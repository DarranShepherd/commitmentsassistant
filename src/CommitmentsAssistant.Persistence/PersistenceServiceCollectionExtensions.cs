using CommitmentsAssistant.Domain.Abstractions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace CommitmentsAssistant.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    public static IServiceCollection AddPersistence(this IServiceCollection services)
    {
        AppPaths.EnsureCreated();

        services.AddDbContextFactory<AssistantDbContext>(options =>
            options.UseSqlite(AppPaths.DatabaseConnectionString));

        services.AddSingleton<IConfigurationStore, JsonConfigurationStore>();
        services.AddSingleton<IActivityLog, ActivityLog>();
        services.AddSingleton<ISyncCursorStore, SyncCursorStore>();
        services.AddHostedService<DatabaseInitializer>();
        return services;
    }
}

/// <summary>Creates the SQLite schema on startup (EnsureCreated for a single-user app).</summary>
public sealed class DatabaseInitializer : IHostedService
{
    private readonly IDbContextFactory<AssistantDbContext> _factory;
    private readonly ILogger<DatabaseInitializer> _logger;

    public DatabaseInitializer(IDbContextFactory<AssistantDbContext> factory, ILogger<DatabaseInitializer> logger)
    {
        _factory = factory;
        _logger = logger;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var db = await _factory.CreateDbContextAsync(cancellationToken);
            await db.Database.EnsureCreatedAsync(cancellationToken);
            await EnsureColumnsAsync(db, cancellationToken);
            _logger.LogInformation("SQLite database ready at {Path}", AppPaths.DatabaseFile);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialise database");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    /// <summary>
    /// EnsureCreated builds the schema for brand-new databases but never alters an existing one.
    /// For a single-user app without EF migrations, additively patch in columns introduced after
    /// a database was first created. Each add is guarded so it is a no-op once present.
    /// </summary>
    private async Task EnsureColumnsAsync(AssistantDbContext db, CancellationToken ct)
    {
        await AddColumnIfMissingAsync(db, "Candidates", "PreviewSummary", "TEXT NULL", ct);
        await AddColumnIfMissingAsync(db, "Candidates", "Owner", "TEXT NULL", ct);
        await AddColumnIfMissingAsync(db, "Candidates", "Priority", "INTEGER NULL", ct);
        await AddColumnIfMissingAsync(db, "Candidates", "PriorityOverridden", "INTEGER NOT NULL DEFAULT 0", ct);
    }

    private async Task AddColumnIfMissingAsync(
        AssistantDbContext db, string table, string column, string definition, CancellationToken ct)
    {
        if (await ColumnExistsAsync(db, table, column, ct)) return;
        await db.Database.ExecuteSqlRawAsync(
            $"ALTER TABLE \"{table}\" ADD COLUMN \"{column}\" {definition};", ct);
        _logger.LogInformation("Added column {Table}.{Column} to existing database", table, column);
    }

    private static async Task<bool> ColumnExistsAsync(
        AssistantDbContext db, string table, string column, CancellationToken ct)
    {
        var conn = db.Database.GetDbConnection();
        var wasClosed = conn.State != System.Data.ConnectionState.Open;
        if (wasClosed) await conn.OpenAsync(ct);
        try
        {
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = $"PRAGMA table_info(\"{table}\");";
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                // PRAGMA table_info columns: 0=cid, 1=name, 2=type, ...
                if (string.Equals(reader.GetString(1), column, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
        finally
        {
            if (wasClosed) await conn.CloseAsync();
        }
    }
}
