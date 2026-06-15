using System.Windows;
using CommitmentsAssistant.App.Tray;
using CommitmentsAssistant.App.Ui;
using CommitmentsAssistant.Domain.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;

namespace CommitmentsAssistant.App;

public partial class App : Application
{
    private IHost? _host;
    private TrayController? _tray;
    private static Mutex? _singleInstanceMutex;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        // Single-instance: a tray app should not run twice.
        _singleInstanceMutex = new Mutex(initiallyOwned: true, "CommitmentsAssistant.SingleInstance", out var isNew);
        if (!isNew)
        {
            MessageBox.Show("Commitments Assistant is already running (see the system tray).",
                "Commitments Assistant", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }

        DispatcherUnhandledException += (_, args) =>
        {
            Log.Error(args.Exception, "Unhandled UI exception");
            args.Handled = true;
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
            Log.Error(args.ExceptionObject as Exception, "Unhandled domain exception");

        try
        {
            _host = AppHost.Build();
            _host.Start();

            _tray = _host.Services.GetRequiredService<TrayController>();
            _tray.Initialize();

            _host.Services.GetRequiredService<Services.NotificationActionRouter>().Start();

            ShowFirstRunIfNeeded();
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Startup failed");
            MessageBox.Show($"Commitments Assistant failed to start: {ex.Message}",
                "Commitments Assistant", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
        }
    }

    private void ShowFirstRunIfNeeded()
    {
        var config = _host!.Services.GetRequiredService<IConfigurationStore>();
        if (config.Current.SetupCompleted) return;

        var settings = _host.Services.GetRequiredService<SettingsWindow>();
        settings.Show();
        settings.Activate();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            _tray?.Dispose();
            if (_host is not null)
            {
                _host.StopAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
                _host.Dispose();
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex, "Shutdown error");
        }
        finally
        {
            Log.CloseAndFlush();
            _singleInstanceMutex?.Dispose();
        }
        base.OnExit(e);
    }
}
