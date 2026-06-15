using System.Windows;
using CommitmentsAssistant.App.Services;
using CommitmentsAssistant.App.Ui;
using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Abstractions;
using Microsoft.Extensions.DependencyInjection;
using WinForms = System.Windows.Forms;

namespace CommitmentsAssistant.App.Tray;

/// <summary>
/// Owns the system-tray icon and context menu and routes commands to the rest of the
/// application. This is the only place the tray UI lives; all processing is behind
/// <see cref="IScanCoordinator"/> and the domain abstractions.
/// </summary>
public sealed class TrayController : IDisposable
{
    private readonly IServiceProvider _services;
    private readonly IScanCoordinator _coordinator;
    private readonly IConfigurationStore _config;
    private readonly NoteLauncher _notes;
    private readonly StartupManager _startup;
    private readonly TrayIconFactory _icons;
    private readonly UiThread _ui;

    private WinForms.NotifyIcon? _notifyIcon;
    private WinForms.ToolStripMenuItem? _statusItem;
    private WinForms.ToolStripMenuItem? _pauseItem;
    private WinForms.ToolStripMenuItem? _startupItem;

    public TrayController(
        IServiceProvider services,
        IScanCoordinator coordinator,
        IConfigurationStore config,
        NoteLauncher notes,
        StartupManager startup,
        TrayIconFactory icons,
        UiThread ui)
    {
        _services = services;
        _coordinator = coordinator;
        _config = config;
        _notes = notes;
        _startup = startup;
        _icons = icons;
        _ui = ui;
    }

    public void Initialize()
    {
        var menu = new WinForms.ContextMenuStrip();

        _statusItem = new WinForms.ToolStripMenuItem("Status: starting…") { Enabled = false };
        menu.Items.Add(_statusItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());

        menu.Items.Add(Item("Run scan now", async () => await RunScanAsync()));
        _pauseItem = Item("Pause scanning", TogglePause);
        menu.Items.Add(_pauseItem);
        menu.Items.Add(new WinForms.ToolStripSeparator());

        menu.Items.Add(Item("Open AI Commitments Inbox", () => _notes.OpenInbox()));
        menu.Items.Add(Item("Open today's daily note", () => _notes.OpenTodayDailyNote()));
        menu.Items.Add(new WinForms.ToolStripSeparator());

        menu.Items.Add(Item("Settings…", OpenSettings));
        menu.Items.Add(Item("Select LM Studio model…", OpenModelSelection));
        menu.Items.Add(Item("Reauthenticate Microsoft 365…", async () => await ReauthenticateAsync()));
        menu.Items.Add(Item("View recent activity…", OpenActivity));
        menu.Items.Add(new WinForms.ToolStripSeparator());

        _startupItem = new WinForms.ToolStripMenuItem("Start at login")
        {
            CheckOnClick = true,
            Checked = _startup.IsEnabled
        };
        _startupItem.CheckedChanged += (_, _) => _startup.SetEnabled(_startupItem.Checked);
        menu.Items.Add(_startupItem);

        menu.Items.Add(Item("Exit", ExitApp));

        _notifyIcon = new WinForms.NotifyIcon
        {
            Icon = _icons.Get(_coordinator.Status),
            Visible = true,
            Text = "Commitments Assistant",
            ContextMenuStrip = menu
        };
        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == WinForms.MouseButtons.Left) ShowMenu();
        };
        _notifyIcon.DoubleClick += (_, _) => OpenActivity();

        _coordinator.StatusChanged += OnStatusChanged;
        UpdateStatusUi(_coordinator.Status, _coordinator.StatusDetail);
    }

    private WinForms.ToolStripMenuItem Item(string text, Action onClick)
    {
        var item = new WinForms.ToolStripMenuItem(text);
        item.Click += (_, _) => onClick();
        return item;
    }

    private WinForms.ToolStripMenuItem Item(string text, Func<Task> onClick)
    {
        var item = new WinForms.ToolStripMenuItem(text);
        item.Click += async (_, _) => await onClick();
        return item;
    }

    private void ShowMenu()
    {
        // Reflection-free way to pop the context menu for left-click.
        _notifyIcon?.ContextMenuStrip?.Show(WinForms.Control.MousePosition);
    }

    private async Task RunScanAsync()
    {
        try { await _coordinator.RunScanNowAsync(); }
        catch { /* surfaced via status */ }
    }

    private void TogglePause()
    {
        if (_coordinator.IsPaused) _coordinator.Resume();
        else _coordinator.Pause();
        UpdatePauseLabel();
    }

    private void UpdatePauseLabel()
    {
        if (_pauseItem is not null)
            _pauseItem.Text = _coordinator.IsPaused ? "Resume scanning" : "Pause scanning";
    }

    private void OnStatusChanged(object? sender, TrayStatusChangedEventArgs e)
        => _ui.Post(() => UpdateStatusUi(e.Status, e.Detail));

    private void UpdateStatusUi(TrayStatus status, string? detail)
    {
        if (_notifyIcon is null) return;
        _notifyIcon.Icon = _icons.Get(status);
        var text = $"Commitments Assistant — {status}";
        if (!string.IsNullOrWhiteSpace(detail)) text += $"\n{detail}";
        _notifyIcon.Text = Truncate(text, 127);
        if (_statusItem is not null)
            _statusItem.Text = $"Status: {status}{(string.IsNullOrWhiteSpace(detail) ? "" : $" — {detail}")}";
        UpdatePauseLabel();
    }

    private void OpenSettings() => ShowSingleton<SettingsWindow>();
    private void OpenActivity() => ShowSingleton<ActivityWindow>();

    private void OpenModelSelection() => ShowSingleton<ModelSelectionWindow>();

    private async Task ReauthenticateAsync()
    {
        var auth = _services.GetService<IGraphAuthenticator>();
        if (auth is null)
        {
            MessageBox.Show("Microsoft 365 sign-in becomes available once Graph is configured in Settings.",
                "Commitments Assistant", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        try { await auth.SignInInteractiveAsync(CancellationToken.None); }
        catch (Exception ex)
        {
            MessageBox.Show($"Sign-in failed: {ex.Message}", "Commitments Assistant",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private readonly Dictionary<Type, Window> _openWindows = new();

    private void ShowSingleton<TWindow>() where TWindow : Window
    {
        _ui.Send(() =>
        {
            if (_openWindows.TryGetValue(typeof(TWindow), out var existing) && existing.IsLoaded)
            {
                existing.Activate();
                return;
            }
            var window = _services.GetRequiredService<TWindow>();
            window.Closed += (_, _) => _openWindows.Remove(typeof(TWindow));
            _openWindows[typeof(TWindow)] = window;
            window.Show();
            window.Activate();
        });
    }

    private void ExitApp()
    {
        _ui.Send(() =>
        {
            Dispose();
            Application.Current.Shutdown();
        });
    }

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    public void Dispose()
    {
        _coordinator.StatusChanged -= OnStatusChanged;
        if (_notifyIcon is not null)
        {
            _notifyIcon.Visible = false;
            _notifyIcon.Dispose();
            _notifyIcon = null;
        }
        _icons.Dispose();
    }
}
