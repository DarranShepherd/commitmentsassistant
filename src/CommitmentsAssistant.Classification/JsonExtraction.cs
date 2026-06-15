namespace CommitmentsAssistant.Classification;

/// <summary>Extracts a JSON object from a model reply that may include fences or prose.</summary>
public static class JsonExtraction
{
    public static string? ExtractJsonObject(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return null;

        var text = content.Trim();

        // Strip ```json ... ``` or ``` ... ``` fences.
        if (text.StartsWith("```"))
        {
            var firstNewline = text.IndexOf('\n');
            if (firstNewline >= 0) text = text[(firstNewline + 1)..];
            var fenceEnd = text.LastIndexOf("```", StringComparison.Ordinal);
            if (fenceEnd >= 0) text = text[..fenceEnd];
            text = text.Trim();
        }

        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end < 0 || end <= start) return null;
        return text[start..(end + 1)];
    }
}
