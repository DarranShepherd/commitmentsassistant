using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Detection;
using CommitmentsAssistant.Domain.Models;
using Xunit;

namespace CommitmentsAssistant.Tests;

public class ConversationResolverTests
{
    private readonly ConversationResolver _resolver = new();

    [Fact]
    public void InboundRequestWithNoReplyAwaitsCurrentUser()
    {
        var trigger = TestData.Message("Can you review the figures?", createdAt: DateTimeOffset.Now.AddHours(-2));
        var result = _resolver.Resolve(trigger, Array.Empty<CommunicationItem>(), TestData.Alex);
        Assert.Equal(ConversationState.AwaitingCurrentUser, result.State);
        Assert.False(result.Resolved);
    }

    [Fact]
    public void UserReplyMovesToAwaitingOther()
    {
        var trigger = TestData.Message("Can you review the figures?", createdAt: DateTimeOffset.Now.AddHours(-2));
        var reply = TestData.Message("Sure, looking now.", sentByUser: true, createdAt: DateTimeOffset.Now.AddHours(-1));
        var result = _resolver.Resolve(trigger, new[] { reply }, TestData.Alex);
        Assert.Equal(ConversationState.AwaitingOther, result.State);
        Assert.True(result.CurrentUserResponded);
    }

    [Fact]
    public void CompletionMessageResolvesConversation()
    {
        var trigger = TestData.Message("Can you deploy the fix?", createdAt: DateTimeOffset.Now.AddHours(-3));
        var done = TestData.Message("Done, deployed and verified.", sentByUser: true,
            createdAt: DateTimeOffset.Now.AddHours(-1));
        var result = _resolver.Resolve(trigger, new[] { done }, TestData.Alex);
        Assert.Equal(ConversationState.Resolved, result.State);
        Assert.True(result.Resolved);
    }

    [Fact]
    public void GroupRequestAnsweredByColleagueIsNotAwaitingCurrentUser()
    {
        // A request to a list (3 recipients), not mentioning the user, that a colleague answers.
        var stefan = new Participant("stefan@example.com", "Stefan Example");
        var trigger = TestData.Message(
            "Can someone tell me how to reset my reporting password?",
            sender: TestData.Alice,
            mentionsUser: false,
            createdAt: DateTimeOffset.Now.AddHours(-2),
            recipients: new[] { TestData.AlexP, stefan, new Participant("support@example.com", "Support") });
        var reply = TestData.Message("Sure — Settings > Security > Reset.",
            sender: stefan, createdAt: DateTimeOffset.Now.AddHours(-1));

        var result = _resolver.Resolve(trigger, new[] { reply }, TestData.Alex);

        Assert.True(result.HandledByOther);
        Assert.False(result.DirectlyAddressedToUser);
        Assert.Equal(ConversationState.AwaitingOther, result.State);
    }

    [Fact]
    public void PersonalRequestStillAwaitsCurrentUserEvenIfOthersChime()
    {
        // Directed at the user by name (@mention); another person commenting doesn't release them.
        var trigger = TestData.Message("Alex, can you approve the budget?",
            mentionsUser: true, createdAt: DateTimeOffset.Now.AddHours(-2));
        var other = TestData.Message("Looks reasonable to me.",
            sender: TestData.Alice, createdAt: DateTimeOffset.Now.AddHours(-1));

        var result = _resolver.Resolve(trigger, new[] { other }, TestData.Alex);

        Assert.True(result.DirectlyAddressedToUser);
        Assert.False(result.HandledByOther);
        Assert.Equal(ConversationState.AwaitingCurrentUser, result.State);
    }

    [Fact]
    public void OwnershipTransferIsDetected()
    {
        var trigger = TestData.Message("Who can take the incident?", createdAt: DateTimeOffset.Now.AddHours(-3));
        var transfer = TestData.Message("I'll take this one, leave it with me.", sender: TestData.Alice,
            createdAt: DateTimeOffset.Now.AddHours(-1));
        var result = _resolver.Resolve(trigger, new[] { transfer }, TestData.Alex);
        Assert.True(result.OwnershipTransferred);
        Assert.True(result.Resolved);
    }
}
