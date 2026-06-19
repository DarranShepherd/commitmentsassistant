using CommitmentsAssistant.Domain.Models;

namespace CommitmentsAssistant.Domain.Abstractions;

/// <summary>Reads the Obsidian vault and indexes Markdown tasks. Does not require a plugin.</summary>
public interface IObsidianVaultReader
{
    /// <summary>True if the configured vault path exists and is accessible.</summary>
    bool IsAvailable { get; }

    /// <summary>Index all tasks from the configured files/folders.</summary>
    Task<IReadOnlyList<ObsidianTask>> IndexTasksAsync(CancellationToken cancellationToken);
}

/// <summary>Outcome of a managed-region write.</summary>
public sealed record WriteResult(bool Written, bool ConflictDetected, string? Error)
{
    public static WriteResult Ok { get; } = new(true, false, null);
    public static WriteResult Conflict { get; } = new(false, true, "External modification detected");
    public static WriteResult Fail(string error) => new(false, false, error);
}

/// <summary>
/// Writes app suggestions into managed Markdown regions only. Never rewrites content
/// outside the markers. Uses atomic writes and timestamped backups.
/// </summary>
public interface IObsidianVaultWriter
{
    /// <summary>
    /// Replace the managed region of the inbox note with the supplied items, grouped by
    /// section. Returns conflict if the file changed unexpectedly since last read.
    /// </summary>
    Task<WriteResult> WriteInboxAsync(
        IReadOnlyList<ManagedItem> items,
        CancellationToken cancellationToken);

    /// <summary>
    /// Replace the managed region of a funnel note (Daily / Now / Next Up) with the full
    /// set of app-owned items for that destination. Re-rendering the whole region from the
    /// authoritative set means reruns update existing items rather than duplicating them.
    /// </summary>
    Task<WriteResult> WriteFunnelRegionAsync(
        Destination destination,
        IReadOnlyList<ManagedItem> items,
        CancellationToken cancellationToken);

    /// <summary>
    /// Replace the managed region of a specific date's daily note. The Daily funnel is
    /// date-stamped, so an unfinished item rolls forward into the current day's note while its
    /// previous day's region is rebuilt (emptied) — keeping a single live copy, never a duplicate.
    /// </summary>
    Task<WriteResult> WriteDailyRegionAsync(
        DateOnly date,
        IReadOnlyList<ManagedItem> items,
        CancellationToken cancellationToken);

    /// <summary>Ensure the daily note for the given date exists, returning its path.</summary>
    Task<string> EnsureDailyNoteAsync(DateOnly date, CancellationToken cancellationToken);
}
