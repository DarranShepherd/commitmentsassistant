using System.Text;
using CommitmentsAssistant.Domain.Models;

namespace CommitmentsAssistant.Obsidian;

/// <summary>Renders <see cref="ManagedItem"/>s into the inbox managed-region Markdown.</summary>
public static class ItemRenderer
{
    private static readonly (InboxSection Section, string Heading)[] SectionOrder =
    {
        (InboxSection.Urgent, "Urgent"),
        (InboxSection.Daily, "Daily"),
        (InboxSection.Now, "Now"),
        (InboxSection.NextUp, "Next Up"),
        (InboxSection.WaitingOnOthers, "Waiting on others"),
        (InboxSection.PossibleMissedReplies, "Possible missed replies"),
    };

    public static string RenderInboxRegion(IReadOnlyList<ManagedItem> items)
    {
        var sb = new StringBuilder();
        foreach (var (section, heading) in SectionOrder)
        {
            sb.Append("## ").Append(heading).Append('\n').Append('\n');
            var sectionItems = items
                .Where(i => i.Section == section)
                .OrderByDescending(i => i.Confidence)
                .ToList();
            foreach (var item in sectionItems)
                sb.Append(RenderItem(item)).Append('\n');
            sb.Append('\n');
        }
        return sb.ToString().TrimEnd('\n');
    }

    public static string RenderItem(ManagedItem item)
    {
        var sb = new StringBuilder();
        var box = item.Completed ? "x" : " ";
        sb.Append("- [").Append(box).Append("] ").Append(item.Title).Append('\n');
        if (item.SourceUrl is not null)
            sb.Append("  - Source: [Open original message](").Append(item.SourceUrl).Append(")\n");
        sb.Append("  - Detected: ").Append(item.DetectedAt.ToString("yyyy-MM-dd HH:mm")).Append('\n');
        sb.Append("  - Confidence: ").Append((int)Math.Round(item.Confidence * 100)).Append("%\n");
        if (!string.IsNullOrWhiteSpace(item.Reason))
            sb.Append("  - Reason: ").Append(OneLine(item.Reason)).Append('\n');
        sb.Append("  ").Append(Markers.SourceComment(item.SourceMetadataId)).Append('\n');
        if (!string.IsNullOrWhiteSpace(item.ConversationId))
            sb.Append("  ").Append(Markers.ConversationComment(item.ConversationId!)).Append('\n');
        return sb.ToString();
    }

    private static string OneLine(string s) =>
        s.Replace("\r", " ").Replace("\n", " ").Trim();
}
