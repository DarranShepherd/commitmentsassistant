using CommitmentsAssistant.Persistence;
using Microsoft.EntityFrameworkCore;

namespace CommitmentsAssistant.Tests;

/// <summary>An <see cref="IDbContextFactory{T}"/> over a unique temporary SQLite file.</summary>
internal sealed class TestDbFactory : IDbContextFactory<AssistantDbContext>, IDisposable
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), "ca-db-" + Guid.NewGuid().ToString("N") + ".db");
    private readonly DbContextOptions<AssistantDbContext> _options;

    public TestDbFactory()
    {
        _options = new DbContextOptionsBuilder<AssistantDbContext>()
            .UseSqlite($"Data Source={_file}")
            .Options;
        using var db = CreateDbContext();
        db.Database.EnsureCreated();
    }

    public AssistantDbContext CreateDbContext() => new(_options);

    public void Dispose()
    {
        try { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); } catch { }
        try { if (File.Exists(_file)) File.Delete(_file); } catch { }
    }
}
