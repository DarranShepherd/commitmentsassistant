using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Detection;
using CommitmentsAssistant.Domain.Models;
using Xunit;

namespace CommitmentsAssistant.Tests;

public class SenderTrustEvaluatorTests
{
    // Alex is alex@example.com, so example.com is the internal domain.
    private static SenderTrustEvaluator Evaluator(params string[] known) =>
        new(TestData.Alex, known);

    private static CommunicationItem From(string senderId, CommunicationSource source = CommunicationSource.OutlookInbox) =>
        TestData.Message("hello", sender: new Participant(senderId, null), source: source);

    [Fact]
    public void SameDomainIsInternalAndNotAStranger()
    {
        var trust = Evaluator().Evaluate(From("bob@example.com"));
        Assert.True(trust.IsInternalDomain);
        Assert.False(trust.IsStranger);
    }

    [Fact]
    public void AddressTheUserHasEmailedIsKnown()
    {
        var trust = Evaluator("client@acme.com").Evaluate(From("client@acme.com"));
        Assert.True(trust.IsKnownCorrespondent);
        Assert.False(trust.IsStranger);
    }

    [Fact]
    public void KnownCorporateDomainTrustsAColleagueAtThatDomain()
    {
        // Emailed one person at acme.com → the whole (non-public) domain is trusted.
        var trust = Evaluator("client@acme.com").Evaluate(From("someone-else@acme.com"));
        Assert.True(trust.IsKnownCorrespondent);
    }

    [Fact]
    public void OneContactAtAPublicDomainDoesNotTrustTheWholeDomain()
    {
        var eval = Evaluator("afriend@gmail.com");
        Assert.False(eval.Evaluate(From("spammer@gmail.com")).IsKnownCorrespondent);
        Assert.True(eval.Evaluate(From("afriend@gmail.com")).IsKnownCorrespondent); // exact address still known
    }

    [Fact]
    public void UnknownExternalSenderIsAStranger()
    {
        var trust = Evaluator("client@acme.com").Evaluate(From("sales@offshore-vendor.com"));
        Assert.True(trust.IsStranger);
    }

    [Fact]
    public void NonEmailSenderIsTreatedAsTrusted()
    {
        // Teams uses opaque AAD ids (no '@'); trust suppression must never apply to them.
        var trust = Evaluator().Evaluate(From("29:1a2b3c-aad-user-id", CommunicationSource.TeamsChannel));
        Assert.False(trust.IsStranger);
    }
}
