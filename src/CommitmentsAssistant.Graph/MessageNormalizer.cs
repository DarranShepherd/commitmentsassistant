using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Models;
using CommitmentsAssistant.Domain.Text;
using GraphModels = Microsoft.Graph.Models;

namespace CommitmentsAssistant.Graph;

/// <summary>Normalises Graph messages/chat-messages into the common domain object.</summary>
public static class MessageNormalizer
{
    public static CommunicationItem FromMail(GraphModels.Message message, CommunicationSource source, CurrentUser user)
    {
        var isHtml = message.Body?.ContentType == GraphModels.BodyType.Html;
        var body = MessageCleaner.CleanEmail(message.Body?.Content ?? message.BodyPreview, isHtml);

        var sender = ToParticipant(message.From?.EmailAddress) ?? ToParticipant(message.Sender?.EmailAddress)
                     ?? new Participant("unknown", null);

        var recipients = new List<Participant>();
        AddRecipients(recipients, message.ToRecipients);
        AddRecipients(recipients, message.CcRecipients);

        var sentByUser = source == CommunicationSource.OutlookSent || user.IsCurrentUser(sender);
        var addressedByName = NameMentioned(body, user) || NameMentioned(message.Subject ?? "", user);
        var createdAt = message.ReceivedDateTime ?? message.SentDateTime ?? DateTimeOffset.UtcNow;

        Uri? url = Uri.TryCreate(message.WebLink, UriKind.Absolute, out var u) ? u : null;

        return new CommunicationItem(
            Id: Guid.NewGuid(),
            Source: source,
            ExternalId: message.Id ?? Guid.NewGuid().ToString("N"),
            ConversationId: message.ConversationId ?? message.Id ?? "",
            ParentExternalId: null,
            CreatedAt: createdAt,
            ModifiedAt: message.LastModifiedDateTime,
            Sender: sender,
            Recipients: recipients,
            Subject: message.Subject,
            PlainTextBody: body,
            MentionsCurrentUser: addressedByName,
            SentByCurrentUser: sentByUser,
            CurrentUserParticipated: true,
            SourceUrl: url,
            ContentHash: MessageCleaner.ContentHash(body));
    }

    public static CommunicationItem FromChat(
        GraphModels.ChatMessage message,
        CommunicationSource source,
        string conversationId,
        Uri? sourceUrl,
        CurrentUser user,
        bool mentionsUser)
    {
        var isHtml = message.Body?.ContentType == GraphModels.BodyType.Html;
        var body = MessageCleaner.CleanChat(message.Body?.Content, isHtml);

        var senderId = message.From?.User?.Id;
        var senderName = message.From?.User?.DisplayName;
        var sender = new Participant(senderId ?? "unknown", senderName);
        var sentByUser = user.IsCurrentUser(sender);

        return new CommunicationItem(
            Id: Guid.NewGuid(),
            Source: source,
            ExternalId: message.Id ?? Guid.NewGuid().ToString("N"),
            ConversationId: conversationId,
            ParentExternalId: message.ReplyToId,
            CreatedAt: message.CreatedDateTime ?? DateTimeOffset.UtcNow,
            ModifiedAt: message.LastModifiedDateTime,
            Sender: sender,
            Recipients: Array.Empty<Participant>(),
            Subject: message.Subject,
            PlainTextBody: body,
            MentionsCurrentUser: mentionsUser || NameMentioned(body, user),
            SentByCurrentUser: sentByUser,
            CurrentUserParticipated: true,
            SourceUrl: sourceUrl,
            ContentHash: MessageCleaner.ContentHash(body));
    }

    private static void AddRecipients(List<Participant> list, List<GraphModels.Recipient>? recipients)
    {
        if (recipients is null) return;
        foreach (var r in recipients)
        {
            var p = ToParticipant(r.EmailAddress);
            if (p is not null) list.Add(p);
        }
    }

    private static Participant? ToParticipant(GraphModels.EmailAddress? email)
    {
        if (email is null || string.IsNullOrWhiteSpace(email.Address)) return null;
        return new Participant(email.Address!, email.Name);
    }

    private static bool NameMentioned(string text, CurrentUser user)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        foreach (var token in user.NameTokens)
        {
            if (token.Length < 2) continue;
            if (text.Contains(token, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }
}
