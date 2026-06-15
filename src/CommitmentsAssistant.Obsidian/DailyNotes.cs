namespace CommitmentsAssistant.Obsidian;

/// <summary>Builds daily-note filenames from a configured date format.</summary>
public static class DailyNotes
{
    /// <summary>
    /// Formats a daily-note filename. The configured format is the DATE pattern only; a
    /// trailing <c>.md</c> (if the user typed one) is stripped before formatting and a
    /// single <c>.md</c> extension is always appended. This means both <c>yyyy-MM-dd</c>
    /// and <c>yyyy-MM-dd.md</c> produce <c>2026-06-15.md</c>, and the literal <c>.md</c> is
    /// never fed to the date formatter (where <c>m</c> = minute and <c>d</c> = day, which
    /// would otherwise turn <c>yyyy-MM-dd.md</c> into <c>2026-06-15.015</c>).
    /// </summary>
    public static string FileName(DateOnly date, string? format)
    {
        format = string.IsNullOrWhiteSpace(format) ? "yyyy-MM-dd" : format.Trim();
        if (format.EndsWith(".md", StringComparison.OrdinalIgnoreCase))
            format = format[..^3];
        var name = date.ToDateTime(TimeOnly.MinValue).ToString(format);
        return name + ".md";
    }
}
