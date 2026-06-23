using System.ComponentModel.DataAnnotations;
using CommitmentsAssistant.Domain;

namespace CommitmentsAssistant.Persistence.Entities;

/// <summary>Delta links (Outlook) and watermarks (Teams) per source key.</summary>
public sealed class SyncCursor
{
    [Key] public string SourceKey { get; set; } = "";   // e.g. "outlook:inbox", "teams:chat:{id}"
    public string? DeltaLink { get; set; }
    public DateTimeOffset? Watermark { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>
/// Normalised communication metadata + (removable) body. After the raw-message
/// retention period the Body is purged but the excerpt/hash/identifiers remain.
/// </summary>
public sealed class CommunicationRecord
{
    [Key] public Guid Id { get; set; }
    public CommunicationSource Source { get; set; }

    [MaxLength(512)] public string ExternalId { get; set; } = "";
    [MaxLength(512)] public string ConversationId { get; set; } = "";
    [MaxLength(512)] public string? ParentExternalId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset? ModifiedAt { get; set; }

    [MaxLength(512)] public string SenderId { get; set; } = "";
    [MaxLength(256)] public string? SenderName { get; set; }
    public string RecipientsJson { get; set; } = "[]";

    [MaxLength(1024)] public string? Subject { get; set; }

    /// <summary>Full normalised body. Null once purged after retention.</summary>
    public string? Body { get; set; }

    /// <summary>Short retained evidence excerpt that survives purge.</summary>
    [MaxLength(400)] public string? EvidenceExcerpt { get; set; }

    public bool BodyPurged { get; set; }

    [MaxLength(128)] public string ContentHash { get; set; } = "";
    public bool MentionsCurrentUser { get; set; }
    public bool SentByCurrentUser { get; set; }
    public bool CurrentUserParticipated { get; set; }

    [MaxLength(2048)] public string? SourceUrl { get; set; }
    public DateTimeOffset IngestedAt { get; set; }
}

/// <summary>An action candidate and its latest classification.</summary>
public sealed class CandidateRecord
{
    [Key] public Guid Id { get; set; }

    /// <summary>Stable id used in Markdown comments, e.g. "teams:{message-id}".</summary>
    [MaxLength(600)] public string SourceMetadataId { get; set; } = "";
    [MaxLength(512)] public string ConversationId { get; set; } = "";
    [MaxLength(512)] public string TriggerExternalId { get; set; } = "";
    public CommunicationSource Source { get; set; }

    [MaxLength(512)] public string? SenderName { get; set; }
    [MaxLength(2048)] public string? SourceUrl { get; set; }

    /// <summary>
    /// For meeting-sourced candidates: a short verbatim transcript/chat extract and the
    /// approximate time into the meeting it was said. Surfaced on the rendered item because a
    /// link to the meeting alone is too ambiguous to identify the action. Null for other sources.
    /// </summary>
    [MaxLength(320)] public string? MeetingExtract { get; set; }
    [MaxLength(32)] public string? MeetingTimestamp { get; set; }

    public CandidateStatus Status { get; set; } = CandidateStatus.Pending;

    // Deterministic detection evidence.
    public string PositiveIndicatorsJson { get; set; } = "[]";
    public bool UrgencySignal { get; set; }

    /// <summary>
    /// Short LLM-generated preview shown in the activity list while the candidate settles,
    /// before full classification produces a <see cref="Title"/>. Null when no model is
    /// configured or the preview call failed.
    /// </summary>
    [MaxLength(200)] public string? PreviewSummary { get; set; }

    // Classification (latest).
    public ClassificationType? Classification { get; set; }
    /// <summary>
    /// Priority suggested by the classifier (P1 highest). Null until classified. Once the user
    /// sets it by hand, <see cref="PriorityOverridden"/> stops re-classification overwriting it.
    /// </summary>
    public Priority? Priority { get; set; }
    /// <summary>True when the user has set the priority by hand; suppresses classifier overwrite.</summary>
    public bool PriorityOverridden { get; set; }
    [MaxLength(512)] public string? Title { get; set; }
    public string? Description { get; set; }
    public Destination Destination { get; set; } = Destination.None;
    public bool Urgent { get; set; }
    public DateOnly? DueDate { get; set; }
    [MaxLength(256)] public string? WaitingOn { get; set; }
    /// <summary>
    /// Who the classifier judged owns this action. For items the current user does not own
    /// (e.g. WaitingOnOther) this is the other person's name; surfaced in the candidates view
    /// so items "owned by someone else" can be shown or filtered out.
    /// </summary>
    [MaxLength(256)] public string? Owner { get; set; }
    public bool Resolved { get; set; }
    /// <summary>True when the classifier judged the current user owns this action.</summary>
    public bool ActionableForUser { get; set; }
    public double Confidence { get; set; }
    [MaxLength(800)] public string? Evidence { get; set; }
    [MaxLength(800)] public string? DecisionSummary { get; set; }

    /// <summary>Version token (hash of title+destination+confidence) to detect change.</summary>
    [MaxLength(128)] public string Version { get; set; } = "";

    public DateTimeOffset DetectedAt { get; set; }
    public DateTimeOffset? SettleUntil { get; set; }
    public DateTimeOffset? ClassifiedAt { get; set; }
    public DateTimeOffset? WrittenAt { get; set; }
    [MaxLength(64)] public string? CorrelationId { get; set; }

    public bool Dismissed { get; set; }
}

/// <summary>Projection of an Obsidian task observed during indexing.</summary>
public sealed class ObsidianTaskRef
{
    [Key] public int Id { get; set; }
    [MaxLength(600)] public string? SourceMetadataId { get; set; }
    [MaxLength(512)] public string? ConversationId { get; set; }
    [MaxLength(1024)] public string FilePath { get; set; } = "";
    public int LineNumber { get; set; }
    public string Text { get; set; } = "";
    public bool Completed { get; set; }
    public bool Dismissed { get; set; }
    public DateTimeOffset LastSeenAt { get; set; }
}

public sealed class UserDecisionRecord
{
    [Key] public int Id { get; set; }
    public Guid CandidateId { get; set; }
    public UserDecisionKind Kind { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    [MaxLength(64)] public string? Source { get; set; } // "tray" | "markdown"
}

public sealed class NotificationRecord
{
    [Key] public int Id { get; set; }
    public Guid CandidateId { get; set; }
    [MaxLength(128)] public string CandidateVersion { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public NotificationOutcome Outcome { get; set; }
}

/// <summary>Processing history and errors for the activity view.</summary>
public sealed class ProcessingEvent
{
    [Key] public int Id { get; set; }
    [MaxLength(64)] public string? CorrelationId { get; set; }
    public DateTimeOffset Timestamp { get; set; }
    [MaxLength(64)] public string Category { get; set; } = "";   // Scan, Ingestion, Classification, Reconciliation, Write, Notification, Error
    [MaxLength(1024)] public string Message { get; set; } = "";
    public bool IsError { get; set; }
}

/// <summary>Generic key/value app state (e.g. last morning review timestamp).</summary>
public sealed class KeyValueState
{
    [Key] public string Key { get; set; } = "";
    public string? Value { get; set; }
}
