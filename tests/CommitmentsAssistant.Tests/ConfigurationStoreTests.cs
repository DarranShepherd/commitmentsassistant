using CommitmentsAssistant.Domain.Configuration;
using CommitmentsAssistant.Persistence;
using Xunit;

namespace CommitmentsAssistant.Tests;

public class ConfigurationStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ca-tests-" + Guid.NewGuid().ToString("N"));

    private string ConfigPath => Path.Combine(_dir, "config.json");

    [Fact]
    public void SelectedModelPersistsAcrossReload()
    {
        var store = new JsonConfigurationStore(ConfigPath);
        var cfg = store.Current;
        cfg.LmStudio.SelectedModel = "qwen2.5-coder-7b";
        cfg.Graph.ClientId = "client-123";
        store.Save(cfg);

        var reloaded = new JsonConfigurationStore(ConfigPath);
        Assert.Equal("qwen2.5-coder-7b", reloaded.Current.LmStudio.SelectedModel);
        Assert.Equal("client-123", reloaded.Current.Graph.ClientId);
    }

    [Fact]
    public void DefaultsAreProvidedWhenFileMissing()
    {
        var store = new JsonConfigurationStore(ConfigPath);
        Assert.Equal(30, store.Current.Graph.PollIntervalMinutes);
        Assert.Equal("http://localhost:1234/v1", store.Current.LmStudio.BaseUrl);
        Assert.False(store.Current.SetupCompleted);
    }

    [Fact]
    public void CorruptConfigFallsBackToDefaults()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(ConfigPath, "{ this is not valid json ");
        var store = new JsonConfigurationStore(ConfigPath);
        Assert.NotNull(store.Current);
        Assert.Equal(30, store.Current.Graph.PollIntervalMinutes);
    }

    [Fact]
    public void SaveRaisesChangedEvent()
    {
        var store = new JsonConfigurationStore(ConfigPath);
        var raised = false;
        store.Changed += (_, _) => raised = true;
        store.Save(store.Current);
        Assert.True(raised);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { }
    }
}
