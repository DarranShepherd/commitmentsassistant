using System.Windows;
using CommitmentsAssistant.Domain.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace CommitmentsAssistant.App.Ui;

public partial class ModelSelectionWindow : Window
{
    private readonly IServiceProvider _services;
    private readonly IConfigurationStore _config;

    public ModelSelectionWindow(IServiceProvider services, IConfigurationStore config)
    {
        _services = services;
        _config = config;
        InitializeComponent();
        EndpointText.Text = _config.Current.LmStudio.BaseUrl;
        CurrentText.Text = SelectedLabel();
        Loaded += async (_, _) => await RefreshAsync();
    }

    private string SelectedLabel()
    {
        var m = _config.Current.LmStudio.SelectedModel;
        return string.IsNullOrWhiteSpace(m) ? "Current: (none selected)" : $"Current: {m}";
    }

    private async void OnRefresh(object sender, RoutedEventArgs e) => await RefreshAsync();

    private async Task RefreshAsync()
    {
        var client = _services.GetService<ILmStudioClient>();
        if (client is null) { StatusText.Text = "LM Studio client unavailable."; return; }

        StatusText.Text = "Loading…";
        ModelList.Items.Clear();
        var models = await client.GetModelsAsync(CancellationToken.None);
        if (models.Count == 0)
        {
            StatusText.Text = "No models (is LM Studio running with a model loaded?).";
            return;
        }
        foreach (var m in models) ModelList.Items.Add(m.Id);

        var selected = _config.Current.LmStudio.SelectedModel;
        if (!string.IsNullOrWhiteSpace(selected) && models.Any(m => m.Id == selected))
            ModelList.SelectedItem = selected;

        StatusText.Text = $"{models.Count} model(s).";
        CurrentText.Text = SelectedLabel();
    }

    private void OnUse(object sender, RoutedEventArgs e)
    {
        if (ModelList.SelectedItem is not string model)
        {
            StatusText.Text = "Select a model first.";
            return;
        }
        var cfg = _config.Current;
        cfg.LmStudio.SelectedModel = model;
        _config.Save(cfg);
        CurrentText.Text = SelectedLabel();
        StatusText.Text = $"Selected '{model}'.";
    }

    private async void OnTest(object sender, RoutedEventArgs e)
    {
        var client = _services.GetService<ILmStudioClient>();
        if (client is null) { StatusText.Text = "LM Studio client unavailable."; return; }
        if (ModelList.SelectedItem is not string model) { StatusText.Text = "Select a model first."; return; }
        StatusText.Text = "Testing…";
        var r = await client.TestModelAsync(model, CancellationToken.None);
        StatusText.Text = r.Success
            ? $"✓ {r.ModelName} — {r.ResponseTime.TotalMilliseconds:F0} ms — {(r.ValidJsonReturned ? "valid JSON" : "no/invalid JSON")}"
            : $"✗ Failed: {r.Error}";
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
