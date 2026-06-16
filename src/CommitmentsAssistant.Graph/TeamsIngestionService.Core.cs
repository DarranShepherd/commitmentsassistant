using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Models;
using Microsoft.Extensions.Logging;
using GraphModels = Microsoft.Graph.Models;

namespace CommitmentsAssistant.Graph;

/// <summary>
/// Teams ingestion: one-to-one and group chats, plus explicitly allow-listed channels
/// (root messages and replies). Per-chat / per-channel watermarks prevent reprocessing
/// whole histories. Channels NOT in the allow-list are never read.
/// </summary>
public sealed partial class TeamsIngestionService
{
    private const int MaxItemsPerConversation = 50;
    private const int MaxChats = 100;

    private Task<List<CommunicationItem>> IngestCoreAsync(CurrentUser user, CancellationToken cancellationToken)
        => RunAsync(user, cancellationToken);

    private async Task<List<CommunicationItem>> RunAsync(CurrentUser user, CancellationToken ct)
    {
        var items = new List<CommunicationItem>();
        var floor = DateTimeOffset.UtcNow.AddDays(-Math.Max(1, _config.Current.Graph.InitialLookbackDays));

        if (_config.Current.Graph.IncludeTeamsChats)
            items.AddRange(await IngestChatsAsync(user, floor, ct));

        items.AddRange(await IngestChannelsAsync(user, floor, ct));
        return items;
    }

