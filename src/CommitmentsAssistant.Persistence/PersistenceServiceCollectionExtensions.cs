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
            _logger.LogInformation("SQLite database ready at {Path}", AppPaths.DatabaseFile);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialise database");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
