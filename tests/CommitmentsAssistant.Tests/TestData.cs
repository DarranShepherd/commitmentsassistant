using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Models;

namespace CommitmentsAssistant.Tests;

/// <summary>Shared fixtures. No real Work content — all messages are invented.</summary>
internal static class TestData
{
    public static readonly CurrentUser Alex = new(
        UserId: "alex-id",
        DisplayName: "Alex Example",
        Email: "alex@example.com",
        Aliases: new[] { "Alex" });

    public static readonly Participant AlexP = new("alex@example.com", "Alex Example");
    public static readonly Participant Alice = new("alice@example.com", "Alice Example");
    public static readonly Participant Bot = new("noreply@build.example.com", "Build Bot");

    public static CommunicationItem Message(
        string body,
        Participant? sender = null,
        CommunicationSource source = CommunicationSource.OutlookInbox,
        string? subject = null,
        bool mentionsUser = false,
        bool sentByUser = false,
        string conversationId = "conv-1",
        string? externalId = null,
        DateTimeOffset? createdAt = null,
        IReadOnlyList<Participant>? recipients = null)
    {
        sender ??= sentByUser ? AlexP : Alice;
        return new CommunicationItem(
            Id: Guid.NewGuid(),
            Source: source,
            ExternalId: externalId ?? Guid.NewGuid().ToString("N"),
            ConversationId: conversationId,
            ParentExternalId: null,
            CreatedAt: createdAt ?? DateTimeOffset.Now,
            ModifiedAt: null,
            Sender: sender,
            Recipients: recipients ?? new[] { sentByUser ? Alice : AlexP },
            Subject: subject,
            PlainTextBody: body,
            MentionsCurrentUser: mentionsUser,
            SentByCurrentUser: sentByUser,
            CurrentUserParticipated: true,
            SourceUrl: new Uri("https://example.com/msg"),
            ContentHash: Guid.NewGuid().ToString("N"));
    }
}
