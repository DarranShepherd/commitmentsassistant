using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Configuration;
using CommitmentsAssistant.Domain.Detection;
using CommitmentsAssistant.Domain.Models;
using Xunit;

namespace CommitmentsAssistant.Tests;

public class StaleRequestEvaluatorTests
{
    private readonly StaleRequestEvaluator _evaluator = new();
    private readonly StaleRequestConfiguration _config = new();

    private static ConversationResolution AwaitingUser =>
        new(ConversationState.AwaitingCurrentUser, false, false, false);

    [Fact]
    public void OldUnansweredDirectChatIsStale()
    {
        var trigger = TestData.Message("Can you confirm the rollout time?",
            source: CommunicationSource.TeamsOneToOneChat,
            createdAt: DateTimeOffset.Now.AddHours(-48));
        var result = _evaluator.Evaluate(trigger, AwaitingUser, _config, hasMatchingTask: false, DateTimeOffset.Now);
        Assert.True(result.IsStale);
    }

    [Fact]
    public void RecentRequestIsNotStale()
    {
        var trigger = TestData.Message("Can you confirm the rollout time?",
            source: CommunicationSource.TeamsOneToOneChat,
            createdAt: DateTimeOffset.Now.AddHours(-1));
        var result = _evaluator.Evaluate(trigger, AwaitingUser, _config, hasMatchingTask: false, DateTimeOffset.Now);
        Assert.False(result.IsStale);
    }

    [Fact]
    public void MatchingTaskSuppressesStale()
    {
        var trigger = TestData.Message("Can you confirm the rollout time?",
            source: CommunicationSource.TeamsOneToOneChat,
            createdAt: DateTimeOffset.Now.AddHours(-72));
        var result = _evaluator.Evaluate(trigger, AwaitingUser, _config, hasMatchingTask: true, DateTimeOffset.Now);
        Assert.False(result.IsStale);
    }

    [Fact]
    public void ResolvedConversationIsNotStale()
    {
        var trigger = TestData.Message("Can you confirm?", source: CommunicationSource.TeamsOneToOneChat,
            createdAt: DateTimeOffset.Now.AddHours(-72));
        var resolved = new ConversationResolution(ConversationState.Resolved, true, false, true);
        var result = _evaluator.Evaluate(trigger, resolved, _config, hasMatchingTask: false, DateTimeOffset.Now);
        Assert.False(result.IsStale);
    }

    [Fact]
    public void PriorityContactUsesShorterThreshold()
    {
        _config.PriorityContacts.Add("alice@example.com");
        var trigger = TestData.Message("Need your input before noon.",
            source: CommunicationSource.OutlookInbox,
            createdAt: DateTimeOffset.Now.AddHours(-9));
        var result = _evaluator.Evaluate(trigger, AwaitingUser, _config, hasMatchingTask: false, DateTimeOffset.Now);
        Assert.True(result.IsStale);
        Assert.Equal(_config.PriorityContactHours, result.ThresholdHours);
    }
}
