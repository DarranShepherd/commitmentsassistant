using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Domain.Configuration;
using CommitmentsAssistant.Domain.Detection;
using CommitmentsAssistant.Domain.Models;
using CommitmentsAssistant.Domain.Reconciliation;
using CommitmentsAssistant.Persistence;
using CommitmentsAssistant.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CommitmentsAssistant.Worker;

/// <summary>
/// End-to-end scan: ingest → persist → deterministic detection → settling → classification
/// → reconciliation → routing → managed-region writes. Each optional integration is skipped
/// gracefully when not configured. Notifications are handled by <see cref="INotificationGate"/>.
/// </summary>
public sealed class ProcessingPipeline : IScanPipeline
{
    private readonly IDbContextFactory<AssistantDbContext> _db;
    private readonly IConfigurationStore _config;
    private readonly IActivityLog _activity;
    private readonly ILogger<ProcessingPipeline> _logger;
    private readonly IGraphIngestionService? _ingestion;
    private readonly ICommitmentClassifier? _classifier;
    private readonly IObsidianVaultReader? _vaultReader;
    private readonly IObsidianVaultWriter? _vaultWriter;
    private readonly INotificationGate? _notifications;
    private readonly IMeetingReviewService? _meetings;
    private readonly IMeetingDistiller? _distiller;
    private readonly ICandidateSummariser? _summariser;

    // Max candidates classified per scan. Sized so a backlog drains in a few scans at the
    // local model's throughput (~3–4s/call) without a single scan running unreasonably long.
    private const int MaxClassificationsPerScan = 100;

    private readonly CandidateDetector _detector = new();
    private readonly ConversationResolver _resolver = new();
    private readonly StaleRequestEvaluator _stale = new();
    private readonly ReconciliationMatcher _matcher = new();
    private readonly RoutingPolicy _routing = new();

    public ProcessingPipeline(
        IDbContextFactory<AssistantDbContext> db,
        IConfigurationStore config,
        IActivityLog activity,
        ILogger<ProcessingPipeline> logger,
        IGraphIngestionService? ingestion = null,
        ICommitmentClassifier? classifier = null,
        IObsidianVaultReader? vaultReader = null,
        IObsidianVaultWriter? vaultWriter = null,
        INotificationGate? notifications = null,
        IMeetingReviewService? meetings = null,
        IMeetingDistiller? distiller = null,
        ICandidateSummariser? summariser = null)
    {
        _db = db;
        _config = config;
        _activity = activity;
        _logger = logger;
        _ingestion = ingestion;
        _classifier = classifier;
        _vaultReader = vaultReader;
        _vaultWriter = vaultWriter;
        _notifications = notifications;
        _meetings = meetings;
        _distiller = distiller;
        _summariser = summariser;
    }

    public async Task<ScanSummary> RunAsync(ScanKind kind, string correlationId, CancellationToken ct)
    {
        var errors = 0;
        var sourceItems = 0;

        CurrentUser user = CurrentUser.Unknown;
        if (_ingestion is not null)
        {
            try { user = await _ingestion.GetCurrentUserAsync(ct) ?? CurrentUser.Unknown; }
            catch { errors++; }
        }

        // 1. Ingest + persist.
        var newComms = new List<CommunicationItem>();
        if (_ingestion is not null)
        {
            var results = await SafeAsync(() => _ingestion.IngestAsync(ct), () => errors++) ?? Array.Empty<IngestionResult>();
            foreach (var r in results)
            {
                if (!r.Succeeded) { errors++; continue; }
                sourceItems += r.Items.Count;
                newComms.AddRange(await PersistNewAsync(r.Items, ct));
            }
        }

        if (sourceItems > 0)
            _logger.LogInformation("[{Correlation}] Ingestion: {New} new of {Total} returned item(s)",
                correlationId, newComms.Count, sourceItems);

        // 2. Deterministic detection over newly-seen messages.
        var detected = await DetectAsync(newComms, user, ct);

        // 2b. Finished-meeting review: distil transcripts + meeting chat into candidates that
        // then flow through the ordinary classification path below.
        detected += await ProcessMeetingsAsync(user, ct);

        // 3. Index vault + apply markdown-based user decisions.
        IReadOnlyList<ObsidianTask> tasks = Array.Empty<ObsidianTask>();
        if (_vaultReader is { IsAvailable: true })
        {
            tasks = await SafeAsync(() => _vaultReader.IndexTasksAsync(ct), () => errors++) ?? Array.Empty<ObsidianTask>();
            await ApplyMarkdownDecisionsAsync(tasks, ct);
        }

        // 3b. Morning: detect stale requests / missed replies the model has not surfaced.
        if (kind == ScanKind.Morning)
            await DetectStaleRequestsAsync(user, tasks, ct);

        // 3c. Re-examine written items whose conversation has gained new, settled activity, so
        // the model can re-judge whether they are now resolved or still under discussion.
        await RequeueChangedConversationsAsync(ct);

        // 4. Classify settled candidates.
        var classified = await ClassifyDueAsync(user, kind, ct);

        // 5/6. Reconcile + route + write.
        var (written, notifications) = await ReconcileRouteWriteAsync(user, tasks, ct);

        // 7. Retention purge (cheap, runs each scan).
        await PurgeAsync(ct);

        return new ScanSummary(sourceItems, newComms.Count, detected, classified, written, notifications, errors);
    }

