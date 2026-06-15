namespace CommitmentsAssistant.Domain.Models;

/// <summary>
/// Normalised representation of a single message from any source (Outlook or Teams).
/// PlainTextBody has already had HTML, quoted history, signatures and footers stripped.
/// Raw bodies are never logged.
/// </summary>
public sealed record CommunicationItem(
    Guid Id,
    CommunicationSource Source,
    string ExternalId,
    string ConversationId,
    string? ParentExternalId,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ModifiedAt,
    Participant Sender,
    IReadOnlyList<Participant> Recipients,
    string? Subject,
    string PlainTextBody,
    bool MentionsCurrentUser,
    bool SentByCurrentUser,
    bool CurrentUserParticipated,
    Uri? SourceUrl,
    string ContentHash);
