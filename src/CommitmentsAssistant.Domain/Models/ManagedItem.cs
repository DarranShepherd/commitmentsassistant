using CommitmentsAssistant.Domain;

namespace CommitmentsAssistant.Domain.Models;

/// <summary>Sections of the AI Commitments Inbox managed region.</summary>
public enum InboxSection
{
    Urgent,
    Daily,
    Now,
    NextUp,
    WaitingOnOthers,
    PossibleMissedReplies
}

/// <summary>
/// A single suggestion to be rendered into an app-managed Markdown region.
/// The stable <see cref="SourceMetadataId"/> lets reruns update rather than duplicate.
/// </summary>
public sealed record ManagedItem
{
    public required InboxSection Section { get; init; }
    public required string Title { get; init; }
    public Uri? SourceUrl { get; init; }

    /// <summary>The originating source, used to label the source link appropriately.</summary>
    public CommunicationSource? Source { get; init; }

    /// <summary>For meeting items: a short transcript/chat extract and approximate time, shown to
    /// disambiguate an item whose source link points only at the meeting. Null otherwise.</summary>
    public string? MeetingExtract { get; init; }
    public string? MeetingTimestamp { get; init; }
    public DateTimeOffset DetectedAt { get; init; }
    public double Confidence { get; init; }
    public string Reason { get; init; } = "";

    /// <summary>e.g. "teams:{message-id}" or "outlook:{message-id}" — stable across reruns.</summary>
    public required string SourceMetadataId { get; init; }
    public string? ConversationId { get; init; }

    public bool Completed { get; init; }
}
