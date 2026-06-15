namespace CommitmentsAssistant.Domain.Abstractions;

public sealed class TrayStatusChangedEventArgs : EventArgs
{
    public required TrayStatus Status { get; init; }
    public string? Detail { get; init; }
}

/// <summary>
/// Drives scanning on a schedule and on demand. The tray UI talks only to this
/// abstraction; all ingestion/classification/reconciliation lives behind it.
/// Overlapping scans are prevented internally.
/// </summary>
public interface IScanCoordinator
{
    TrayStatus Status { get; }
    string? StatusDetail { get; }
    bool IsPaused { get; }

    event EventHandler<TrayStatusChangedEventArgs>? StatusChanged;

    Task RunScanNowAsync(CancellationToken cancellationToken = default);
    void Pause();
    void Resume();
}
