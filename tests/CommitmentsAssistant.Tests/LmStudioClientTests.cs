using CommitmentsAssistant.Classification;
using CommitmentsAssistant.Persistence;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace CommitmentsAssistant.Tests;

public class LmStudioClientTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ca-lm-" + Guid.NewGuid().ToString("N"));
    private readonly ServiceProvider _sp;

    public LmStudioClientTests()
    {
        var services = new ServiceCollection();
        services.AddHttpClient();
        _sp = services.BuildServiceProvider();
    }

    private LmStudioClient Client(string baseUrl, bool allowNonLoopback = false)
    {
        var store = new JsonConfigurationStore(Path.Combine(_dir, "config.json"));
        var cfg = store.Current;
        cfg.LmStudio.BaseUrl = baseUrl;
        cfg.LmStudio.TimeoutSeconds = 5;
        cfg.LmStudio.AllowNonLoopbackEndpoint = allowNonLoopback;
        store.Save(cfg);
        return new LmStudioClient(
            _sp.GetRequiredService<IHttpClientFactory>(), store, NullLogger<LmStudioClient>.Instance);
    }

    [Fact]
    public async Task MissingServerReturnsEmptyModelsWithoutThrowing()
    {
        // Port 9 (discard) on loopback is effectively closed for HTTP.
        var client = Client("http://127.0.0.1:9/v1");
        var models = await client.GetModelsAsync(CancellationToken.None);
        Assert.Empty(models);
    }

    [Fact]
    public async Task TestModelOnMissingServerReportsFailure()
    {
        var client = Client("http://127.0.0.1:9/v1");
        var result = await client.TestModelAsync("some-model", CancellationToken.None);
        Assert.False(result.Success);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public async Task NonLoopbackEndpointIsRefusedByDefault()
    {
        var client = Client("http://203.0.113.10:1234/v1", allowNonLoopback: false);
        var models = await client.GetModelsAsync(CancellationToken.None);
        Assert.Empty(models); // refused -> empty, never contacted
    }

    public void Dispose()
    {
        _sp.Dispose();
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { }
    }
}
