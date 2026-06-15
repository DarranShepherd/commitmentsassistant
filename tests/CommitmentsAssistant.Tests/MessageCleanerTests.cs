using CommitmentsAssistant.Domain.Text;
using Xunit;

namespace CommitmentsAssistant.Tests;

public class MessageCleanerTests
{
    [Fact]
    public void HtmlIsConvertedToPlainText()
    {
        var html = "<html><head><style>p{}</style></head><body><p>Hello <b>Alex</b></p><p>Line two</p></body></html>";
        var text = MessageCleaner.HtmlToPlainText(html);
        Assert.Contains("Hello Alex", text);
        Assert.Contains("Line two", text);
        Assert.DoesNotContain("<", text);
        Assert.DoesNotContain("style", text);
    }

    [Fact]
    public void QuotedHistoryIsStripped()
    {
        var body = "Here is my reply.\n\nFrom: Alice\nSent: Monday\nThe original question text.";
        var cleaned = MessageCleaner.StripQuotedHistory(body);
        Assert.Contains("Here is my reply.", cleaned);
        Assert.DoesNotContain("original question", cleaned);
    }

    [Fact]
    public void OnWroteBoundaryStripsHistory()
    {
        var body = "Sounds good.\nOn Tuesday Alice wrote:\n> earlier message";
        var cleaned = MessageCleaner.StripQuotedHistory(body);
        Assert.Equal("Sounds good.", cleaned);
    }

    [Fact]
    public void LegalFooterIsRemoved()
    {
        var body = "Please approve the budget.\n\nThis email is confidential and intended solely for the recipient.";
        var cleaned = MessageCleaner.StripSignatureAndFooter(body);
        Assert.Contains("Please approve the budget.", cleaned);
        Assert.DoesNotContain("confidential", cleaned);
    }

    [Fact]
    public void ContentHashIsStable()
    {
        var a = MessageCleaner.ContentHash("hello world");
        var b = MessageCleaner.ContentHash("hello world");
        var c = MessageCleaner.ContentHash("different");
        Assert.Equal(a, b);
        Assert.NotEqual(a, c);
    }
}
