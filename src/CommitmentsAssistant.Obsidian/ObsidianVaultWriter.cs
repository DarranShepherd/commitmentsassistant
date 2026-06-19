using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Domain.Models;
using Microsoft.Extensions.Logging;

namespace CommitmentsAssistant.Obsidian;

/// <summary>
/// Writes app suggestions into managed Markdown regions only, using atomic writes with
/// backups and optimistic concurrency. Content outside the markers is preserved verbatim.
/// </summary>
public sealed class ObsidianVaultWriter : IObsidianVaultWriter
{
    private readonly IConfigurationStore _config;
    private readonly ILogger<ObsidianVaultWriter> _logger;
    private readonly AtomicFileWriter _writer;

    public ObsidianVaultWriter(IConfigurationStore config, ILogger<ObsidianVaultWriter> logger)
    {
        _config = config;
        _logger = logger;
        var backupDir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CommitmentsAssistant", "backups");
        _writer = new AtomicFileWriter(backupDir, config.Current.Obsidian.BackupRetentionCount);
    }

    public Task<WriteResult> WriteInboxAsync(IReadOnlyList<ManagedItem> items, CancellationToken cancellationToken)
    {
        var path = ObsidianVaultReader.Resolve(_config.Current.Obsidian.VaultPath, _config.Current.Obsidian.InboxNotePath);
        var region = ItemRenderer.RenderInboxRegion(items);
        // No H1 title: Obsidian shows the filename as the note title, so an added heading
        // would duplicate it. The managed region (## sections) is the whole content.
        return Task.FromResult(WriteRegion(path, region, ensureTitle: null));
    }

    public Task<WriteResult> WriteFunnelRegionAsync(Destination destination, IReadOnlyList<ManagedItem> items, CancellationToken cancellationToken)
    {
        // Daily is date-stamped, so it always targets the current day's note.
        if (destination == Destination.Daily)
            return WriteDailyRegionAsync(DateOnly.FromDateTime(DateTime.Today), items, cancellationToken);

        var o = _config.Current.Obsidian;
        var relative = destination switch
        {
            Destination.Now => o.NowNotePath,
            Destination.Soon => o.NextUpNotePath,
            _ => o.InboxNotePath
        };
        var path = ObsidianVaultReader.Resolve(o.VaultPath, relative);
        return Task.FromResult(WriteFunnelPath(path, items));
    }

    public Task<WriteResult> WriteDailyRegionAsync(DateOnly date, IReadOnlyList<ManagedItem> items, CancellationToken cancellationToken)
    {
        var o = _config.Current.Obsidian;
        var path = ObsidianVaultReader.Resolve(o.VaultPath, DailyNoteRelative(date));
        return Task.FromResult(WriteFunnelPath(path, items));
    }

    private WriteResult WriteFunnelPath(string path, IReadOnlyList<ManagedItem> items)
    {
        // When there are no items, only clear a region that already exists — never add an
        // empty managed region to a note the app has never written to.
        if (items.Count == 0)
        {
            if (!File.Exists(path)) return WriteResult.Ok;
            try
            {
                if (!File.ReadAllText(path).Contains(Markers.RegionStart))
                    return WriteResult.Ok;
            }
            catch (Exception ex)
            {
                return WriteResult.Fail(ex.Message);
            }
        }

        var body = string.Join("\n", items
            .OrderByDescending(i => i.Confidence)
            .Select(ItemRenderer.RenderItem));
        var region = string.IsNullOrWhiteSpace(body) ? "_(no items)_" : body;
        return WriteRegion(path, region, ensureTitle: null);
    }

    public async Task<string> EnsureDailyNoteAsync(DateOnly date, CancellationToken cancellationToken)
    {
        var o = _config.Current.Obsidian;
        var path = ObsidianVaultReader.Resolve(o.VaultPath, DailyNoteRelative(date));
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, $"# {date:yyyy-MM-dd}\n\n", cancellationToken);
        }
        return path;
    }

    private string DailyNoteRelative(DateOnly date)
    {
        var o = _config.Current.Obsidian;
        var fileName = DailyNotes.FileName(date, o.DailyNoteFormat);
        return $"{o.DailyNotesFolder}/{fileName}";
    }

    private WriteResult WriteRegion(string path, string regionBody, string? ensureTitle)
    {
        if (string.IsNullOrWhiteSpace(_config.Current.Obsidian.VaultPath))
            return WriteResult.Fail("Obsidian vault path not configured");

        try
        {
            string current;
            string? expectedHash = null;
            if (File.Exists(path))
            {
                current = File.ReadAllText(path);
                expectedHash = AtomicFileWriter.Hash(current);
            }
            else
            {
                current = ensureTitle is not null ? ensureTitle + "\n\n" : string.Empty;
            }

            if (ensureTitle is not null && !current.Contains(ensureTitle, StringComparison.Ordinal))
                current = ensureTitle + "\n\n" + current;

            var updated = ManagedRegionEditor.ReplaceRegion(current, regionBody);
            if (updated.Replace("\r\n", "\n") == current.Replace("\r\n", "\n"))
            {
                _logger.LogDebug("No managed-region change for {File}", Path.GetFileName(path));
                return WriteResult.Ok;
            }

            var outcome = _writer.Write(path, updated, expectedHash);
            if (outcome.Conflict)
            {
                _logger.LogWarning("Concurrent edit detected on {File}; skipping write", Path.GetFileName(path));
                return WriteResult.Conflict;
            }
            if (!outcome.Written)
                return WriteResult.Fail(outcome.Error ?? "write failed");

            _logger.LogInformation("Updated managed region in {File}", Path.GetFileName(path));
            return WriteResult.Ok;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed writing {File}", Path.GetFileName(path));
            return WriteResult.Fail(ex.Message);
        }
    }
}
