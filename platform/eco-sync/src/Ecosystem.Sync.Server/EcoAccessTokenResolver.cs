using System.Text.Json;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Ecosystem.Sync.Server;

/// <summary>
/// Creates a non-listening resolver from trusted host configuration and independent authorization authorities.
/// Signing keys are a pinned snapshot: a host must replace the resolver to apply a trusted rotation.
/// </summary>
public sealed class EcoAccessTokenResolver : IPrincipalResolver, IReadinessProbe
{
    private readonly JsonWebTokenHandler _handler = new() { MapInboundClaims = false };
    private readonly TokenValidationParameters _parameters;
    private readonly HashSet<string> _clients;
    internal bool RequireNumaAccessToken { get; init; }
    private readonly ISpaceGrants _grants;
    private readonly ISessionRevocations _revocations;

    public EcoAccessTokenResolver(string issuer, string audience, IEnumerable<RsaSecurityKey> publicKeys,
        IEnumerable<string> clients, ISpaceGrants grants, ISessionRevocations revocations)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(audience);
        if (!Uri.TryCreate(issuer, UriKind.Absolute, out var origin) || origin.Scheme != Uri.UriSchemeHttps ||
            string.IsNullOrEmpty(origin.Host) || origin.UserInfo.Length != 0 || origin.Query.Length != 0 || origin.Fragment.Length != 0)
            throw new ArgumentException("An explicit HTTPS issuer without credentials, query or fragment is required.", nameof(issuer));
        ArgumentNullException.ThrowIfNull(publicKeys);
        var keys = publicKeys.Take(17).Select(key =>
        {
            ArgumentNullException.ThrowIfNull(key);
            if (key.KeySize < 2048 || key.PrivateKeyStatus != PrivateKeyStatus.DoesNotExist)
                throw new ArgumentException("Expected explicit public RSA keys.", nameof(publicKeys));
            ArgumentException.ThrowIfNullOrWhiteSpace(key.KeyId);
            var parameters = key.Rsa is not null ? key.Rsa.ExportParameters(false) : key.Parameters;
            return new RsaSecurityKey(parameters)
            {
                KeyId = key.KeyId
            };
        }).ToArray();
        if (keys.Length is < 1 or > 16 || keys.Select(key => key.KeyId).Distinct(StringComparer.Ordinal).Count() != keys.Length)
            throw new ArgumentException("Expected one to sixteen explicit public RSA keys.", nameof(publicKeys));
        _clients = new(clients, StringComparer.Ordinal);
        if (_clients.Count == 0 || _clients.Any(string.IsNullOrWhiteSpace))
            throw new ArgumentException("Explicit allowed clients required", nameof(clients));
        _grants = grants ?? throw new ArgumentNullException(nameof(grants));
        _revocations = revocations ?? throw new ArgumentNullException(nameof(revocations));
        _parameters = new TokenValidationParameters
        {
            ValidIssuer = issuer, ValidAudience = audience, IssuerSigningKeys = keys, TryAllIssuerSigningKeys = false,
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
        // The deployed Numa client has one resource audience, not a token shared
        // across applications. Accept both JWT encodings of a single audience.
        if (RequireNumaAccessToken && (jwt.Typ != "at+jwt" ||
            !claims.TryGetProperty("aud", out var audience) ||
            !(Text("aud") == _parameters.ValidAudience ||
              (audience.ValueKind == JsonValueKind.Array && audience.GetArrayLength() == 1 &&
               audience[0].ValueKind == JsonValueKind.String && audience[0].GetString() == _parameters.ValidAudience))))
            return null;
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
    public bool IsReady()
    {
        if (_grants is IReadinessProbe grants && !grants.IsReady()) return false;
        return ReferenceEquals(_grants, _revocations) ||
               _revocations is not IReadinessProbe revocations || revocations.IsReady();
    }
}
