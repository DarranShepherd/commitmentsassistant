using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Persistence;
using CommitmentsAssistant.Persistence.Entities;
using Microsoft.EntityFrameworkCore;

namespace CommitmentsAssistant.App.Services;

/// <summary>Handles user actions invoked from Windows notifications.</summary>
public sealed class NotificationActionRouter
{
    private readonly INotifier _notifier;
    private readonly IDbContextFactory<AssistantDbContext> _db;
    private readonly IActivityLog _activity;
    private readonly NoteLauncher _notes;
    private readonly UiThread _ui;

    public NotificationActionRouter(
        INotifier notifier,
        IDbContextFactory<AssistantDbContext> db,
        IActivityLog activity,
        NoteLauncher notes,
        UiThread ui)
    {
        _notifier = notifier;
        _db = db;
        _activity = activity;
        _notes = notes;
        _ui = ui;
    }

    public void Start() => _notifier.Activated += OnActivated;

    private async void OnActivated(object? sender, NotificationActivatedEventArgs e)
    {
        if (!Guid.TryParse(e.CandidateId, out var id)) return;

        await using var db = await _db.CreateDbContextAsync();
        var candidate = await db.Candidates.FindAsync(id);
        if (candidate is null) return;

        switch (e.Action)
        {
            case NotificationAction.OpenSource:
                if (Uri.TryCreate(candidate.SourceUrl, UriKind.Absolute, out var url))
                    _ui.Post(() => _notes.OpenUrl(url));
                break;

            case NotificationAction.AddToDailyNote:
                candidate.Destination = Destination.Daily;
                candidate.Status = CandidateStatus.Classified;
                db.UserDecisions.Add(new UserDecisionRecord
                {
                    CandidateId = id, Kind = UserDecisionKind.MoveToDaily,
                    CreatedAt = DateTimeOffset.Now, Source = "notification"
                });
                await db.SaveChangesAsync();
                await _activity.RecordAsync("Decision", $"Notification: added '{candidate.Title}' to daily note");
                _ui.Post(() => _notes.OpenTodayDailyNote());
                break;

            case NotificationAction.Dismiss:
                candidate.Dismissed = true;
                candidate.Status = CandidateStatus.Dismissed;
                db.UserDecisions.Add(new UserDecisionRecord
                {
                    CandidateId = id, Kind = UserDecisionKind.Dismiss,
                    CreatedAt = DateTimeOffset.Now, Source = "notification"
                });
                await db.SaveChangesAsync();
                await _activity.RecordAsync("Decision", $"Notification: dismissed '{candidate.Title}'");
                break;
        }
    }
}
