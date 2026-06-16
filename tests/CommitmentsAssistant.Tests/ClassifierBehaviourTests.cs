using CommitmentsAssistant.Classification;
using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Domain.Configuration;
using CommitmentsAssistant.Domain.Models;
using CommitmentsAssistant.Persistence;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CommitmentsAssistant.Tests;

public class ClassifierBehaviourTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ca-clf-" + Guid.NewGuid().ToString("N"));

    private IConfigurationStore ConfigWithModel(string model)
    {
        var store = new JsonConfigurationStore(Path.Combine(_dir, "config.json"));
        var cfg = store.Current;
        cfg.LmStudio.SelectedModel = model;
        store.Save(cfg);
        return store;
    }

    private static ClassificationRequest Request() => new()
    {
        Trigger = TestData.Message("I'll review the tracing after deployment.", sentByUser: true),
        CurrentUser = TestData.Alex
    };

    private const string ValidJson =
        "{\"actionRequired\":true,\"owner\":\"Alex\",\"classification\":\"ExplicitCommitment\"," +
        "\"title\":\"Review tracing\",\"description\":\"\",\"destination\":\"Now\",\"urgent\":false," +
        "\"dueDate\":null,\"waitingOn\":null,\"resolved\":false,\"confidence\":0.9,\"evidence\":\"x\",\"decisionSummary\":\"y\"}";

    [Fact]
    public async Task ReturnsInvalidWhenNoModelSelected()
    {
        var classifier = new LmStudioClassifier(new FakeClient("anything"), ConfigWithModel(""), NullLogger<LmStudioClassifier>.Instance);
        var r = await classifier.ClassifyAsync(Request(), CancellationToken.None);
        Assert.False(r.IsValid);
    }

    [Fact]
    public async Task ValidFirstResponseIsAccepted()
    {
        var client = new FakeClient(ValidJson);
        var classifier = new LmStudioClassifier(client, ConfigWithModel("m"), NullLogger<LmStudioClassifier>.Instance);
        var r = await classifier.ClassifyAsync(Request(), CancellationToken.None);
        Assert.True(r.IsValid);
        Assert.Equal(1, client.Calls);
    }

    [Fact]
    public async Task MalformedThenValidTriggersOneRepairRetry()
    {
        var client = new FakeClient("not json", ValidJson);
        var classifier = new LmStudioClassifier(client, ConfigWithModel("m"), NullLogger<LmStudioClassifier>.Instance);
        var r = await classifier.ClassifyAsync(Request(), CancellationToken.None);
        Assert.True(r.IsValid);
        Assert.Equal(2, client.Calls);
    }

    [Fact]
    public async Task TwoMalformedResponsesYieldInvalidResult()
    {
        var client = new FakeClient("nope", "still not json");
        var classifier = new LmStudioClassifier(client, ConfigWithModel("m"), NullLogger<LmStudioClassifier>.Instance);
        var r = await classifier.ClassifyAsync(Request(), CancellationToken.None);
        Assert.False(r.IsValid);
        Assert.Equal(2, client.Calls);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { }
    }

    private sealed class FakeClient : ILmStudioClient
    {
        private readonly Queue<string> _responses;
        public int Calls { get; private set; }

        public FakeClient(params string[] responses) => _responses = new Queue<string>(responses);

        public Task<IReadOnlyList<LmStudioModel>> GetModelsAsync(CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<LmStudioModel>>(new[] { new LmStudioModel("m", null) });

        public Task<string> CompleteAsync(string model, IReadOnlyList<ChatMessage> messages, bool requireJson, string? jsonSchema, CancellationToken ct, int? maxTokens = null)
        {
            Calls++;
            return Task.FromResult(_responses.Count > 0 ? _responses.Dequeue() : "");
        }

        public Task<ModelTestResult> TestModelAsync(string model, CancellationToken ct) =>
            Task.FromResult(new ModelTestResult(true, model, TimeSpan.Zero, true, null));
    }
}
