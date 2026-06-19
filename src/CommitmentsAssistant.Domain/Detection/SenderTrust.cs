using CommitmentsAssistant.Domain.Models;

namespace CommitmentsAssistant.Domain.Detection;

/// <summary>
/// Relationship signal for a message's sender. Supplied to <see cref="CandidateDetector"/>
/// so it can demote unsolicited outreach from strangers (cold sales, spam) without dropping
/// genuine first contact from real people. Computed by <see cref="SenderTrustEvaluator"/>,
/// which needs message history, so that the detector itself stays pure.
/// </summary>
public sealed record SenderTrust(bool IsInternalDomain, bool IsKnownCorrespondent)
{
    /// <summary>Permissive default — applies no trust-based suppression.</summary>
    public static readonly SenderTrust Trusted = new(IsInternalDomain: true, IsKnownCorrespondent: true);

    /// <summary>External sender the user has never corresponded with.</summary>
    public bool IsStranger => !IsInternalDomain && !IsKnownCorrespondent;
}

/// <summary>
/// Decides whether a message's sender is internal, a known correspondent, or a stranger.
/// "Known" means an address — or a non-public domain — the user has previously emailed.
/// Build once per scan from the user's sent history, then call <see cref="Evaluate"/> per item.
/// </summary>
public sealed class SenderTrustEvaluator
{
    // Domains where a single prior contact must NOT make the whole domain trusted, otherwise
    // emailing one person at gmail.com would trust every spammer using the same provider.
    private static readonly HashSet<string> PublicDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "gmail.com", "googlemail.com", "outlook.com", "hotmail.com", "live.com",
        "yahoo.com", "yahoo.co.uk", "icloud.com", "me.com", "aol.com",
        "protonmail.com", "proton.me", "gmx.com", "msn.com"
    };

    private readonly HashSet<string> _internalDomains = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _knownAddresses = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _knownDomains = new(StringComparer.OrdinalIgnoreCase);

    public SenderTrustEvaluator(CurrentUser user, IEnumerable<string> knownCorrespondentAddresses)
    {
        foreach (var d in DomainsOf(user))
            _internalDomains.Add(d);

        foreach (var raw in knownCorrespondentAddresses)
        {
            var addr = Normalize(raw);
            if (addr is null) continue;
            _knownAddresses.Add(addr);
            var domain = DomainOf(addr);
            if (domain is not null && !PublicDomains.Contains(domain))
                _knownDomains.Add(domain);
        }
    }

    public SenderTrust Evaluate(CommunicationItem item)
    {
        // Only email senders carry a domain identity. Teams/opaque ids have no '@', so they are
        // treated as trusted — trust-based suppression only ever applies to inbound email.
        var addr = Normalize(item.Sender.Identifier);
        var domain = DomainOf(addr);
        if (addr is null || domain is null)
            return SenderTrust.Trusted;

        var internalDomain = _internalDomains.Contains(domain);
        var known = _knownAddresses.Contains(addr) || _knownDomains.Contains(domain);
        return new SenderTrust(internalDomain, known);
    }

    private static IEnumerable<string> DomainsOf(CurrentUser user)
    {
        var primary = DomainOf(Normalize(user.Email));
        if (primary is not null) yield return primary;
        foreach (var alias in user.Aliases)
        {
            var d = DomainOf(Normalize(alias));
            if (d is not null) yield return d;
        }
    }

    private static string? Normalize(string? identifier)
    {
        if (string.IsNullOrWhiteSpace(identifier)) return null;
        var s = identifier.Trim();
        // Unwrap a "Display Name <addr>" form if present.
        var lt = s.IndexOf('<');
        var gt = s.IndexOf('>');
        if (lt >= 0 && gt > lt) s = s[(lt + 1)..gt].Trim();
        return s.Contains('@') ? s.ToLowerInvariant() : null;
    }

    private static string? DomainOf(string? address)
    {
        if (string.IsNullOrWhiteSpace(address)) return null;
        var at = address.LastIndexOf('@');
        return at >= 0 && at < address.Length - 1 ? address[(at + 1)..] : null;
    }
}
