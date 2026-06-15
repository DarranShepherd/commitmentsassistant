namespace CommitmentsAssistant.Obsidian;

/// <summary>Canonical app marker strings recognised in and written to Markdown.</summary>
public static class Markers
{
    public const string RegionStart = "<!-- commitments-assistant:start -->";
    public const string RegionEnd = "<!-- commitments-assistant:end -->";
    public const string DismissedMarker = "commitments-assistant:dismissed";

    public const string SourcePrefix = "commitments-assistant:source=";
    public const string ConversationPrefix = "commitments-assistant:conversation=";

    public static string SourceComment(string sourceMetadataId) =>
        $"<!-- {SourcePrefix}{sourceMetadataId} -->";

    public static string ConversationComment(string conversationId) =>
        $"<!-- {ConversationPrefix}{conversationId} -->";

    public static string DismissedComment() => $"<!-- {DismissedMarker} -->";
}
