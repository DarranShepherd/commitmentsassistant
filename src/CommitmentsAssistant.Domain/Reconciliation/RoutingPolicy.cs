using CommitmentsAssistant.Domain.Configuration;
using CommitmentsAssistant.Domain.Models;

namespace CommitmentsAssistant.Domain.Reconciliation;

public enum RoutingBucket
{
    /// <summary>Nothing is written to Obsidian.</summary>
    None,
    /// <summary>Written directly to a Daily/Now/Soon funnel note (high confidence).</summary>
    Funnel,
    /// <summary>Written to the AI Commitments Inbox.</summary>
    Inbox
}

public sealed record RoutingDecision(
    RoutingBucket Bucket,
    InboxSection Section,
    Destination FunnelDestination,
    bool Notify);

/// <summary>
/// Decides where a classified candidate is written and whether it qualifies for an urgent
/// notification. Pure and unit-testable. Application code performs the actual writing.
/// </summary>
public sealed class RoutingPolicy
{
    public RoutingDecision Decide(
        ClassificationResult result,
        ProcessingConfiguration config,
        CurrentUser user,
        bool hasMatchingTask)
    {
        if (!result.IsValid || hasMatchingTask)
            return new RoutingDecision(RoutingBucket.None, InboxSection.Daily, Destination.None, false);

        var actionable = result.IsActionableForCurrentUser(user);
        var waiting = result.Classification == ClassificationType.WaitingOnOther;
        var missed = result.Classification == ClassificationType.MissedReply;
        var urgent = result.Urgent && actionable;

        // Nothing to surface.
        if (!actionable && !waiting && !missed)
            return new RoutingDecision(RoutingBucket.None, InboxSection.Daily, Destination.None, false);

        var section = SectionFor(result, actionable, waiting, missed, urgent);

        var funnelEligible =
            actionable && !waiting && !missed &&
            result.Destination is Destination.Daily or Destination.Now or Destination.Soon &&
            result.Confidence >= AutoThreshold(result.Destination, config);

        var notify =
            urgent &&
            result.Confidence >= config.UrgentConfidenceThreshold &&
            !result.Resolved;

        return funnelEligible
            ? new RoutingDecision(RoutingBucket.Funnel, section, result.Destination, notify)
            : new RoutingDecision(RoutingBucket.Inbox, section, result.Destination, notify);
    }

    private static InboxSection SectionFor(ClassificationResult r, bool actionable, bool waiting, bool missed, bool urgent)
    {
        if (urgent) return InboxSection.Urgent;
        if (waiting) return InboxSection.WaitingOnOthers;
        if (missed) return InboxSection.PossibleMissedReplies;
        return r.Destination switch
        {
            Destination.Daily => InboxSection.Daily,
            Destination.Now => InboxSection.Now,
            Destination.Soon => InboxSection.NextUp,
            _ => InboxSection.NextUp // uncertain (Inbox) actionable items
        };
    }

    private static double AutoThreshold(Destination dest, ProcessingConfiguration config) =>
        dest == Destination.Daily ? config.AutomaticDailyNoteThreshold : config.AutomaticNowSoonThreshold;
}
