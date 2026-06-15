using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Abstractions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CommitmentsAssistant.Worker;

/// <summary>
/// Background scheduler and on-demand scan coordinator. Prevents overlapping scans,
/// surfaces status to the tray, and runs a regular incremental scan plus a once-daily
/// morning re-evaluation.
/// </summary>
public sealed class ScanOrchestrator : BackgroundService, IScanCoordinator
{
    private readonly IScanPipeline _pipeline;
    private readonly IConfigurationStore _config;
    private readonly IActivityLog _activity;
    private readonly IGraphAuthenticator? _auth;
    private readonly ILogger<ScanOrchestrator> _logger;

    private readonly SemaphoreSlim _scanGate = new(1, 1);
    private DateOnly _lastMorningRun = DateOnly.MinValue;

    public ScanOrchestrator(
        IScanPipeline pipeline,
        IConfigurationStore config,
        IActivityLog activity,
        ILogger<ScanOrchestrator> logger,
        IGraphAuthenticator? auth = null)
    {
        _pipeline = pipeline;
        _config = config;
        _activity = activity;
        _logger = logger;
        _auth = auth;
        IsPaused = !config.Current.ScanningEnabled;
    }

    public TrayStatus Status { get; private set; } = TrayStatus.Normal;
    public string? StatusDetail { get; private set; }
    public bool IsPaused { get; private set; }

    public event EventHandler<TrayStatusChangedEventArgs>? StatusChanged;

    private void SetStatus(TrayStatus status, string? detail = null)
    {
        Status = status;
        StatusDetail = detail;
        StatusChanged?.Invoke(this, new TrayStatusChangedEventArgs { Status = status, Detail = detail });
    }

    public void Pause()
    {
        IsPaused = true;
        Persist(false);
        SetStatus(TrayStatus.Paused, "Scanning paused");
    }

    public void Resume()
    {
        IsPaused = false;
        Persist(true);
        SetStatus(TrayStatus.Normal, "Scanning resumed");
    }

    private void Persist(bool enabled)
    {
        var cfg = _config.Current;
        cfg.ScanningEnabled = enabled;
        _config.Save(cfg);
    }

    public Task RunScanNowAsync(CancellationToken cancellationToken = default) =>
        RunOnceAsync(ScanKind.Regular, cancellationToken);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        // Small startup delay so the UI is responsive first.
        try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); }
        catch (OperationCanceledException) { return; }

        while (!stoppingToken.IsCancellationRequested)
        {
            var cfg = _config.Current;
            var interval = TimeSpan.FromMinutes(Math.Max(1, cfg.Graph.PollIntervalMinutes));

            if (!IsPaused && cfg.SetupCompleted)
            {
                if (IsMorningWindow() && _lastMorningRun != DateOnly.FromDateTime(DateTime.Now))
                {
                    await RunOnceAsync(ScanKind.Morning, stoppingToken);
                    _lastMorningRun = DateOnly.FromDateTime(DateTime.Now);
                }
                else
                {
                    await RunOnceAsync(ScanKind.Regular, stoppingToken);
                }
            }

            try { await Task.Delay(interval, stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private static bool IsMorningWindow()
    {
        var now = DateTime.Now;
        return now.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday)
               && now.Hour is >= 7 and < 10;
    }

    private async Task RunOnceAsync(ScanKind kind, CancellationToken cancellationToken)
    {
        if (!await _scanGate.WaitAsync(0, cancellationToken))
        {
            _logger.LogDebug("Scan already running; skipping overlapping {Kind} scan", kind);
            return;
        }

        var correlationId = Guid.NewGuid().ToString("N")[..8];
        try
        {
            if (_auth is { Status.State: AuthState.InteractionRequired or AuthState.SignedOut })
            {
                SetStatus(TrayStatus.AuthenticationRequired, "Sign in to Microsoft 365");
            }

            SetStatus(TrayStatus.Processing, $"{kind} scan running");
            _logger.LogInformation("Scan {Kind} started [{Correlation}]", kind, correlationId);
            await _activity.RecordAsync("Scan", $"{kind} scan started", correlationId: correlationId,
                cancellationToken: cancellationToken);

            var summary = await _pipeline.RunAsync(kind, correlationId, cancellationToken);

            await _activity.RecordAsync("Scan",
                $"{kind} scan complete: {summary.SourceItems} items ({summary.NewItems} new), " +
                $"{summary.Candidates} candidates, {summary.Classified} classified, {summary.Written} written, " +
                $"{summary.Notifications} notifications, {summary.Errors} errors",
                isError: summary.Errors > 0, correlationId: correlationId, cancellationToken: cancellationToken);
            _logger.LogInformation("Scan {Kind} complete [{Correlation}] {@Summary}", kind, correlationId, summary);

            SetStatus(summary.Errors > 0 ? TrayStatus.Error : (IsPaused ? TrayStatus.Paused : TrayStatus.Normal),
                summary.Errors > 0 ? "Completed with errors" : "Idle");
        }
        catch (OperationCanceledException)
        {
            SetStatus(IsPaused ? TrayStatus.Paused : TrayStatus.Normal);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Scan {Kind} failed [{Correlation}]", kind, correlationId);
            await _activity.RecordAsync("Error", $"{kind} scan failed: {ex.Message}", isError: true,
                correlationId: correlationId, cancellationToken: cancellationToken);
            SetStatus(TrayStatus.Error, ex.Message);
        }
        finally
        {
            _scanGate.Release();
        }
    }
}
