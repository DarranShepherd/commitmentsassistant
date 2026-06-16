using CommitmentsAssistant.Domain.Text;
using Xunit;

namespace CommitmentsAssistant.Tests;

public class TranscriptParserTests
{
    private const string Vtt = """
        WEBVTT

        0e7c1e6a-1/1
        00:00:01.000 --> 00:00:04.000
        <v Alex Example>Morning everyone, let's get going.</v>

        00:00:04.500 --> 00:00:08.000
        <v Bob Jones>Can you send me the revised figures by Friday?</v>

        00:00:08.500 --> 00:00:11.000
        <v Alex Example>Sure, I'll get those over to you.</v>
        """;

    [Fact]
    public void ParsesSpeakersAndText()
    {
        var utterances = TranscriptParser.ParseVtt(Vtt);

        Assert.Equal(3, utterances.Count);
        Assert.Equal("Alex Example", utterances[0].Speaker);
        Assert.Contains("Morning everyone", utterances[0].Text);
        Assert.Equal("Bob Jones", utterances[1].Speaker);
        Assert.Contains("revised figures by Friday", utterances[1].Text);
        Assert.Equal("00:00:04.500", utterances[1].Timestamp);
    }

    [Fact]
    public void MergesConsecutiveCuesFromSameSpeaker()
    {
        const string vtt = """
            WEBVTT

            00:00:01.000 --> 00:00:03.000
            <v Alex>First part of the thought</v>

            00:00:03.000 --> 00:00:05.000
            <v Alex>and the rest of it.</v>
            """;

        var utterances = TranscriptParser.ParseVtt(vtt);

        Assert.Single(utterances);
        Assert.Equal("Alex", utterances[0].Speaker);
        Assert.Contains("First part", utterances[0].Text);
        Assert.Contains("rest of it", utterances[0].Text);
    }

    [Fact]
    public void RenderPlainTextProducesSpeakerLines()
    {
        var text = TranscriptParser.RenderPlainText(Vtt);

        Assert.NotNull(text);
        Assert.Contains("Bob Jones: Can you send me the revised figures by Friday?", text);
    }

    [Fact]
    public void EmptyOrNonVttYieldsNothing()
    {
        Assert.Empty(TranscriptParser.ParseVtt(null));
        Assert.Empty(TranscriptParser.ParseVtt("   "));
        Assert.Null(TranscriptParser.RenderPlainText(""));
    }

    [Fact]
    public void DecodesHtmlEntitiesAndStripsTags()
    {
        const string vtt = """
            WEBVTT

            00:00:01.000 --> 00:00:03.000
            <v Carol>Use &lt;config&gt; &amp; restart the service.</v>
            """;

        var utterances = TranscriptParser.ParseVtt(vtt);

        Assert.Single(utterances);
        Assert.Equal("Use <config> & restart the service.", utterances[0].Text);
    }
}
