using System.Collections.Concurrent;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Ecosystem.Sync.Server;

// P10 (#1113), CANDIDATE FOR THE LABORATORY. It does not choose an identity provider, a database or a host (DEC-0074 stays
// open): it accepts access tokens from ANY standard OIDC issuer the operator configures (Keycloak, ZITADEL, OpenIddict...).
// Authentication and authorization are separate (eco-technical-foundation/12): the token only says WHO is calling (issuer +
// stable subject + audience); WHICH spaces that subject may touch comes from the domain grant store, checked on every request.

/// <summary>What an access token must satisfy. Keys come from the issuer's JWKS (fetched and pinned by the operator).</summary>
public sealed record OidcResolverOptions
{
    /// <summary>Exact <c>iss</c> of the tokens.</summary>
    public required string Issuer { get; init; }
    /// <summary>The <c>aud</c> that names this service. A token minted for another service (another audience) is refused.</summary>
    public required string Audience { get; init; }
    public required IReadOnlyList<SecurityKey> SigningKeys { get; init; }
    public TimeSpan ClockSkew { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>Asymmetric algorithms only: a shared-secret (HS*) token or an unsigned one is never accepted.</summary>
    public IReadOnlyList<string> Algorithms { get; init; } = [SecurityAlgorithms.RsaSha256, SecurityAlgorithms.EcdsaSha256];
    public int MaxTokenLength { get; init; } = 16 * 1024;
    /// <summary>JOSE <c>typ</c> of a JWT access token (RFC 9068 §4): an ID token or any other JWT from the same issuer is refused.</summary>
    public IReadOnlyList<string> AccessTokenTypes { get; init; } = ["at+jwt", "application/at+jwt"];

    public static IReadOnlyList<SecurityKey> KeysFromJwks(string jwksJson) => new JsonWebKeySet(jwksJson).GetSigningKeys().ToList();
}

/// <summary>Domain authorization: which spaces a subject may read or write. Nothing here comes from the token.</summary>
public interface ISpaceGrants
{
    IReadOnlyDictionary<string, SpaceAccess> For(string subject);
}

/// <summary>In-memory grant store for the laboratory and tests. A revoked grant stops working on the next request.</summary>
public sealed class InMemorySpaceGrants : ISpaceGrants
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
public interface ISessionRevocations
{
    bool IsRevoked(string subject, string? sessionId, string? tokenId);
}

public sealed class InMemorySessionRevocations : ISessionRevocations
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

/// <summary>
/// Turns a signed OIDC access token into a principal: issuer, audience, lifetime and signature checked locally, then the
/// revocation list, then the grants of the subject. The principal id is the token's <c>sub</c>, stable across clients and
/// sessions of the same account. Any failure answers "no principal" (401); the reason is not echoed to the caller.
/// </summary>
public sealed class OidcAccessTokenResolver : IPrincipalResolver
{
    private readonly JsonWebTokenHandler _handler = new() { MapInboundClaims = false };
    private readonly TokenValidationParameters _parameters;
    private readonly OidcResolverOptions _options;
    private readonly ISpaceGrants _grants;
    private readonly ISessionRevocations _revocations;

    /// <summary>Revocation is required, never silently off: a store with nothing revoked is the explicit "none yet".</summary>
    public OidcAccessTokenResolver(OidcResolverOptions options, ISpaceGrants grants, ISessionRevocations revocations)
    {
        ArgumentNullException.ThrowIfNull(grants);
        ArgumentNullException.ThrowIfNull(revocations);
        if (string.IsNullOrWhiteSpace(options.Issuer) || string.IsNullOrWhiteSpace(options.Audience) || options.SigningKeys.Count == 0 || options.AccessTokenTypes.Count == 0)
            throw new ArgumentException("issuer, audience, access token types and at least one signing key are required", nameof(options));
        _options = options;
        _grants = grants;
        _revocations = revocations;
        _parameters = new TokenValidationParameters
        {
            ValidIssuer = options.Issuer,
            ValidAudience = options.Audience,
            IssuerSigningKeys = options.SigningKeys,
            ValidAlgorithms = options.Algorithms,
            ValidTypes = options.AccessTokenTypes,
            IgnoreTrailingSlashWhenValidatingAudience = false,   // the audience is matched exactly
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            RequireExpirationTime = true,
            RequireSignedTokens = true,
            ClockSkew = options.ClockSkew,
        };
    }

    public async ValueTask<Principal?> ResolveAsync(string bearerToken, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(bearerToken) || bearerToken.Length > _options.MaxTokenLength) return null;
        TokenValidationResult result;
        try { result = await _handler.ValidateTokenAsync(bearerToken, _parameters); }
        catch (Exception e) when (e is ArgumentException or SecurityTokenException or FormatException) { return null; }
        if (!result.IsValid || result.SecurityToken is not JsonWebToken jwt) return null;
        var subject = jwt.Subject;
        if (string.IsNullOrEmpty(subject)) return null;
        var sessionId = jwt.TryGetPayloadValue<string>("sid", out var sid) && !string.IsNullOrEmpty(sid) ? sid : null;
        var tokenId = string.IsNullOrEmpty(jwt.Id) ? null : jwt.Id;
        if (_revocations.IsRevoked(subject, sessionId, tokenId)) return null;
        return new Principal(subject, _grants.For(subject));
    }
}
