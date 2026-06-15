using CommitmentsAssistant.Domain.Models;

namespace CommitmentsAssistant.Domain.Abstractions;

public enum AuthState
{
    SignedOut,
    SignedIn,
    InteractionRequired,
    Error
}

public sealed record AuthStatus(AuthState State, CurrentUser? User, string? Error)
{
    public static AuthStatus SignedOut { get; } = new(AuthState.SignedOut, null, null);
}

/// <summary>
/// Delegated MSAL authentication for the single signed-in Microsoft 365 user.
/// Token cache is persisted securely for the current Windows user (DPAPI).
/// </summary>
public interface IGraphAuthenticator
{
    AuthStatus Status { get; }
    event EventHandler<AuthStatus>? StatusChanged;

    /// <summary>The delegated scopes requested by the app.</summary>
    IReadOnlyList<string> Scopes { get; }

    /// <summary>Attempt silent acquisition; falls back to InteractionRequired.</summary>
    Task<AuthStatus> AcquireSilentAsync(CancellationToken cancellationToken);

    /// <summary>First-time / re-consent interactive login.</summary>
    Task<AuthStatus> SignInInteractiveAsync(CancellationToken cancellationToken);

    /// <summary>Sign out and clear the local token cache for this account.</summary>
    Task SignOutAsync(CancellationToken cancellationToken);

    /// <summary>Acquire an access token, silently if possible. Null when interaction is required.</summary>
    Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken);
}
