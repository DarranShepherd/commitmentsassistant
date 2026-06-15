using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Domain.Configuration;
using CommitmentsAssistant.Domain.Models;
using Microsoft.Extensions.Logging;

namespace CommitmentsAssistant.Graph;

/// <summary>
/// Combines Outlook and Teams ingestion behind <see cref="IGraphIngestionService"/>.
/// Each source fails independently. Teams ingestion is supplied in Slice 5.
/// </summary>
public sealed class GraphIngestionService : IGraphIngestionService
{
    private readonly IGraphAuthenticator _auth;
    private readonly GraphClientProvider _graph;
    private readonly OutlookIngestionService _outlook;
    private readonly TeamsIngestionService _teams;
    private readonly IConfigurationStore _config;
    private readonly ILogger<GraphIngestionService> _logger;

    private CurrentUser? _cachedUser;

    public GraphIngestionService(
        IGraphAuthenticator auth,
        GraphClientProvider graph,
        OutlookIngestionService outlook,
        TeamsIngestionService teams,
        IConfigurationStore config,
        ILogger<GraphIngestionService> logger)
    {
        _auth = auth;
        _graph = graph;
        _outlook = outlook;
        _teams = teams;
        _config = config;
        _logger = logger;
    }

    public async Task<IReadOnlyList<IngestionResult>> IngestAsync(CancellationToken cancellationToken)
    {
        var results = new List<IngestionResult>();

        var user = await EnsureUserAsync(cancellationToken);
        if (user is null)
        {
            _logger.LogInformation("Graph not authenticated; skipping ingestion");
            return results;
        }

        if (_config.Current.Graph.IncludeOutlook)
        {
            try
            {
                var mail = await _outlook.IngestAsync(user, cancellationToken);
                results.Add(new IngestionResult(CommunicationSource.OutlookInbox, mail, true, null));
            }
            catch (Exception ex)
            {
                results.Add(new IngestionResult(CommunicationSource.OutlookInbox, Array.Empty<CommunicationItem>(), false, ex.Message));
            }
        }

        try
        {
            var teams = await _teams.IngestAsync(user, cancellationToken);
            results.Add(new IngestionResult(CommunicationSource.TeamsOneToOneChat, teams, true, null));
        }
        catch (Exception ex)
        {
            results.Add(new IngestionResult(CommunicationSource.TeamsOneToOneChat, Array.Empty<CommunicationItem>(), false, ex.Message));
        }

        return results;
    }

    public Task<CurrentUser?> GetCurrentUserAsync(CancellationToken cancellationToken) =>
        EnsureUserAsync(cancellationToken);

    public async Task<CurrentUser?> EnsureUserAsync(CancellationToken cancellationToken)
    {
        if (_cachedUser is not null) return _cachedUser;

        var status = await _auth.AcquireSilentAsync(cancellationToken);
        if (status.State != AuthState.SignedIn)
            return null;

        try
        {
            var me = await _graph.Client.Me.GetAsync(rc =>
                rc.QueryParameters.Select = new[] { "id", "displayName", "mail", "userPrincipalName" },
                cancellationToken);

            var name = me?.DisplayName ?? status.User?.DisplayName ?? "the current user";
            var email = me?.Mail ?? me?.UserPrincipalName ?? status.User?.Email ?? "";
            var id = me?.Id ?? status.User?.UserId ?? "";
            var aliases = new List<string>();
            var first = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
            if (!string.IsNullOrWhiteSpace(first)) aliases.Add(first);

            _cachedUser = new CurrentUser(id, name, email, aliases);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Failed to fetch /me: {Message}", ex.Message);
            _cachedUser = status.User;
        }

        return _cachedUser;
    }

    public async Task<IReadOnlyList<(string TeamId, string DisplayName)>> ListJoinedTeamsAsync(CancellationToken cancellationToken)
    {
        try
        {
            var page = await _graph.Client.Me.JoinedTeams.GetAsync(cancellationToken: cancellationToken);
            return (page?.Value ?? new())
                .Select(t => (t.Id ?? "", t.DisplayName ?? ""))
                .Where(t => t.Item1.Length > 0)
                .ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning("ListJoinedTeams failed: {Message}", ex.Message);
            return Array.Empty<(string, string)>();
        }
    }

    public async Task<IReadOnlyList<TeamsChannelRef>> ListChannelsAsync(string teamId, CancellationToken cancellationToken)
    {
        try
        {
            var page = await _graph.Client.Teams[teamId].Channels.GetAsync(cancellationToken: cancellationToken);
            return (page?.Value ?? new())
                .Select(c => new TeamsChannelRef { TeamId = teamId, ChannelId = c.Id ?? "", DisplayName = c.DisplayName ?? "" })
                .Where(c => c.ChannelId.Length > 0)
                .ToList();
        }
        catch (Exception ex)
        {
            _logger.LogWarning("ListChannels failed: {Message}", ex.Message);
            return Array.Empty<TeamsChannelRef>();
        }
    }
}
