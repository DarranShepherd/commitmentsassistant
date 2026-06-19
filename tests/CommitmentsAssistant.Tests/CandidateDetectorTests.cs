using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Detection;
using CommitmentsAssistant.Domain.Models;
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

    private static readonly SenderTrust Stranger = new(IsInternalDomain: false, IsKnownCorrespondent: false);
    private static readonly SenderTrust Known = new(IsInternalDomain: false, IsKnownCorrespondent: true);

    [Fact]
    public void IgnoresQuarantineDigestEvenWhenAddressedToUser()
    {
        // Carries the user's name and request language — would escape the soft-negative path,
        // so it must be suppressed as spam-class regardless.
        var msg = TestData.Message(
            "Alex, you have 3 new messages in quarantine. Review these messages to release this message or block sender.",
            sender: new Participant("quarantine@messaging.microsoft.com", "Microsoft"),
            subject: "You have new quarantined messages", mentionsUser: true);
        var result = _detector.Evaluate(msg, TestData.Alex, Stranger);
        Assert.False(result.IsCandidate);
        Assert.Contains("spam/quarantine notification", result.NegativeIndicators);
    }

    [Fact]
    public void IgnoresUnsolicitedSalesPitchFromStranger()
    {
        var msg = TestData.Message(
            "Hi Alex, would you be interested in offshoring your development team to cut your costs? Happy to book a demo.",
            sender: new Participant("sales@offshore-vendor.com", "Offshore Sales"),
            subject: "Reduce your engineering costs");
        var result = _detector.Evaluate(msg, TestData.Alex, Stranger);
        Assert.False(result.IsCandidate);
        Assert.Contains("unsolicited sales/marketing outreach", result.NegativeIndicators);
    }

    [Fact]
    public void KeepsGenuineRequestFromStrangerButFlagsTheSender()
    {
        // A real first-contact request (no sales language) is kept, but the model is told the
        // sender is an unknown external party so it can apply precision.
        var msg = TestData.Message(
            "Hi Alex, could you send over the signed SOW so we can get started next week?",
            sender: new Participant("jordan@newclient.com", "Jordan Client"));
        var result = _detector.Evaluate(msg, TestData.Alex, Stranger);
        Assert.True(result.IsCandidate);
        Assert.Contains(result.PositiveIndicators, p => p.Contains("external"));
    }

    [Fact]
    public void DoesNotSuppressSalesLanguageFromKnownContact()
    {
        // Same "book a demo" phrasing, but from someone the user already corresponds with.
        var msg = TestData.Message(
            "Following up — shall we book a demo of the new module we discussed? Could you confirm a time?",
            sender: new Participant("rep@knownpartner.com", "Known Rep"));
        var result = _detector.Evaluate(msg, TestData.Alex, Known);
        Assert.True(result.IsCandidate);
    }
}
