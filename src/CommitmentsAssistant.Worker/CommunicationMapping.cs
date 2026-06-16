using System.Text.Json;
using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Models;
using CommitmentsAssistant.Persistence.Entities;

namespace CommitmentsAssistant.Worker;

/// <summary>Maps between domain <see cref="CommunicationItem"/> and the EF entity.</summary>
internal static class CommunicationMapping
{
    public static string SourceMetadataId(CommunicationItem item) => SourceMetadataId(item.Source, item.ExternalId);

    public static string SourceMetadataId(CommunicationSource source, string externalId)
    {
        var prefix = source switch
        {
            CommunicationSource.OutlookInbox or CommunicationSource.OutlookSent => "outlook",
            CommunicationSource.TeamsMeetingTranscript => "meeting",
            _ => "teams"
        };
        return $"{prefix}:{externalId}";
    }

    public static CommunicationRecord ToRecord(CommunicationItem item)
    {
        var excerpt = item.PlainTextBody.Length > 200 ? item.PlainTextBody[..200] : item.PlainTextBody;
        return new CommunicationRecord
        {
            Id = item.Id,
            Source = item.Source,
            ExternalId = item.ExternalId,
            ConversationId = item.ConversationId,
            ParentExternalId = item.ParentExternalId,
            CreatedAt = item.CreatedAt,
            ModifiedAt = item.ModifiedAt,
            SenderId = item.Sender.Identifier,
            SenderName = item.Sender.DisplayName,
            RecipientsJson = JsonSerializer.Serialize(item.Recipients.Select(r => new[] { r.Identifier, r.DisplayName ?? "" })),
            Subject = item.Subject,
            Body = item.PlainTextBody,
            EvidenceExcerpt = excerpt,
            ContentHash = item.ContentHash,
            MentionsCurrentUser = item.MentionsCurrentUser,
            SentByCurrentUser = item.SentByCurrentUser,
            CurrentUserParticipated = item.CurrentUserParticipated,
            SourceUrl = item.SourceUrl?.ToString(),
            IngestedAt = DateTimeOffset.Now
        };
    }

    public static CommunicationItem ToDomain(CommunicationRecord r)
    {
        var recipients = new List<Participant>();
        try
        {
            var arr = JsonSerializer.Deserialize<List<string[]>>(r.RecipientsJson) ?? new();
            foreach (var pair in arr)
                if (pair.Length >= 1)
                    recipients.Add(new Participant(pair[0], pair.Length >= 2 ? pair[1] : null));
        }
        catch { /* ignore malformed */ }

        Uri? url = Uri.TryCreate(r.SourceUrl, UriKind.Absolute, out var u) ? u : null;

        return new CommunicationItem(
            Id: r.Id,
            Source: r.Source,
            ExternalId: r.ExternalId,
            ConversationId: r.ConversationId,
            ParentExternalId: r.ParentExternalId,
            CreatedAt: r.CreatedAt,
            ModifiedAt: r.ModifiedAt,
            Sender: new Participant(r.SenderId, r.SenderName),
            Recipients: recipients,
            Subject: r.Subject,
            PlainTextBody: r.Body ?? r.EvidenceExcerpt ?? "",
            MentionsCurrentUser: r.MentionsCurrentUser,
            SentByCurrentUser: r.SentByCurrentUser,
            CurrentUserParticipated: r.CurrentUserParticipated,
            SourceUrl: url,
            ContentHash: r.ContentHash);
    }
}
