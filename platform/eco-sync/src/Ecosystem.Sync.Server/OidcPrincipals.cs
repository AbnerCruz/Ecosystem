using System.Collections.Concurrent;
using System.Security.Cryptography;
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
    /// <summary>Fixed keys. Ignored when <see cref="KeySource"/> is set.</summary>
    public IReadOnlyList<SecurityKey> SigningKeys { get; init; } = [];
    /// <summary>Keys that can change while the server runs (rotation), e.g. <see cref="JwksFileKeySource"/>.</summary>
    public ISigningKeySource? KeySource { get; init; }
    public TimeSpan ClockSkew { get; init; } = TimeSpan.FromSeconds(30);
    /// <summary>Asymmetric algorithms only: a shared-secret (HS*) token or an unsigned one is never accepted.</summary>
    public IReadOnlyList<string> Algorithms { get; init; } = [SecurityAlgorithms.RsaSha256, SecurityAlgorithms.EcdsaSha256];
    public int MaxTokenLength { get; init; } = 16 * 1024;
    /// <summary>JOSE <c>typ</c> of a JWT access token (RFC 9068 §4): an ID token or any other JWT from the same issuer is refused.</summary>
    public IReadOnlyList<string> AccessTokenTypes { get; init; } = ["at+jwt", "application/at+jwt"];
    /// <summary>RFC 9068 §2.2 profile: the claim naming the client (default <c>client_id</c>; a laboratory issuer that only emits <c>azp</c> can name that).</summary>
    public string ClientIdClaim { get; init; } = "client_id";
    /// <summary>RFC 9068 §2.2 profile: <c>jti</c> and <c>iat</c> are required (also what token revocation and audit key on).</summary>
    public bool RequireTokenIdAndIssuedAt { get; init; } = true;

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
    private readonly ISigningKeySource _keys;

    /// <summary>Revocation is required, never silently off: a store with nothing revoked is the explicit "none yet".</summary>
    public OidcAccessTokenResolver(OidcResolverOptions options, ISpaceGrants grants, ISessionRevocations revocations)
    {
        ArgumentNullException.ThrowIfNull(grants);
        ArgumentNullException.ThrowIfNull(revocations);
        if (string.IsNullOrWhiteSpace(options.Issuer) || string.IsNullOrWhiteSpace(options.Audience) || options.AccessTokenTypes.Count == 0)
            throw new ArgumentException("issuer, audience and access token types are required", nameof(options));
        if (string.IsNullOrWhiteSpace(options.ClientIdClaim)) throw new ArgumentException("client id claim is required", nameof(options));
        _keys = options.KeySource ?? new StaticKeySource(options.SigningKeys);
        if (_keys.Current().Count == 0) throw new ArgumentException("at least one signing key is required", nameof(options));
        _options = options;
        _grants = grants;
        _revocations = revocations;
        _parameters = new TokenValidationParameters
        {
            ValidIssuer = options.Issuer,
            ValidAudience = options.Audience,
            IssuerSigningKeyResolver = (_, _, _, _) => _keys.Current(),   // read on every token: rotated keys apply without restart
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
        if (!jwt.TryGetPayloadValue<string>(_options.ClientIdClaim, out var client) || string.IsNullOrEmpty(client)) return null;
        if (_options.RequireTokenIdAndIssuedAt)
        {
            if (string.IsNullOrEmpty(jwt.Id) || !jwt.TryGetPayloadValue<long>("iat", out var iat)) return null;
            if (DateTimeOffset.FromUnixTimeSeconds(iat) > DateTimeOffset.UtcNow + _options.ClockSkew) return null;   // issued in the future
        }
        var sessionId = jwt.TryGetPayloadValue<string>("sid", out var sid) && !string.IsNullOrEmpty(sid) ? sid : null;
        var tokenId = string.IsNullOrEmpty(jwt.Id) ? null : jwt.Id;
        if (_revocations.IsRevoked(subject, sessionId, tokenId)) return null;
        return new Principal(subject, _grants.For(subject));
    }
}

/// <summary>Where the resolver reads the issuer's current signing keys, on every token.</summary>
public interface ISigningKeySource
{
    IReadOnlyList<SecurityKey> Current();
}

public sealed class StaticKeySource(IReadOnlyList<SecurityKey> keys) : ISigningKeySource
{
    public IReadOnlyList<SecurityKey> Current() => keys;
}

/// <summary>
/// A JWKS document the operator keeps up to date on disk (copied from the issuer). Checked at most every <c>checkEvery</c>;
/// a changed file replaces the keys, so a rotation needs no restart and a removed key stops verifying. An unreadable,
/// unparseable or keyless update is NOT applied: the last good keys stay and <see cref="LastError"/> says why. The first
/// load must succeed (fail closed at start). Does no network fetch.
/// </summary>
public sealed class JwksFileKeySource : ISigningKeySource
{
    private readonly string _path;
    private readonly TimeSpan _checkEvery;
    private readonly object _lock = new();
    private IReadOnlyList<SecurityKey> _keys;
    private string _hash;
    private DateTime _checkedAt;

    public string? LastError { get; private set; }