    // ---------- 1. Persistence of new communications ----------
    private async Task<List<CommunicationItem>> PersistNewAsync(IReadOnlyList<CommunicationItem> items, CancellationToken ct)
    {
        var added = new List<CommunicationItem>();
        if (items.Count == 0) return added;

        await using var db = await _db.CreateDbContextAsync(ct);
        var ids = items.Select(i => i.ExternalId).ToList();
        var existing = await db.Communications
            .Where(c => ids.Contains(c.ExternalId))
            .Select(c => c.ExternalId)
            .ToListAsync(ct);
        var existingSet = existing.ToHashSet(StringComparer.Ordinal);

        foreach (var item in items)
        {
            if (existingSet.Contains(item.ExternalId)) continue;
            db.Communications.Add(CommunicationMapping.ToRecord(item));
            existingSet.Add(item.ExternalId);
            added.Add(item);
        }
        await db.SaveChangesAsync(ct);
        return added;
    }

    // ---------- 2. Detection ----------
    private async Task<int> DetectAsync(IReadOnlyList<CommunicationItem> comms, CurrentUser user, CancellationToken ct)
    {
        if (comms.Count == 0) return 0;
        var settlingMinutes = _config.Current.Processing.ConversationSettlingMinutes;

        await using var db = await _db.CreateDbContextAsync(ct);
        var trust = await BuildSenderTrustAsync(user, db, ct);
        var count = 0;
        foreach (var item in comms)
        {
            var detection = _detector.Evaluate(item, user, trust.Evaluate(item));
            if (!detection.IsCandidate) continue;

            var sourceId = CommunicationMapping.SourceMetadataId(item);
            var existing = await db.Candidates.FirstOrDefaultAsync(c => c.SourceMetadataId == sourceId, ct);
            if (existing is not null) continue; // already a candidate; do not duplicate

            var record = new CandidateRecord
            {
                Id = Guid.NewGuid(),
                SourceMetadataId = sourceId,
                ConversationId = item.ConversationId,
                TriggerExternalId = item.ExternalId,
                Source = item.Source,
                SenderName = item.Sender.DisplayName,
                SourceUrl = item.SourceUrl?.ToString(),
                Status = CandidateStatus.Pending,
                PositiveIndicatorsJson = System.Text.Json.JsonSerializer.Serialize(detection.PositiveIndicators),
                UrgencySignal = detection.UrgencySignal,
                DetectedAt = DateTimeOffset.Now,
                SettleUntil = detection.UrgencySignal ? DateTimeOffset.Now : DateTimeOffset.Now.AddMinutes(settlingMinutes)
            };

            // Generate a short preview for the list during settling. Urgent items skip settling
            // and are classified in this same scan, so a preview would be wasted there.
            if (_summariser is not null && !detection.UrgencySignal)
                record.PreviewSummary = await _summariser.SummariseAsync(item, user, ct);

            db.Candidates.Add(record);
            count++;
        }
        await db.SaveChangesAsync(ct);
        return count;
    }

    /// <summary>
    /// Builds a sender-trust oracle from the user's sent history: every address the user has
    /// emailed (a recipient of a sent message) counts as a known correspondent. Used to tell a
    /// genuine first-contact request apart from cold/spam outreach, which is suppressed.
    /// </summary>
    private static async Task<SenderTrustEvaluator> BuildSenderTrustAsync(
        CurrentUser user, AssistantDbContext db, CancellationToken ct)
    {
        var sentRecipients = await db.Communications
            .Where(c => c.SentByCurrentUser)
            .Select(c => c.RecipientsJson)
            .ToListAsync(ct);

        var known = new List<string>();
        foreach (var json in sentRecipients)
        {
            if (string.IsNullOrWhiteSpace(json)) continue;
            try
            {
                var pairs = System.Text.Json.JsonSerializer.Deserialize<List<string[]>>(json);
                if (pairs is null) continue;
                foreach (var pair in pairs)
                    if (pair.Length >= 1 && !string.IsNullOrWhiteSpace(pair[0]))
                        known.Add(pair[0]);
            }
            catch { /* ignore malformed recipient json */ }
        }

        return new SenderTrustEvaluator(user, known);
    }

