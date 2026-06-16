namespace CommitmentsAssistant.Domain.Models;

/// <summary>Outcome of attempting to retrieve a meeting's transcript (delegated-only).</summary>
public enum MeetingTranscriptOutcome
{
    /// <summary>A transcript was retrieved.</summary>
    Retrieved,
    /// <summary>The meeting has no transcript (transcription/recording was not enabled, or not ready).</summary>
    NotAvailable,
    /// <summary>Graph refused the transcript for this meeting (403) — an expected entitlement gap.</summary>
    AccessDenied,
    /// <summary>An unexpected error occurred while retrieving the transcript.</summary>
    Error
}

/// <summary>
/// A finished Teams meeting assembled for review: its metadata, the transcript text
/// (when retrievable) and a rendered view of the meeting chat. Produced by the Graph
/// layer and handed to the Stage-1 distiller. Raw bodies are never logged.
/// </summary>
public sealed record MeetingReview(
    string MeetingId,
    string? Subject,
    Participant Organizer,
    IReadOnlyList<Participant> Attendees,
    DateTimeOffset StartedAt,
    DateTimeOffset EndedAt,
    Uri? JoinUrl,
    string? TranscriptText,
    string? ChatText,
    MeetingTranscriptOutcome TranscriptOutcome,
    string? OutcomeDetail,
    // Per-occurrence Outlook link. Unlike the join URL (shared across a recurring series), this
    // identifies the specific finished occurrence, so it can reach that occurrence's recap.
    Uri? WebLink = null,
    bool IsRecurring = false,
    // Direct SharePoint/Stream link to this occurrence's recording, when one exists (read from
    // the meeting chat's "recording ready" event). Preferred over WebLink/JoinUrl as the source.
    Uri? RecordingUrl = null)
{
    /// <summary>True when there is some content (transcript or chat) worth distilling.</summary>
    public bool HasContent =>
        !string.IsNullOrWhiteSpace(TranscriptText) || !string.IsNullOrWhiteSpace(ChatText);
}

/// <summary>
/// A single action item, commitment, request or follow-up extracted from a meeting by the
/// Stage-1 distiller. Each becomes a synthetic <see cref="CommunicationItem"/> that flows
/// through the ordinary classification pipeline.
/// </summary>
public sealed record MeetingActionItem(
    string Statement,
    string? Owner,
    string? Counterparty,
    string? EvidenceQuote,
    string? ApproxTimestamp);
