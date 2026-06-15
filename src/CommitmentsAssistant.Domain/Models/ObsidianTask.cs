namespace CommitmentsAssistant.Domain.Models;

/// <summary>
/// A Markdown task parsed from the Obsidian vault. Obsidian is the authoritative
/// task store; these are read-only projections used for reconciliation.
/// </summary>
public sealed record ObsidianTask
{
    public required string Text { get; init; }
    public bool IsCompleted { get; init; }
    public required string FilePath { get; init; }
    public int LineNumber { get; init; }

    /// <summary>Heading breadcrumb, e.g. ["Now", "Northwind"].</summary>
    public IReadOnlyList<string> HeadingPath { get; init; } = Array.Empty<string>();

    public DateOnly? DueDate { get; init; }

    /// <summary>Obsidian block id (the trailing <c>^abc123</c>), if present.</summary>
    public string? BlockId { get; init; }

    /// <summary>Source identifier captured from a managed metadata comment, if present.</summary>
    public string? SourceMetadataId { get; init; }

    /// <summary>Conversation id captured from a managed metadata comment, if present.</summary>
    public string? ConversationMetadataId { get; init; }

    /// <summary>True if a commitments-assistant:dismissed marker was attached.</summary>
    public bool IsDismissed { get; init; }

    /// <summary>True if this task lives inside an app-managed region.</summary>
    public bool InManagedRegion { get; init; }
}
