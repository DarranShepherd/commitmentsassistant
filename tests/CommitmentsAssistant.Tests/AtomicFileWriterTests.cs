using CommitmentsAssistant.Obsidian;
using Xunit;

namespace CommitmentsAssistant.Tests;

public class AtomicFileWriterTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ca-atomic-" + Guid.NewGuid().ToString("N"));

    private string File(string name) => Path.Combine(_dir, name);

    public AtomicFileWriterTests() => Directory.CreateDirectory(_dir);

    [Fact]
    public void WritesNewFile()
    {
        var w = new AtomicFileWriter(Path.Combine(_dir, "backups"), 5);
        var outcome = w.Write(File("a.md"), "hello", expectedCurrentHash: null);
        Assert.True(outcome.Written);
        Assert.Equal("hello", System.IO.File.ReadAllText(File("a.md")));
    }

    [Fact]
    public void OverwritesAndCreatesBackup()
    {
        var path = File("b.md");
        System.IO.File.WriteAllText(path, "v1");
        var backupDir = Path.Combine(_dir, "backups");
        var w = new AtomicFileWriter(backupDir, 5);

        var hash = AtomicFileWriter.Hash("v1");
        var outcome = w.Write(path, "v2", hash);

        Assert.True(outcome.Written);
        Assert.Equal("v2", System.IO.File.ReadAllText(path));
        Assert.True(Directory.GetFiles(backupDir, "b.md.*.bak").Length >= 1);
    }

    [Fact]
    public void DetectsExternalModification()
    {
        var path = File("c.md");
        System.IO.File.WriteAllText(path, "original");
        var w = new AtomicFileWriter(Path.Combine(_dir, "backups"), 5);

        // Simulate having read an older version.
        var staleHash = AtomicFileWriter.Hash("something else");
        var outcome = w.Write(path, "new content", staleHash);

        Assert.False(outcome.Written);
        Assert.True(outcome.Conflict);
        Assert.Equal("original", System.IO.File.ReadAllText(path));
    }

    [Fact]
    public void BackupRetentionIsBounded()
    {
        var path = File("d.md");
        var backupDir = Path.Combine(_dir, "backups");
        var w = new AtomicFileWriter(backupDir, 3);
        System.IO.File.WriteAllText(path, "v0");

        for (var i = 1; i <= 6; i++)
        {
            var hash = AtomicFileWriter.Hash(System.IO.File.ReadAllText(path));
            w.Write(path, $"v{i}", hash);
            Thread.Sleep(5); // ensure distinct timestamps
        }

        Assert.True(Directory.GetFiles(backupDir, "d.md.*.bak").Length <= 3);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { }
    }
}
