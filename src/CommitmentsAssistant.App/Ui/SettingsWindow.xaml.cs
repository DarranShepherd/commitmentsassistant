using System.Text;
using System.Text.Json;
using System.Windows;
using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Domain.Configuration;
using Microsoft.Extensions.DependencyInjection;
using WinForms = System.Windows.Forms;

namespace CommitmentsAssistant.App.Ui;

public partial class SettingsWindow : Window
{
    private readonly IServiceProvider _services;
    private readonly IConfigurationStore _store;
    private AppConfiguration _working;

    public SettingsWindow(IServiceProvider services, IConfigurationStore store)
    {
        _services = services;
        _store = store;
        _working = Clone(store.Current);
        InitializeComponent();
        DataContext = _working;
        LoadLists();
        _ = RefreshModelsAsync(silent: true);
        UpdateAuthStatus();
    }

    private static AppConfiguration Clone(AppConfiguration cfg) =>
        JsonSerializer.Deserialize<AppConfiguration>(JsonSerializer.Serialize(cfg))!;

    private void LoadLists()
    {
        IndexBox.Text = string.Join(Environment.NewLine, _working.Obsidian.FilesToIndex);
        PriorityBox.Text = string.Join(Environment.NewLine, _working.StaleRequests.PriorityContacts);
        ChannelsBox.Text = string.Join(Environment.NewLine,
            _working.Graph.IncludedTeamsChannels.Select(c => $"{c.TeamId}|{c.ChannelId}|{c.DisplayName}"));
        if (!string.IsNullOrWhiteSpace(_working.LmStudio.SelectedModel))
        {
            ModelCombo.Items.Add(_working.LmStudio.SelectedModel);
            ModelCombo.SelectedItem = _working.LmStudio.SelectedModel;
        }
    }

    private void ApplyLists()
    {
        _working.Obsidian.FilesToIndex = SplitLines(IndexBox.Text);
        _working.StaleRequests.PriorityContacts = SplitLines(PriorityBox.Text);
        _working.Graph.IncludedTeamsChannels = SplitLines(ChannelsBox.Text)
            .Select(line => line.Split('|'))
            .Where(p => p.Length >= 2)
            .Select(p => new TeamsChannelRef
            {
                TeamId = p[0].Trim(),
                ChannelId = p[1].Trim(),
                DisplayName = p.Length >= 3 ? p[2].Trim() : ""
            })
            .ToList();
        if (ModelCombo.SelectedItem is string model)
            _working.LmStudio.SelectedModel = model;
    }

    private static List<string> SplitLines(string text) =>
        text.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(l => l.Trim()).Where(l => l.Length > 0).ToList();

    private void OnSave(object sender, RoutedEventArgs e)
    {
        ApplyLists();

        if (!ValidateLmEndpoint(out var error))
        {
            StatusText.Text = error;
            return;
        }

        // Mark setup complete when the essential fields are present.
        _working.SetupCompleted =
            !string.IsNullOrWhiteSpace(_working.Graph.ClientId) &&
            !string.IsNullOrWhiteSpace(_working.Obsidian.VaultPath);

        _store.Save(_working);
        _working = Clone(_store.Current);
        DataContext = _working;
        LoadLists();
        StatusText.Text = $"Saved {DateTime.Now:HH:mm:ss}";
    }