    // ---------- 2b. Finished-meeting review (Stage 1 → candidates) ----------
    private async Task<int> ProcessMeetingsAsync(CurrentUser user, CancellationToken ct)
    {
        if (_meetings is null || _distiller is null) return 0;
        if (string.IsNullOrWhiteSpace(_config.Current.LmStudio.SelectedModel)) return 0;
        if (string.IsNullOrEmpty(user.UserId)) return 0; // not signed in

        IReadOnlyList<MeetingReview> meetings;
        try { meetings = await _meetings.GetFinishedMeetingsAsync(user, ct); }
        catch (Exception ex) { _logger.LogWarning("Meeting discovery failed: {Message}", ex.Message); return 0; }
        if (meetings.Count == 0) return 0;

        var created = 0;
        foreach (var meeting in meetings)
        {
            ct.ThrowIfCancellationRequested();

            IReadOnlyList<MeetingActionItem> actions;
            try { actions = await _distiller.DistilAsync(meeting, user, ct); }
            catch (Exception ex)
            {
                // Leave the meeting unmarked so a transient model failure is retried next scan.
                _logger.LogWarning("Meeting distillation failed: {Message}", ex.Message);
                continue;
            }

            var seeds = actions.Select(a => MeetingItemFactory.ToSeed(meeting, a, user)).ToList();
            await PersistNewAsync(seeds.Select(s => s.Item).ToList(), ct);
            created += await CreateMeetingCandidatesAsync(seeds, ct);

            // Mark processed after a successful distil — even with zero action items — so an
            // actionless meeting is not redistilled on every scan.
            try { await _meetings.MarkProcessedAsync(meeting.MeetingId, ct); }
            catch (Exception ex) { _logger.LogWarning("Marking meeting processed failed: {Message}", ex.Message); }
        }

        if (created > 0)
            _logger.LogInformation("Meetings: created {Count} candidate(s) from finished meetings", created);
        return created;
    }

    private async Task<int> CreateMeetingCandidatesAsync(IReadOnlyList<MeetingCandidateSeed> seeds, CancellationToken ct)
    {
        if (seeds.Count == 0) return 0;

        await using var db = await _db.CreateDbContextAsync(ct);
        var now = DateTimeOffset.Now;
        var count = 0;

        foreach (var seed in seeds)
        {
            var sourceId = CommunicationMapping.SourceMetadataId(seed.Item);
            if (await db.Candidates.AnyAsync(c => c.SourceMetadataId == sourceId, ct)) continue;

            db.Candidates.Add(new CandidateRecord
            {
                Id = Guid.NewGuid(),
                SourceMetadataId = sourceId,
                ConversationId = seed.Item.ConversationId,
                TriggerExternalId = seed.Item.ExternalId,
                Source = seed.Item.Source,
                SenderName = seed.Item.Sender.DisplayName,
                SourceUrl = seed.Item.SourceUrl?.ToString(),
                MeetingExtract = seed.Extract,
                MeetingTimestamp = seed.Timestamp,
                Status = CandidateStatus.Pending,
                PositiveIndicatorsJson = System.Text.Json.JsonSerializer.Serialize(seed.Hints),
                UrgencySignal = seed.Urgency,
                DetectedAt = now,
                // The meeting has already finished, so there is nothing to settle — classify next pass.
                SettleUntil = now
            });
            count++;
        }

        await db.SaveChangesAsync(ct);
        return count;
    }

