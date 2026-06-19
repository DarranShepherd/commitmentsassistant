using System.Text;
using CommitmentsAssistant.Domain;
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
        // A meeting recording/recap link alone is too ambiguous to identify the action, so meeting
        // items relabel the link and carry an approximate time + a short transcript extract.
        var isMeeting = item.Source == CommunicationSource.TeamsMeetingTranscript;

        var sb = new StringBuilder();
        var box = item.Completed ? "x" : " ";
        sb.Append("- [").Append(box).Append("] ").Append(item.Title).Append('\n');
        if (item.SourceUrl is not null)
        {
            var label = isMeeting ? "Open meeting recap" : "Open original message";
            sb.Append("  - Source: [").Append(label).Append("](").Append(item.SourceUrl).Append(')');
            if (isMeeting && !string.IsNullOrWhiteSpace(item.MeetingTimestamp))
                sb.Append(" · ~").Append(item.MeetingTimestamp).Append(" in");
            sb.Append('\n');
        }
        sb.Append("  - Detected: ").Append(item.DetectedAt.ToString("yyyy-MM-dd HH:mm")).Append('\n');
        sb.Append("  - Confidence: ").Append((int)Math.Round(item.Confidence * 100)).Append("%\n");
        if (isMeeting && !string.IsNullOrWhiteSpace(item.MeetingExtract))
        {
            // When there is no source link to hang it on, fold the time into the extract line.
            if (item.SourceUrl is null && !string.IsNullOrWhiteSpace(item.MeetingTimestamp))
                sb.Append("  - From meeting (~").Append(item.MeetingTimestamp).Append(" in): \"");
            else
                sb.Append("  - From meeting: \"");
            sb.Append(OneLine(item.MeetingExtract!)).Append("\"\n");
        }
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
