using CommitmentsAssistant.Domain.Models;

namespace CommitmentsAssistant.Domain.Abstractions;

/// <summary>
/// Discovers finished Teams meetings on the signed-in user's calendar and assembles a
/// <see cref="MeetingReview"/> for each (transcript + meeting chat). Delegated access only:
/// per-meeting entitlement gaps (e.g. 403) are surfaced on the review's
/// <see cref="MeetingReview.TranscriptOutcome"/>, never thrown.
/// </summary>
public interface IMeetingReviewService
{
    /// <summary>
    /// Returns reviews for finished meetings not yet processed (see
    /// <see cref="MarkProcessedAsync"/>). Only meetings with content to distil are returned.
    /// </summary>
    Task<IReadOnlyList<MeetingReview>> GetFinishedMeetingsAsync(CurrentUser user, CancellationToken cancellationToken);

    /// <summary>
    /// Records that a meeting has been distilled so it is not reprocessed on the next scan.
    /// Called by the pipeline only after Stage-1 distillation has succeeded.
    /// </summary>
    Task MarkProcessedAsync(string meetingId, CancellationToken cancellationToken);
}
