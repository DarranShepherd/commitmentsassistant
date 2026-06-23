using System.Windows;
using System.Windows.Threading;
using CommitmentsAssistant.App.Services;
using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Persistence;
using CommitmentsAssistant.Persistence.Entities;
using Microsoft.EntityFrameworkCore;
using Media = System.Windows.Media;

namespace CommitmentsAssistant.App.Ui;

public partial class ActivityWindow : Window
{
    private readonly IActivityLog _activity;
    private readonly IScanCoordinator _coordinator;
    private readonly IDbContextFactory<AssistantDbContext> _db;
    private readonly NoteLauncher _notes;
    private DispatcherTimer? _autoRefresh;

    public ActivityWindow(
        IActivityLog activity,
        IScanCoordinator coordinator,
        IDbContextFactory<AssistantDbContext> db,
        NoteLauncher notes)
    {
        _activity = activity;
        _coordinator = coordinator;
        _db = db;
        _notes = notes;
        InitializeComponent();

        _coordinator.StatusChanged += OnStatusChanged;
        Loaded += async (_, _) =>
        {
            UpdateStatus();
            StartAutoRefresh();
            await ReloadAsync();
        };
        Closed += (_, _) =>
        {
            _coordinator.StatusChanged -= OnStatusChanged;
            _autoRefresh?.Stop();
        };
    }

    private void StartAutoRefresh()
    {
        _autoRefresh = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _autoRefresh.Tick += async (_, _) =>
        {
            if (AutoRefreshCheck.IsChecked == true && IsVisible)
                await ReloadAsync();
        };
        _autoRefresh.Start();
    }

    private void OnStatusChanged(object? sender, TrayStatusChangedEventArgs e) =>
        Dispatcher.BeginInvoke(() =>
        {
            UpdateStatus();
            // Refresh on transitions (e.g. a scan completing) so data and status stay in sync.
            if (AutoRefreshCheck.IsChecked == true) _ = ReloadAsync();
        });

    private void UpdateStatus()
    {
        var status = _coordinator.Status;
        var detail = _coordinator.StatusDetail;
        StatusDot.Fill = StatusBrush(status);
        StatusText.Text = $"Status: {status}" +
            (string.IsNullOrWhiteSpace(detail) ? "" : $" — {detail}");
    }

    private static Media.Brush StatusBrush(TrayStatus status) => new Media.SolidColorBrush(status switch
    {
        TrayStatus.Normal => Media.Color.FromRgb(0x2E, 0x7D, 0x32),
        TrayStatus.Paused => Media.Color.FromRgb(0x75, 0x75, 0x75),
        TrayStatus.AuthenticationRequired => Media.Color.FromRgb(0xF9, 0xA8, 0x25),
        TrayStatus.Processing => Media.Color.FromRgb(0x15, 0x65, 0xC0),
        TrayStatus.Error => Media.Color.FromRgb(0xC6, 0x28, 0x28),
        _ => Media.Color.FromRgb(0x75, 0x75, 0x75)
    });

    public sealed record CandidateRow(
        Guid Id, DateTimeOffset DetectedAt, string Title, Priority? Priority, Destination Destination,
        double Confidence, CandidateStatus Status, string? SourceUrl, string? FilePath,
        string? Why, string? Owner)
    {
        public string ConfidencePercent => $"{Confidence * 100:F0}%";
    }

    private async Task ReloadAsync()
    {
        var entries = await _activity.GetRecentAsync(200);
        ActivityList.ItemsSource = entries;

        var selectedId = (CandidateList.SelectedItem as CandidateRow)?.Id;

        var hidden = new List<CandidateStatus>();
        if (ShowDiscardedCheck.IsChecked != true) hidden.Add(CandidateStatus.Discarded);
        if (ShowDismissedCheck.IsChecked != true) hidden.Add(CandidateStatus.Dismissed);
        if (ShowDoneCheck.IsChecked != true) hidden.Add(CandidateStatus.Done);

        await using var db = await _db.CreateDbContextAsync();
        IQueryable<CandidateRecord> query = db.Candidates;
        if (hidden.Count > 0)
            query = query.Where(c => !hidden.Contains(c.Status));
        // Hide items the classifier judged are owned by someone else (e.g. WaitingOnOther),
        // but keep not-yet-classified candidates — their ownership is simply undecided.
        if (ShowOwnedByOthersCheck.IsChecked != true)
            query = query.Where(c => c.ActionableForUser || c.ClassifiedAt == null);

        // Sort by priority descending (P1 highest first), then date ascending. Unclassified rows
        // have no priority yet, so they sort last.
        var rows = await query
            .OrderBy(c => c.Priority == null)
            .ThenBy(c => c.Priority)
            .ThenBy(c => c.DetectedAt)
            .Take(300)
            .Select(c => new CandidateRow(
                c.Id, c.DetectedAt, c.Title ?? c.PreviewSummary ?? "(unclassified)", c.Priority, c.Destination,
                c.Confidence, c.Status, c.SourceUrl, null,
                c.DecisionSummary ?? c.Evidence,
                // Show the owner only for items the user doesn't own — for their own items it
                // would just repeat their name. Fall back to WaitingOn for rows predating Owner.
                !c.ActionableForUser ? (c.Owner ?? c.WaitingOn) : null))
            .ToListAsync();
        CandidateList.ItemsSource = rows;

        // Count everything excluded by the active filters (status and/or ownership), so the
        // tally stays correct as more filters are added.
        var hiddenCount = await db.Candidates.CountAsync() - await query.CountAsync();
        CandidateCountText.Text = hiddenCount > 0 ? $"{rows.Count} shown · {hiddenCount} hidden" : $"{rows.Count} shown";

        // Keep the user's current selection across auto-refreshes so mid-triage isn't disrupted.
        if (selectedId is Guid id)
            CandidateList.SelectedItem = rows.FirstOrDefault(r => r.Id == id);
    }

