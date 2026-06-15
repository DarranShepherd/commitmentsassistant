using System.Text.RegularExpressions;
using CommitmentsAssistant.Domain.Models;

namespace CommitmentsAssistant.Obsidian;

/// <summary>
/// Parses standard Markdown checkbox tasks from a single file's text, capturing
/// completion state, heading hierarchy, line number, due dates, block ids and the
/// app's source-metadata comments. Does not require any Obsidian plugin.
/// </summary>
public static partial class MarkdownTaskParser
{
    [GeneratedRegex(@"^(?<indent>\s*)[-*+]\s+\[(?<state>[ xX])\]\s+(?<text>.*?)\s*$")]
    private static partial Regex TaskLine();

    [GeneratedRegex(@"^(#{1,6})\s+(.*?)\s*$")]
    private static partial Regex HeadingLine();

    [GeneratedRegex(@"\^(?<id>[A-Za-z0-9-]{2,})\s*$")]
    private static partial Regex BlockId();

    // Recognises 📅 2026-06-15, due: 2026-06-15, [due:: 2026-06-15], @2026-06-15.
    [GeneratedRegex(@"(?:📅\s*|due::?\s*|@)(?<date>\d{4}-\d{2}-\d{2})", RegexOptions.IgnoreCase)]
    private static partial Regex DueDate();

    public static IReadOnlyList<ObsidianTask> Parse(string filePath, string content)
    {
        var lines = content.Replace("\r\n", "\n").Split('\n');
        var headings = new List<(int Level, string Text)>();
        var tasks = new List<ObsidianTask>();

        var inManaged = false;

        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i];

            if (line.Contains(Markers.RegionStart)) { inManaged = true; continue; }
            if (line.Contains(Markers.RegionEnd)) { inManaged = false; continue; }

            var headingMatch = HeadingLine().Match(line);
            if (headingMatch.Success)
            {
                var level = headingMatch.Groups[1].Value.Length;
                var text = headingMatch.Groups[2].Value;
                while (headings.Count > 0 && headings[^1].Level >= level)
                    headings.RemoveAt(headings.Count - 1);
                headings.Add((level, text));
                continue;
            }

            var taskMatch = TaskLine().Match(line);
            if (!taskMatch.Success) continue;

            var rawText = taskMatch.Groups["text"].Value;
            var completed = !taskMatch.Groups["state"].Value.Equals(" ");

            var blockId = BlockId().Match(rawText) is { Success: true } bm ? bm.Groups["id"].Value : null;
            DateOnly? due = DueDate().Match(rawText) is { Success: true } dm
                && DateOnly.TryParse(dm.Groups["date"].Value, out var d) ? d : null;

            // Look ahead for metadata comments attached to this task.
            var (sourceId, conversationId, dismissed) = ReadMetadata(lines, i + 1, taskMatch.Groups["indent"].Value.Length);

            tasks.Add(new ObsidianTask
            {
                Text = CleanTaskText(rawText),
                IsCompleted = completed,
                FilePath = filePath,
                LineNumber = i + 1,
                HeadingPath = headings.Select(h => h.Text).ToArray(),
                DueDate = due,
                BlockId = blockId,
                SourceMetadataId = sourceId,
                ConversationMetadataId = conversationId,
                IsDismissed = dismissed,
                InManagedRegion = inManaged
            });
        }

        return tasks;
    }

    private static (string? sourceId, string? conversationId, bool dismissed) ReadMetadata(
        string[] lines, int start, int taskIndent)
    {
        string? sourceId = null, conversationId = null;
        var dismissed = false;

        for (var j = start; j < lines.Length; j++)
        {
            var line = lines[j];
            if (string.IsNullOrWhiteSpace(line)) continue;

            var indent = line.Length - line.TrimStart().Length;
            var trimmed = line.TrimStart();

            // Stop when we reach a sibling/ancestor task or a heading.
            if (TaskLine().IsMatch(line) && indent <= taskIndent) break;
            if (HeadingLine().IsMatch(line)) break;

            // Only consider indented child lines / comments belonging to the task.
            if (!trimmed.StartsWith("<!--") && indent <= taskIndent && !trimmed.StartsWith('-'))
                break;

            if (trimmed.Contains(Markers.SourcePrefix))
                sourceId = Extract(trimmed, Markers.SourcePrefix);
            else if (trimmed.Contains(Markers.ConversationPrefix))
                conversationId = Extract(trimmed, Markers.ConversationPrefix);
            else if (trimmed.Contains(Markers.DismissedMarker))
                dismissed = true;
        }

        return (sourceId, conversationId, dismissed);
    }

    private static string Extract(string commentLine, string prefix)
    {
        var idx = commentLine.IndexOf(prefix, StringComparison.Ordinal) + prefix.Length;
        var rest = commentLine[idx..];
        var end = rest.IndexOf("-->", StringComparison.Ordinal);
        if (end >= 0) rest = rest[..end];
        return rest.Trim();
    }

    private static string CleanTaskText(string raw)
    {
        // Strip trailing block id and common due-date syntax for a clean comparison title.
        var text = BlockId().Replace(raw, "").Trim();
        text = DueDate().Replace(text, "").Trim();
        return text;
    }
}
