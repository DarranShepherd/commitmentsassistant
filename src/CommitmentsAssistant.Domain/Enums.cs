namespace CommitmentsAssistant.Domain;

public enum CommunicationSource
{
    OutlookInbox,
    OutlookSent,
    TeamsOneToOneChat,
    TeamsGroupChat,
    TeamsChannel,

    /// <summary>
    /// An action item distilled from a finished Teams meeting (its transcript and/or
    /// meeting chat). Appended last so existing persisted integer values are unchanged.
    /// </summary>
    TeamsMeetingTranscript
}

/// <summary>Classification types returned by the language model.</summary>
public enum ClassificationType
{
    ExplicitRequest,
    ExplicitCommitment,
    PossibleAction,
    MissedReply,
    WaitingOnOther,
    Resolved,
    Informational
}

/// <summary>
/// Where a classified item should be routed. The model may NOT choose Backlog;
/// Backlog placement is a manual planning decision.
/// </summary>
public enum Destination
{
    Daily,
    Now,
    Soon,
    Inbox,
    None
}

/// <summary>
/// Action priority. P1 is the highest. Suggested by the classifier and overridable in the UI.
/// Values are ordered so the lowest integer is the most important.
/// </summary>
public enum Priority
{
    P1,
    P2,
    P3
}

public enum CandidateStatus
{
    /// <summary>Detected deterministically, awaiting settling/classification.</summary>
    Pending,
    /// <summary>Within the conversation settling window.</summary>
    Settling,
    /// <summary>Sent to the classifier.</summary>
    Classified,
    /// <summary>Written to Obsidian (inbox or a funnel note).</summary>
    Written,
    /// <summary>Determined to already be represented by an existing task/candidate.</summary>
    AlreadyRepresented,
    /// <summary>Model said no action / discarded.</summary>
    Discarded,
    /// <summary>User dismissed the suggestion.</summary>
    Dismissed,
    /// <summary>User marked the underlying work done.</summary>
    Done,
    /// <summary>Classification failed (malformed model output etc.).</summary>
    Failed
}

public enum ConversationState
{
    Open,
    AwaitingCurrentUser,
    AwaitingOther,
    Resolved
}

public enum NotificationOutcome
{
    Sent,
    SuppressedAlreadyNotified,
    SuppressedThrottled,
    SuppressedNotUrgent,
    SuppressedHasTask,
    SuppressedNotOwner,
    SuppressedResolved,
    Failed
}

public enum UserDecisionKind
{
    Dismiss,
    MarkDone,
    MarkAlreadyCovered,
    MoveToDaily,
    MoveToNow,
    MoveToSoon,
    SetPriorityP1,
    SetPriorityP2,
    SetPriorityP3
}

/// <summary>Visual state surfaced by the tray icon.</summary>
public enum TrayStatus
{
    Normal,
    Paused,
    AuthenticationRequired,
    Processing,
    Error
}

/// <summary>How a candidate was matched to an existing task/candidate.</summary>
public enum MatchMethod
{
    None,
    SourceIdentifier,
    SourceUrl,
    Conversation,
    TitleSimilarity,
    Semantic,
    ModelAdjudication
}
