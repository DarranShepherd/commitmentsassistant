using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Persistence;
using CommitmentsAssistant.Persistence.Entities;
using CommitmentsAssistant.Worker;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CommitmentsAssistant.Tests;

public class NotificationGateTests : IDisposable
{
    private readonly TestDbFactory _db = new();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ca-ng-" + Guid.NewGuid().ToString("N"));
    private readonly CountingNotifier _notifier = new();

    private NotificationGate Gate()
    {
        var config = new JsonConfigurationStore(Path.Combine(_dir, "config.json"));
        var activity = new ActivityLog(_db);
        return new NotificationGate(_db, config, activity, NullLogger<NotificationGate>.Instance, _notifier);
    }

    private CandidateRecord Candidate(bool urgent = true, bool actionable = true, double confidence = 0.95,
        bool resolved = false, bool dismissed = false)
    {
        return new CandidateRecord
        {
            Id = Guid.NewGuid(),
            SourceMetadataId = "teams:" + Guid.NewGuid().ToString("N"),
            Title = "Urgent request from a director",
            SenderName = "Director",
            Urgent = urgent,
            ActionableForUser = actionable,
            Confidence = confidence,
            Resolved = resolved,
            Dismissed = dismissed,
            Version = "v1",
            DetectedAt = DateTimeOffset.Now,
            Status = CandidateStatus.Classified
        };
    }

    private async Task SaveAsync(CandidateRecord c)
    {
        await using var db = _db.CreateDbContext();
        db.Candidates.Add(c);
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task SendsWhenAllConditionsMet()
    {
        var c = Candidate();
        await SaveAsync(c);
        var sent = await Gate().TryNotifyAsync(c, CancellationToken.None);
        Assert.True(sent);
        Assert.Equal(1, _notifier.Count);
    }

    [Fact]
    public async Task SuppressesWhenNotUrgent()
    {
        var c = Candidate(urgent: false);
        await SaveAsync(c);
        Assert.False(await Gate().TryNotifyAsync(c, CancellationToken.None));
        Assert.Equal(0, _notifier.Count);
    }

    [Fact]
    public async Task SuppressesWhenNotOwnedByUser()
    {
        var c = Candidate(actionable: false);
        await SaveAsync(c);
        Assert.False(await Gate().TryNotifyAsync(c, CancellationToken.None));
    }

    [Fact]
    public async Task SuppressesWhenConfidenceBelowThreshold()
    {
        var c = Candidate(confidence: 0.5);
        await SaveAsync(c);
        Assert.False(await Gate().TryNotifyAsync(c, CancellationToken.None));
    }

    [Fact]
    public async Task SuppressesDismissedCandidate()
    {
        var c = Candidate(dismissed: true);
        await SaveAsync(c);
        Assert.False(await Gate().TryNotifyAsync(c, CancellationToken.None));
    }

    [Fact]
    public async Task DoesNotNotifyTwiceForSameVersion()
    {
        var c = Candidate();
        await SaveAsync(c);
        var gate = Gate();
        Assert.True(await gate.TryNotifyAsync(c, CancellationToken.None));
        // Second attempt is throttled or already-notified — either way, no new toast.
        Assert.False(await gate.TryNotifyAsync(c, CancellationToken.None));
        Assert.Equal(1, _notifier.Count);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { }
    }

    private sealed class CountingNotifier : INotifier
    {
        public int Count { get; private set; }
        public event EventHandler<NotificationActivatedEventArgs>? Activated;
        public Task ShowUrgentAsync(UrgentNotification notification, CancellationToken ct)
        {
            Count++;
            _ = Activated; // keep compiler happy
            return Task.CompletedTask;
        }
    }
}
