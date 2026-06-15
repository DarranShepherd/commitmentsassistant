using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Models;
using CommitmentsAssistant.Obsidian;
using Xunit;

namespace CommitmentsAssistant.Tests;

public class ManagedRegionTests
{
    [Fact]
    public void InsertsRegionWhenAbsent()
    {
        var original = "# My note\n\nSome user content.\n";
        var updated = ManagedRegionEditor.ReplaceRegion(original, "## Urgent\n");
        Assert.Contains(Markers.RegionStart, updated);
        Assert.Contains(Markers.RegionEnd, updated);
        Assert.Contains("Some user content.", updated);
    }

    [Fact]
    public void ReplacesOnlyRegionBodyAndPreservesOutsideContent()
    {
        var original =
            "# Title\n\nUser intro.\n\n" +
            Markers.RegionStart + "\nOLD REGION\n" + Markers.RegionEnd +
            "\n\nUser footer that must survive.\n";

        var updated = ManagedRegionEditor.ReplaceRegion(original, "NEW REGION");

        Assert.Contains("NEW REGION", updated);
        Assert.DoesNotContain("OLD REGION", updated);
        Assert.Contains("User intro.", updated);
        Assert.Contains("User footer that must survive.", updated);
    }

    [Fact]
    public void ExtractRegionBodyReturnsCurrentContent()
    {
        var content = Markers.RegionStart + "\nhello region\n" + Markers.RegionEnd;
        Assert.Equal("hello region", ManagedRegionEditor.ExtractRegionBody(content));
    }

    [Fact]
    public void ExtractReturnsNullWhenNoRegion()
    {
        Assert.Null(ManagedRegionEditor.ExtractRegionBody("# Just a note"));
    }

    [Fact]
    public void RenderedInboxContainsAllSectionsAndItem()
    {
        var item = new ManagedItem
        {
            Section = InboxSection.Now,
            Title = "Review Northwind tracing after deployment",
            SourceUrl = new Uri("https://teams.example/msg"),
            DetectedAt = new DateTimeOffset(2026, 6, 15, 14, 30, 0, TimeSpan.Zero),
            Confidence = 0.93,
            Reason = "You stated that you would review tracing after deployment.",
            SourceMetadataId = "teams:msg-1001",
            ConversationId = "conv-northwind"
        };

        var region = ItemRenderer.RenderInboxRegion(new[] { item });

        Assert.Contains("## Urgent", region);
        Assert.Contains("## Possible missed replies", region);
        Assert.Contains("- [ ] Review Northwind tracing after deployment", region);
        Assert.Contains("Confidence: 93%", region);
        Assert.Contains("commitments-assistant:source=teams:msg-1001", region);
        Assert.Contains("commitments-assistant:conversation=conv-northwind", region);
    }
}
