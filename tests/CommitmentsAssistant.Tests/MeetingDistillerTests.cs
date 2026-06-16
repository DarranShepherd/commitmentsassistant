using CommitmentsAssistant.Classification;
using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Domain.Models;
using CommitmentsAssistant.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CommitmentsAssistant.Tests;

public class MeetingDistillerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ca-dist-" + Guid.NewGuid().ToString("N"));

    private JsonConfigurationStore Config(string model = "m", int chunkChars = 2000)
    {
        var store = new JsonConfigurationStore(Path.Combine(_dir, "config.json"));
        var cfg = store.Current;
        cfg.LmStudio.SelectedModel = model;
        cfg.Processing.MeetingTranscriptChunkChars = chunkChars;
        store.Save(cfg);
        return store;
    }

    private static MeetingReview Meeting(string? transcript, string? chat = null) => new(
        MeetingId: "evt-1",
        Subject: "Planning sync",
        Organizer: new Participant("alice@example.com", "Alice Example"),
        Attendees: new[] { new Participant("alex@example.com", "Alex Example") },
        StartedAt: DateTimeOffset.Now.AddHours(-1),
        EndedAt: DateTimeOffset.Now.AddMinutes(-30),
        JoinUrl: new Uri("https://teams.microsoft.com/meet/1"),
        TranscriptText: transcript,
        ChatText: chat,
        TranscriptOutcome: MeetingTranscriptOutcome.Retrieved,
        OutcomeDetail: null);

    private const string OneItem =
        "{\"items\":[{\"statement\":\"Send the revised figures to Bob\",\"owner\":\"Alex\"," +
        "\"counterparty\":\"Bob\",\"evidenceQuote\":\"I'll get those over to you\",\"approxTimestamp\":\"00:01:00\"}]}";

    [Fact]
    public async Task NoModelSelectedReturnsEmpty()
    {
        var distiller = new LmStudioMeetingDistiller(new FakeClient(OneItem), Config(model: ""), NullLogger<LmStudioMeetingDistiller>.Instance);
        var items = await distiller.DistilAsync(Meeting("Alex: I'll send figures."), TestData.Alex, CancellationToken.None);
        Assert.Empty(items);
    }

    [Fact]
    public async Task ExtractsItemFromShortTranscript()
    {
        var client = new FakeClient(OneItem);
        var distiller = new LmStudioMeetingDistiller(client, Config(), NullLogger<LmStudioMeetingDistiller>.Instance);

        var items = await distiller.DistilAsync(Meeting("Alex: I'll send the figures to Bob."), TestData.Alex, CancellationToken.None);

        Assert.Single(items);
        Assert.Equal("Send the revised figures to Bob", items[0].Statement);
        Assert.Equal("Alex", items[0].Owner);
        Assert.Equal("Bob", items[0].Counterparty);
        Assert.Equal(1, client.Calls); // one chunk
    }

    [Fact]
    public async Task ChatOnlyMeetingIsDistilled()
    {
        var client = new FakeClient(OneItem);
        var distiller = new LmStudioMeetingDistiller(client, Config(), NullLogger<LmStudioMeetingDistiller>.Instance);

        var items = await distiller.DistilAsync(Meeting(transcript: null, chat: "Bob: can you send figures?"), TestData.Alex, CancellationToken.None);

        Assert.Single(items);
        Assert.Equal(1, client.Calls);
    }

    [Fact]
    public async Task LargeTranscriptIsChunkedAndItemsAreDeduped()
    {
        // A transcript well over the (clamped 2000-char) budget forces multiple chunks.
        var line = "Alex: We discussed the rollout plan in some detail here.\n";
        var big = string.Concat(Enumerable.Repeat(line, 120)); // ~6.7k chars

        var client = new FakeClient(OneItem); // every chunk returns the SAME item
        var distiller = new LmStudioMeetingDistiller(client, Config(chunkChars: 2000), NullLogger<LmStudioMeetingDistiller>.Instance);

        var items = await distiller.DistilAsync(Meeting(big), TestData.Alex, CancellationToken.None);

        Assert.True(client.Calls > 1, $"expected multiple chunks, got {client.Calls}");
        Assert.Single(items); // identical statements de-duplicated across chunks
    }

    [Fact]
    public async Task ChunkFailureIsToleratedAndOthersStillContribute()
    {
        // First chunk throws, second returns an item — distiller should still yield it.
        var client = new FakeClient(new Exception("boom"), OneItem);
        var line = "Alex: lengthy discussion line number to push past the chunk budget here.\n";
        var big = string.Concat(Enumerable.Repeat(line, 120));

        var distiller = new LmStudioMeetingDistiller(client, Config(chunkChars: 2000), NullLogger<LmStudioMeetingDistiller>.Instance);
        var items = await distiller.DistilAsync(Meeting(big), TestData.Alex, CancellationToken.None);

        Assert.Single(items);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { }
    }

    /// <summary>Returns queued responses; a queued Exception is thrown for that call.</summary>
    private sealed class FakeClient : ILmStudioClient
    {
        private readonly Queue<object> _responses;
        public int Calls { get; private set; }

        public FakeClient(params object[] responses) => _responses = new Queue<object>(responses);

        public Task<IReadOnlyList<LmStudioModel>> GetModelsAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<LmStudioModel>>(new[] { new LmStudioModel("m", null) });

        public Task<string> CompleteAsync(string model, IReadOnlyList<ChatMessage> messages, bool requireJson, string? jsonSchema, CancellationToken ct, int? maxTokens = null)
        {
            Calls++;
            var next = _responses.Count > 0 ? _responses.Dequeue() : "";
            // Last response repeats for any remaining chunks.
            if (_responses.Count == 0 && next is not Exception) _responses.Enqueue(next);
            if (next is Exception ex) throw ex;
            return Task.FromResult((string)next);
        }

        public Task<ModelTestResult> TestModelAsync(string model, CancellationToken ct) =>
            Task.FromResult(new ModelTestResult(true, model, TimeSpan.Zero, true, null));
    }
}
