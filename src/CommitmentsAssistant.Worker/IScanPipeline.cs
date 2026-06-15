namespace CommitmentsAssistant.Worker;

public enum ScanKind
{
    /// <summary>Regular 30-minute incremental scan.</summary>
    Regular,
    /// <summary>Once-per-morning deeper re-evaluation of unresolved conversations.</summary>
    Morning
}

public sealed record ScanSummary(
    int SourceItems,
    int NewItems,
    int Candidates,
    int Classified,
    int Written,
    int Notifications,
    int Errors)
{
    public static ScanSummary Empty { get; } = new(0, 0, 0, 0, 0, 0, 0);
}

/// <summary>
/// The end-to-end processing pipeline for a single scan. Implementations are composed
/// across slices (ingestion → detection → classification → reconciliation → write → notify).
/// </summary>
public interface IScanPipeline
{
    Task<ScanSummary> RunAsync(ScanKind kind, string correlationId, CancellationToken cancellationToken);
}
