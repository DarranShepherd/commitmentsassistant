using CommitmentsAssistant.Domain.Models;

namespace CommitmentsAssistant.Domain.Abstractions;

/// <summary>
/// Stage 1 of meeting processing: reads a meeting's transcript and chat (chunking large
/// transcripts to respect the local model's context window) and returns the discrete action
/// items, commitments and requests it contains. Returns an empty list for a meeting with no
/// actionable content. Like the classifier, it returns data only — it performs no I/O beyond
/// the model call and never writes to Obsidian or raises notifications.
/// </summary>
public interface IMeetingDistiller
{
    Task<IReadOnlyList<MeetingActionItem>> DistilAsync(
        MeetingReview meeting,
        CurrentUser currentUser,
        CancellationToken cancellationToken);
}
