namespace CommitmentsAssistant.Domain.Abstractions;

/// <summary>An urgent notification request decided by application policy.</summary>
public sealed record UrgentNotification
{
    public required string CandidateId { get; init; }
    public required string Sender { get; init; }
    public required string Title { get; init; }
    public Uri? SourceUrl { get; init; }

    /// <summary>Version token so a changed candidate can re-notify.</summary>
    public required string Version { get; init; }
}

/// <summary>Actions a user may invoke from a notification.</summary>
public enum NotificationAction
{
    OpenSource,
    AddToDailyNote,
    Dismiss
}

/// <summary>
/// Platform notifier abstraction. The classifier never calls this; only application
/// policy does, after all notification conditions are satisfied.
/// </summary>
public interface INotifier
{
    Task ShowUrgentAsync(UrgentNotification notification, CancellationToken cancellationToken);

    /// <summary>Raised when the user invokes an action on a notification.</summary>
    event EventHandler<NotificationActivatedEventArgs>? Activated;
}

public sealed class NotificationActivatedEventArgs : EventArgs
{
    public required string CandidateId { get; init; }
    public required NotificationAction Action { get; init; }
}
