using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Domain.Models;
using Microsoft.Extensions.Logging;

namespace CommitmentsAssistant.Graph;

/// <summary>
/// Ingests Teams chats and configured channels. The full implementation lands in Slice 5;
/// this version composes cleanly so Outlook ingestion (Slice 4) is runnable on its own.
/// </summary>
public sealed partial class TeamsIngestionService
{
    private readonly GraphClientProvider _graph;
    private readonly ISyncCursorStore _cursors;
    private readonly IConfigurationStore _config;
    private readonly ILogger<TeamsIngestionService> _logger;

    public TeamsIngestionService(
        GraphClientProvider graph,
        ISyncCursorStore cursors,
        IConfigurationStore config,
        ILogger<TeamsIngestionService> logger)
    {
        _graph = graph;
        _cursors = cursors;
        _config = config;
        _logger = logger;
    }

    public async Task<List<CommunicationItem>> IngestAsync(CurrentUser user, CancellationToken cancellationToken)
        => await IngestCoreAsync(user, cancellationToken);
}
