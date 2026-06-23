using CommitmentsAssistant.Classification;
using CommitmentsAssistant.Domain;
using Xunit;

namespace CommitmentsAssistant.Tests;

public class ClassificationParserTests
{
    private const string Valid = """
    {
      "actionRequired": true,
      "owner": "Alex",
      "classification": "ExplicitCommitment",
      "priority": "P1",
      "title": "Review Northwind tracing after deployment",
      "description": "Review tracing and identify remaining report load bottlenecks.",
      "destination": "Now",
      "urgent": false,
      "dueDate": null,
      "waitingOn": null,
      "resolved": false,
      "confidence": 0.93,
      "evidence": "Alex stated that he would add tracing after the deployment.",
      "decisionSummary": "A specific future action was accepted and no later resolution was found."
    }
    """;

    [Fact]
    public void ParsesValidResult()
    {
        var r = ClassificationParser.Parse(Valid);
        Assert.True(r.IsValid);
        Assert.Equal(ClassificationType.ExplicitCommitment, r.Classification);
        Assert.Equal(Destination.Now, r.Destination);
        Assert.Equal(0.93, r.Confidence, 3);
        Assert.Equal("Alex", r.Owner);
        Assert.Equal(Priority.P1, r.Priority);
    }

    [Fact]
    public void DefaultsPriorityToP2WhenMissing()
    {
        var json = Valid.Replace("\"priority\": \"P1\",", "");
        var r = ClassificationParser.Parse(json);
        Assert.True(r.IsValid);
        Assert.Equal(Priority.P2, r.Priority);
    }

    [Fact]
    public void DefaultsPriorityToP2WhenUnrecognised()
    {
        var json = Valid.Replace("\"P1\"", "\"P9\"");
        var r = ClassificationParser.Parse(json);
        Assert.True(r.IsValid);
        Assert.Equal(Priority.P2, r.Priority);
    }

    [Fact]
    public void ParsesJsonInsideCodeFence()
    {
        var fenced = "```json\n" + Valid + "\n```";
        var r = ClassificationParser.Parse(fenced);
        Assert.True(r.IsValid);
    }

    [Fact]
    public void ParsesJsonWithSurroundingProse()
    {
        var noisy = "Sure! Here is the result:\n" + Valid + "\nHope that helps.";
        var r = ClassificationParser.Parse(noisy);
        Assert.True(r.IsValid);
    }

    [Fact]
    public void RejectsMalformedJson()
    {
        var r = ClassificationParser.Parse("{ not valid json ");
        Assert.False(r.IsValid);
    }

    [Fact]
    public void RejectsNonJson()
    {
        var r = ClassificationParser.Parse("I cannot help with that.");
        Assert.False(r.IsValid);
    }

    [Fact]
    public void RejectsBacklogDestination()
    {
        var json = Valid.Replace("\"Now\"", "\"Backlog\"");
        var r = ClassificationParser.Parse(json);
        Assert.False(r.IsValid);
        Assert.Contains("Backlog", r.ValidationError);
    }

    [Fact]
    public void RejectsConfidenceOutOfRange()
    {
        var json = Valid.Replace("0.93", "1.7");
        var r = ClassificationParser.Parse(json);
        Assert.False(r.IsValid);
    }

    [Fact]
    public void RejectsUnknownClassification()
    {
        var json = Valid.Replace("ExplicitCommitment", "Banana");
        var r = ClassificationParser.Parse(json);
        Assert.False(r.IsValid);
    }

    [Fact]
    public void IsActionableForCurrentUserHonoursOwnerAndResolution()
    {
        var r = ClassificationParser.Parse(Valid);
        Assert.True(r.IsActionableForCurrentUser(TestData.Alex));

        var resolved = ClassificationParser.Parse(Valid.Replace("\"resolved\": false", "\"resolved\": true"));
        Assert.False(resolved.IsActionableForCurrentUser(TestData.Alex));
    }
}
