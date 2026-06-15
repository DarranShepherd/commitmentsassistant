using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Domain.Models;
using Microsoft.Extensions.Logging;
using GraphModels = Microsoft.Graph.Models;

namespace CommitmentsAssistant.Graph;

/// <summary>
/// Ingests Outlook Inbox and Sent Items using delta queries. On first run a bounded
/// lookback query seeds recent history and a "latest" delta link is stored; subsequent
/// runs follow the stored delta link so history is not reprocessed.
/// </summary>
public sealed class OutlookIngestionService
{
    private const string GraphBase = "https://graph.microsoft.com/v1.0";
    private const int MaxPagesPerRun = 20;

    private static readonly string[] SelectFields =
    {
        "id", "subject", "from", "sender", "toRecipients", "ccRecipients",
        "body", "bodyPreview", "conversationId", "receivedDateTime",
        "sentDateTime", "lastModifiedDateTime", "webLink"
    };

    private readonly GraphClientProvider _graph;
    private readonly ISyncCursorStore _cursors;
    private readonly IConfigurationStore _config;
    private readonly ILogger<OutlookIngestionService> _logger;

    public OutlookIngestionService(
        GraphClientProvider graph,
        ISyncCursorStore cursors,
        IConfigurationStore config,
        ILogger<OutlookIngestionService> logger)
    {
        _graph = graph;
        _cursors = cursors;
        _config = config;
        _logger = logger;
    }

    public async Task<List<CommunicationItem>> IngestAsync(CurrentUser user, CancellationToken cancellationToken)
    {
        var items = new List<CommunicationItem>();
        items.AddRange(await IngestFolderAsync("inbox", "outlook:inbox", CommunicationSource.OutlookInbox, user, cancellationToken));
        items.AddRange(await IngestFolderAsync("sentitems", "outlook:sent", CommunicationSource.OutlookSent, user, cancellationToken));
        return items;
    }

    private async Task<List<CommunicationItem>> IngestFolderAsync(
        string folderId, string cursorKey, CommunicationSource source, CurrentUser user, CancellationToken ct)
    {
        var items = new List<CommunicationItem>();
        var client = _graph.Client;

        try
        {
            var cursor = await _cursors.GetAsync(cursorKey, ct);

            if (string.IsNullOrEmpty(cursor.DeltaLink))
            {
                // Seed: bounded lookback query, then store a "latest" delta link.
                var lookback = DateTimeOffset.UtcNow.AddDays(-Math.Max(1, _config.Current.Graph.InitialLookbackDays));
                var filter = $"receivedDateTime ge {lookback:yyyy-MM-ddTHH:mm:ssZ}";

                var page = await client.Me.MailFolders[folderId].Messages.GetAsync(rc =>
                {
                    rc.QueryParameters.Filter = filter;
                    rc.QueryParameters.Top = 50;
                    rc.QueryParameters.Orderby = new[] { "receivedDateTime desc" };
                    rc.QueryParameters.Select = SelectFields;
                }, ct);

                var pages = 0;
                while (page is not null && pages++ < MaxPagesPerRun)
                {
                    foreach (var m in page.Value ?? new())
                        items.Add(MessageNormalizer.FromMail(m, source, user));
                    if (string.IsNullOrEmpty(page.OdataNextLink)) break;
                    page = await client.Me.MailFolders[folderId].Messages
                        .WithUrl(page.OdataNextLink).GetAsync(cancellationToken: ct);
                }

                var latestUrl = $"{GraphBase}/me/mailFolders/{folderId}/messages/delta?$deltatoken=latest";
                var latest = await client.Me.MailFolders[folderId].Messages.Delta
                    .WithUrl(latestUrl).GetAsDeltaGetResponseAsync(cancellationToken: ct);
                await StoreDeltaLink(cursorKey, latest, ct);

                _logger.LogInformation("Seeded {Cursor}: {Count} recent message(s)", cursorKey, items.Count);
            }
            else
            {
                // Follow the stored delta link.
                var response = await client.Me.MailFolders[folderId].Messages.Delta
                    .WithUrl(cursor.DeltaLink).GetAsDeltaGetResponseAsync(cancellationToken: ct);

                var pages = 0;
                while (response is not null && pages++ < MaxPagesPerRun)
                {
                    foreach (var m in response.Value ?? new())
                    {
                        // Deleted items appear with @removed; skip those without a body.
                        if (m.Id is null) continue;
                        items.Add(MessageNormalizer.FromMail(m, source, user));
                    }

                    if (!string.IsNullOrEmpty(response.OdataNextLink))
                    {
                        response = await client.Me.MailFolders[folderId].Messages.Delta
                            .WithUrl(response.OdataNextLink).GetAsDeltaGetResponseAsync(cancellationToken: ct);
                    }
                    else
                    {
                        await StoreDeltaLink(cursorKey, response, ct);
                        break;
                    }
                }

                _logger.LogInformation("Delta {Cursor}: {Count} changed message(s)", cursorKey, items.Count);
            }
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Outlook ingestion failed for {Cursor}: {Message}", cursorKey, ex.Message);
        }

        return items;
    }

    private async Task StoreDeltaLink(
        string cursorKey,
        Microsoft.Graph.Me.MailFolders.Item.Messages.Delta.DeltaGetResponse? response,
        CancellationToken ct)
    {
        var deltaLink = response?.OdataDeltaLink;
        if (!string.IsNullOrEmpty(deltaLink))
            await _cursors.SetDeltaLinkAsync(cursorKey, deltaLink, ct);
    }
}
