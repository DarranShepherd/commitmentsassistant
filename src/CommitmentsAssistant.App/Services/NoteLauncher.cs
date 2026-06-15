using System.Diagnostics;
using System.IO;
using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Obsidian;

namespace CommitmentsAssistant.App.Services;

/// <summary>Opens Obsidian notes, folders, and source URLs with the default handler.</summary>
public sealed class NoteLauncher
{
    private readonly IConfigurationStore _config;

    public NoteLauncher(IConfigurationStore config) => _config = config;

    public string? VaultPath => _config.Current.Obsidian.VaultPath;

    public string ResolveVaultRelative(string relative)
    {
        var vault = VaultPath ?? "";
        return Path.GetFullPath(Path.Combine(vault, relative.Replace('/', Path.DirectorySeparatorChar)));
    }

    public void OpenInbox() => OpenVaultRelative(_config.Current.Obsidian.InboxNotePath);

    public void OpenTodayDailyNote()
    {
        var o = _config.Current.Obsidian;
        var fileName = DailyNotes.FileName(DateOnly.FromDateTime(DateTime.Now), o.DailyNoteFormat);
        var rel = $"{o.DailyNotesFolder}/{fileName}";
        var full = ResolveVaultRelative(rel);
        if (File.Exists(full)) OpenPath(full);
        else OpenPath(Path.GetDirectoryName(full) ?? VaultPath ?? "");
    }

    public void OpenVaultRelative(string relative)
    {
        var full = ResolveVaultRelative(relative);
        if (File.Exists(full)) OpenPath(full);
        else if (Directory.Exists(full)) OpenPath(full);
        else OpenPath(Path.GetDirectoryName(full) ?? VaultPath ?? "");
    }

    public void OpenPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch { /* best-effort: a missing default handler must not crash the tray */ }
    }

    public void OpenUrl(Uri url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url.ToString()) { UseShellExecute = true });
        }
        catch { }
    }
}
