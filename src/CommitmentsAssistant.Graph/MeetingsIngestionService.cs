using System.Globalization;
using System.Text;
using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Domain.Models;
using CommitmentsAssistant.Domain.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Graph.Models.ODataErrors;
using GraphModels = Microsoft.Graph.Models;

namespace CommitmentsAssistant.Graph;

/// <summary>
/// Reviews finished Teams meetings on the signed-in user's calendar. For each meeting it
/// resolves the online meeting, reads the transcript (WebVTT) and the meeting chat, and
/// returns a <see cref="MeetingReview"/> for the Stage-1 distiller.
///
/// Delegated access only — no application permissions or access policies. Transcript access
/// is documented for users on the meeting invite, but entitlement varies: a 403 (or a meeting
/// with transcription disabled) is an expected per-meeting outcome that is recorded and never
/// fails the scan. A per-meeting watermark prevents reprocessing.
/// </summary>
public sealed class MeetingsIngestionService : IMeetingReviewService
{
    private const int MaxMeetingsPerRun = 20;
    // Graph caps $top at 50 for chat messages.
    private const int MaxChatMessages = 50;

    // How long after a meeting ends we keep retrying a missing transcript before giving up
    // (transcripts can take several minutes to become available after the meeting ends).
    private static readonly TimeSpan TranscriptReadyGrace = TimeSpan.FromHours(24);

    private readonly GraphClientProvider _graph;
    private readonly ISyncCursorStore _cursors;
    private readonly IConfigurationStore _config;
    private readonly ILogger<MeetingsIngestionService> _logger;

    public MeetingsIngestionService(
        GraphClientProvider graph,
        ISyncCursorStore cursors,
        IConfigurationStore config,
        ILogger<MeetingsIngestionService> logger)
    {
        _graph = graph;
        _cursors = cursors;
        _config = config;
        _logger = logger;
    }

    private static string CursorKey(string meetingId) => $"meeting:{meetingId}";

