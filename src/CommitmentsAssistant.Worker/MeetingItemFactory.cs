using System.Text;
using CommitmentsAssistant.Domain;
using CommitmentsAssistant.Domain.Models;
using CommitmentsAssistant.Domain.Text;

namespace CommitmentsAssistant.Worker;

/// <summary>A synthetic meeting communication plus the detection hints for its candidate.</summary>
/// <param name="Extract">A short verbatim extract shown on the rendered item to disambiguate it.</param>
/// <param name="Timestamp">Approximate time into the meeting the action was said (mm:ss), or null.</param>
internal sealed record MeetingCandidateSeed(
    CommunicationItem Item, List<string> Hints, bool Urgency, string? Extract, string? Timestamp);

/// <summary>
/// Turns a distilled <see cref="MeetingActionItem"/> into a synthetic
/// <see cref="CommunicationItem"/> so it flows through the ordinary classification pipeline.
/// All items from one meeting share a conversation id (<c>meeting:{id}</c>) so they are grouped.
/// </summary>
internal static class MeetingItemFactory
{
    public static MeetingCandidateSeed ToSeed(MeetingReview meeting, MeetingActionItem action, CurrentUser user)
    {
        var body = new StringBuilder(action.Statement.Trim());
        if (!string.IsNullOrWhiteSpace(action.EvidenceQuote))
            body.Append("\n\nQuoted from the meeting: \"").Append(action.EvidenceQuote!.Trim()).Append('"');
        var bodyText = body.ToString();

        var ownerIsUser = NameMatches(action.Owner, user);
        var mentionsUser = ownerIsUser
            || NameMatches(action.Counterparty, user)
            || NameMentionedInText(bodyText, user);

        var ownerName = string.IsNullOrWhiteSpace(action.Owner) ? null : action.Owner!.Trim();
        var sender = new Participant(
            ownerName ?? meeting.Organizer.Identifier,
            ownerName ?? meeting.Organizer.DisplayName);

        // Stable external id: meeting + a hash of the statement, so re-distilling never duplicates.
        var externalId = $"{meeting.MeetingId}:{MessageCleaner.ContentHash(action.Statement)[..16]}";

        // Prefer a direct SharePoint/Stream recording link when one exists. Otherwise: a recurring
        // series shares one join URL across occurrences, so it can't deep-link to a specific
        // finished occurrence — fall back to the per-occurrence Outlook link; one-off meetings keep
        // the join URL (the launcher re-routes it to the Teams recap).
        var sourceUrl = meeting.RecordingUrl
            ?? (meeting.IsRecurring && meeting.WebLink is not null ? meeting.WebLink : meeting.JoinUrl);

        var item = new CommunicationItem(
            Id: Guid.NewGuid(),
            Source: CommunicationSource.TeamsMeetingTranscript,
            ExternalId: externalId,
            ConversationId: $"meeting:{meeting.MeetingId}",
            ParentExternalId: null,
            CreatedAt: meeting.EndedAt,
            ModifiedAt: null,
            Sender: sender,
            Recipients: meeting.Attendees,
            Subject: meeting.Subject,
            PlainTextBody: bodyText,
            MentionsCurrentUser: mentionsUser,
            SentByCurrentUser: ownerIsUser,
            CurrentUserParticipated: true,
            SourceUrl: sourceUrl,
            ContentHash: MessageCleaner.ContentHash(bodyText));

        var hints = new List<string> { "extracted from a finished meeting (transcript and/or meeting chat)" };
        if (ownerName is not null) hints.Add($"the meeting attributed this action to: {ownerName}");
        if (!string.IsNullOrWhiteSpace(action.Counterparty)) hints.Add($"requested by / waiting on: {action.Counterparty!.Trim()}");

        return new MeetingCandidateSeed(item, hints, Urgency: false,
            Extract: CleanExtract(action.EvidenceQuote), Timestamp: CleanTimestamp(action.ApproxTimestamp));
    }

    /// <summary>Trims a transcript quote for display and caps it to the stored column length.</summary>
    private static string? CleanExtract(string? quote)
    {
        if (string.IsNullOrWhiteSpace(quote)) return null;
        var text = quote.Replace('\r', ' ').Replace('\n', ' ').Trim().Trim('"', '\'', '“', '”');
        if (text.Length == 0) return null;
        return text.Length <= 300 ? text : text[..300].TrimEnd() + "…";
    }

    /// <summary>Normalises the model's approximate timestamp (e.g. strips stray brackets/quotes).</summary>
    private static string? CleanTimestamp(string? stamp)
    {
        if (string.IsNullOrWhiteSpace(stamp)) return null;
        var text = stamp.Trim().Trim('[', ']', '"', '\'', ' ');
        return text.Length is 0 or > 32 ? null : text;
    }

    private static bool NameMatches(string? name, CurrentUser user)
    {
        if (string.IsNullOrWhiteSpace(name)) return false;
        foreach (var token in user.NameTokens)
        {
            if (token.Length < 2) continue;
            if (name.Contains(token, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }

    private static bool NameMentionedInText(string text, CurrentUser user)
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
