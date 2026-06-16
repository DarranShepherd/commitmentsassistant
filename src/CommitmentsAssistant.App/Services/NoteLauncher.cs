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
        if (File.Exists(full)) OpenNote(full);
        else OpenPath(Path.GetDirectoryName(full) ?? VaultPath ?? "");
    }

    public void OpenVaultRelative(string relative)
    {
        var full = ResolveVaultRelative(relative);
        if (File.Exists(full)) OpenNote(full);
        else if (Directory.Exists(full)) OpenPath(full);
        else OpenPath(Path.GetDirectoryName(full) ?? VaultPath ?? "");
    }

    /// <summary>
    /// Open a markdown note in Obsidian via the obsidian:// URI scheme, so it lands in the vault
    /// rather than the default .md handler (e.g. VS Code). Falls back to a normal shell-open if
    /// the note is outside the vault or Obsidian is not registered for the protocol.
    /// </summary>
    public void OpenNote(string fullPath)
    {
        if (!string.IsNullOrWhiteSpace(fullPath) && File.Exists(fullPath)
            && fullPath.EndsWith(".md", StringComparison.OrdinalIgnoreCase) && IsInVault(fullPath))
        {
            var uri = "obsidian://open?path=" + Uri.EscapeDataString(Path.GetFullPath(fullPath));
            try
            {
                Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
                return;
            }
            catch { /* Obsidian not installed / protocol not registered — fall back below */ }
        }
        OpenPath(fullPath);
    }

    private bool IsInVault(string fullPath)
    {
        var vault = VaultPath;
        if (string.IsNullOrWhiteSpace(vault)) return false;
        var root = Path.GetFullPath(vault).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        return Path.GetFullPath(fullPath)
            .StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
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
            Process.Start(new ProcessStartInfo(LaunchTarget(url)) { UseShellExecute = true });
        }
        catch { }
    }

    /// <summary>
    /// A Teams meeting JOIN link opens an ended meeting's browser join screen, not its recap.
    /// Re-route such links through the Teams desktop client (msteams: protocol), which opens the
    /// finished meeting's chat and Recap tab. Other URLs are launched unchanged so an https
    /// source link still renders/clicks normally elsewhere (e.g. in Obsidian).
    /// </summary>
    internal static string LaunchTarget(Uri url)
    {
        if (url.Host.Equals("teams.microsoft.com", StringComparison.OrdinalIgnoreCase)
            && url.AbsolutePath.StartsWith("/l/meetup-join/", StringComparison.OrdinalIgnoreCase))
            return "msteams:" + url.PathAndQuery;
        return url.ToString();
    }
}
