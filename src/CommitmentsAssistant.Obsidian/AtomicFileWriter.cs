using System.Security.Cryptography;
using System.Text;

namespace CommitmentsAssistant.Obsidian;

public sealed record AtomicWriteOutcome(bool Written, bool Conflict, string? Error);

/// <summary>
/// Atomic Markdown writes: temp file + replace, timestamped backups with bounded
/// retention, and optimistic concurrency (detects external edits since the file was read).
/// </summary>
public sealed class AtomicFileWriter
{
    private readonly string _backupDir;
    private readonly int _backupRetention;

    public AtomicFileWriter(string backupDir, int backupRetention)
    {
        _backupDir = backupDir;
        _backupRetention = Math.Max(0, backupRetention);
    }

    public static string Hash(string content)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(content));
        return Convert.ToHexString(bytes);
    }

    /// <summary>
    /// Replace the file's content atomically. If <paramref name="expectedCurrentHash"/> is
    /// supplied and the on-disk content no longer matches it, the write is refused as a
    /// conflict so concurrent external edits are never clobbered.
    /// </summary>
    public AtomicWriteOutcome Write(string path, string newContent, string? expectedCurrentHash)
    {
        try
        {
            var exists = File.Exists(path);

            if (exists && expectedCurrentHash is not null)
            {
                var currentHash = Hash(File.ReadAllText(path));
                if (!string.Equals(currentHash, expectedCurrentHash, StringComparison.Ordinal))
                    return new AtomicWriteOutcome(false, true, "External modification detected");
            }

            if (exists)
                Backup(path);

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, newContent, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));

            if (exists)
                File.Replace(tmp, path, null);
            else
                File.Move(tmp, path);

            return new AtomicWriteOutcome(true, false, null);
        }
        catch (IOException ex)
        {
            return new AtomicWriteOutcome(false, false, $"File locked or unavailable: {ex.Message}");
        }
        catch (Exception ex)
        {
            return new AtomicWriteOutcome(false, false, ex.Message);
        }
    }

    private void Backup(string path)
    {
        if (_backupRetention == 0) return;
        try
        {
            Directory.CreateDirectory(_backupDir);
            var name = Path.GetFileName(path);
            var stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff");
            File.Copy(path, Path.Combine(_backupDir, $"{name}.{stamp}.bak"), overwrite: true);
            PruneBackups(name);
        }
        catch
        {
            // Backups are best-effort and must not block a write.
        }
    }

    private void PruneBackups(string fileName)
    {
        var backups = Directory.GetFiles(_backupDir, $"{fileName}.*.bak")
            .OrderByDescending(f => f)
            .Skip(_backupRetention)
            .ToList();
        foreach (var old in backups)
        {
            try { File.Delete(old); } catch { /* ignore */ }
        }
    }
}
