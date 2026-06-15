using System.Text.Json;
using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Domain.Configuration;

namespace CommitmentsAssistant.Persistence;

/// <summary>
/// File-backed <see cref="IConfigurationStore"/>. Writes are atomic (temp file + replace)
/// and never contain secrets or token material.
/// </summary>
public sealed class JsonConfigurationStore : IConfigurationStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _gate = new();
    private readonly string _path;
    private AppConfiguration _current;

    public JsonConfigurationStore() : this(AppPaths.ConfigFile)
    {
    }

    public JsonConfigurationStore(string configFilePath)
    {
        _path = configFilePath;
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        _current = Load();
    }

    public AppConfiguration Current
    {
        get { lock (_gate) return _current; }
    }

    public string ConfigFilePath => _path;

    public event EventHandler? Changed;

    public AppConfiguration Load()
    {
        lock (_gate)
        {
            try
            {
                if (File.Exists(_path))
                {
                    var json = File.ReadAllText(_path);
                    var cfg = JsonSerializer.Deserialize<AppConfiguration>(json, Options);
                    if (cfg is not null)
                    {
                        _current = cfg;
                        return cfg;
                    }
                }
            }
            catch
            {
                // Corrupt config: fall back to defaults rather than crash.
            }

            _current = new AppConfiguration();
            return _current;
        }
    }

    public void Save(AppConfiguration configuration)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var json = JsonSerializer.Serialize(configuration, Options);
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, json);
            if (File.Exists(_path))
                File.Replace(tmp, _path, null);
            else
                File.Move(tmp, _path);
            _current = configuration;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }
}
