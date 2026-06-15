namespace CommitmentsAssistant.Domain.Models;

/// <summary>
/// Outcome of the deterministic candidate-detection stage for a single message.
/// This stage favours recall; precision is provided later by the model.
/// </summary>
public sealed record DetectionResult
{
    public required bool IsCandidate { get; init; }

    /// <summary>Human-readable positive indicators that fired (for logging/evidence).</summary>
    public IReadOnlyList<string> PositiveIndicators { get; init; } = Array.Empty<string>();

    /// <summary>Human-readable negative indicators that fired.</summary>
    public IReadOnlyList<string> NegativeIndicators { get; init; } = Array.Empty<string>();

    /// <summary>True when urgency language was detected (may bypass settling delay).</summary>
    public bool UrgencySignal { get; init; }

    /// <summary>True when the message is a commitment made BY the current user.</summary>
    public bool SelfCommitmentSignal { get; init; }

    /// <summary>True when the message contains a direct question to the current user.</summary>
    public bool DirectQuestionSignal { get; init; }

    public static DetectionResult NotACandidate(params string[] negatives) =>
        new() { IsCandidate = false, NegativeIndicators = negatives };
}