    private bool ValidateLmEndpoint(out string error)
    {
        error = "";
        var url = _working.LmStudio.BaseUrl;
        if (string.IsNullOrWhiteSpace(url)) return true;
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
        {
            error = "LM Studio Base URL is not a valid URL.";
            return false;
        }
        var isLoopback = uri.IsLoopback ||
            uri.Host is "localhost" or "127.0.0.1" or "::1";
        if (!isLoopback && !_working.LmStudio.AllowNonLoopbackEndpoint)
        {
            error = "Non-loopback LM Studio endpoints require the explicit opt-in checkbox.";
            return false;
        }
        return true;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    private void OnBrowseVault(object sender, RoutedEventArgs e)
    {
        using var dialog = new WinForms.FolderBrowserDialog { Description = "Select your Obsidian vault folder" };
        if (!string.IsNullOrWhiteSpace(_working.Obsidian.VaultPath))
            dialog.SelectedPath = _working.Obsidian.VaultPath;
        if (dialog.ShowDialog() == WinForms.DialogResult.OK)
        {
            _working.Obsidian.VaultPath = dialog.SelectedPath;
            DataContext = null;
            DataContext = _working;
            LoadLists();
        }
    }

    private async void OnSignIn(object sender, RoutedEventArgs e)
    {
        var auth = _services.GetService<IGraphAuthenticator>();
        if (auth is null)
        {
            AuthStatusText.Text = "Graph integration not yet available in this build.";
            return;
        }
        AuthStatusText.Text = "Signing in…";
        try
        {
            var status = await auth.SignInInteractiveAsync(CancellationToken.None);
            UpdateAuthStatus(status);
        }
        catch (Exception ex)
        {
            AuthStatusText.Text = $"Sign-in failed: {ex.Message}";
        }
    }

    private async void OnDiscoverChannels(object sender, RoutedEventArgs e)
    {
        var ingestion = _services.GetService<IGraphIngestionService>();
        if (ingestion is null) { ChannelsStatus.Text = "Sign in to Microsoft 365 first."; return; }

        ChannelsStatus.Text = "Discovering teams and channels…";
        try
        {
            var existing = SplitLines(ChannelsBox.Text).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var teams = await ingestion.ListJoinedTeamsAsync(CancellationToken.None);
            var added = 0;
            foreach (var (teamId, teamName) in teams)
            {
                var channels = await ingestion.ListChannelsAsync(teamId, CancellationToken.None);
                foreach (var c in channels)
                {
                    var line = $"{c.TeamId}|{c.ChannelId}|{teamName} / {c.DisplayName}";
                    if (existing.Add(line)) added++;
                }
            }
            ChannelsBox.Text = string.Join(Environment.NewLine, existing);
            ChannelsStatus.Text = $"Found {teams.Count} team(s); added {added} channel line(s). Remove any you don't want monitored.";
        }
        catch (Exception ex)
        {
            ChannelsStatus.Text = $"Discovery failed: {ex.Message}";
        }
    }

    private void UpdateAuthStatus(AuthStatus? status = null)
    {
        var auth = _services.GetService<IGraphAuthenticator>();
        status ??= auth?.Status;
        AuthStatusText.Text = status is null
            ? "Not configured"
            : status.State switch
            {
                AuthState.SignedIn => $"Signed in as {status.User?.DisplayName}",
                AuthState.InteractionRequired => "Sign-in required",
                AuthState.Error => $"Error: {status.Error}",
                _ => "Signed out"
            };
    }

    private async void OnRefreshModels(object sender, RoutedEventArgs e) => await RefreshModelsAsync(silent: false);

    private async Task RefreshModelsAsync(bool silent)
    {
        var client = _services.GetService<ILmStudioClient>();
        if (client is null)
        {
            if (!silent) ModelStatusText.Text = "LM Studio client not yet available in this build.";
            return;
        }
        ApplyLists();
        ModelStatusText.Text = "Querying models…";
        try
        {
            var models = await client.GetModelsAsync(CancellationToken.None);
            var selected = _working.LmStudio.SelectedModel;
            ModelCombo.Items.Clear();
            foreach (var m in models) ModelCombo.Items.Add(m.Id);
            if (!string.IsNullOrWhiteSpace(selected) && models.Any(m => m.Id == selected))
                ModelCombo.SelectedItem = selected;
            else
                ModelCombo.SelectedItem = null; // do not silently pick another model
            ModelStatusText.Text = models.Count == 0
                ? "No models returned (is LM Studio running with a model loaded?)."
                : $"{models.Count} model(s) available.";
        }
        catch (Exception ex)
        {
            ModelStatusText.Text = $"Could not reach LM Studio: {ex.Message}";
        }
    }

    private async void OnTestModel(object sender, RoutedEventArgs e)
    {
        var client = _services.GetService<ILmStudioClient>();
        if (client is null) { ModelStatusText.Text = "LM Studio client not yet available."; return; }
        if (ModelCombo.SelectedItem is not string model) { ModelStatusText.Text = "Select a model first."; return; }
        ModelStatusText.Text = "Testing…";
        var r = await client.TestModelAsync(model, CancellationToken.None);
        var sb = new StringBuilder();
        sb.Append(r.Success ? "✓ Success" : "✗ Failed");
        sb.Append($" — {r.ModelName}, {r.ResponseTime.TotalMilliseconds:F0} ms, ");
        sb.Append(r.ValidJsonReturned ? "valid JSON" : "no/invalid JSON");
        if (!string.IsNullOrEmpty(r.Error)) sb.Append($" — {r.Error}");
        ModelStatusText.Text = sb.ToString();
    }
}
