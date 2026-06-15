namespace CommitmentsAssistant.Domain.Abstractions;

public sealed record SyncCursorState(string? DeltaLink, DateTimeOffset? Watermark);

/// <summary>
/// Persists per-source incremental-sync state: Outlook delta links and Teams watermarks.
/// </summary>
public interface ISyncCursorStore
{
    Task<SyncCursorState> GetAsync(string sourceKey, CancellationToken cancellationToken);
    Task SetDeltaLinkAsync(string sourceKey, string? deltaLink, CancellationToken cancellationToken);
    Task SetWatermarkAsync(string sourceKey, DateTimeOffset watermark, CancellationToken cancellationToken);
}
