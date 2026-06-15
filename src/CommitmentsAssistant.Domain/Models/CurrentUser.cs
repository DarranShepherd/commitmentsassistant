namespace CommitmentsAssistant.Domain.Models;

/// <summary>Identity of the single signed-in Microsoft 365 user.</summary>
public sealed record CurrentUser(
    string UserId,
    string DisplayName,
    string Email,
    IReadOnlyList<string> Aliases)
{
    public static CurrentUser Unknown { get; } =
        new("", "the current user", "", Array.Empty<string>());

    /// <summary>First-name tokens used for "Alex," style name detection.</summary>
    public IEnumerable<string> NameTokens
    {
        get
        {
            if (!string.IsNullOrWhiteSpace(DisplayName))
            {
                foreach (var part in DisplayName.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                    yield return part;
            }
            foreach (var alias in Aliases)
                if (!string.IsNullOrWhiteSpace(alias))
                    yield return alias;
        }
    }

    public bool IsCurrentUser(Participant p) =>
        p.Matches(UserId) || p.Matches(Email) || Aliases.Any(p.Matches);
}
