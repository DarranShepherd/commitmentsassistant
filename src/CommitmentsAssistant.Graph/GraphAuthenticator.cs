using CommitmentsAssistant.Domain.Abstractions;
using CommitmentsAssistant.Domain.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Extensions.Msal;

namespace CommitmentsAssistant.Graph;

/// <summary>
/// Delegated MSAL authentication for the single signed-in Microsoft 365 user. The token
/// cache is persisted securely for the current Windows user (DPAPI via MSAL.Extensions).
/// </summary>
public sealed class GraphAuthenticator : IGraphAuthenticator
{
    private const string CacheFileName = "msal_cache.bin";

    private readonly IConfigurationStore _config;
    private readonly ILogger<GraphAuthenticator> _logger;
    private readonly string _cacheDir;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private IPublicClientApplication? _app;
    private string? _builtClientId;
    private string? _builtTenantId;

    public GraphAuthenticator(IConfigurationStore config, ILogger<GraphAuthenticator> logger, string cacheDirectory)
    {
        _config = config;
        _logger = logger;
        _cacheDir = cacheDirectory;
        Directory.CreateDirectory(_cacheDir);
    }

    public AuthStatus Status { get; private set; } = AuthStatus.SignedOut;
    public event EventHandler<AuthStatus>? StatusChanged;
    public IReadOnlyList<string> Scopes => GraphScopes.Delegated;

    private void SetStatus(AuthStatus status)
    {
        Status = status;
        StatusChanged?.Invoke(this, status);
    }

    private async Task<IPublicClientApplication?> GetAppAsync()
    {
        var g = _config.Current.Graph;
        if (string.IsNullOrWhiteSpace(g.ClientId) || string.IsNullOrWhiteSpace(g.TenantId))
        {
            _logger.LogInformation("Graph client/tenant not configured");
            return null;
        }

        if (_app is not null && _builtClientId == g.ClientId && _builtTenantId == g.TenantId)
            return _app;

        var app = PublicClientApplicationBuilder
            .Create(g.ClientId)
            .WithAuthority(AzureCloudInstance.AzurePublic, g.TenantId)
            .WithRedirectUri("http://localhost")
            .Build();

        // Persist the token cache encrypted for the current Windows user.
        var storage = new StorageCreationPropertiesBuilder(CacheFileName, _cacheDir).Build();
        var cacheHelper = await MsalCacheHelper.CreateAsync(storage);
        cacheHelper.RegisterCache(app.UserTokenCache);

        _app = app;
        _builtClientId = g.ClientId;
        _builtTenantId = g.TenantId;
        return app;
    }

    public async Task<AuthStatus> AcquireSilentAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var app = await GetAppAsync();
            if (app is null) { SetStatus(AuthStatus.SignedOut); return Status; }

            var accounts = await app.GetAccountsAsync();
            var account = accounts.FirstOrDefault();
            if (account is null)
            {
                SetStatus(new AuthStatus(AuthState.InteractionRequired, null, null));
                return Status;
            }

            try
            {
                var result = await app.AcquireTokenSilent(GraphScopes.Delegated, account)
                    .ExecuteAsync(cancellationToken);
                SetStatus(new AuthStatus(AuthState.SignedIn, UserFrom(result), null));
            }
            catch (MsalUiRequiredException)
            {
                SetStatus(new AuthStatus(AuthState.InteractionRequired, null, null));
            }
            return Status;
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Silent token acquisition failed: {Message}", ex.Message);
            SetStatus(new AuthStatus(AuthState.Error, null, ex.Message));
            return Status;
        }
        finally { _gate.Release(); }
    }

    public async Task<AuthStatus> SignInInteractiveAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var app = await GetAppAsync();
            if (app is null)
            {
                SetStatus(new AuthStatus(AuthState.Error, null, "Graph client/tenant not configured"));
                return Status;
            }

            var result = await app.AcquireTokenInteractive(GraphScopes.Delegated)
                .WithUseEmbeddedWebView(false)
                .ExecuteAsync(cancellationToken);
            SetStatus(new AuthStatus(AuthState.SignedIn, UserFrom(result), null));
            return Status;
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Interactive sign-in failed: {Message}", ex.Message);
            SetStatus(new AuthStatus(AuthState.Error, null, ex.Message));
            return Status;
        }
        finally { _gate.Release(); }
    }

    public async Task SignOutAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var app = await GetAppAsync();
            if (app is not null)
            {
                foreach (var account in await app.GetAccountsAsync())
                    await app.RemoveAsync(account);
            }
            SetStatus(AuthStatus.SignedOut);
        }
        finally { _gate.Release(); }
    }

    public async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        var app = await GetAppAsync();
        if (app is null) return null;

        var accounts = await app.GetAccountsAsync();
        var account = accounts.FirstOrDefault();
        if (account is null)
        {
            SetStatus(new AuthStatus(AuthState.InteractionRequired, null, null));
            return null;
        }

        try
        {
            var result = await app.AcquireTokenSilent(GraphScopes.Delegated, account)
                .ExecuteAsync(cancellationToken);
            return result.AccessToken;
        }
        catch (MsalUiRequiredException)
        {
            SetStatus(new AuthStatus(AuthState.InteractionRequired, null, null));
            return null;
        }
    }

    private static CurrentUser UserFrom(AuthenticationResult result)
    {
        var account = result.Account;
        var name = result.ClaimsPrincipal?.FindFirst("name")?.Value ?? account?.Username ?? "the current user";
        var oid = result.UniqueId ?? account?.HomeAccountId?.ObjectId ?? "";
        var email = account?.Username ?? "";
        var aliases = new List<string>();
        var first = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(first)) aliases.Add(first);
        return new CurrentUser(oid, name, email, aliases);
    }
}
