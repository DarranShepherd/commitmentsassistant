using CommitmentsAssistant.Domain.Models;

namespace CommitmentsAssistant.Domain.Abstractions;

/// <summary>
/// Produces a short, human-readable preview of what a freshly-detected message is about.
/// Shown in the activity list while a candidate settles, before full classification has run
/// (where it would otherwise read "(unclassified)"). Implementations must tolerate the model
/// being unavailable and return null rather than throw.
/// </summary>
public interface ICandidateSummariser
{
    /// <summary>
    /// Returns a one-line preview (a few words) describing the trigger message from the
    /// current user's point of view, or null when no model is configured or the call fails.
    /// </summary>
    Task<string?> SummariseAsync(CommunicationItem trigger, CurrentUser user, CancellationToken cancellationToken);
}