    public JwksFileKeySource(string path, TimeSpan? checkEvery = null)
    {
        _path = path;
        _checkEvery = checkEvery ?? TimeSpan.FromSeconds(30);
        var text = File.ReadAllText(path);
        _keys = Parse(text) ?? throw new ArgumentException("JWKS sem chave de assinatura utilizável", nameof(path));
        _hash = Hash(text);
        _checkedAt = DateTime.UtcNow;
    }

    private static string Hash(string text) => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(text)));

    private static IReadOnlyList<SecurityKey>? Parse(string text)
    {
        try
        {
            var keys = OidcResolverOptions.KeysFromJwks(text).Where(k => k is not SymmetricSecurityKey && k is not JsonWebKey { Kty: "oct" }).ToList();
            return keys.Count == 0 ? null : keys;
        }
        catch (Exception) { return null; }   // any unreadable document is "no usable key"
    }

    public IReadOnlyList<SecurityKey> Current()
    {
        lock (_lock)
        {
            if (DateTime.UtcNow - _checkedAt < _checkEvery) return _keys;
            _checkedAt = DateTime.UtcNow;
            string text;
            try { text = File.ReadAllText(_path); }
            catch (IOException e) { LastError = e.Message; return _keys; }
            catch (UnauthorizedAccessException e) { LastError = e.Message; return _keys; }
            var hash = Hash(text);
            if (hash == _hash) return _keys;
            var parsed = Parse(text);
            if (parsed is null) { LastError = "JWKS novo sem chave utilizável; mantidas as chaves anteriores"; return _keys; }
            _keys = parsed;
            _hash = hash;
            LastError = null;
            return _keys;
        }
    }
}

/// <summary>
/// The issuer's JWKS fetched over HTTPS (http only on loopback, laboratory). Refetched at most every <c>refreshEvery</c>, in the
/// background of a request: a failed or keyless fetch keeps the last good keys (<see cref="LastError"/> says why). The first
/// fetch must succeed (<see cref="CreateAsync"/> fails closed). The address comes from the operator's configuration (or a
/// discovery document checked against the configured issuer), never from a token.
/// </summary>
public sealed class HttpJwksKeySource : ISigningKeySource
{
    private readonly HttpClient _http;
    private readonly Uri _jwksUri;
    private readonly TimeSpan _refreshEvery;
    private IReadOnlyList<SecurityKey> _keys;
    private DateTime _fetchedAt;
    private int _refreshing;

    public string? LastError { get; private set; }

    private HttpJwksKeySource(HttpClient http, Uri jwksUri, TimeSpan refreshEvery, IReadOnlyList<SecurityKey> keys)
    {
        _http = http; _jwksUri = jwksUri; _refreshEvery = refreshEvery; _keys = keys; _fetchedAt = DateTime.UtcNow;
    }

    public static async Task<HttpJwksKeySource> CreateAsync(HttpClient http, Uri jwksUri, TimeSpan? refreshEvery, CancellationToken ct)
    {
        if (!(jwksUri.Scheme == Uri.UriSchemeHttps || (jwksUri.Scheme == Uri.UriSchemeHttp && jwksUri.IsLoopback)))
            throw new ArgumentException("JWKS só por https (http apenas em loopback)", nameof(jwksUri));
        var keys = await FetchAsync(http, jwksUri, ct) ?? throw new ArgumentException("JWKS sem chave de assinatura utilizável", nameof(jwksUri));
        return new HttpJwksKeySource(http, jwksUri, refreshEvery ?? TimeSpan.FromMinutes(5), keys);
    }

    private static async Task<IReadOnlyList<SecurityKey>?> FetchAsync(HttpClient http, Uri uri, CancellationToken ct)
    {
        try
        {
            using var response = await http.GetAsync(uri, ct);
            if (!response.IsSuccessStatusCode) return null;
            var text = await response.Content.ReadAsStringAsync(ct);
            if (text.Length > 256 * 1024) return null;
            var keys = OidcResolverOptions.KeysFromJwks(text).Where(k => k is not SymmetricSecurityKey && k is not JsonWebKey { Kty: "oct" }).ToList();
            return keys.Count == 0 ? null : keys;
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return null; }
    }

    /// <summary>Waits for a refetch now (tests, or an operator signal after a rotation). True when new keys were applied.</summary>
    public async Task<bool> RefreshNowAsync(CancellationToken ct)
    {
        var keys = await FetchAsync(_http, _jwksUri, ct);
        _fetchedAt = DateTime.UtcNow;
        if (keys is null) { LastError = "JWKS indisponível ou sem chave; mantidas as chaves anteriores"; return false; }
        _keys = keys;
        LastError = null;
        return true;
    }

    public IReadOnlyList<SecurityKey> Current()
    {
        if (DateTime.UtcNow - _fetchedAt >= _refreshEvery && Interlocked.CompareExchange(ref _refreshing, 1, 0) == 0)
            _ = Task.Run(async () => { try { await RefreshNowAsync(CancellationToken.None); } finally { Volatile.Write(ref _refreshing, 0); } });
        return _keys;
    }
}
