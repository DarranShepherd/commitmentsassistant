using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Detection;
using Xunit;

namespace CommitmentsAssistant.Tests;

public class CandidateDetectorTests
{
    private readonly CandidateDetector _detector = new();

    [Theory]
    [InlineData("Can you review the deployment plan before Friday?")]
    [InlineData("Could you send me the latest figures?")]
    [InlineData("Please update the dashboard when you get a chance.")]
    [InlineData("Would you mind taking a look at this?")]
    public void DetectsRequestLanguage(string body)
    {
        var result = _detector.Evaluate(TestData.Message(body), TestData.Alex);
        Assert.True(result.IsCandidate);
        Assert.Contains(result.PositiveIndicators, p => p.Contains("request") || p.Contains("question") || p.Contains("polite"));
    }

    [Fact]
    public void DetectsAddressByName()
    {
        var result = _detector.Evaluate(TestData.Message("Alex, can you confirm the numbers?"), TestData.Alex);
        Assert.True(result.IsCandidate);
        Assert.Contains("addressed by name", result.PositiveIndicators);
    }

    [Fact]
    public void DetectsSelfCommitment()
    {
        var msg = TestData.Message("I'll review the tracing after the deployment.", sentByUser: true);
        var result = _detector.Evaluate(msg, TestData.Alex);
        Assert.True(result.IsCandidate);
        Assert.True(result.SelfCommitmentSignal);
    }

    [Fact]
    public void DetectsUrgency()
    {
        var msg = TestData.Message("This is urgent — I need the report before the meeting.");
        var result = _detector.Evaluate(msg, TestData.Alex);
        Assert.True(result.IsCandidate);
        Assert.True(result.UrgencySignal);
    }

    [Fact]
    public void IgnoresAutomatedSender()
    {
        var msg = TestData.Message("Build #1234 failed on main.", sender: TestData.Bot,
            subject: "Build failed");
        var result = _detector.Evaluate(msg, TestData.Alex);
        Assert.False(result.IsCandidate);
        Assert.Contains("automated sender", result.NegativeIndicators);
    }

    [Fact]
    public void IgnoresNewsletter()
    {
        var msg = TestData.Message("Read our latest insights. Unsubscribe here.", subject: "Monthly newsletter");
        var result = _detector.Evaluate(msg, TestData.Alex);
        Assert.False(result.IsCandidate);
    }

    [Fact]
    public void IgnoresCalendarResponse()
    {
        var msg = TestData.Message("", subject: "Accepted: Project sync");
        var result = _detector.Evaluate(msg, TestData.Alex);
        Assert.False(result.IsCandidate);
    }

    [Fact]
    public void InformationalMessageIsNotCandidate()
    {
        var msg = TestData.Message("FYI the release notes are now published on the wiki.");
        var result = _detector.Evaluate(msg, TestData.Alex);
        Assert.False(result.IsCandidate);
    }

    [Fact]
    public void EmptyMessageIsNotCandidate()
    {
        var msg = TestData.Message("");
        var result = _detector.Evaluate(msg, TestData.Alex);
        Assert.False(result.IsCandidate);
    }

    [Fact]
    public void MentionWithRequestInChannelIsCandidate()
    {
        var msg = TestData.Message("@Alex could you take ownership of the incident?",
            source: CommunicationSource.TeamsChannel, mentionsUser: true);
        var result = _detector.Evaluate(msg, TestData.Alex);
        Assert.True(result.IsCandidate);
        Assert.Contains("direct mention of current user", result.PositiveIndicators);
    }
}
