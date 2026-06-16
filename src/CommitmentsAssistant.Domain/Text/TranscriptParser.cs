using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace CommitmentsAssistant.Domain.Text;

/// <summary>A single spoken line from a meeting transcript.</summary>
public sealed record TranscriptUtterance(string? Speaker, string Text, string? Timestamp);

/// <summary>
/// Parses Microsoft Teams meeting transcripts delivered as WebVTT into speaker-attributed
/// utterances and a compact, readable plain-text rendering for the distiller. Pure and
/// dependency-free so it is fully unit-testable.
/// </summary>
public static partial class TranscriptParser
{
    [GeneratedRegex(@"<v\s+([^>]+)>(.*?)</v>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex VoiceTag();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex AnyTag();

    // A cue timing line: "00:00:01.000 --> 00:00:05.000" (with optional cue settings after).
    [GeneratedRegex(@"^(\d{2}:)?\d{2}:\d{2}[.,]\d{3}\s*-->\s*", RegexOptions.None)]
    private static partial Regex CueTiming();

    /// <summary>
    /// Parse a WebVTT transcript into ordered utterances. Speaker is taken from the
    /// <c>&lt;v Name&gt;</c> voice tag when present. Consecutive cues from the same speaker
    /// are merged. Non-VTT or empty input yields an empty list.
    /// </summary>
    public static IReadOnlyList<TranscriptUtterance> ParseVtt(string? vtt)
    {
        var result = new List<TranscriptUtterance>();
        if (string.IsNullOrWhiteSpace(vtt)) return result;

        var lines = vtt.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        string? currentTimestamp = null;
        var pendingText = new StringBuilder();

        void Flush()
        {
            if (pendingText.Length == 0) return;
            var raw = pendingText.ToString().Trim();
            pendingText.Clear();
            if (raw.Length == 0) return;

            string? speaker = null;
            var match = VoiceTag().Match(raw);
            if (match.Success)
            {
                speaker = CleanInline(match.Groups[1].Value).Trim();
                // Join the raw text of all voice tags in the cue; cleaned once below so a
                // decoded entity (e.g. &lt;config&gt;) is not then mistaken for a tag.
                var sb = new StringBuilder();
                foreach (Match m in VoiceTag().Matches(raw))
                    sb.Append(m.Groups[2].Value).Append(' ');
                raw = sb.ToString();
            }

            var text = CleanInline(raw).Trim();
            if (text.Length == 0) return;

            // Merge with the previous utterance when the same speaker continues.
            if (result.Count > 0 && string.Equals(result[^1].Speaker, speaker, StringComparison.OrdinalIgnoreCase))
            {
                var prev = result[^1];
                result[^1] = prev with { Text = (prev.Text + " " + text).Trim() };
            }
            else
            {
                result.Add(new TranscriptUtterance(NullIfEmpty(speaker), text, currentTimestamp));
            }
        }

        foreach (var line in lines)
        {
            var trimmed = line.Trim();

            if (trimmed.Length == 0) { Flush(); continue; }
            if (trimmed.StartsWith("WEBVTT", StringComparison.OrdinalIgnoreCase)) continue;
            if (trimmed.StartsWith("NOTE", StringComparison.Ordinal)) continue;

            if (CueTiming().IsMatch(trimmed))
            {
                Flush();
                currentTimestamp = trimmed.Split("-->", StringSplitOptions.TrimEntries)[0].Split(' ')[0];
                continue;
            }

            // A bare cue identifier (number or GUID) on its own line — ignore it.
            if (pendingText.Length == 0 && IsCueIdentifier(trimmed)) continue;

            pendingText.Append(trimmed).Append('\n');
        }
        Flush();

        return result;
    }

    /// <summary>
    /// Render a transcript (VTT) as compact plain text: one "Speaker: line" per utterance.
    /// Returns null when there is nothing usable to render.
    /// </summary>
    public static string? RenderPlainText(string? vtt)
    {
        var utterances = ParseVtt(vtt);
        if (utterances.Count == 0) return null;

        var sb = new StringBuilder();
        foreach (var u in utterances)
        {
            if (!string.IsNullOrWhiteSpace(u.Speaker)) sb.Append(u.Speaker).Append(": ");
            sb.AppendLine(u.Text);
        }
        var text = sb.ToString().Trim();
        return text.Length == 0 ? null : text;
    }

    private static bool IsCueIdentifier(string line) =>
        Regex.IsMatch(line, @"^[0-9a-fA-F]+(-[0-9a-fA-F]+)*(/\d+)?$");

    private static string CleanInline(string s)
    {
        s = AnyTag().Replace(s, string.Empty);
        s = WebUtility.HtmlDecode(s);
        return s.Replace('\n', ' ').Replace("  ", " ");
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
