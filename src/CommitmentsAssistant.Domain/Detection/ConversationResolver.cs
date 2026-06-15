using CommitmentsAssistant.Domain.Models;

namespace CommitmentsAssistant.Domain.Detection;

public sealed record ConversationResolution(
    ConversationState State,
    bool Resolved,
    bool OwnershipTransferred,
    bool CurrentUserResponded)
{
    /// <summary>
    /// True when the trigger was a request NOT addressed to the current user personally
    /// (e.g. to a shared mailbox / list / channel) and another participant has already
    /// replied — i.e. it was most likely handled by someone else, not the current user.
    /// </summary>
    public bool HandledByOther { get; init; }

    /// <summary>True when the trigger was directed at the current user by name or as the sole recipient.</summary>
    public bool DirectlyAddressedToUser { get; init; }
}

/// <summary>
/// Examines a trigger message together with later messages in the same conversation to
/// decide whether an apparent action is still open, has been answered by the current
/// user, was resolved, or whether someone else took ownership. Pure / unit-testable.
/// </summary>
public sealed class ConversationResolver
{
    public ConversationResolution Resolve(
        CommunicationItem trigger,
        IReadOnlyList<CommunicationItem> laterMessages,
        CurrentUser user)
    {
        var later = laterMessages
            .Where(m => m.CreatedAt > trigger.CreatedAt)
            .OrderBy(m => m.CreatedAt)
            .ToList();

        var triggerIsInboundRequest = !trigger.SentByCurrentUser;
        var triggerIsSentQuestion = trigger.SentByCurrentUser && (trigger.PlainTextBody?.Contains('?') ?? false);

        var userResponded = later.Any(m => m.SentByCurrentUser);
        var otherResponded = later.Any(m => !m.SentByCurrentUser);

        // Was the request aimed at the current user specifically, or at a group/list?
        var directlyAddressed =
            trigger.MentionsCurrentUser ||
            (trigger.Recipients.Count == 1 && user.IsCurrentUser(trigger.Recipients[0]));

        // A group/shared request that someone else has already answered is most likely
        // theirs to own, not the current user's.
        var handledByOther = triggerIsInboundRequest && !directlyAddressed && !userResponded && otherResponded;

        var resolvedByCompletion = later.Any(m =>
            PhraseSets.ContainsAny(m.PlainTextBody ?? "", PhraseSets.CompletionPhrases));

        var ownershipTransferred = later.Any(m =>
            !m.SentByCurrentUser &&
            PhraseSets.ContainsAny(m.PlainTextBody ?? "", PhraseSets.OwnershipTransferPhrases));

        // A sent commitment followed by the user's own completion message is resolved.
        var selfResolved = trigger.SentByCurrentUser && later.Any(m =>
            m.SentByCurrentUser &&
            PhraseSets.ContainsAny(m.PlainTextBody ?? "", PhraseSets.CompletionPhrases));

        var resolved = resolvedByCompletion || ownershipTransferred || selfResolved;

        ConversationState state;
        if (resolved)
            state = ConversationState.Resolved;
        else if (handledByOther)
            // Group/shared request another participant has already picked up.
            state = ConversationState.AwaitingOther;
        else if (triggerIsInboundRequest && !userResponded)
            state = ConversationState.AwaitingCurrentUser;
        else if (triggerIsInboundRequest && userResponded)
            state = ConversationState.AwaitingOther;
        else if (triggerIsSentQuestion && !otherResponded)
            state = ConversationState.AwaitingOther;
        else
            state = ConversationState.Open;

        return new ConversationResolution(state, resolved, ownershipTransferred, userResponded)
        {
            HandledByOther = handledByOther,
            DirectlyAddressedToUser = directlyAddressed
        };
    }
}
