using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Configuration;
using CommitmentsAssistant.Domain.Models;
using CommitmentsAssistant.Domain.Reconciliation;
using Xunit;

namespace CommitmentsAssistant.Tests;

public class RoutingPolicyTests
{
    private readonly RoutingPolicy _policy = new();
    private readonly ProcessingConfiguration _config = new();

    private ClassificationResult Owned(Destination dest, double confidence, bool urgent = false,
        ClassificationType type = ClassificationType.ExplicitCommitment, bool resolved = false) => new()
    {
        ActionRequired = true,
        Owner = "Alex",
        Classification = type,
        Title = "Do the thing",
        Destination = dest,
        Urgent = urgent,
        Resolved = resolved,
        Confidence = confidence,
        IsValid = true
    };

    [Fact]
    public void HighConfidenceNowGoesToFunnel()
    {
        var d = _policy.Decide(Owned(Destination.Now, 0.95), _config, TestData.Alex, hasMatchingTask: false);
        Assert.Equal(RoutingBucket.Funnel, d.Bucket);
        Assert.Equal(Destination.Now, d.FunnelDestination);
    }

    [Fact]
    public void LowConfidenceActionableGoesToInbox()
    {
        var d = _policy.Decide(Owned(Destination.Now, 0.6), _config, TestData.Alex, hasMatchingTask: false);
        Assert.Equal(RoutingBucket.Inbox, d.Bucket);
    }

    [Fact]
    public void MatchingTaskSuppressesAllWriting()
    {
        var d = _policy.Decide(Owned(Destination.Now, 0.99), _config, TestData.Alex, hasMatchingTask: true);
        Assert.Equal(RoutingBucket.None, d.Bucket);
    }

    [Fact]
    public void WaitingOnOtherGoesToInboxWaitingSection()
    {
        var r = Owned(Destination.Inbox, 0.8, type: ClassificationType.WaitingOnOther);
        r = r with { Owner = "Alice" };
        var d = _policy.Decide(r, _config, TestData.Alex, hasMatchingTask: false);
        Assert.Equal(RoutingBucket.Inbox, d.Bucket);
        Assert.Equal(InboxSection.WaitingOnOthers, d.Section);
    }

    [Fact]
    public void MissedReplyGoesToMissedSection()
    {
        var r = Owned(Destination.Inbox, 0.8, type: ClassificationType.MissedReply);
        var d = _policy.Decide(r, _config, TestData.Alex, hasMatchingTask: false);
        Assert.Equal(InboxSection.PossibleMissedReplies, d.Section);
    }

    [Fact]
    public void UrgentOwnedHighConfidenceTriggersNotify()
    {
        var d = _policy.Decide(Owned(Destination.Daily, 0.95, urgent: true), _config, TestData.Alex, hasMatchingTask: false);
        Assert.True(d.Notify);
        Assert.Equal(InboxSection.Urgent, d.Section);
    }

    [Fact]
    public void ResolvedItemIsNotWritten()
    {
        var d = _policy.Decide(Owned(Destination.Now, 0.95, resolved: true), _config, TestData.Alex, hasMatchingTask: false);
        Assert.Equal(RoutingBucket.None, d.Bucket);
    }

    [Fact]
    public void DailyUsesDailyThreshold()
    {
        // 0.91 >= AutomaticDailyNoteThreshold (0.9) but < Now/Soon threshold (0.92)
        var daily = _policy.Decide(Owned(Destination.Daily, 0.91), _config, TestData.Alex, false);
        Assert.Equal(RoutingBucket.Funnel, daily.Bucket);

        var now = _policy.Decide(Owned(Destination.Now, 0.91), _config, TestData.Alex, false);
        Assert.Equal(RoutingBucket.Inbox, now.Bucket);
    }
}