    public async Task MarkProcessedAsync(string meetingId, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(meetingId))
            await _cursors.SetWatermarkAsync(CursorKey(meetingId), DateTimeOffset.Now, cancellationToken);
    }

    public async Task<IReadOnlyList<MeetingReview>> GetFinishedMeetingsAsync(CurrentUser user, CancellationToken ct)
    {
        var reviews = new List<MeetingReview>();
        if (!_config.Current.Graph.IncludeTeamsMeetings) return reviews;

        var now = DateTimeOffset.UtcNow;
        var lookback = now.AddDays(-Math.Max(1, _config.Current.Graph.MeetingLookbackDays));

        List<GraphModels.Event> events;
        try
        {
            events = await ListFinishedTeamsMeetingsAsync(lookback, now, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Listing calendar meetings failed: {Message}", ex.Message);
            return reviews;
        }

        var processed = 0;
        foreach (var ev in events)
        {
            if (processed >= MaxMeetingsPerRun) break;
            ct.ThrowIfCancellationRequested();

            var joinUrl = ev.OnlineMeeting?.JoinUrl;
            if (string.IsNullOrEmpty(joinUrl) || string.IsNullOrEmpty(ev.Id)) continue;

            // Use the calendar event id as the stable per-meeting key (the onlineMeeting id is
            // resolved fresh each time and is not guaranteed stable across queries).
            var meetingKey = ev.Id!;
            var cursor = await _cursors.GetAsync(CursorKey(meetingKey), ct);
            if (cursor.Watermark is not null) continue; // already processed

            processed++;
            var ended = ParseTime(ev.End) ?? now;

            var review = await BuildReviewAsync(ev, meetingKey, joinUrl!, ended, user, ct);

            if (review.HasContent)
            {
                // Leave unmarked: the pipeline marks it processed after a successful distil so a
                // transient model failure can be retried.
                reviews.Add(review);
            }
            else if (IsTerminalWithoutContent(review, ended, now))
            {
                await MarkProcessedAsync(meetingKey, ct);
            }

            RecordOutcome(meetingKey, review.TranscriptOutcome, review.OutcomeDetail);
        }

        if (reviews.Count > 0)
            _logger.LogInformation("Meetings: {Count} finished meeting(s) ready for distillation", reviews.Count);
        return reviews;
    }

    private async Task<List<GraphModels.Event>> ListFinishedTeamsMeetingsAsync(
        DateTimeOffset from, DateTimeOffset to, CancellationToken ct)
    {
        var client = _graph.Client;
        var page = await client.Me.CalendarView.GetAsync(rc =>
        {
            rc.QueryParameters.StartDateTime = from.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            rc.QueryParameters.EndDateTime = to.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
            rc.QueryParameters.Select = new[] { "id", "subject", "start", "end", "isOnlineMeeting", "onlineMeetingProvider", "onlineMeeting", "organizer", "attendees", "webLink", "type", "seriesMasterId" };
            rc.QueryParameters.Orderby = new[] { "end/dateTime desc" };
            rc.QueryParameters.Top = 50;
        }, ct);

        var results = new List<GraphModels.Event>();
        foreach (var ev in page?.Value ?? new())
        {
            if (ev.IsOnlineMeeting != true) continue;
            if (ev.OnlineMeetingProvider != GraphModels.OnlineMeetingProviderType.TeamsForBusiness) continue;
            var ended = ParseTime(ev.End);
            if (ended is null || ended > to) continue; // not finished yet
            results.Add(ev);
        }
        return results;
    }

    private async Task<MeetingReview> BuildReviewAsync(
        GraphModels.Event ev, string meetingKey, string joinUrl, DateTimeOffset ended, CurrentUser user, CancellationToken ct)
    {
        var organizer = ToParticipant(ev.Organizer?.EmailAddress) ?? new Participant("unknown", null);
        var attendees = (ev.Attendees ?? new())
            .Select(a => ToParticipant(a.EmailAddress))
            .Where(p => p is not null)
            .Select(p => p!)
            .ToList();
        var started = ParseTime(ev.Start) ?? ended;
        Uri? joinUri = Uri.TryCreate(joinUrl, UriKind.Absolute, out var u) ? u : null;
        Uri? webLink = Uri.TryCreate(ev.WebLink, UriKind.Absolute, out var wl) ? wl : null;
        var isRecurring = ev.Type is GraphModels.EventType.Occurrence or GraphModels.EventType.Exception
                          || !string.IsNullOrEmpty(ev.SeriesMasterId);

        string? transcriptText = null;
        string? chatText = null;
        Uri? recordingUrl = null;
        var outcome = MeetingTranscriptOutcome.NotAvailable;
        string? detail = null;

        // Resolve the online meeting (needed for both the transcript and the chat thread id).
        GraphModels.OnlineMeeting? onlineMeeting;
        try
        {
            onlineMeeting = await ResolveOnlineMeetingAsync(joinUrl, ct);
        }
        catch (ODataError ex) when (ex.ResponseStatusCode == 403)
        {
            return Review(MeetingTranscriptOutcome.AccessDenied, "online meeting access denied");
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Resolving online meeting {Ref} failed: {Message}", ShortRef(meetingKey), ex.Message);
            return Review(MeetingTranscriptOutcome.Error, "resolve failed");
        }

        if (onlineMeeting?.Id is null)
            return Review(MeetingTranscriptOutcome.NotAvailable, "no online meeting found");

        // Transcript (best-effort; entitlement gaps are expected).
        try
        {
            transcriptText = await FetchTranscriptAsync(onlineMeeting.Id!, started, ended, ct);
            outcome = transcriptText is null ? MeetingTranscriptOutcome.NotAvailable : MeetingTranscriptOutcome.Retrieved;
        }
        catch (ODataError ex) when (ex.ResponseStatusCode is 403)
        {
            outcome = MeetingTranscriptOutcome.AccessDenied;
            detail = "transcript access denied";
        }
        catch (ODataError ex) when (ex.ResponseStatusCode is 404)
        {
            outcome = MeetingTranscriptOutcome.NotAvailable;
        }
        catch (Exception ex)
        {
            outcome = MeetingTranscriptOutcome.Error;
            detail = "transcript fetch failed";
            _logger.LogWarning("Transcript fetch for {Ref} failed: {Message}", ShortRef(meetingKey), ex.Message);
        }

        // Meeting chat + recording link (separate failure domain; never blocks the transcript).
        try
        {
            (chatText, recordingUrl) = await FetchChatAndRecordingAsync(onlineMeeting.ChatInfo?.ThreadId, started, ended, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Meeting chat fetch for {Ref} failed: {Message}", ShortRef(meetingKey), ex.Message);
        }

        return Review(outcome, detail);

        MeetingReview Review(MeetingTranscriptOutcome o, string? d) => new(
            MeetingId: meetingKey,
            Subject: ev.Subject,
            Organizer: organizer,
            Attendees: attendees,
            StartedAt: started,
            EndedAt: ended,
            JoinUrl: joinUri,
            TranscriptText: transcriptText,
            ChatText: chatText,
            TranscriptOutcome: o,
            OutcomeDetail: d,
            WebLink: webLink,
            IsRecurring: isRecurring,
            RecordingUrl: recordingUrl);
    }

    private async Task<GraphModels.OnlineMeeting?> ResolveOnlineMeetingAsync(string joinUrl, CancellationToken ct)
    {
        var escaped = joinUrl.Replace("'", "''");
        var page = await _graph.Client.Me.OnlineMeetings.GetAsync(rc =>
        {
            rc.QueryParameters.Filter = $"JoinWebUrl eq '{escaped}'";
        }, ct);
        return page?.Value?.FirstOrDefault();
    }

    private async Task<string?> FetchTranscriptAsync(
        string onlineMeetingId, DateTimeOffset started, DateTimeOffset ended, CancellationToken ct)
    {
        var transcripts = await _graph.Client.Me.OnlineMeetings[onlineMeetingId].Transcripts.GetAsync(cancellationToken: ct);
        var all = transcripts?.Value ?? new();

        GraphModels.CallTranscript? transcript;
        if (all.Count <= 1)
        {
            transcript = all.FirstOrDefault();
        }
        else
        {
            // A recurring series exposes one online meeting with a transcript per occurrence.
            // Select the transcript created within THIS occurrence's window (transcripts appear
            // shortly after a meeting ends) rather than the latest, which belongs to another
            // occurrence. If none matches, return nothing rather than the wrong occurrence's text.
            var windowStart = started - TimeSpan.FromHours(1);
            var windowEnd = ended + TimeSpan.FromHours(48);
            transcript = all
                .Where(t => t.CreatedDateTime is { } c && c >= windowStart && c <= windowEnd)
                .OrderBy(t => t.CreatedDateTime!.Value)
                .FirstOrDefault();
        }
        if (transcript?.Id is null) return null;

        // The transcript content endpoint determines the format from the Accept header; the
        // SDK's default ("application/octet-stream, application/json") is rejected with
        // "Invalid format ... specified". Request VTT explicitly. (Kiota's TryAdd leaves a
        // value set here in place, so this replaces the default rather than appending to it.)
        await using var stream = await _graph.Client.Me.OnlineMeetings[onlineMeetingId]
            .Transcripts[transcript.Id].Content.GetAsync(rc => rc.Headers.Add("Accept", "text/vtt"), ct);
        if (stream is null) return null;

        using var reader = new StreamReader(stream, Encoding.UTF8);
        var vtt = await reader.ReadToEndAsync(ct);
        return TranscriptParser.RenderPlainText(vtt);
    }

    private async Task<(string? ChatText, Uri? RecordingUrl)> FetchChatAndRecordingAsync(
        string? threadId, DateTimeOffset started, DateTimeOffset ended, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(threadId)) return (null, null);

        var messages = await _graph.Client.Chats[threadId].Messages.GetAsync(rc =>
        {
            rc.QueryParameters.Top = MaxChatMessages;
            rc.QueryParameters.Orderby = new[] { "createdDateTime desc" };
        }, ct);
        var all = messages?.Value ?? new();

        // Chat text from real messages (system/event messages are excluded here).
        var sb = new StringBuilder();
        foreach (var m in all
                     .Where(m => m.MessageType is null or GraphModels.ChatMessageType.Message)
                     .OrderBy(m => m.CreatedDateTime ?? DateTimeOffset.MinValue))
        {
            var isHtml = m.Body?.ContentType == GraphModels.BodyType.Html;
            var text = Domain.Text.MessageCleaner.CleanChat(m.Body?.Content, isHtml);
            if (string.IsNullOrWhiteSpace(text)) continue;
            var who = m.From?.User?.DisplayName ?? "Unknown";
            sb.Append(who).Append(": ").AppendLine(text);
        }
        var chat = sb.ToString().Trim();

        return (chat.Length == 0 ? null : chat, FindRecordingUrl(all, started, ended));
    }

    /// <summary>
    /// Extracts the recording's SharePoint/Stream link from the chat's "recording ready" system
    /// event (<c>callRecordingEventMessageDetail.callRecordingUrl</c>). For a recurring series the
    /// shared chat carries one event per occurrence, so the event is matched to THIS occurrence by
    /// time. Returns null when there is no (matching) recording.
    /// </summary>
    private static Uri? FindRecordingUrl(
        IEnumerable<GraphModels.ChatMessage> messages, DateTimeOffset started, DateTimeOffset ended)
    {
        var events = messages
            .Select(m => new
            {
                m.CreatedDateTime,
                Detail = m.EventDetail as GraphModels.CallRecordingEventMessageDetail
            })
            .Where(x => !string.IsNullOrEmpty(x.Detail?.CallRecordingUrl)
                        && x.Detail!.CallRecordingStatus is null or GraphModels.CallRecordingStatus.Success)
            .ToList();
        if (events.Count == 0) return null;

        var windowStart = started - TimeSpan.FromHours(1);
        var windowEnd = ended + TimeSpan.FromHours(48);
        var match = events
            .Where(x => x.CreatedDateTime is { } c && c >= windowStart && c <= windowEnd)
            .OrderByDescending(x => x.CreatedDateTime)
            .FirstOrDefault()
            ?? (events.Count == 1 ? events[0] : null); // single, unambiguous recording

        return Uri.TryCreate(match?.Detail?.CallRecordingUrl, UriKind.Absolute, out var u) ? u : null;
    }

    private static bool IsTerminalWithoutContent(MeetingReview review, DateTimeOffset ended, DateTimeOffset now) =>
        review.TranscriptOutcome switch
        {
            MeetingTranscriptOutcome.AccessDenied => true,
            // Give a freshly-ended meeting time for its transcript to appear before giving up.
            MeetingTranscriptOutcome.NotAvailable => now - ended > TranscriptReadyGrace,
            _ => false // Error / Retrieved-with-no-text: allow a retry next scan
        };

    private void RecordOutcome(string meetingKey, MeetingTranscriptOutcome outcome, string? detail)
    {
        // Per-meeting transcript outcome is diagnostic detail about delegated entitlement, so it
        // goes to the log file only — not the user-facing activity feed, where it is just noise.
        // Never log subjects or bodies, only a stable short ref and the outcome.
        if (detail is null)
            _logger.LogInformation("Meeting {Ref}: transcript {Outcome}", ShortRef(meetingKey), outcome);
        else
            _logger.LogInformation("Meeting {Ref}: transcript {Outcome} ({Detail})", ShortRef(meetingKey), outcome, detail);
    }

    private static DateTimeOffset? ParseTime(GraphModels.DateTimeTimeZone? dt)
    {
        if (dt?.DateTime is null) return null;
        // calendarView returns UTC by default; treat a bare date-time as UTC.
        if (DateTimeOffset.TryParse(dt.DateTime, CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var parsed))
            return parsed;
        return null;
    }

    private static Participant? ToParticipant(GraphModels.EmailAddress? email)
    {
        if (email is null || string.IsNullOrWhiteSpace(email.Address)) return null;
        return new Participant(email.Address!, email.Name);
    }

    private static string ShortRef(string? id) =>
        string.IsNullOrEmpty(id) ? "(unknown)" : "#" + Domain.Text.MessageCleaner.ContentHash(id)[..8];
}
