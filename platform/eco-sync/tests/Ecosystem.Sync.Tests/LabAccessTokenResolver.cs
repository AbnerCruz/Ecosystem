using System.Collections.Concurrent;
using System.Text.Json;
using Ecosystem.Sync.Server;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Ecosystem.Sync.Tests;

// P10 lab only. One pinned issuer and public key per isolated grant and revocation domain.
// Derived from c892fe99. No discovery, key download or operational registration.
/// <summary>Domain authorization: which spaces a subject may read or write. Nothing here comes from the token.</summary>
internal interface ISpaceGrants
{
    IReadOnlyDictionary<string, SpaceAccess> For(string subject);
}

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
internal interface ISessionRevocations
{
    bool IsRevoked(string subject, string? sessionId, string? tokenId);
}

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
    private readonly JsonWebTokenHandler _handler = new() { MapInboundClaims = false };
    private readonly TokenValidationParameters _parameters;
    private readonly HashSet<string> _clients;
    private readonly ISpaceGrants _grants;
    private readonly ISessionRevocations _revocations;

    public LabAccessTokenResolver(string issuer, string audience, RsaSecurityKey publicKey,
        IEnumerable<string> clients, ISpaceGrants grants, ISessionRevocations revocations)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(audience);
        ArgumentNullException.ThrowIfNull(publicKey);
        if (publicKey.KeySize < 2048 || publicKey.PrivateKeyStatus != PrivateKeyStatus.DoesNotExist)
            throw new ArgumentException("Expected a pinned public RSA key", nameof(publicKey));
        _clients = new(clients, StringComparer.Ordinal);
        if (_clients.Count == 0 || _clients.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Explicit lab clients required", nameof(clients));
        _grants = grants ?? throw new ArgumentNullException(nameof(grants));
        _revocations = revocations ?? throw new ArgumentNullException(nameof(revocations));
        _parameters = new TokenValidationParameters
        {
            ValidIssuer = issuer, ValidAudience = audience, IssuerSigningKey = publicKey,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ValidTypes = ["at+jwt", "application/at+jwt"],
            IgnoreTrailingSlashWhenValidatingAudience = false,
            ValidateIssuer = true, ValidateAudience = true, ValidateLifetime = true,
            ValidateIssuerSigningKey = true, RequireExpirationTime = true, RequireSignedTokens = true,
            ClockSkew = TimeSpan.Zero
        };
    }

    public async ValueTask<Principal?> ResolveAsync(string bearerToken, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(bearerToken) || bearerToken.Length > 16 * 1024) return null;
        TokenValidationResult result;
        try { result = await _handler.ValidateTokenAsync(bearerToken, _parameters); }
        catch (Exception e) when (e is ArgumentException or SecurityTokenException or FormatException) { return null; }
        if (!result.IsValid || result.SecurityToken is not JsonWebToken jwt) return null;

        // Inspect original JSON types after signature validation. No string coercion or azp fallback.
        JsonElement claims;
        try
        {
            claims = JsonElement.Parse(Base64UrlEncoder.DecodeBytes(jwt.EncodedPayload),
                new JsonDocumentOptions { AllowDuplicateProperties = false });
        }
        catch (JsonException) { return null; }
        if (claims.ValueKind != JsonValueKind.Object) return null;
        string? Text(string name) => claims.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString() : null;
        var sub = Text("sub");
        var jti = Text("jti");
        var sid = Text("sid");
        if (string.IsNullOrWhiteSpace(sub) || string.IsNullOrWhiteSpace(jti) ||
            (claims.TryGetProperty("sid", out _) && string.IsNullOrWhiteSpace(sid)) ||
            Text("client_id") is not { } client || !_clients.Contains(client) ||
            !claims.TryGetProperty("exp", out var expiry) || expiry.ValueKind != JsonValueKind.Number ||
            !expiry.TryGetInt64(out _) ||
            !claims.TryGetProperty("iat", out var issued) || issued.ValueKind != JsonValueKind.Number ||
            !issued.TryGetInt64(out var seconds) || seconds > DateTimeOffset.UtcNow.ToUnixTimeSeconds()) return null;
        ct.ThrowIfCancellationRequested();
        if (_revocations.IsRevoked(sub, sid, jti)) return null;
        return new Principal(sub, _grants.For(sub));
    }
}
