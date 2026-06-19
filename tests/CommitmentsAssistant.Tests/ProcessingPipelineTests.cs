using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Domain.Configuration;
using CommitmentsAssistant.Domain.Models;
using CommitmentsAssistant.Obsidian;
using CommitmentsAssistant.Persistence;
using CommitmentsAssistant.Persistence.Entities;
using CommitmentsAssistant.Worker;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CommitmentsAssistant.Tests;

public class ProcessingPipelineTests : IDisposable
{
    private readonly TestDbFactory _db = new();
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ca-pipe-" + Guid.NewGuid().ToString("N"));
    private readonly string _vault;
    private readonly JsonConfigurationStore _config;

    public ProcessingPipelineTests()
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
        cfg.Processing.ConversationSettlingMinutes = 0; // classify immediately
        _config.Save(cfg);
    }

    private ProcessingPipeline BuildPipeline(ICommitmentClassifier classifier, IGraphIngestionService ingestion)
    {
        var activity = new ActivityLog(_db);
        var reader = new ObsidianVaultReader(_config, NullLogger<ObsidianVaultReader>.Instance);
        var writer = new ObsidianVaultWriter(_config, NullLogger<ObsidianVaultWriter>.Instance);
        return new ProcessingPipeline(_db, _config, activity, NullLogger<ProcessingPipeline>.Instance,
            ingestion, classifier, reader, writer, notifications: null);
    }

    [Fact]
    public async Task HighConfidenceCommitmentIsWrittenToNowFunnelNote()
    {
        var ingestion = new FakeIngestion(TestData.Message(
            "I'll review the Northwind tracing after the deployment.", sentByUser: true, externalId: "msg-1"));
        var classifier = new FakeClassifier(Destination.Now, 0.95, ClassificationType.ExplicitCommitment);

        var summary = await BuildPipeline(classifier, ingestion).RunAsync(ScanKind.Regular, "test", CancellationToken.None);

        Assert.True(summary.SourceItems >= 1);
        Assert.True(summary.Candidates >= 1);

        var nowPath = Path.Combine(_vault, "Now.md");
        Assert.True(File.Exists(nowPath));
        var content = await File.ReadAllTextAsync(nowPath);
        Assert.Contains(Markers.RegionStart, content);
        Assert.Contains("review", content, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("commitments-assistant:source=outlook:msg-1", content);
    }

    [Fact]
    public async Task RerunDoesNotDuplicateCandidate()
    {
        var ingestion = new FakeIngestion(TestData.Message(
            "Can you confirm the figures before Friday?", externalId: "msg-2"));
        var classifier = new FakeClassifier(Destination.Inbox, 0.7, ClassificationType.ExplicitRequest);
        var pipeline = BuildPipeline(classifier, ingestion);

        await pipeline.RunAsync(ScanKind.Regular, "r1", CancellationToken.None);
        await pipeline.RunAsync(ScanKind.Regular, "r2", CancellationToken.None);

        await using var db = _db.CreateDbContext();
        Assert.Equal(1, db.Candidates.Count(c => c.SourceMetadataId == "outlook:msg-2"));
    }

    [Fact]
    public async Task DailyItemRollsForwardIntoTodayAndPriorDayNoteIsCleared()
    {
        // Real setups index the daily-notes folder; doing so here recreates the condition that
        // surfaced the duplicate-key crash — the same item sitting in two daily notes at once.
        var cfg = _config.Current;
        cfg.Obsidian.FilesToIndex = new List<string> { "Daily" };
        _config.Save(cfg);

        const string title = "Review the Northwind tracing after deployment";
        const string sourceId = "outlook:msg-roll";

        // Simulate the item having been written into *yesterday's* daily note yesterday.
        var yesterday = DateOnly.FromDateTime(DateTime.Today.AddDays(-1));
        var dailyDir = Path.Combine(_vault, "Daily");
        Directory.CreateDirectory(dailyDir);
        var yesterdayPath = Path.Combine(dailyDir, $"{yesterday:yyyy-MM-dd}.md");
        await File.WriteAllTextAsync(yesterdayPath,
            $"# {yesterday:yyyy-MM-dd}\n\n" +
            Markers.RegionStart + "\n" +
            $"- [ ] {title}\n" +
            $"  <!-- commitments-assistant:source={sourceId} -->\n" +
            Markers.RegionEnd + "\n");

        await using (var db = _db.CreateDbContext())
        {
            db.Candidates.Add(new CandidateRecord
            {
                Id = Guid.NewGuid(),
                SourceMetadataId = sourceId,
                ConversationId = "conv-roll",
                TriggerExternalId = "msg-roll",
                Source = CommunicationSource.OutlookInbox,
                Status = CandidateStatus.Written,
                Classification = ClassificationType.ExplicitCommitment,
                Title = title,
                Destination = Destination.Daily,
                ActionableForUser = true,
                Confidence = 0.95,
                Resolved = false,
                DetectedAt = DateTimeOffset.Now.AddDays(-1),
                ClassifiedAt = DateTimeOffset.Now.AddDays(-1),
                WrittenAt = DateTimeOffset.Now.AddDays(-1)
            });
            await db.SaveChangesAsync();
        }

        // No new messages this scan — the already-written candidate is simply re-reconciled.
        var classifier = new FakeClassifier(Destination.Daily, 0.95, ClassificationType.ExplicitCommitment);
        await BuildPipeline(classifier, new FakeIngestion()).RunAsync(ScanKind.Regular, "roll", CancellationToken.None);

        var today = DateOnly.FromDateTime(DateTime.Today);
        var todayPath = Path.Combine(dailyDir, $"{today:yyyy-MM-dd}.md");

        // Rolled forward into today's note...
        Assert.True(File.Exists(todayPath));
        Assert.Contains(title, await File.ReadAllTextAsync(todayPath));
        // ...and removed from the prior day's managed region, so it exists in exactly one place.
        Assert.DoesNotContain(title, await File.ReadAllTextAsync(yesterdayPath));
    }

    [Fact]
    public async Task LowConfidenceRequestGoesToInbox()
    {
        var ingestion = new FakeIngestion(TestData.Message(
            "Could you take a look at the report when you can?", externalId: "msg-3"));
        var classifier = new FakeClassifier(Destination.Inbox, 0.7, ClassificationType.ExplicitRequest);

        await BuildPipeline(classifier, ingestion).RunAsync(ScanKind.Regular, "t", CancellationToken.None);

        var inbox = Path.Combine(_vault, "Inbox.md");
        Assert.True(File.Exists(inbox));
        var content = await File.ReadAllTextAsync(inbox);
        // No "# AI Commitments Inbox" H1 — Obsidian shows the filename as the title.
        Assert.DoesNotContain("# AI Commitments Inbox", content);
        Assert.Contains("## Urgent", content);
        Assert.Contains("commitments-assistant:source=outlook:msg-3", content);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { }
    }

    private sealed class FakeIngestion : IGraphIngestionService
    {
        private readonly CommunicationItem[] _items;
        public FakeIngestion(params CommunicationItem[] items) => _items = items;

        public Task<IReadOnlyList<IngestionResult>> IngestAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<IngestionResult>>(new[]
            {
                new IngestionResult(CommunicationSource.OutlookInbox, _items, true, null)
            });

        public Task<CurrentUser?> GetCurrentUserAsync(CancellationToken ct) => Task.FromResult<CurrentUser?>(TestData.Alex);
        public Task<IReadOnlyList<(string, string)>> ListJoinedTeamsAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<(string, string)>>(Array.Empty<(string, string)>());
        public Task<IReadOnlyList<TeamsChannelRef>> ListChannelsAsync(string teamId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TeamsChannelRef>>(Array.Empty<TeamsChannelRef>());
    }

    private sealed class FakeClassifier : ICommitmentClassifier
    {
        private readonly Destination _dest;
        private readonly double _confidence;
        private readonly ClassificationType _type;

        public FakeClassifier(Destination dest, double confidence, ClassificationType type)
        {
            _dest = dest; _confidence = confidence; _type = type;
        }

        public Task<ClassificationResult> ClassifyAsync(ClassificationRequest request, CancellationToken ct) =>
            Task.FromResult(new ClassificationResult
            {
                ActionRequired = true,
                Owner = "Alex",
                Classification = _type,
                Title = "Review the Northwind tracing after deployment",
                Description = "",
                Destination = _dest,
                Confidence = _confidence,
                Evidence = "evidence",
                DecisionSummary = "summary",
                IsValid = true
            });
    }

    [Fact]
    public async Task FunnelNoteIsClearedWhenItsLastItemIsDismissed()
    {
        var ingestion = new FakeIngestion(TestData.Message(
            "I'll review the Northwind tracing after deployment.", sentByUser: true, externalId: "msg-fc1"));
        var classifier = new FakeClassifier(Destination.Now, 0.95, ClassificationType.ExplicitCommitment);
        var pipeline = BuildPipeline(classifier, ingestion);
        var nowPath = Path.Combine(_vault, "Now.md");

        await pipeline.RunAsync(ScanKind.Regular, "s1", CancellationToken.None);
        Assert.Contains("Review the Northwind tracing after deployment", await File.ReadAllTextAsync(nowPath));

        // User dismisses it from the activity window.
        await using (var db = _db.CreateDbContext())
        {
            var c = db.Candidates.Single();
            c.Dismissed = true;
            c.Status = CandidateStatus.Dismissed;
            await db.SaveChangesAsync();
        }

        await pipeline.RunAsync(ScanKind.Regular, "s2", CancellationToken.None);
        var content = await File.ReadAllTextAsync(nowPath);
        Assert.DoesNotContain("Review the Northwind tracing after deployment", content);
        Assert.Contains(Markers.RegionStart, content); // region kept, just emptied
    }

    [Fact]
    public async Task ExplicitMoveToNowOverridesConfidenceGate()
    {
        // Low-confidence request → normally routes to the inbox, not a funnel note.
        var ingestion = new FakeIngestion(TestData.Message(
            "Could you take a look at the report when you can?", externalId: "msg-mv1"));
        var classifier = new FakeClassifier(Destination.Inbox, 0.6, ClassificationType.ExplicitRequest);
        var pipeline = BuildPipeline(classifier, ingestion);

        await pipeline.RunAsync(ScanKind.Regular, "s1", CancellationToken.None);

        // User clicks "Move to Now" in the tray.
        await using (var db = _db.CreateDbContext())
        {
            var c = db.Candidates.Single();
            db.UserDecisions.Add(new UserDecisionRecord
            {
                CandidateId = c.Id, Kind = UserDecisionKind.MoveToNow,
                CreatedAt = DateTimeOffset.Now, Source = "tray"
            });
            await db.SaveChangesAsync();
        }

        await pipeline.RunAsync(ScanKind.Regular, "s2", CancellationToken.None);

        var nowContent = await File.ReadAllTextAsync(Path.Combine(_vault, "Now.md"));
        Assert.Contains("Review the Northwind tracing after deployment", nowContent);
    }

    [Fact]
    public async Task NewSettledReplyReclassifiesAndTicksInPlaceWhenResolved()
    {
        var original = TestData.Message("Can you review the Northwind tracing?",
            externalId: "msg-r1", createdAt: DateTimeOffset.Now.AddMinutes(-60));

        var ingestion = new MutableIngestion(new[] { original });
        var classifier = new SequencedClassifier(
            new ClassificationResult { ActionRequired = true, Owner = "Alex", Classification = ClassificationType.ExplicitRequest, Title = "Review the Northwind tracing", Destination = Destination.Now, Confidence = 0.95, Resolved = false, IsValid = true },
            new ClassificationResult { ActionRequired = false, Owner = "Alex", Classification = ClassificationType.Resolved, Title = "Review the Northwind tracing", Destination = Destination.None, Confidence = 0.95, Resolved = true, IsValid = true });

        var pipeline = BuildPipeline(classifier, ingestion);
        var nowPath = Path.Combine(_vault, "Now.md");

        await pipeline.RunAsync(ScanKind.Regular, "s1", CancellationToken.None);
        var afterFirst = await File.ReadAllTextAsync(nowPath);
        Assert.Contains("- [ ] Review the Northwind tracing", afterFirst);

        // A reply arrives AFTER the first classification, then settles (settling = 0 in this test).
        var reply = TestData.Message("Thanks, all handled now.", sentByUser: true,
            externalId: "msg-r2", createdAt: DateTimeOffset.Now);
        ingestion.Current = new[] { original, reply };

        await pipeline.RunAsync(ScanKind.Regular, "s2", CancellationToken.None);
        var afterSecond = await File.ReadAllTextAsync(nowPath);
        Assert.Contains("- [x] Review the Northwind tracing", afterSecond);
        Assert.Equal(2, classifier.Calls); // re-classified, not frozen
    }

    private sealed class MutableIngestion : IGraphIngestionService
    {
        public CommunicationItem[] Current { get; set; }
        public MutableIngestion(CommunicationItem[] initial) => Current = initial;

        public Task<IReadOnlyList<IngestionResult>> IngestAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<IngestionResult>>(new[]
            {
                new IngestionResult(CommunicationSource.OutlookInbox, Current, true, null)
            });

        public Task<CurrentUser?> GetCurrentUserAsync(CancellationToken ct) => Task.FromResult<CurrentUser?>(TestData.Alex);
        public Task<IReadOnlyList<(string, string)>> ListJoinedTeamsAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<(string, string)>>(Array.Empty<(string, string)>());
        public Task<IReadOnlyList<TeamsChannelRef>> ListChannelsAsync(string teamId, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<TeamsChannelRef>>(Array.Empty<TeamsChannelRef>());
    }

    private sealed class SequencedClassifier : ICommitmentClassifier
    {
        private readonly Queue<ClassificationResult> _results;
        public int Calls { get; private set; }

        public SequencedClassifier(params ClassificationResult[] results) => _results = new(results);

        public Task<ClassificationResult> ClassifyAsync(ClassificationRequest request, CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(_results.Count > 0 ? _results.Dequeue() : _results.Peek());
        }
    }
}
