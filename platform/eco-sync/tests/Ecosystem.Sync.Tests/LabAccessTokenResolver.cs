using System.Collections.Concurrent;
using Ecosystem.Sync.Server;
using Microsoft.IdentityModel.Tokens;

namespace Ecosystem.Sync.Tests;

// P10 lab only. One pinned issuer and public key per isolated grant and revocation domain.
// Derived from c892fe99. No discovery, key download or operational registration.
/// <summary>Domain authorization: which spaces a subject may read or write. Nothing here comes from the token.</summary>
/// <summary>In-memory grant store for the laboratory and tests. A revoked grant stops working on the next request.</summary>
internal sealed class InMemorySpaceGrants : ISpaceGrants
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, SpaceAccess>> _grants = new(StringComparer.Ordinal);

    public InMemorySpaceGrants Grant(string subject, string space, SpaceAccess access)
    {
        _grants.GetOrAdd(subject, _ => new ConcurrentDictionary<string, SpaceAccess>(StringComparer.Ordinal))[space] = access;
        return this;
    }

    public bool Revoke(string subject, string space) => _grants.TryGetValue(subject, out var s) && s.TryRemove(space, out _);

    public IReadOnlyDictionary<string, SpaceAccess> For(string subject) =>
        _grants.TryGetValue(subject, out var s)
            ? new Dictionary<string, SpaceAccess>(s, StringComparer.Ordinal)
            : new Dictionary<string, SpaceAccess>(StringComparer.Ordinal);
}

/// <summary>
/// Revocations the service must honour before the token expires (a signature alone stays valid until <c>exp</c>, as L14
/// observed). Ended sessions (<c>sid</c>), single tokens (<c>jti</c>) or a whole subject.
/// </summary>
internal sealed class InMemorySessionRevocations : ISessionRevocations
{
    private readonly ConcurrentDictionary<string, byte> _sessions = new(StringComparer.Ordinal), _tokens = new(StringComparer.Ordinal), _subjects = new(StringComparer.Ordinal);

    public void RevokeSession(string sessionId) => _sessions[sessionId] = 0;
    public void RevokeToken(string tokenId) => _tokens[tokenId] = 0;
    public void RevokeSubject(string subject) => _subjects[subject] = 0;

    public bool IsRevoked(string subject, string? sessionId, string? tokenId) =>
        _subjects.ContainsKey(subject)
        || (sessionId is not null && _sessions.ContainsKey(sessionId))
        || (tokenId is not null && _tokens.ContainsKey(tokenId));
}

internal sealed class LabAccessTokenResolver : IPrincipalResolver
{
    private readonly EcoAccessTokenResolver _resolver;

    public LabAccessTokenResolver(string issuer, string audience, RsaSecurityKey publicKey,
        IEnumerable<string> clients, ISpaceGrants grants, ISessionRevocations revocations)
        => _resolver = new EcoAccessTokenResolver(issuer, audience, [publicKey], clients, grants, revocations);

    public ValueTask<Principal?> ResolveAsync(string bearerToken, CancellationToken ct) =>
        _resolver.ResolveAsync(bearerToken, ct);
}
