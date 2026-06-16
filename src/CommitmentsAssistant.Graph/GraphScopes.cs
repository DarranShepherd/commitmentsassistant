namespace CommitmentsAssistant.Graph;

public static class GraphScopes
{
    /// <summary>
    /// Delegated scopes only. offline_access / openid / profile are added implicitly by MSAL.
    /// No application-wide (tenant) permissions are ever requested.
    /// </summary>
    public static readonly string[] Delegated =
    {
        "User.Read",
        "Mail.Read",
        "Chat.Read",
        "ChannelMessage.Read.All",
        "Team.ReadBasic.All",
        "Channel.ReadBasic.All",
        // Finished-meeting review: read the calendar to find meetings, resolve the online
        // meeting, and read its transcript. Delegated transcript access is available to users
        // on the meeting's calendar invite; entitlement gaps surface as per-meeting 403s.
        "Calendars.Read",
        "OnlineMeetings.Read",
        "OnlineMeetingTranscript.Read.All"
    };
}
