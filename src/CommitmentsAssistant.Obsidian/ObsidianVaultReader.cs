using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Domain.Models;
using Microsoft.Extensions.Logging;

namespace CommitmentsAssistant.Obsidian;

/// <summary>Indexes Markdown tasks from the configured vault files and folders.</summary>
public sealed class ObsidianVaultReader : IObsidianVaultReader
{
    private readonly IConfigurationStore _config;
    private readonly ILogger<ObsidianVaultReader> _logger;

    public ObsidianVaultReader(IConfigurationStore config, ILogger<ObsidianVaultReader> logger)
    {
        _config = config;
        _logger = logger;
    }

    public bool IsAvailable
    {
        get
        {
            var path = _config.Current.Obsidian.VaultPath;
            return !string.IsNullOrWhiteSpace(path) && Directory.Exists(path);
        }
    }

    public async Task<IReadOnlyList<ObsidianTask>> IndexTasksAsync(CancellationToken cancellationToken)
    {
        var o = _config.Current.Obsidian;
        if (!IsAvailable)
        {
            _logger.LogWarning("Obsidian vault not available at {Path}", o.VaultPath);
            return Array.Empty<ObsidianTask>();
        }

        var entries = o.FilesToIndex
            .Concat(new[] { o.InboxNotePath, o.NowNotePath, o.NextUpNotePath })
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var files = new List<string>();
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var full = Resolve(o.VaultPath, entry);
            if (Directory.Exists(full))
            {
                var isDailyFolder = entry.Replace('\\', '/')
                    .Equals(o.DailyNotesFolder.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);
                foreach (var f in Directory.EnumerateFiles(full, "*.md", SearchOption.AllDirectories))
                {
                    if (isDailyFolder && !IsRecentDailyNote(f, o.DailyNoteIndexDays)) continue;
                    files.Add(f);
                }
            }
            else if (File.Exists(full))
            {
                files.Add(full);
            }
        }

        var tasks = new List<ObsidianTask>();
        foreach (var file in files.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var content = await File.ReadAllTextAsync(file, cancellationToken);
                tasks.AddRange(MarkdownTaskParser.Parse(file, content));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to index {File}", Path.GetFileName(file));
            }
        }

        _logger.LogInformation("Indexed {TaskCount} tasks from {FileCount} files", tasks.Count, files.Count);
        return tasks;
    }

    private static bool IsRecentDailyNote(string path, int days)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        // Daily notes typically begin with an ISO date.
        if (name.Length >= 10 && DateOnly.TryParse(name[..10], out var date))
            return date >= DateOnly.FromDateTime(DateTime.Today.AddDays(-days));
        return true; // unknown format: include it
    }

    internal static string Resolve(string vault, string relative) =>
        Path.GetFullPath(Path.Combine(vault, relative.Replace('/', Path.DirectorySeparatorChar)));
}