    // ---------- 3. Markdown-driven user decisions ----------
    private async Task ApplyMarkdownDecisionsAsync(IReadOnlyList<ObsidianTask> tasks, CancellationToken ct)
    {
        // The same source id can appear on more than one task — a commitment written into two
        // managed notes, moved between funnel notes, or duplicated by the user. Group by source
        // id (a plain ToDictionary throws on the collision) and keep the task that carries a user
        // action, so an explicit dismiss/complete anywhere in the vault is still honoured.
        var bySource = tasks.Where(t => !string.IsNullOrEmpty(t.SourceMetadataId))
            .GroupBy(t => t.SourceMetadataId!, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(
                g => g.Key,
                g => g.OrderByDescending(t => t.IsDismissed).ThenByDescending(t => t.IsCompleted).First(),
                StringComparer.OrdinalIgnoreCase);
        if (bySource.Count == 0) return;

        await using var db = await _db.CreateDbContextAsync(ct);
        var candidates = await db.Candidates
            .Where(c => bySource.Keys.Contains(c.SourceMetadataId))
            .ToListAsync(ct);

        foreach (var c in candidates)
        {
            var task = bySource[c.SourceMetadataId];
            if (task.IsDismissed && c.Status != CandidateStatus.Dismissed)
            {
                c.Status = CandidateStatus.Dismissed;
                c.Dismissed = true;
            }
            else if (task.IsCompleted && c.Status != CandidateStatus.Done)
            {
                c.Status = CandidateStatus.Done;
            }
        }
        await db.SaveChangesAsync(ct);
    }

    // ---------- 3b. Stale request / missed reply detection ----------
    private async Task DetectStaleRequestsAsync(CurrentUser user, IReadOnlyList<ObsidianTask> tasks, CancellationToken ct)
    {
        var staleCfg = _config.Current.StaleRequests;
        var window = DateTimeOffset.Now.AddDays(-Math.Max(7, _config.Current.Graph.InitialLookbackDays));

        await using var db = await _db.CreateDbContextAsync(ct);
        var recent = await db.Communications
            .Where(c => c.CreatedAt >= window)
            .OrderBy(c => c.CreatedAt)
            .ToListAsync(ct);
        if (recent.Count == 0) return;

        var trust = await BuildSenderTrustAsync(user, db, ct);

        var byConversation = recent
            .Select(CommunicationMapping.ToDomain)
            .GroupBy(m => m.ConversationId)
            .ToDictionary(g => g.Key, g => g.OrderBy(m => m.CreatedAt).ToList());

        var now = DateTimeOffset.Now;
        var created = 0;

        foreach (var convo in byConversation.Values)
        {
            foreach (var trigger in convo)
            {
                ct.ThrowIfCancellationRequested();
                // Only inbound requests/questions directed to the user are candidates for staleness.
                var detection = _detector.Evaluate(trigger, user, trust.Evaluate(trigger));
                if (trigger.SentByCurrentUser || !detection.IsCandidate) continue;

                var sourceId = CommunicationMapping.SourceMetadataId(trigger);
                if (await db.Candidates.AnyAsync(c => c.SourceMetadataId == sourceId, ct)) continue;

                var later = convo.Where(m => m.CreatedAt > trigger.CreatedAt).ToList();
                var resolution = _resolver.Resolve(trigger, later, user);

                var hasTask = tasks.Any(t =>
                    string.Equals(t.ConversationMetadataId, trigger.ConversationId, StringComparison.OrdinalIgnoreCase) ||
                    TitleLike(t.Text, trigger.PlainTextBody));

                var eval = _stale.Evaluate(trigger, resolution, staleCfg, hasTask, now);
                if (!eval.IsStale) continue;

                db.Candidates.Add(new CandidateRecord
                {
                    Id = Guid.NewGuid(),
                    SourceMetadataId = sourceId,
                    ConversationId = trigger.ConversationId,
                    TriggerExternalId = trigger.ExternalId,
                    Source = trigger.Source,
                    SenderName = trigger.Sender.DisplayName,
                    SourceUrl = trigger.SourceUrl?.ToString(),
                    Status = CandidateStatus.Classified,
                    Classification = ClassificationType.MissedReply,
                    Title = Summarise(trigger),
                    Description = eval.Reason,
                    Destination = Destination.Inbox,
                    ActionableForUser = true,
                    Confidence = 0.7,
                    Evidence = eval.Reason,
                    DecisionSummary = $"No reply after {eval.AgeHours:F0}h (threshold {eval.ThresholdHours:F0}h).",
                    UrgencySignal = detection.UrgencySignal,
                    DetectedAt = trigger.CreatedAt,
                    ClassifiedAt = now,
                    Version = Domain.Text.MessageCleaner.ContentHash(sourceId + ":missedreply")[..16]
                });
                created++;
            }
        }

        if (created > 0)
        {
            await db.SaveChangesAsync(ct);
            _logger.LogInformation("Morning stale pass created {Count} possible missed-reply item(s)", created);
        }
    }

    private static bool TitleLike(string a, string b) =>
        Domain.Reconciliation.TitleSimilarity.Similarity(a, b) >= 0.6;

    private static string Summarise(CommunicationItem item)
    {
        var text = string.IsNullOrWhiteSpace(item.Subject) ? item.PlainTextBody : item.Subject!;
        text = text.Replace('\n', ' ').Replace('\r', ' ').Trim();
        return text.Length <= 100 ? text : text[..100] + "…";
    }

    // ---------- 3c. Re-classification on conversation change ----------
    /// <summary>
    /// Marks a written candidate for re-classification when its conversation has new messages
    /// that arrived after it was last classified AND have since settled. The model then
    /// re-reads the full thread and decides whether it is resolved, still owned, transferred,
    /// or merely under discussion — rather than a naive "a reply was sent ⇒ done" rule.
    /// </summary>
    private async Task RequeueChangedConversationsAsync(CancellationToken ct)
    {
        if (_classifier is null || string.IsNullOrWhiteSpace(_config.Current.LmStudio.SelectedModel))
            return;

        var now = DateTimeOffset.Now;
        var settledBefore = now - TimeSpan.FromMinutes(Math.Max(0, _config.Current.Processing.ConversationSettlingMinutes));

        await using var db = await _db.CreateDbContextAsync(ct);
        var written = await db.Candidates
            .Where(c => c.Status == CandidateStatus.Written && !c.Dismissed)
            .ToListAsync(ct);
        if (written.Count == 0) return;

        var convIds = written.Select(c => c.ConversationId).Distinct().ToList();
        var msgs = await db.Communications
            .Where(m => convIds.Contains(m.ConversationId))
            .Select(m => new { m.ConversationId, m.CreatedAt })
            .ToListAsync(ct);
        var newestByConv = msgs
            .GroupBy(x => x.ConversationId)
            .ToDictionary(g => g.Key, g => g.Max(x => x.CreatedAt));

        var requeued = 0;
        foreach (var c in written)
        {
            if (!newestByConv.TryGetValue(c.ConversationId, out var newest)) continue;
            var lastSeen = c.ClassifiedAt ?? c.DetectedAt;
            if (newest > lastSeen && newest <= settledBefore)
            {
                // Re-queue; WrittenAt is preserved so reconciliation still knows it was written.
                c.Status = CandidateStatus.Pending;
                c.SettleUntil = now;
                requeued++;
            }
        }

        if (requeued > 0)
        {
            await db.SaveChangesAsync(ct);
            _logger.LogInformation("Re-queued {Count} candidate(s) for re-classification after new conversation activity", requeued);
        }
    }

    // ---------- 4. Classification ----------
    private async Task<int> ClassifyDueAsync(CurrentUser user, ScanKind kind, CancellationToken ct)
    {
        if (_classifier is null) return 0;
        if (string.IsNullOrWhiteSpace(_config.Current.LmStudio.SelectedModel)) return 0;

        await using var db = await _db.CreateDbContextAsync(ct);
        var now = DateTimeOffset.Now;
        // Pick up Pending candidates whose settling has elapsed, AND previously Failed ones
        // that are due for a retry (their SettleUntil acts as a back-off timer). This lets
        // transient failures — a model being unavailable, a malformed reply — self-heal.
        var due = await db.Candidates
            .Where(c => (c.Status == CandidateStatus.Pending || c.Status == CandidateStatus.Failed)
                        && c.SettleUntil != null && c.SettleUntil <= now)
            .OrderBy(c => c.DetectedAt)
            .Take(MaxClassificationsPerScan)
            .ToListAsync(ct);

        if (due.Count == 0) return 0;

        var count = 0;
        foreach (var candidate in due)
        {
            ct.ThrowIfCancellationRequested();
            var request = await BuildRequestAsync(candidate, user, db, ct);
            if (request is null) { candidate.Status = CandidateStatus.Discarded; continue; }

            ClassificationResult result;
            try { result = await _classifier.ClassifyAsync(request, ct); }
            catch (Exception ex)
            {
                _logger.LogWarning("Classification failed for {Id}: {Message}", candidate.SourceMetadataId, ex.Message);
                MarkForRetry(candidate, now);
                continue;
            }

            if (!result.IsValid)
            {
                _logger.LogWarning("Classification invalid for {Id}: {Error}", candidate.SourceMetadataId, result.ValidationError);
                MarkForRetry(candidate, now);
                continue;
            }

            ApplyClassification(candidate, result, user);
            count++;
        }

        await db.SaveChangesAsync(ct);
        return count;
    }

    // Back-off before a failed candidate is retried, so a persistently-bad item can't
    // hammer the model on every scan. Existing Failed items (with a past SettleUntil) are
    // eligible immediately on the next scan; only freshly-failed ones wait.
    private static readonly TimeSpan RetryBackoff = TimeSpan.FromMinutes(15);

    private static void MarkForRetry(CandidateRecord candidate, DateTimeOffset now)
    {
        candidate.Status = CandidateStatus.Failed;
        candidate.SettleUntil = now + RetryBackoff;
    }

    private async Task<ClassificationRequest?> BuildRequestAsync(
        CandidateRecord candidate, CurrentUser user, AssistantDbContext db, CancellationToken ct)
    {
        var trigger = await db.Communications.FirstOrDefaultAsync(c => c.ExternalId == candidate.TriggerExternalId, ct);
        if (trigger is null) return null;

        var convo = await db.Communications
            .Where(c => c.ConversationId == candidate.ConversationId)
            .OrderBy(c => c.CreatedAt)
            .ToListAsync(ct);

        var triggerItem = CommunicationMapping.ToDomain(trigger);
        var domainConvo = convo.Select(CommunicationMapping.ToDomain).ToList();
        var preceding = domainConvo.Where(m => m.CreatedAt < triggerItem.CreatedAt).TakeLast(5).ToList();
        var later = domainConvo.Where(m => m.CreatedAt > triggerItem.CreatedAt).ToList();

        var resolution = _resolver.Resolve(triggerItem, later, user);

        var hints = System.Text.Json.JsonSerializer
            .Deserialize<List<string>>(candidate.PositiveIndicatorsJson) ?? new();
        if (!triggerItem.SentByCurrentUser && !resolution.DirectlyAddressedToUser)
            hints.Add("this message was sent to a group/list/channel, not addressed to you by name");
        if (resolution.HandledByOther)
            hints.Add("another participant has already replied — it was most likely picked up by someone else, not you");

        return new ClassificationRequest
        {
            Trigger = triggerItem,
            PrecedingMessages = preceding,
            LaterMessages = later,
            ConversationState = resolution.State,
            CurrentUser = user,
            CurrentTime = DateTimeOffset.Now,
            DeterministicIndicators = hints
        };
    }

    private static void ApplyClassification(CandidateRecord candidate, ClassificationResult r, CurrentUser user)
    {
        // When a re-classification resolves a previously-written item, the model typically
        // returns destination None — but we need to remember where it lived so it can be
        // ticked in place. Preserve the original placement (destination/confidence/urgent).
        var preservePlacement = r.Resolved && candidate.WrittenAt != null;

        candidate.Classification = r.Classification;
        // The classifier suggests a priority, but a user's hand-set priority wins and survives
        // re-classification.
        if (!candidate.PriorityOverridden) candidate.Priority = r.Priority;
        candidate.Title = string.IsNullOrWhiteSpace(r.Title) ? candidate.Title ?? "(no title)" : r.Title;
        candidate.Description = r.Description;
        candidate.Destination = preservePlacement ? candidate.Destination : r.Destination;
        candidate.Urgent = preservePlacement ? candidate.Urgent : r.Urgent;
        candidate.DueDate = r.DueDate;
        candidate.WaitingOn = r.WaitingOn;
        // Owner is informational (not placement), so always reflect the latest classification —
        // even when placement is preserved on resolve, ownership may have transferred.
        candidate.Owner = r.Owner;
        candidate.Resolved = r.Resolved;
        candidate.ActionableForUser = r.IsActionableForCurrentUser(user);
        candidate.Confidence = preservePlacement ? candidate.Confidence : r.Confidence;
        candidate.Evidence = r.Evidence;
        candidate.DecisionSummary = r.DecisionSummary;
        candidate.ClassifiedAt = DateTimeOffset.Now;
        candidate.Status = CandidateStatus.Classified;
        candidate.Version = VersionToken(r);
    }

    private static string VersionToken(ClassificationResult r) =>
        Domain.Text.MessageCleaner.ContentHash($"{r.Title}|{r.Destination}|{r.Urgent}|{r.Resolved}|{r.Confidence:F2}")[..16];

    // ---------- 5/6. Reconcile + route + write ----------
    private async Task<(int written, int notifications)> ReconcileRouteWriteAsync(
        CurrentUser user, IReadOnlyList<ObsidianTask> tasks, CancellationToken ct)
    {
        if (_vaultWriter is null || string.IsNullOrWhiteSpace(_config.Current.Obsidian.VaultPath))
            return (0, 0);

        var processing = _config.Current.Processing;
        await using var db = await _db.CreateDbContextAsync(ct);

        var candidates = await db.Candidates
            .Where(c => c.Status == CandidateStatus.Classified || c.Status == CandidateStatus.Written
                        || c.Status == CandidateStatus.AlreadyRepresented || c.Status == CandidateStatus.Done)
            .ToListAsync(ct);

        // Explicit "Move to Daily/Now/Soon" decisions from the tray. A deliberate user move
        // pins the item to that funnel note, overriding the confidence gate and task matching.
        var moveDecisions = await db.UserDecisions
            .Where(d => d.Kind == UserDecisionKind.MoveToDaily || d.Kind == UserDecisionKind.MoveToNow
                        || d.Kind == UserDecisionKind.MoveToSoon)
            .ToListAsync(ct);
        var pinned = moveDecisions
            .GroupBy(d => d.CandidateId)
            .ToDictionary(g => g.Key, g => DestinationFor(g.OrderByDescending(x => x.CreatedAt).First().Kind));

        var now = DateTimeOffset.Now;
        var today = DateOnly.FromDateTime(DateTime.Today);

        // The Daily funnel is date-stamped: each scan re-writes its items into *today's* note.
        // Any candidate previously written to an earlier day's daily note must therefore have
        // that old note's region rebuilt this scan — open items roll forward into today's note
        // (re-added below), while dismissed/resolved/relocated ones simply vanish. Either way the
        // prior day must not keep a stale copy. Capture those dates now, before the loop overwrites
        // WrittenAt with today's timestamp.
        var staleDailyDates = candidates
            .Where(c => c.Destination == Destination.Daily && c.WrittenAt is not null)
            .Select(c => DateOnly.FromDateTime(c.WrittenAt!.Value.LocalDateTime))
            .Where(d => d < today)
            .ToHashSet();

        var inboxItems = new List<ManagedItem>();
        var funnel = new Dictionary<Destination, List<ManagedItem>>
        {
            [Destination.Daily] = new(), [Destination.Now] = new(), [Destination.Soon] = new()
        };
        var notifications = 0;

        // Renders a (completed) item back into the note it was written to, by routing it as if
        // it were still open — so an auto-resolved task is ticked in place, not relocated.
        void TickInPlace(CandidateRecord c)
        {
            var place = PlaceAsIfOpen(c, processing, user);
            var ticked = ToManagedItem(c, place.Section) with { Section = place.Section, Completed = true };
            if (place.Bucket == RoutingBucket.Funnel) funnel[place.FunnelDestination].Add(ticked);
            else if (place.Bucket == RoutingBucket.Inbox) inboxItems.Add(ticked);
        }

        foreach (var c in candidates)
        {
            if (c.Dismissed || c.Status == CandidateStatus.Dismissed) continue;

            // Auto-resolved items: show ticked for a grace window, then they drop out.
            if (c.Status == CandidateStatus.Done)
            {
                if (c.Resolved && c.ClassifiedAt is { } resolvedAt && now - resolvedAt <= ResolvedTickGrace)
                    TickInPlace(c);
                continue; // user-ticked (Resolved == false) items are simply left out
            }

            // Explicit user move wins: place it in the chosen funnel note regardless of
            // confidence or a similar existing task. (Once resolved, it falls through to tick.)
            if (pinned.TryGetValue(c.Id, out var pinnedDest) && !c.Resolved)
            {
                funnel[pinnedDest].Add(ToManagedItem(c, SectionForDestination(pinnedDest)));
                c.Status = CandidateStatus.Written;
                c.Destination = pinnedDest;
                c.WrittenAt = now;
                continue;
            }

            var result = ToResult(c, user);
            var match = _matcher.Match(
                new ReconciliationInput(c.SourceMetadataId,
                    Uri.TryCreate(c.SourceUrl, UriKind.Absolute, out var u) ? u : null,
                    c.ConversationId, c.Title ?? ""),
                tasks.Where(t => !t.InManagedRegion).ToList());

            var hasMatch = match.IsMatch;
            var decision = _routing.Decide(result, processing, user, hasMatch);

            if (hasMatch)
            {
                c.Status = CandidateStatus.AlreadyRepresented;
                continue;
            }

            if (decision.Bucket == RoutingBucket.None)
            {
                // A previously-written item the model now considers resolved: tick it in place
                // this cycle (and for the grace window), then it drops.
                if (c.Resolved && c.WrittenAt != null)
                {
                    c.Status = CandidateStatus.Done;
                    c.ClassifiedAt = now; // marks resolved-at for the grace window
                    TickInPlace(c);
                }
                else
                {
                    c.Status = CandidateStatus.Discarded;
                }
                continue;
            }

            var item = ToManagedItem(c, decision.Section);
            if (decision.Bucket == RoutingBucket.Funnel)
                funnel[decision.FunnelDestination].Add(item with { Section = decision.Section });
            else
                inboxItems.Add(item);

            c.Status = CandidateStatus.Written;
            c.WrittenAt = now;

            if (decision.Notify && _notifications is not null)
            {
                var sent = await _notifications.TryNotifyAsync(c, ct);
                if (sent) notifications++;
            }
        }

        var written = 0;
        var inbox = await _vaultWriter.WriteInboxAsync(inboxItems, ct);
        if (inbox.Written) written += inboxItems.Count;

        // Always reconcile every funnel destination — including empty ones — so a note whose
        // last managed item was dismissed/done/resolved gets its region cleared rather than
        // keeping a stale entry. (The writer no-ops for notes that have no managed region.)
        foreach (var (dest, items) in funnel)
        {
            var res = await _vaultWriter.WriteFunnelRegionAsync(dest, items, ct);
            if (res.Written) written += items.Count;
        }

        // Roll-forward cleanup: today's daily note was (re)written above with all live Daily
        // items; now rebuild each earlier day's daily region so the item is not duplicated across
        // notes. All live items have rolled into today, so these prior regions empty out.
        foreach (var date in staleDailyDates)
            await _vaultWriter.WriteDailyRegionAsync(date, Array.Empty<ManagedItem>(), ct);

        await db.SaveChangesAsync(ct);
        return (written, notifications);
    }

    // How long an auto-resolved item stays visible (ticked) before it drops out of the region.
    // 24h so an item resolved during the day is still ticked at the next morning's stand-up.
    private static readonly TimeSpan ResolvedTickGrace = TimeSpan.FromHours(24);

    private static Destination DestinationFor(UserDecisionKind kind) => kind switch
    {
        UserDecisionKind.MoveToDaily => Destination.Daily,
        UserDecisionKind.MoveToNow => Destination.Now,
        UserDecisionKind.MoveToSoon => Destination.Soon,
        _ => Destination.Inbox
    };

    private static InboxSection SectionForDestination(Destination d) => d switch
    {
        Destination.Daily => InboxSection.Daily,
        Destination.Now => InboxSection.Now,
        Destination.Soon => InboxSection.NextUp,
        _ => InboxSection.NextUp
    };

    /// <summary>
    /// Routes a candidate as if it were still open, to find which note/section it belongs to —
    /// used to tick an auto-resolved item in the same place it was originally written.
    /// </summary>
    private RoutingDecision PlaceAsIfOpen(CandidateRecord c, ProcessingConfiguration p, CurrentUser user)
    {
        var asIfOpen = new ClassificationResult
        {
            ActionRequired = true,
            Owner = user.NameTokens.FirstOrDefault() ?? "you",
            Classification = c.Classification ?? ClassificationType.PossibleAction,
            Title = c.Title ?? "",
            Destination = c.Destination,
            Urgent = c.Urgent,
            Confidence = c.Confidence,
            Resolved = false,
            IsValid = true
        };
        return _routing.Decide(asIfOpen, p, user, hasMatchingTask: false);
    }

    private static ClassificationResult ToResult(CandidateRecord c, CurrentUser user) => new()
    {
        ActionRequired = true,
        // Re-state ownership so RoutingPolicy.IsActionableForCurrentUser resolves correctly
        // from the persisted ActionableForUser flag captured at classification time.
        Owner = c.ActionableForUser
            ? (user.NameTokens.FirstOrDefault() ?? user.DisplayName)
            : (c.WaitingOn ?? "another person"),
        Classification = c.Classification ?? ClassificationType.PossibleAction,
        Priority = c.Priority ?? Priority.P2,
        Title = c.Title ?? "",
        Description = c.Description ?? "",
        Destination = c.Destination,
        Urgent = c.Urgent,
        DueDate = c.DueDate,
        WaitingOn = c.WaitingOn,
        Resolved = c.Resolved,
        Confidence = c.Confidence,
        Evidence = c.Evidence ?? "",
        DecisionSummary = c.DecisionSummary ?? "",
        IsValid = true
    };

    private static ManagedItem ToManagedItem(CandidateRecord c, InboxSection section) => new()
    {
        Section = section,
        Title = c.Title ?? "(no title)",
        SourceUrl = Uri.TryCreate(c.SourceUrl, UriKind.Absolute, out var u) ? u : null,
        Source = c.Source,
        MeetingExtract = c.MeetingExtract,
        MeetingTimestamp = c.MeetingTimestamp,
        DetectedAt = c.DetectedAt,
        Confidence = c.Confidence,
        Reason = c.DecisionSummary ?? c.Evidence ?? "",
        SourceMetadataId = c.SourceMetadataId,
        ConversationId = c.ConversationId
    };

    // ---------- 7. Retention ----------
    private async Task PurgeAsync(CancellationToken ct)
    {
        var p = _config.Current.Processing;
        var rawCutoff = DateTimeOffset.Now.AddDays(-Math.Max(1, p.RawMessageRetentionDays));
        var candidateCutoff = DateTimeOffset.Now.AddDays(-Math.Max(1, p.CandidateRetentionDays));

        await using var db = await _db.CreateDbContextAsync(ct);

        var stale = await db.Communications
            .Where(c => !c.BodyPurged && c.IngestedAt < rawCutoff)
            .ToListAsync(ct);
        foreach (var c in stale) { c.Body = null; c.BodyPurged = true; }

        var oldCandidates = await db.Candidates
            .Where(c => c.DetectedAt < candidateCutoff &&
                        (c.Status == CandidateStatus.Done || c.Status == CandidateStatus.Dismissed
                         || c.Status == CandidateStatus.Discarded || c.Status == CandidateStatus.AlreadyRepresented))
            .ToListAsync(ct);
        db.Candidates.RemoveRange(oldCandidates);

        if (stale.Count > 0 || oldCandidates.Count > 0)
            await db.SaveChangesAsync(ct);
    }

    private static async Task<T?> SafeAsync<T>(Func<Task<T>> action, Action onError) where T : class
    {
        try { return await action(); }
        catch { onError(); return null; }
    }
}

/// <summary>
/// Decides — using full notification policy and suppression — whether to actually raise a
/// Windows notification for a candidate. Implemented in Slice 7.
/// </summary>
public interface INotificationGate
{
    Task<bool> TryNotifyAsync(CommitmentsAssistant.Persistence.Entities.CandidateRecord candidate, CancellationToken cancellationToken);
}
