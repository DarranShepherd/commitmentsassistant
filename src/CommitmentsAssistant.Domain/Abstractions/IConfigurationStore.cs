using CommitmentsAssistant.Domain.Configuration;

namespace CommitmentsAssistant.Domain.Abstractions;

/// <summary>
/// Loads and persists <see cref="AppConfiguration"/> as JSON under
/// %LOCALAPPDATA%\CommitmentsAssistant\config.json. Never stores secrets.
/// </summary>
public interface IConfigurationStore
{
    AppConfiguration Current { get; }

    /// <summary>Raised after configuration is reloaded or saved.</summary>
    event EventHandler? Changed;

    AppConfiguration Load();
    void Save(AppConfiguration configuration);

    /// <summary>Absolute path to the config file (for diagnostics).</summary>
    string ConfigFilePath { get; }
}
