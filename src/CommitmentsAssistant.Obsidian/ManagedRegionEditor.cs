namespace CommitmentsAssistant.Obsidian;

/// <summary>
/// Edits only the app-managed region delimited by the start/end markers. Content outside
/// the markers is never altered. If the markers are absent the region is appended.
/// </summary>
public static class ManagedRegionEditor
{
    /// <summary>Returns the text between the markers, or null if no managed region exists.</summary>
    public static string? ExtractRegionBody(string content)
    {
        var (start, end) = FindMarkers(content);
        if (start < 0 || end < 0 || end < start) return null;
        var bodyStart = start + Markers.RegionStart.Length;
        return content[bodyStart..end].Trim('\n', '\r');
    }

    /// <summary>
    /// Replace the managed region body, preserving everything outside the markers.
    /// </summary>
    public static string ReplaceRegion(string content, string regionBody)
    {
        content ??= string.Empty;
        var normalized = content.Replace("\r\n", "\n");
        var (start, end) = FindMarkers(normalized);

        if (start >= 0 && end >= 0 && end >= start)
        {
            var before = normalized[..start];
            var after = normalized[(end + Markers.RegionEnd.Length)..];
            return before
                   + Markers.RegionStart + "\n"
                   + regionBody.Trim('\n') + "\n"
                   + Markers.RegionEnd
                   + after;
        }

        // No region yet: append one.
        var prefix = string.IsNullOrWhiteSpace(normalized) ? "" : normalized.TrimEnd('\n') + "\n\n";
        return prefix
               + Markers.RegionStart + "\n"
               + regionBody.Trim('\n') + "\n"
               + Markers.RegionEnd + "\n";
    }

    private static (int start, int end) FindMarkers(string content)
    {
        var start = content.IndexOf(Markers.RegionStart, StringComparison.Ordinal);
        var end = content.IndexOf(Markers.RegionEnd, StringComparison.Ordinal);
        return (start, end);
    }
}
