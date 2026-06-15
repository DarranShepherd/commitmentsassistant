namespace CommitmentsAssistant.Domain.Models;

/// <summary>
/// A person involved in a communication. Identifier is an email address (Outlook)
/// or an Entra/AAD user id (Teams). Comparison is case-insensitive on Identifier.
/// </summary>
public sealed record Participant(string Identifier, string? DisplayName)
{
    public bool Matches(string? other) =>
        !string.IsNullOrWhiteSpace(other) &&
        string.Equals(Identifier, other, StringComparison.OrdinalIgnoreCase);
}
