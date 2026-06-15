using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace CommitmentsAssistant.Domain.Text;

/// <summary>
/// Pure text utilities for converting message bodies into clean plain text:
/// HTML removal, quoted-history trimming, signature and legal-footer stripping,
/// and tracking-pixel/automation removal. Kept dependency-free and unit-testable.
/// </summary>
public static partial class MessageCleaner
{
    [GeneratedRegex("<style.*?</style>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex StyleBlock();

    [GeneratedRegex("<script.*?</script>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex ScriptBlock();

    [GeneratedRegex("<head.*?</head>", RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex HeadBlock();

    [GeneratedRegex("<(br|/p|/div|/li|/tr|/h[1-6])\\s*/?>", RegexOptions.IgnoreCase)]
    private static partial Regex LineBreakTags();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex AnyTag();

    [GeneratedRegex("[ \\t]+\\n")]
    private static partial Regex TrailingSpace();

    [GeneratedRegex("\\n{3,}")]
    private static partial Regex ExtraBlankLines();

    /// <summary>Convert an HTML body to readable plain text.</summary>
    public static string HtmlToPlainText(string? html)
    {
        if (string.IsNullOrWhiteSpace(html)) return string.Empty;

        var s = html;
        s = StyleBlock().Replace(s, " ");
        s = ScriptBlock().Replace(s, " ");
        s = HeadBlock().Replace(s, " ");
        s = LineBreakTags().Replace(s, "\n");
        s = AnyTag().Replace(s, string.Empty);
        s = WebUtility.HtmlDecode(s);
        s = s.Replace("\r\n", "\n").Replace('\r', '\n');
        s = TrailingSpace().Replace(s, "\n");
        s = ExtraBlankLines().Replace(s, "\n\n");
        return s.Trim();
    }

    // Lines that begin quoted email history.
    private static readonly Regex[] QuoteBoundaries =
    {
        new(@"^\s*-{2,}\s*Original Message\s*-{2,}", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^\s*From:\s.+", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^\s*On .+ wrote:\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^\s*_{5,}\s*$", RegexOptions.Compiled),
        new(@"^\s*Sent from my \w+", RegexOptions.IgnoreCase | RegexOptions.Compiled),
    };

    // Common signature delimiters / legal footer markers.
    private static readonly Regex[] SignatureBoundaries =
    {
        new(@"^\s*--\s*$", RegexOptions.Compiled),
        new(@"^\s*(Kind|Best|Warm)\s+regards\b", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^\s*Thanks(,| and regards)?\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^\s*Cheers\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
    };

    private static readonly Regex[] LegalFooterMarkers =
    {
        new(@"This e?-?mail (and any attachments )?(is|are) confidential", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"is intended (solely|only) for", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"please consider the environment", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"registered in England", RegexOptions.IgnoreCase | RegexOptions.Compiled),
        new(@"^\s*\[?cid:[^\]]+\]?\s*$", RegexOptions.IgnoreCase | RegexOptions.Compiled),
    };

    /// <summary>
    /// Trim quoted reply history. Everything from the first quote boundary onward
    /// is removed (best-effort).
    /// </summary>
    public static string StripQuotedHistory(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var lines = text.Replace("\r\n", "\n").Split('\n');
        var keep = new List<string>();
        foreach (var line in lines)
        {
            if (QuoteBoundaries.Any(r => r.IsMatch(line)))
                break;
            // Drop classic ">" quoted lines.
            if (Regex.IsMatch(line, @"^\s*>")) continue;
            keep.Add(line);
        }
        return string.Join("\n", keep).Trim();
    }

    /// <summary>
    /// Remove a trailing signature block and legal footer where practical. Conservative:
    /// only trims when a recognised boundary is found in the latter part of the message.
    /// </summary>
    public static string StripSignatureAndFooter(string text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();

        // Legal footer: cut from the first footer marker onward.
        for (var i = 0; i < lines.Count; i++)
        {
            if (LegalFooterMarkers.Any(r => r.IsMatch(lines[i])))
            {
                lines = lines.Take(i).ToList();
                break;
            }
        }

        // Signature: only consider boundaries in the second half of the message so we
        // do not chop a short genuine message that merely opens with "Thanks".
        var half = Math.Max(1, lines.Count / 2);
        for (var i = half; i < lines.Count; i++)
        {
            if (SignatureBoundaries.Any(r => r.IsMatch(lines[i])))
            {
                lines = lines.Take(i).ToList();
                break;
            }
        }

        return string.Join("\n", lines).Trim();
    }

    /// <summary>Full clean pipeline for an email-like body supplied as HTML or text.</summary>
    public static string CleanEmail(string? body, bool isHtml)
    {
        var text = isHtml ? HtmlToPlainText(body) : (body ?? string.Empty);
        text = StripQuotedHistory(text);
        text = StripSignatureAndFooter(text);
        return Collapse(text);
    }

    /// <summary>Lighter clean for chat messages (HTML, but no email-style history).</summary>
    public static string CleanChat(string? body, bool isHtml)
    {
        var text = isHtml ? HtmlToPlainText(body) : (body ?? string.Empty);
        return Collapse(text);
    }

    private static string Collapse(string text)
    {
        text = ExtraBlankLines().Replace(text.Replace("\r\n", "\n"), "\n\n");
        return text.Trim();
    }

    /// <summary>SHA-256 hex content hash of normalised text (stable dedupe key).</summary>
    public static string ContentHash(string normalisedText)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(
            Encoding.UTF8.GetBytes(normalisedText ?? string.Empty));
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }
}
