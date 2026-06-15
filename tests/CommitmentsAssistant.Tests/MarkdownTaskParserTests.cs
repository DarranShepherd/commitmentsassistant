using CommitmentsAssistant.Obsidian;
using Xunit;

namespace CommitmentsAssistant.Tests;

public class MarkdownTaskParserTests
{
    [Fact]
    public void ParsesOpenAndCompletedTasks()
    {
        var md = "- [ ] Open task\n- [x] Completed task\n";
        var tasks = MarkdownTaskParser.Parse("f.md", md);
        Assert.Equal(2, tasks.Count);
        Assert.False(tasks[0].IsCompleted);
        Assert.True(tasks[1].IsCompleted);
    }

    [Fact]
    public void CapturesHeadingHierarchy()
    {
        var md = "# Top\n## Now\n- [ ] A task under Now\n";
        var tasks = MarkdownTaskParser.Parse("f.md", md);
        Assert.Single(tasks);
        Assert.Equal(new[] { "Top", "Now" }, tasks[0].HeadingPath);
    }

    [Fact]
    public void CapturesLineNumberDueDateAndBlockId()
    {
        var md = "intro\n- [ ] Ship the release 📅 2026-06-20 ^ship-rel\n";
        var tasks = MarkdownTaskParser.Parse("f.md", md);
        Assert.Equal(2, tasks[0].LineNumber);
        Assert.Equal(new DateOnly(2026, 6, 20), tasks[0].DueDate);
        Assert.Equal("ship-rel", tasks[0].BlockId);
        Assert.DoesNotContain("📅", tasks[0].Text);
        Assert.DoesNotContain("^ship-rel", tasks[0].Text);
    }

    [Fact]
    public void CapturesSourceAndConversationMetadata()
    {
        var md =
            "- [ ] Review tracing\n" +
            "  <!-- commitments-assistant:source=teams:msg-1 -->\n" +
            "  <!-- commitments-assistant:conversation=conv-9 -->\n";
        var tasks = MarkdownTaskParser.Parse("f.md", md);
        Assert.Equal("teams:msg-1", tasks[0].SourceMetadataId);
        Assert.Equal("conv-9", tasks[0].ConversationMetadataId);
    }

    [Fact]
    public void RecognisesDismissedMarker()
    {
        var md =
            "- [ ] Some suggestion\n" +
            "  <!-- commitments-assistant:dismissed -->\n";
        var tasks = MarkdownTaskParser.Parse("f.md", md);
        Assert.True(tasks[0].IsDismissed);
    }

    [Fact]
    public void TracksManagedRegionMembership()
    {
        var md =
            "- [ ] Outside task\n" +
            "<!-- commitments-assistant:start -->\n" +
            "- [ ] Inside task\n" +
            "<!-- commitments-assistant:end -->\n";
        var tasks = MarkdownTaskParser.Parse("f.md", md);
        Assert.False(tasks.Single(t => t.Text == "Outside task").InManagedRegion);
        Assert.True(tasks.Single(t => t.Text == "Inside task").InManagedRegion);
    }
}
