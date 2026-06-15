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
        "Channel.ReadBasic.All"
    };
}
