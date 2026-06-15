using CommitmentsAssistant.Domain.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Toolkit.Uwp.Notifications;

namespace CommitmentsAssistant.Notifications;

/// <summary>
/// Native Windows toast notifications via the (unpackaged-capable) Notifications compat
/// library. Implements the three actions; if activation cannot be wired the toast still
/// shows and clicking it opens the source. Notification failures never crash the app.
/// </summary>
public sealed class WindowsToastNotifier : INotifier, IDisposable
{
    private readonly ILogger<WindowsToastNotifier> _logger;
    private bool _activationHooked;

    public WindowsToastNotifier(ILogger<WindowsToastNotifier> logger)
    {
        _logger = logger;
        TryHookActivation();
    }

    public event EventHandler<NotificationActivatedEventArgs>? Activated;

    public Task ShowUrgentAsync(UrgentNotification notification, CancellationToken cancellationToken)
    {
        try
        {
            var builder = new ToastContentBuilder()
                .AddArgument("candidateId", notification.CandidateId)
                .AddArgument("action", "open")
                .AddText($"Possible urgent request from {notification.Sender}")
                .AddText(notification.Title);

            if (notification.SourceUrl is not null)
                builder.AddButton(new ToastButton()
                    .SetContent("Open source")
                    .AddArgument("candidateId", notification.CandidateId)
                    .AddArgument("action", "openSource"));

            builder.AddButton(new ToastButton()
                    .SetContent("Add to daily note")
                    .AddArgument("candidateId", notification.CandidateId)
                    .AddArgument("action", "addDaily"))
                .AddButton(new ToastButton()
                    .SetContent("Dismiss")
                    .AddArgument("candidateId", notification.CandidateId)
                    .AddArgument("action", "dismiss"));

            builder.Show();
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Failed to raise toast: {Message}", ex.Message);
        }
        return Task.CompletedTask;
    }

    private void TryHookActivation()
    {
        if (_activationHooked) return;
        try
        {
            ToastNotificationManagerCompat.OnActivated += OnToastActivated;
            _activationHooked = true;
        }
        catch (Exception ex)
        {
            _logger.LogInformation("Toast activation not available: {Message}", ex.Message);
        }
    }

    private void OnToastActivated(ToastNotificationActivatedEventArgsCompat e)
    {
        try
        {
            var args = ToastArguments.Parse(e.Argument);
            if (!args.TryGetValue("candidateId", out var candidateId)) return;
            var action = args.TryGetValue("action", out var a) ? a : "open";
            var mapped = action switch
            {
                "openSource" or "open" => NotificationAction.OpenSource,
                "addDaily" => NotificationAction.AddToDailyNote,
                "dismiss" => NotificationAction.Dismiss,
                _ => NotificationAction.OpenSource
            };
            Activated?.Invoke(this, new NotificationActivatedEventArgs { CandidateId = candidateId, Action = mapped });
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Toast activation handling failed: {Message}", ex.Message);
        }
    }

    public void Dispose()
    {
        try
        {
            if (_activationHooked)
                ToastNotificationManagerCompat.OnActivated -= OnToastActivated;
            ToastNotificationManagerCompat.Uninstall();
        }
        catch { /* ignore */ }
    }
}
