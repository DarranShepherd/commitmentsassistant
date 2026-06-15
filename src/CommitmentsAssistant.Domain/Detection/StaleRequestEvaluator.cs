using CommitmentsAssistant.Domain.Configuration;
using CommitmentsAssistant.Domain.Models;

namespace CommitmentsAssistant.Domain.Detection;

public sealed record StaleEvaluation(
    bool IsStale,
    double ThresholdHours,
    double AgeHours,
    string Reason);

/// <summary>
/// Detects possible missed replies / stale requests. A request or question directed to
/// the current user that has not been responded to, not resolved by anyone else, has no
/// matching Obsidian task, and has exceeded a context-specific age threshold.
/// </summary>
public sealed class StaleRequestEvaluator
{
    public StaleEvaluation Evaluate(
        CommunicationItem trigger,
        ConversationResolution resolution,
        StaleRequestConfiguration config,
        bool hasMatchingTask,
        DateTimeOffset now)
    {
        var ageHours = (now - trigger.CreatedAt).TotalHours;
        var threshold = ThresholdFor(trigger, config);

        if (resolution.Resolved)
            return new StaleEvaluation(false, threshold, ageHours, "conversation resolved");
        if (hasMatchingTask)
            return new StaleEvaluation(false, threshold, ageHours, "already tracked by an Obsidian task");

        // Inbound request the user has not answered.
        var inboundUnanswered =
            !trigger.SentByCurrentUser &&
            resolution.State == ConversationState.AwaitingCurrentUser;

        // A sent commitment/question the user is still owed a follow-up on.
        var sentOutstanding =
            trigger.SentByCurrentUser &&
            resolution.State == ConversationState.AwaitingOther;

        if (!inboundUnanswered && !sentOutstanding)
            return new StaleEvaluation(false, threshold, ageHours, "no outstanding direction");

        if (ageHours < threshold)
            return new StaleEvaluation(false, threshold, ageHours, "within threshold");

        var reason = inboundUnanswered
            ? "unanswered request directed to you"
            : "your sent request has had no reply";
        return new StaleEvaluation(true, threshold, ageHours, reason);
    }

    private static double ThresholdFor(CommunicationItem trigger, StaleRequestConfiguration config)
    {
        // Priority contact takes precedence (shortest threshold).
        if (config.PriorityContacts.Any(p =>
                trigger.Sender.Matches(p) ||
                (trigger.Sender.DisplayName?.Contains(p, StringComparison.OrdinalIgnoreCase) ?? false)))
            return config.PriorityContactHours;

        if (trigger.SentByCurrentUser)
            return config.SentCommitmentHours;

        return trigger.Source switch
        {
            CommunicationSource.TeamsOneToOneChat => config.DirectChatHours,
            CommunicationSource.TeamsGroupChat => config.GroupChatHours,
            CommunicationSource.TeamsChannel => config.ChannelMentionHours,
            CommunicationSource.OutlookInbox => config.DirectEmailHours,
            _ => config.DirectEmailHours
        };
    }
}
