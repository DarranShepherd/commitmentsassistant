using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Persistence;
using CommitmentsAssistant.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace CommitmentsAssistant.Worker;

/// <summary>
/// Applies the full notification policy and suppression rules before raising a Windows
/// notification, and records notification history. The classifier never reaches this code;
/// only the routing stage does, and only for items it already judged urgent and owned.
/// </summary>
public sealed class NotificationGate : INotificationGate
{
    private readonly INotifier? _notifier;
    private readonly IDbContextFactory<AssistantDbContext> _db;
    private readonly IConfigurationStore _config;
    private readonly IActivityLog _activity;
    private readonly ILogger<NotificationGate> _logger;

    public NotificationGate(
        IDbContextFactory<AssistantDbContext> db,
        IConfigurationStore config,
        IActivityLog activity,
        ILogger<NotificationGate> logger,
        INotifier? notifier = null)
    {
        _db = db;
        _config = config;
        _activity = activity;
        _logger = logger;
        _notifier = notifier;
    }

    public async Task<bool> TryNotifyAsync(CandidateRecord candidate, CancellationToken ct)
    {
        if (_notifier is null) return false;

        var p = _config.Current.Processing;

        // Policy gates (routing already verified urgent + owner + unresolved + no task match).
        if (!candidate.ActionableForUser || !candidate.Urgent || candidate.Resolved || candidate.Dismissed)
            return await Record(candidate, NotificationOutcome.SuppressedNotUrgent, ct);
        if (candidate.Confidence < p.UrgentConfidenceThreshold)
            return await Record(candidate, NotificationOutcome.SuppressedNotUrgent, ct);

        await using var db = await _db.CreateDbContextAsync(ct);

        // Already notified for this candidate version?
        var alreadyNotified = await db.Notifications.AnyAsync(
            n => n.CandidateId == candidate.Id && n.CandidateVersion == candidate.Version
                 && n.Outcome == NotificationOutcome.Sent, ct);
        if (alreadyNotified)
            return await Record(candidate, NotificationOutcome.SuppressedAlreadyNotified, ct);

        // Throttle across all notifications.
        var throttleCutoff = DateTimeOffset.Now.AddMinutes(-Math.Max(0, p.NotificationThrottleMinutes));
        var lastSentAt = await db.Notifications
            .Where(n => n.Outcome == NotificationOutcome.Sent)
            .OrderByDescending(n => n.Id)
            .Select(n => (DateTimeOffset?)n.CreatedAt)
            .FirstOrDefaultAsync(ct);
        if (lastSentAt is not null && lastSentAt.Value >= throttleCutoff)
            return await Record(candidate, NotificationOutcome.SuppressedThrottled, ct);

        try
        {
            await _notifier.ShowUrgentAsync(new UrgentNotification
            {
                CandidateId = candidate.Id.ToString(),
                Sender = candidate.SenderName ?? "someone",
                Title = candidate.Title ?? "Possible urgent request",
                SourceUrl = Uri.TryCreate(candidate.SourceUrl, UriKind.Absolute, out var u) ? u : null,
                Version = candidate.Version
            }, ct);

            await _activity.RecordAsync("Notification", $"Urgent notification raised: '{candidate.Title}'");
            return await Record(candidate, NotificationOutcome.Sent, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Notification failed: {Message}", ex.Message);
            return await Record(candidate, NotificationOutcome.Failed, ct);
        }
    }

    private async Task<bool> Record(CandidateRecord candidate, NotificationOutcome outcome, CancellationToken ct)
    {
        await using var db = await _db.CreateDbContextAsync(ct);
        db.Notifications.Add(new NotificationRecord
        {
            CandidateId = candidate.Id,
            CandidateVersion = candidate.Version,
            CreatedAt = DateTimeOffset.Now,
            Outcome = outcome
        });
        await db.SaveChangesAsync(ct);
        return outcome == NotificationOutcome.Sent;
    }
}
