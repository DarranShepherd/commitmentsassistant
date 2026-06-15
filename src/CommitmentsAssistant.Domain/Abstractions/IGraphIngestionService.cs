using CommitmentsAssistant.Domain.Configuration;
using CommitmentsAssistant.Domain.Models;

namespace CommitmentsAssistant.Domain.Abstractions;

/// <summary>Result of an ingestion pass for one source.</summary>
public sealed record IngestionResult(
    CommunicationSource Source,
    IReadOnlyList<CommunicationItem> Items,
    bool Succeeded,
    string? Error);

/// <summary>
/// Pulls new/changed messages from a Graph source using incremental sync
/// (delta queries for Outlook, watermarks for Teams) and normalises them.
/// Allow-list enforcement for channels happens inside the implementation.
/// </summary>
public interface IGraphIngestionService
{
    /// <summary>Run all configured sources. Each source fails independently.</summary>
    Task<IReadOnlyList<IngestionResult>> IngestAsync(CancellationToken cancellationToken);

    /// <summary>Resolve the signed-in user's identity (null if not authenticated).</summary>
    Task<CurrentUser?> GetCurrentUserAsync(CancellationToken cancellationToken);

    /// <summary>List Teams the user is a member of (for the allow-list picker).</summary>
    Task<IReadOnlyList<(string TeamId, string DisplayName)>> ListJoinedTeamsAsync(CancellationToken cancellationToken);

    /// <summary>List channels of a team (for the allow-list picker).</summary>
    Task<IReadOnlyList<TeamsChannelRef>> ListChannelsAsync(string teamId, CancellationToken cancellationToken);
}
