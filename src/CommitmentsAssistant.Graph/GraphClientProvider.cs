using CommitmentsAssistant.Domain.Abstractions;
using Microsoft.Graph;
using Microsoft.Kiota.Abstractions.Authentication;

namespace CommitmentsAssistant.Graph;

/// <summary>Adapts <see cref="IGraphAuthenticator"/> to a Kiota access-token provider.</summary>
internal sealed class DelegatedTokenProvider : IAccessTokenProvider
{
    private readonly IGraphAuthenticator _auth;
    public DelegatedTokenProvider(IGraphAuthenticator auth) => _auth = auth;

    public AllowedHostsValidator AllowedHostsValidator { get; } =
        new(new[] { "graph.microsoft.com" });

    public async Task<string> GetAuthorizationTokenAsync(
        Uri uri,
        Dictionary<string, object>? additionalAuthenticationContext = null,
        CancellationToken cancellationToken = default)
    {
        var token = await _auth.GetAccessTokenAsync(cancellationToken);
        return token ?? throw new InvalidOperationException("interaction_required: no delegated token available");
    }
}

/// <summary>Lazily builds a <see cref="GraphServiceClient"/> using the delegated token.</summary>
public sealed class GraphClientProvider
{
    private readonly IGraphAuthenticator _auth;
    private GraphServiceClient? _client;

    public GraphClientProvider(IGraphAuthenticator auth) => _auth = auth;

    public GraphServiceClient Client
    {
        get
        {
            _client ??= new GraphServiceClient(
                new BaseBearerTokenAuthenticationProvider(new DelegatedTokenProvider(_auth)));
            return _client;
        }
    }
}
