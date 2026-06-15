using CommitmentsAssistant.Obsidian;
using Xunit;

namespace CommitmentsAssistant.Tests;

public class DailyNotesTests
{
    private static readonly DateOnly Date = new(2026, 6, 15);

    [Fact]
    public void TreatsMdExtensionAsLiteralNotDateSpecifiers()
    {
        // Regression: "yyyy-MM-dd.md" must not format ".md" as ".<minute><day>".
        Assert.Equal("2026-06-15.md", DailyNotes.FileName(Date, "yyyy-MM-dd.md"));
    }

    [Fact]
    public void HandlesDottedDatePartWithExtension()
    {
        Assert.Equal("2026.06.15.md", DailyNotes.FileName(Date, "yyyy.MM.dd.md"));
    }

    [Fact]
    public void AppendsMdWhenFormatHasNoExtension()
    {
        // Obsidian-style date-only format also works — .md is always ensured.
        Assert.Equal("2026-06-15.md", DailyNotes.FileName(Date, "yyyy-MM-dd"));
    }

    [Fact]
    public void HandlesDottedSeparatorsWithoutExtension()
    {
        Assert.Equal("2026.06.15.md", DailyNotes.FileName(Date, "yyyy.MM.dd"));
    }

    [Fact]
    public void FallsBackToDefaultForEmptyFormat()
    {
        Assert.Equal("2026-06-15.md", DailyNotes.FileName(Date, ""));
    }
}