    private async Task<List<CommunicationItem>> IngestChatsAsync(CurrentUser user, DateTimeOffset floor, CancellationToken ct)
    {
        var items = new List<CommunicationItem>();
        var client = _graph.Client;

        GraphModels.ChatCollectionResponse? chats;
        try
        {
            chats = await client.Me.Chats.GetAsync(rc =>
            {
                rc.QueryParameters.Top = 50;
                rc.QueryParameters.Select = new[] { "id", "chatType", "topic", "webUrl" };
            }, ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Listing Teams chats failed: {Message}", ex.Message);
            return items;
        }

        var processed = 0;
        var list = chats?.Value ?? new();
        foreach (var chat in list)
        {
            if (processed++ >= MaxChats) break;
            if (string.IsNullOrEmpty(chat.Id)) continue;
            ct.ThrowIfCancellationRequested();

            // Meeting chats are owned by the meeting-review pipeline (transcript + chat are
            // distilled together), so they are deliberately skipped here to avoid double-processing.
            if (chat.ChatType == GraphModels.ChatType.Meeting) continue;

            var source = chat.ChatType == GraphModels.ChatType.OneOnOne
                ? CommunicationSource.TeamsOneToOneChat
                : CommunicationSource.TeamsGroupChat;
            var cursorKey = $"teams:chat:{chat.Id}";
            var watermark = (await _cursors.GetAsync(cursorKey, ct)).Watermark ?? floor;
            var newWatermark = watermark;

            try
            {
                var messages = await client.Me.Chats[chat.Id].Messages.GetAsync(rc =>
                {
                    rc.QueryParameters.Top = MaxItemsPerConversation;
                    rc.QueryParameters.Orderby = new[] { "createdDateTime desc" };
                }, ct);

                foreach (var m in messages?.Value ?? new())
                {
                    var created = m.CreatedDateTime ?? DateTimeOffset.MinValue;
                    if (created <= watermark) continue;
                    if (IsSystemMessage(m)) continue;

                    var url = Uri.TryCreate(chat.WebUrl, UriKind.Absolute, out var u) ? u : null;
                    items.Add(MessageNormalizer.FromChat(m, source, chat.Id, url, user, Mentions(m, user)));
                    if (created > newWatermark) newWatermark = created;
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Reading chat {ChatRef} failed: {Message}", ShortRef(chat.Id), ex.Message);
                continue;
            }

            if (newWatermark > watermark)
                await _cursors.SetWatermarkAsync(cursorKey, newWatermark, ct);
        }

        _logger.LogInformation("Teams chats: {Count} new message(s)", items.Count);
        return items;
    }

    private async Task<List<CommunicationItem>> IngestChannelsAsync(CurrentUser user, DateTimeOffset floor, CancellationToken ct)
    {
        var items = new List<CommunicationItem>();
        var client = _graph.Client;

        foreach (var channel in _config.Current.Graph.IncludedTeamsChannels)
        {
            if (string.IsNullOrEmpty(channel.TeamId) || string.IsNullOrEmpty(channel.ChannelId)) continue;
            ct.ThrowIfCancellationRequested();

            var cursorKey = $"teams:channel:{channel.TeamId}:{channel.ChannelId}";
            var watermark = (await _cursors.GetAsync(cursorKey, ct)).Watermark ?? floor;
            var newWatermark = watermark;
            var conversationBase = $"{channel.TeamId}:{channel.ChannelId}";

            try
            {
                var roots = await client.Teams[channel.TeamId].Channels[channel.ChannelId].Messages.GetAsync(rc =>
                {
                    rc.QueryParameters.Top = MaxItemsPerConversation;
                }, ct);

                foreach (var root in roots?.Value ?? new())
                {
                    var created = root.LastModifiedDateTime ?? root.CreatedDateTime ?? DateTimeOffset.MinValue;
                    if (!IsSystemMessage(root) && (root.CreatedDateTime ?? DateTimeOffset.MinValue) > watermark)
                    {
                        var url = Uri.TryCreate(root.WebUrl, UriKind.Absolute, out var ru) ? ru : null;
                        items.Add(MessageNormalizer.FromChat(root, CommunicationSource.TeamsChannel,
                            $"{conversationBase}:{root.Id}", url, user, Mentions(root, user)));
                    }
                    if (created > newWatermark) newWatermark = created;

                    // Replies under this root.
                    if (string.IsNullOrEmpty(root.Id)) continue;
                    try
                    {
                        var replies = await client.Teams[channel.TeamId].Channels[channel.ChannelId]
                            .Messages[root.Id].Replies.GetAsync(rc => rc.QueryParameters.Top = MaxItemsPerConversation, ct);
                        foreach (var reply in replies?.Value ?? new())
                        {
                            var rCreated = reply.CreatedDateTime ?? DateTimeOffset.MinValue;
                            if (rCreated <= watermark || IsSystemMessage(reply)) continue;
                            var rurl = Uri.TryCreate(reply.WebUrl, UriKind.Absolute, out var ru2) ? ru2 : null;
                            items.Add(MessageNormalizer.FromChat(reply, CommunicationSource.TeamsChannel,
                                $"{conversationBase}:{root.Id}", rurl, user, Mentions(reply, user)));
                            if (rCreated > newWatermark) newWatermark = rCreated;
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning("Reading replies in channel {ChannelRef} failed: {Message}", ShortRef(channel.ChannelId), ex.Message);
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogWarning("Reading channel {ChannelRef} failed: {Message}", ShortRef(channel.ChannelId), ex.Message);
                continue;
            }

            if (newWatermark > watermark)
                await _cursors.SetWatermarkAsync(cursorKey, newWatermark, ct);
        }

        if (_config.Current.Graph.IncludedTeamsChannels.Count > 0)
            _logger.LogInformation("Teams channels: {Count} new message(s)", items.Count);
        return items;
    }

    private static bool IsSystemMessage(GraphModels.ChatMessage m) =>
        m.MessageType is not null && m.MessageType != GraphModels.ChatMessageType.Message;

    private static bool Mentions(GraphModels.ChatMessage m, CurrentUser user)
    {
        if (m.Mentions is null || string.IsNullOrEmpty(user.UserId)) return false;
        return m.Mentions.Any(mn =>
            string.Equals(mn.Mentioned?.User?.Id, user.UserId, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// A short, stable hash of an opaque identifier for logs — lets you correlate failures
    /// without recording the raw chat/channel id or a project-revealing display name.
    /// </summary>
    private static string ShortRef(string? id) =>
        string.IsNullOrEmpty(id) ? "(unknown)" : "#" + Domain.Text.MessageCleaner.ContentHash(id)[..8];
}
