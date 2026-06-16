namespace CommitmentsAssistant.Domain.Configuration;

/// <summary>
/// Root user-editable configuration, persisted as JSON under
/// %LOCALAPPDATA%\CommitmentsAssistant\config.json.
/// Secrets and token caches are NEVER stored here.
/// </summary>
public sealed class AppConfiguration
{
    public GraphConfiguration Graph { get; set; } = new();
    public ObsidianConfiguration Obsidian { get; set; } = new();
    public LmStudioConfiguration LmStudio { get; set; } = new();
    public ProcessingConfiguration Processing { get; set; } = new();
    public StaleRequestConfiguration StaleRequests { get; set; } = new();

    /// <summary>Set once the first-run wizard has completed successfully.</summary>
    public bool SetupCompleted { get; set; }

    /// <summary>When false the background scheduler will not run scans.</summary>
    public bool ScanningEnabled { get; set; } = true;
}

public sealed class GraphConfiguration
{
    public string TenantId { get; set; } = "";
    public string ClientId { get; set; } = "";

    /// <summary>Allow-list of Teams channels the app is permitted to read.</summary>
    public List<TeamsChannelRef> IncludedTeamsChannels { get; set; } = new();

    public int PollIntervalMinutes { get; set; } = 30;
    public int InitialLookbackDays { get; set; } = 14;

    /// <summary>Whether to ingest Outlook mail.</summary>
    public bool IncludeOutlook { get; set; } = true;

    /// <summary>Whether to ingest Teams one-to-one and group chats.</summary>
    public bool IncludeTeamsChats { get; set; } = true;

    /// <summary>
    /// Whether to review finished Teams meetings (transcript + meeting chat). Requires the
    /// additional delegated scopes (Calendars.Read, OnlineMeetings.Read,
    /// OnlineMeetingTranscript.Read.All) granted at sign-in.
    /// </summary>
    public bool IncludeTeamsMeetings { get; set; } = true;

    /// <summary>How far back (days) to look for finished meetings on the user's calendar.</summary>
    public int MeetingLookbackDays { get; set; } = 7;
}

public sealed class TeamsChannelRef
{
    public string TeamId { get; set; } = "";
    public string ChannelId { get; set; } = "";
    public string DisplayName { get; set; } = "";
}

public sealed class ObsidianConfiguration
{
    public string VaultPath { get; set; } = "";
    public string DailyNotesFolder { get; set; } = "Work/Daily Notes";
    public string DailyNoteFormat { get; set; } = "yyyy-MM-dd.md";
    public string InboxNotePath { get; set; } = "Work/AI Commitments Inbox.md";
    public string NowNotePath { get; set; } = "Work/Now.md";
    public string NextUpNotePath { get; set; } = "Work/Next Up.md";

    public List<string> FilesToIndex { get; set; } = new()
    {
        "Work/Daily Notes",
        "Work/Now.md",
        "Work/Next Up.md",
        "Work/Backlog.md"
    };

    /// <summary>How many timestamped backups to keep per managed file.</summary>
    public int BackupRetentionCount { get; set; } = 10;

    /// <summary>Recent daily notes to index, in days.</summary>
    public int DailyNoteIndexDays { get; set; } = 30;
}

public sealed class LmStudioConfiguration
{
    public string BaseUrl { get; set; } = "http://localhost:1234/v1";
    public string SelectedModel { get; set; } = "";
    public int TimeoutSeconds { get; set; } = 120;

    /// <summary>
    /// When false (default) only loopback endpoints are permitted. Setting this to
    /// true is an explicit opt-in required to talk to a non-loopback LM Studio host.
    /// </summary>
    public bool AllowNonLoopbackEndpoint { get; set; }
}

public sealed class ProcessingConfiguration
{
    public double UrgentConfidenceThreshold { get; set; } = 0.9;
    public double AutomaticDailyNoteThreshold { get; set; } = 0.9;
    public double AutomaticNowSoonThreshold { get; set; } = 0.92;
    public int CandidateRetentionDays { get; set; } = 90;
    public int RawMessageRetentionDays { get; set; } = 30;
    public int ConversationSettlingMinutes { get; set; } = 30;

    /// <summary>
    /// Maximum characters of meeting transcript sent to the Stage-1 distiller in one model
    /// call. Larger transcripts are split into overlapping chunks of roughly this size.
    /// </summary>
    public int MeetingTranscriptChunkChars { get; set; } = 12000;

    /// <summary>Max completion tokens the Stage-1 meeting distiller may produce per chunk.</summary>
    public int MeetingDistillMaxTokens { get; set; } = 1500;

    /// <summary>Minimum minutes between any two Windows notifications.</summary>
    public int NotificationThrottleMinutes { get; set; } = 5;
}

/// <summary>
/// Stale-request thresholds (in hours) that vary by communication context.
/// </summary>
public sealed class StaleRequestConfiguration
{
    public int DirectChatHours { get; set; } = 24;
    public int GroupChatHours { get; set; } = 48;
    public int ChannelMentionHours { get; set; } = 48;
    public int DirectEmailHours { get; set; } = 24;
    public int SentCommitmentHours { get; set; } = 72;
    public int PriorityContactHours { get; set; } = 8;

    /// <summary>Priority senders: email addresses or Entra user IDs (case-insensitive).</summary>
    public List<string> PriorityContacts { get; set; } = new();
}
