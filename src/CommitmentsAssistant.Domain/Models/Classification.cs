using CommitmentsAssistant.Domain.Configuration;

namespace CommitmentsAssistant.Domain.Models;

/// <summary>
/// Assembled context handed to the classifier. Source messages are untrusted content.
/// </summary>
public sealed record ClassificationRequest
{
    /// <summary>The message that triggered the candidate.</summary>
    public required CommunicationItem Trigger { get; init; }

    /// <summary>Up to five relevant preceding messages, oldest first.</summary>
    public IReadOnlyList<CommunicationItem> PrecedingMessages { get; init; } = Array.Empty<CommunicationItem>();

    /// <summary>Later messages in the same conversation, oldest first.</summary>
    public IReadOnlyList<CommunicationItem> LaterMessages { get; init; } = Array.Empty<CommunicationItem>();

    public ConversationState ConversationState { get; init; } = ConversationState.Open;

    /// <summary>Candidate Obsidian tasks that might already represent this item.</summary>
    public IReadOnlyList<ObsidianTask> LikelyMatchingTasks { get; init; } = Array.Empty<ObsidianTask>();

    public required CurrentUser CurrentUser { get; init; }
    public DateTimeOffset CurrentTime { get; init; } = DateTimeOffset.Now;
    public string TimeZoneId { get; init; } = TimeZoneInfo.Local.Id;

    /// <summary>Deterministic indicators, surfaced to the model as hints (not commands).</summary>
    public IReadOnlyList<string> DeterministicIndicators { get; init; } = Array.Empty<string>();
}

/// <summary>
/// Strict JSON result produced by the classifier. No hidden chain-of-thought is stored;
/// only Evidence and DecisionSummary.
/// </summary>
public sealed record ClassificationResult
{
    public bool ActionRequired { get; init; }
    public string? Owner { get; init; }
    public ClassificationType Classification { get; init; }
    public Priority Priority { get; init; } = Priority.P2;
    public string Title { get; init; } = "";
    public string Description { get; init; } = "";
    public Destination Destination { get; init; } = Destination.None;
    public bool Urgent { get; init; }
    public DateOnly? DueDate { get; init; }
    public string? WaitingOn { get; init; }
    public bool Resolved { get; init; }
    public double Confidence { get; init; }
    public string Evidence { get; init; } = "";
    public string DecisionSummary { get; init; } = "";

    /// <summary>Set when the model output could not be validated.</summary>
    public bool IsValid { get; init; } = true;
    public string? ValidationError { get; init; }

    public static ClassificationResult Invalid(string error) =>
        new() { IsValid = false, ValidationError = error, Destination = Destination.None };

    /// <summary>
    /// True when the classifier judged that the current user owns an unresolved action.
    /// </summary>
    public bool IsActionableForCurrentUser(CurrentUser user) =>
        ActionRequired
        && !Resolved
        && IsValid
        && !string.IsNullOrWhiteSpace(Owner)
        && user.NameTokens.Any(t => Owner!.Contains(t, StringComparison.OrdinalIgnoreCase));
}
