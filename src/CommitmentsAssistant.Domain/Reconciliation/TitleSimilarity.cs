using System.Text.RegularExpressions;

namespace CommitmentsAssistant.Domain.Reconciliation;

/// <summary>Normalised token-set similarity used for duplicate task matching.</summary>
public static partial class TitleSimilarity
{
    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "a", "an", "to", "for", "of", "and", "on", "in", "with", "review",
        "please", "can", "you", "i", "we", "is", "are", "be", "this", "that", "it",
        "at", "by", "after", "before", "from", "into", "about"
    };

    [GeneratedRegex("[^a-z0-9 ]+")]
    private static partial Regex NonAlphaNum();

    [GeneratedRegex("\\s+")]
    private static partial Regex Whitespace();

    public static string Normalize(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return string.Empty;
        var s = text.ToLowerInvariant();
        s = NonAlphaNum().Replace(s, " ");
        s = Whitespace().Replace(s, " ").Trim();
        return s;
    }

    public static IReadOnlyCollection<string> Tokens(string? text) =>
        Normalize(text)
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length > 1 && !StopWords.Contains(t))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

    /// <summary>Jaccard similarity over content tokens (0..1).</summary>
    public static double Similarity(string? a, string? b)
    {
        var ta = Tokens(a);
        var tb = Tokens(b);
        if (ta.Count == 0 || tb.Count == 0) return 0d;
        var intersect = ta.Count(tb.Contains);
        var union = ta.Count + tb.Count - intersect;
        return union == 0 ? 0d : (double)intersect / union;
    }
}
