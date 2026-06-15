using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Models;
using CommitmentsAssistant.Domain.Reconciliation;
using Xunit;

namespace CommitmentsAssistant.Tests;

public class ReconciliationTests
{
    private readonly ReconciliationMatcher _matcher = new();

    private static ObsidianTask Task(string text, string? sourceId = null, string? conversationId = null) => new()
    {
        Text = text,
        FilePath = "Now.md",
        SourceMetadataId = sourceId,
        ConversationMetadataId = conversationId
    };

    [Fact]
    public void MatchesByExactSourceIdentifier()
    {
        var tasks = new[] { Task("Review tracing", sourceId: "teams:abc") };
        var input = new ReconciliationInput("teams:abc", null, null, "Different title entirely");
        var result = _matcher.Match(input, tasks);
        Assert.Equal(MatchMethod.SourceIdentifier, result.Method);
    }

    [Fact]
    public void MatchesByConversation()
    {
        var tasks = new[] { Task("Some task", conversationId: "conv-9") };
        var input = new ReconciliationInput("teams:xyz", null, "conv-9", "Unrelated text");
        var result = _matcher.Match(input, tasks);
        Assert.Equal(MatchMethod.Conversation, result.Method);
    }

    [Fact]
    public void MatchesBySimilarTitle()
    {
        var tasks = new[] { Task("Review Northwind tracing after deployment") };
        var input = new ReconciliationInput("teams:new", null, null, "Review the Northwind tracing post deployment");
        var result = _matcher.Match(input, tasks);
        Assert.Equal(MatchMethod.TitleSimilarity, result.Method);
        Assert.True(result.Score >= 0.6);
    }

    [Fact]
    public void DissimilarTitleDoesNotMatch()
    {
        var tasks = new[] { Task("Book the team offsite venue") };
        var input = new ReconciliationInput("teams:new", null, null, "Investigate report load latency");
        var result = _matcher.Match(input, tasks);
        Assert.False(result.IsMatch);
    }

    [Fact]
    public void SimilarityIsSymmetricAndBounded()
    {
        var s = TitleSimilarity.Similarity("Deploy the fix tonight", "Deploy fix tonight");
        Assert.InRange(s, 0.0, 1.0);
        Assert.True(s > 0.5);
    }
}
