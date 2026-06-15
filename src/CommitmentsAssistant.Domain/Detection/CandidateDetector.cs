using CommitmentsAssistant.Domain.Models;

namespace CommitmentsAssistant.Domain.Detection;

/// <summary>
/// Deterministic, recall-favouring candidate detection. Decides whether a single
/// message is worth sending to the language model for precise classification.
/// Pure and fully unit-testable: no I/O, no external state.
/// </summary>
public sealed class CandidateDetector
{
    /// <summary>
    /// Evaluate one message in isolation (context-free). Conversation-level resolution
    /// is handled separately by <see cref="ConversationResolver"/>.
    /// </summary>
    public DetectionResult Evaluate(CommunicationItem item, CurrentUser user)
    {
        var body = item.PlainTextBody ?? string.Empty;
        var subject = item.Subject ?? string.Empty;
        var combined = subject + "\n" + body;

        var positives = new List<string>();
        var negatives = new List<string>();

        // ---- Hard negatives: disqualify regardless of positives ----
        if (string.IsNullOrWhiteSpace(body) && string.IsNullOrWhiteSpace(subject))
            return DetectionResult.NotACandidate("empty/reaction message");

        if (IsAutomatedSender(item.Sender))
            negatives.Add("automated sender");

        if (PhraseSets.CalendarResponseSubject.IsMatch(subject))
            negatives.Add("calendar response");

        if (PhraseSets.ContainsAny(combined, PhraseSets.NewsletterMarkers))
            negatives.Add("newsletter");

        if (PhraseSets.ContainsAny(combined, PhraseSets.BuildMarkers))
            negatives.Add("build/automation notification");

        var hardNegative =
            negatives.Contains("automated sender") ||
            negatives.Contains("calendar response") ||
            negatives.Contains("newsletter") ||
            negatives.Contains("build/automation notification");

        // ---- Positives ----
        var mentions = item.MentionsCurrentUser;
        if (mentions) positives.Add("direct mention of current user");

        if (UsesUserName(body, user)) positives.Add("addressed by name");

        var hasQuestion = body.Contains('?');
        var directQuestion = hasQuestion && (mentions || item.Recipients.Count <= 3 || UsesUserName(body, user));
        if (directQuestion && !item.SentByCurrentUser)
            positives.Add("direct question to current user");

        if (PhraseSets.ContainsAny(combined, PhraseSets.RequestPhrases))
            positives.Add("request/imperative language");

        if (PhraseSets.ContainsAny(combined, PhraseSets.PoliteRequestWords) && hasQuestion)
            positives.Add("polite request");

        var deadline = PhraseSets.DeadlinePattern.IsMatch(combined) ||
                       PhraseSets.ExplicitDuePattern.IsMatch(combined);
        if (deadline) positives.Add("explicit deadline");

        var urgency = PhraseSets.ContainsAny(combined, PhraseSets.UrgencyWords);
        if (urgency) positives.Add("urgency language");

        var selfCommitment = item.SentByCurrentUser &&
                             PhraseSets.ContainsAny(body, PhraseSets.CommitmentPhrases);
        if (selfCommitment) positives.Add("self-commitment phrase");

        // A question the user sent to others -> potential waiting-on / stale tracking.
        var sentQuestion = item.SentByCurrentUser && hasQuestion;
        if (sentQuestion) positives.Add("sent question awaiting reply");

        // ---- Decision (favour recall) ----
        bool isCandidate;
        if (hardNegative)
        {
            // Even automated traffic can rarely be a genuine assigned action, but the
            // spec treats these as negatives — suppress unless explicitly mentioned with
            // a request directed at the user.
            isCandidate = mentions && (directQuestion ||
                          PhraseSets.ContainsAny(combined, PhraseSets.RequestPhrases));
        }
        else
        {
            isCandidate = positives.Count > 0;
        }

        return new DetectionResult
        {
            IsCandidate = isCandidate,
            PositiveIndicators = positives,
            NegativeIndicators = negatives,
            UrgencySignal = urgency || deadline,
            SelfCommitmentSignal = selfCommitment,
            DirectQuestionSignal = directQuestion && !item.SentByCurrentUser
        };
    }

    private static bool IsAutomatedSender(Participant sender)
    {
        var id = sender.Identifier ?? string.Empty;
        var name = sender.DisplayName ?? string.Empty;
        return PhraseSets.AutomatedSenderTokens.Any(t =>
            id.Contains(t, StringComparison.OrdinalIgnoreCase) ||
            name.Contains(t, StringComparison.OrdinalIgnoreCase));
    }

    private static bool UsesUserName(string body, CurrentUser user)
    {
        foreach (var token in user.NameTokens)
        {
            if (token.Length < 2) continue;
            // "Alex," or "Hi Alex" — token followed by punctuation or at a word edge.
            var idx = body.IndexOf(token, StringComparison.OrdinalIgnoreCase);
            while (idx >= 0)
            {
                var after = idx + token.Length;
                var boundaryBefore = idx == 0 || !char.IsLetter(body[idx - 1]);
                var boundaryAfter = after >= body.Length || !char.IsLetter(body[after]);
                if (boundaryBefore && boundaryAfter)
                    return true;
                idx = body.IndexOf(token, idx + 1, StringComparison.OrdinalIgnoreCase);
            }
        }
        return false;
    }
}