    private async void OnFilterChanged(object sender, RoutedEventArgs e) => await ReloadAsync();

    private async void OnRefresh(object sender, RoutedEventArgs e) => await ReloadAsync();

    private async void OnRunScan(object sender, RoutedEventArgs e)
    {
        await _coordinator.RunScanNowAsync();
        await ReloadAsync();
    }

    private CandidateRow? Selected => CandidateList.SelectedItem as CandidateRow;

    // Select the row under the cursor so the context-menu actions (which act on the selection)
    // target the right-clicked candidate rather than whatever was previously selected.
    private void OnCandidateRightClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (sender is System.Windows.Controls.ListViewItem item)
            item.IsSelected = true;
    }

    private async void OnDismiss(object sender, RoutedEventArgs e) =>
        await ApplyDecisionAsync(UserDecisionKind.Dismiss, CandidateStatus.Dismissed, markDismissed: true);

    private async void OnMarkDone(object sender, RoutedEventArgs e) =>
        await ApplyDecisionAsync(UserDecisionKind.MarkDone, CandidateStatus.Done);

    private async void OnAlreadyCovered(object sender, RoutedEventArgs e) =>
        await ApplyDecisionAsync(UserDecisionKind.MarkAlreadyCovered, CandidateStatus.AlreadyRepresented);

    private async void OnMoveDaily(object sender, RoutedEventArgs e) =>
        await ApplyDecisionAsync(UserDecisionKind.MoveToDaily, null, destination: Destination.Daily);

    private async void OnMoveNow(object sender, RoutedEventArgs e) =>
        await ApplyDecisionAsync(UserDecisionKind.MoveToNow, null, destination: Destination.Now);

    private async void OnMoveSoon(object sender, RoutedEventArgs e) =>
        await ApplyDecisionAsync(UserDecisionKind.MoveToSoon, null, destination: Destination.Soon);

    private async void OnSetP1(object sender, RoutedEventArgs e) =>
        await ApplyDecisionAsync(UserDecisionKind.SetPriorityP1, null, priority: Priority.P1);

    private async void OnSetP2(object sender, RoutedEventArgs e) =>
        await ApplyDecisionAsync(UserDecisionKind.SetPriorityP2, null, priority: Priority.P2);

    private async void OnSetP3(object sender, RoutedEventArgs e) =>
        await ApplyDecisionAsync(UserDecisionKind.SetPriorityP3, null, priority: Priority.P3);

    private async Task ApplyDecisionAsync(
        UserDecisionKind kind, CandidateStatus? newStatus,
        Destination? destination = null, Priority? priority = null, bool markDismissed = false)
    {
        var row = Selected;
        if (row is null) return;

        await using var db = await _db.CreateDbContextAsync();
        var candidate = await db.Candidates.FindAsync(row.Id);
        if (candidate is null) return;

        db.UserDecisions.Add(new UserDecisionRecord
        {
            CandidateId = candidate.Id,
            Kind = kind,
            CreatedAt = DateTimeOffset.Now,
            Source = "tray"
        });

        if (newStatus.HasValue) candidate.Status = newStatus.Value;
        if (destination.HasValue) candidate.Destination = destination.Value;
        if (priority.HasValue)
        {
            candidate.Priority = priority.Value;
            // Pin the user's choice so the next re-classification doesn't overwrite it.
            candidate.PriorityOverridden = true;
        }
        if (markDismissed) candidate.Dismissed = true;

        await db.SaveChangesAsync();
        await _activity.RecordAsync("Decision", $"{kind} applied to '{candidate.Title}'");
        await ReloadAsync();
    }

    private void OnOpenSource(object sender, RoutedEventArgs e)
    {
        if (Selected?.SourceUrl is { } url && Uri.TryCreate(url, UriKind.Absolute, out var uri))
            _notes.OpenUrl(uri);
    }

    private void OnOpenNote(object sender, RoutedEventArgs e) => _notes.OpenInbox();
}
