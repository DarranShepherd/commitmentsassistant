using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Domain.Configuration;
using CommitmentsAssistant.Domain.Models;
using CommitmentsAssistant.Obsidian;
using CommitmentsAssistant.Persistence;
using CommitmentsAssistant.Worker;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CommitmentsAssistant.Tests;

public class MeetingPipelineTests : IDisposable
{
    private readonly TestDbFactory _db = new();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ca-mtg-" + Guid.NewGuid().ToString("N"));
    private readonly string _vault;
    private readonly JsonConfigurationStore _config;

    public MeetingPipelineTests()
    {
        _vault = Path.Combine(_root, "vault");
        Directory.CreateDirectory(_vault);
        _config = new JsonConfigurationStore(Path.Combine(_root, "config.json"));
        var cfg = _config.Current;
        cfg.Obsidian.VaultPath = _vault;
        cfg.Obsidian.InboxNotePath = "Inbox.md";
        cfg.Obsidian.NowNotePath = "Now.md";
        cfg.Obsidian.NextUpNotePath = "Next Up.md";
        cfg.Obsidian.FilesToIndex = new List<string>();
        cfg.Obsidian.DailyNotesFolder = "Daily";
        cfg.LmStudio.SelectedModel = "test-model";
        cfg.Processing.ConversationSettlingMinutes = 0;
        _config.Save(cfg);
    }

    private ProcessingPipeline Build(IMeetingReviewService meetings, IMeetingDistiller distiller)
    {
        var activity = new ActivityLog(_db);
        var reader = new ObsidianVaultReader(_config, NullLogger<ObsidianVaultReader>.Instance);
        var writer = new ObsidianVaultWriter(_config, NullLogger<ObsidianVaultWriter>.Instance);
        var classifier = new FakeClassifier();
        return new ProcessingPipeline(_db, _config, activity, NullLogger<ProcessingPipeline>.Instance,
            new UserOnlyIngestion(), classifier, reader, writer, notifications: null,
            meetings: meetings, distiller: distiller);
    }

    [Fact]
    public async Task FinishedMeetingProducesCandidateWrittenToNow()
    {
        var meetings = new FakeMeetings(Review());
        var distiller = new FakeDistiller(new MeetingActionItem(
            "Send the revised figures to Bob", Owner: "Alex", Counterparty: "Bob",
            EvidenceQuote: "I'll get those over to you", ApproxTimestamp: "00:01:00"));

        var summary = await Build(meetings, distiller).RunAsync(ScanKind.Regular, "m1", CancellationToken.None);

        Assert.True(summary.Candidates >= 1);

        await using (var db = _db.CreateDbContext())
        {
            var candidate = Assert.Single(db.Candidates);
            Assert.StartsWith("meeting:evt-1:", candidate.SourceMetadataId);
            Assert.Equal(CommunicationSource.TeamsMeetingTranscript, candidate.Source);
        }

        var nowContent = await File.ReadAllTextAsync(Path.Combine(_vault, "Now.md"));
        Assert.Contains("Send the revised figures to Bob", nowContent);
        // Meeting items relabel the link and carry a disambiguating extract + approximate time.
        Assert.Contains("[Open meeting recap]", nowContent);
        Assert.Contains("~00:01:00 in", nowContent);
        Assert.Contains("From meeting: \"I'll get those over to you\"", nowContent);
        Assert.True(meetings.Processed.Contains("evt-1"), "meeting should be marked processed");
    }

    [Fact]
    public async Task ProcessedMeetingIsNotDistilledAgain()
    {
        var meetings = new FakeMeetings(Review());
        var distiller = new FakeDistiller(new MeetingActionItem("Send figures", "Alex", "Bob", "q", ""));
        var pipeline = Build(meetings, distiller);

        await pipeline.RunAsync(ScanKind.Regular, "m1", CancellationToken.None);
        await pipeline.RunAsync(ScanKind.Regular, "m2", CancellationToken.None);

        Assert.Equal(1, distiller.Calls); // second run skips the already-processed meeting
        await using var db = _db.CreateDbContext();
        Assert.Equal(1, db.Candidates.Count());
    }

    [Fact]
    public async Task ActionlessMeetingIsStillMarkedProcessed()
    {
        var meetings = new FakeMeetings(Review());
        var distiller = new FakeDistiller(); // returns no items

        await Build(meetings, distiller).RunAsync(ScanKind.Regular, "m1", CancellationToken.None);

        Assert.Contains("evt-1", meetings.Processed);
        await using var db = _db.CreateDbContext();
        Assert.Empty(db.Candidates);
    }

    private static MeetingReview Review() => new(
        MeetingId: "evt-1",
        Subject: "Planning sync",
        Organizer: new Participant("alice@example.com", "Alice Example"),
        Attendees: new[] { TestData.AlexP, TestData.Alice },
        StartedAt: DateTimeOffset.Now.AddHours(-1),
        EndedAt: DateTimeOffset.Now.AddMinutes(-30),
        JoinUrl: new Uri("https://teams.microsoft.com/meet/1"),
        TranscriptText: "Alex: I'll get the figures over to Bob.",
        ChatText: null,
        TranscriptOutcome: MeetingTranscriptOutcome.Retrieved,
        OutcomeDetail: null);

    public void Dispose()
    {
        _db.Dispose();
        try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { }
    }

    private sealed class FakeMeetings : IMeetingReviewService
    {
        private readonly MeetingReview[] _all;
        public HashSet<string> Processed { get; } = new();

        public FakeMeetings(params MeetingReview[] all) => _all = all;

        public Task<IReadOnlyList<MeetingReview>> GetFinishedMeetingsAsync(CurrentUser user, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<MeetingReview>>(_all.Where(m => !Processed.Contains(m.MeetingId)).ToList());

        public Task MarkProcessedAsync(string meetingId, CancellationToken ct)
        {
            Processed.Add(meetingId);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeDistiller : IMeetingDistiller
    {
        private readonly MeetingActionItem[] _items;
        public int Calls { get; private set; }

        public FakeDistiller(params MeetingActionItem[] items) => _items = items;

        public Task<IReadOnlyList<MeetingActionItem>> DistilAsync(MeetingReview meeting, CurrentUser user, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult<IReadOnlyList<MeetingActionItem>>(_items);
        }
    }

    private sealed class UserOnlyIngestion : IGraphIngestionService
    {
        public Task<IReadOnlyList<IngestionResult>> IngestAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<IngestionResult>>(Array.Empty<IngestionResult>());
        public Task<CurrentUser?> GetCurrentUserAsync(CancellationToken ct) => Task.FromResult<CurrentUser?>(TestData.Alex);
        public Task<IReadOnlyList<(string, string)>> ListJoinedTeamsAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<(string, string)>>(Array.Empty<(string, string)>());
        public Task<IReadOnlyList<TeamsChannelRef>> ListChannelsAsync(string teamId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TeamsChannelRef>>(Array.Empty<TeamsChannelRef>());
    }

    private sealed class FakeClassifier : ICommitmentClassifier
    {
        public Task<ClassificationResult> ClassifyAsync(ClassificationRequest request, CancellationToken ct) =>
            Task.FromResult(new ClassificationResult
            {
                ActionRequired = true,
                Owner = "Alex",
                Classification = ClassificationType.ExplicitCommitment,
                Title = request.Trigger.PlainTextBody.Split('\n')[0],
                Description = "",
                Destination = Destination.Now,
                Confidence = 0.95,
                Evidence = "evidence",
                DecisionSummary = "summary",
                IsValid = true
            });
    }
}
