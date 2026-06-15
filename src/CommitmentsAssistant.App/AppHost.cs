using System.IO;
using CommitmentsAssistant.App.Services;
using CommitmentsAssistant.App.Tray;
using CommitmentsAssistant.App.Ui;
using CommitmentsAssistant.Persistence;
using CommitmentsAssistant.Worker;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Formatting.Compact;

namespace CommitmentsAssistant.App;

/// <summary>
/// Composition root. Builds the generic host with Serilog file logging and registers
/// every layer. Platform-specific tray/notification code lives in the App and
/// Notifications projects only; the processing layers remain platform-neutral.
/// </summary>
public static class AppHost
{
    public static IHost Build()
    {
        AppPaths.EnsureCreated();

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            // Silence framework noise (EF Core logs every SQL command at Information level)
            // so the app's own scan/ingestion/classification messages are readable.
            .MinimumLevel.Override("Microsoft", Serilog.Events.LogEventLevel.Warning)
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore", Serilog.Events.LogEventLevel.Warning)
            .MinimumLevel.Override("System.Net.Http", Serilog.Events.LogEventLevel.Warning)
            .Enrich.FromLogContext()
            .WriteTo.File(
                formatter: new CompactJsonFormatter(),
                path: Path.Combine(AppPaths.LogsDirectory, "assistant-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 14,
                shared: true)
            .CreateLogger();

        var builder = Host.CreateApplicationBuilder();

        builder.Logging.ClearProviders();
        builder.Logging.AddSerilog(Log.Logger, dispose: true);

        var services = builder.Services;

        // Layers.
        services.AddPersistence();
        services.AddWorker();
        // Later slices register: AddGraph(), AddClassification(), AddObsidian(), AddNotifications().
        SliceRegistration.RegisterOptionalServices(services);

        // App-side (UI) services.
        services.AddSingleton<TrayIconFactory>();
        services.AddSingleton<StartupManager>();
        services.AddSingleton<NoteLauncher>();
        services.AddSingleton<TrayController>();
        services.AddSingleton<UiThread>();
        services.AddSingleton<NotificationActionRouter>();

        // Windows (transient – created on demand).
        services.AddTransient<SettingsWindow>();
        services.AddTransient<ActivityWindow>();
        services.AddTransient<ModelSelectionWindow>();

        return builder.Build();
    }
}
