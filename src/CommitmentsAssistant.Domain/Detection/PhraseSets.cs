using System.Text.RegularExpressions;

namespace CommitmentsAssistant.Domain.Detection;

/// <summary>
/// Isolated, unit-testable phrase and pattern sets used by deterministic detection.
/// Keeping them here means the rules can be reviewed and tested independently of any
/// message plumbing.
/// </summary>
public static class PhraseSets
{
    public static readonly string[] RequestPhrases =
    {
        "can you", "could you", "would you", "will you", "can we", "could we",
        "are you able", "do you mind", "any chance", "please could", "please can",
        "would you mind", "let me know", "could i get", "can i get", "i need you to",
        "we need you to", "happy to", "when you get a chance", "when you have a moment"
    };

    public static readonly string[] PoliteRequestWords = { "please" };

    /// <summary>Self-commitment phrases (only meaningful in messages SENT by the user).</summary>
    public static readonly string[] CommitmentPhrases =
    {
        "i'll", "i will", "i’ll", "ill ", "i need to", "i have to", "let me ",
        "i'm going to", "i am going to", "i shall", "will do", "i can ",
        "i'll come back", "i'll get back", "i'll send", "i'll look", "i'll review",
        "i'll sort", "i'll pick", "i'll take", "i'll chase", "i'll follow up",
        "i'll check", "leave it with me", "on it"
    };

    public static readonly string[] UrgencyWords =
    {
        "urgent", "asap", "a.s.a.p", "immediately", "critical", "right away",
        "as soon as possible", "time sensitive", "time-sensitive", "eod",
        "end of day", "cob", "blocker", "blocking", "production down", "prod down",
        "p1", "sev1", "sev 1", "high priority", "before the meeting", "by close of play"
    };

    /// <summary>Senders that indicate automated / non-human traffic.</summary>
    public static readonly string[] AutomatedSenderTokens =
    {
        "noreply", "no-reply", "donotreply", "do-not-reply", "no_reply",
        "notifications", "notification", "alerts", "alert@", "mailer", "automated",
        "jenkins", "buildbot", "teamcity", "github.com", "gitlab", "azuredevops",
        "atlassian", "jira", "confluence", "newsletter", "marketing", "bounce",
        "postmaster", "mailchimp", "sendgrid"
    };

    public static readonly Regex CalendarResponseSubject =
        new(@"^\s*(Accepted|Declined|Tentative|Cancell?ed|Canceled):", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static readonly string[] NewsletterMarkers =
    {
        "unsubscribe", "view this email in your browser", "manage preferences",
        "you are receiving this", "update your preferences"
    };

    public static readonly string[] BuildMarkers =
    {
        "build succeeded", "build failed", "build #", "pipeline succeeded",
        "pipeline failed", "deployment succeeded", "deployment failed",
        "run failed", "workflow run", "merge request", "pull request #"
    };

    /// <summary>
    /// Sender tokens that identify spam/quarantine/junk infrastructure (e.g. the Microsoft
    /// 365 quarantine digest). Mail from these addresses is never a personal action.
    /// </summary>
    public static readonly string[] QuarantineSenderTokens =
    {
        "quarantine@", "quarantine.", "messaging.microsoft.com",
        "protection.outlook.com", "spamprotection", "abuse@", "spam@"
    };

    /// <summary>Body/subject markers of a spam-quarantine or junk-mail digest/notification.</summary>
    public static readonly string[] QuarantineMarkers =
    {
        "in quarantine", "quarantined message", "quarantine notification",
        "messages are being held", "review these messages", "release this message",
        "block sender", "report as junk", "identified as spam", "marked as spam",
        "detected as spam", "your spam quarantine"
    };

    /// <summary>
    /// Cold sales / marketing / prospecting language, written from the seller's point of view.
    /// Only disqualifying for EXTERNAL senders the user has never corresponded with — internal
    /// colleagues and known contacts can use the same phrases legitimately.
    /// </summary>
    public static readonly string[] SolicitationMarkers =
    {
        "book a demo", "schedule a demo", "schedule a call", "hop on a call",
        "free trial", "free consultation", "no obligation", "special offer",
        "limited time offer", "limited-time offer", "exclusive offer", "boost your",
        "grow your business", "scale your team", "reduce your costs", "cut your costs",
        "lower your costs", "save up to", "increase your revenue", "outsource your",
        "offshore your", "offshoring", "nearshore", "we specialise in", "we specialize in",
        "partner with us", "interested in learning more", "would you be interested in",
        "let me know if you'd be interested", "let me know if you would be interested"
    };

    public static readonly Regex DeadlinePattern = new(
        @"\b(by|before|due|deadline)\b.{0,30}\b(eod|cob|today|tomorrow|tonight|this (week|afternoon|morning)|next week|monday|tuesday|wednesday|thursday|friday|saturday|sunday|\d{1,2}(:\d{2})?\s*(am|pm)?)\b",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static readonly Regex ExplicitDuePattern = new(
        @"\b(due|deadline)\b", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Markers that a later message completed/resolved an action.</summary>
    public static readonly string[] CompletionPhrases =
    {
        "done", "completed", "sorted", "finished", "all set", "that's done",
        "i've done", "i have done", "i've sent", "i have sent", "sent it",
        "resolved", "fixed", "deployed", "thanks, got it", "no longer needed",
        "ignore my last", "disregard", "sorted now", "all good now"
    };

    /// <summary>Markers that another person accepted ownership.</summary>
    public static readonly string[] OwnershipTransferPhrases =
    {
        "i'll take this", "i'll pick this up", "i've got this", "i can take",
        "leave it with me", "i'll handle", "i'll own", "assigning to me",
        "i'll deal with", "i'll sort this", "let me take"
    };

    public static bool ContainsAny(string haystack, IEnumerable<string> needles) =>
        needles.Any(n => haystack.Contains(n, StringComparison.OrdinalIgnoreCase));
}
