namespace CommitmentsAssistant.Domain.Abstractions;

public sealed record ActivityEntry(
    DateTimeOffset Timestamp,
    string Category,
    string Message,
    bool IsError);

/// <summary>
/// Persisted processing history surfaced in the tray "recent activity" view. Messages
/// must never contain raw message bodies, tokens, or sensitive content.
/// </summary>
public interface IActivityLog
{
    Task RecordAsync(string category, string message, bool isError = false,
        string? correlationId = null, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ActivityEntry>> GetRecentAsync(int count, CancellationToken cancellationToken = default);
}
