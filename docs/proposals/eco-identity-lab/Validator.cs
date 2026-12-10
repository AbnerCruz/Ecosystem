using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Security.Cryptography;

namespace EcoIdentityLab;

public enum SpaceAccess { Read, ReadWrite }
public sealed record Principal(string Id, IReadOnlyDictionary<string, SpaceAccess> Spaces, string SessionId);

/// <summary>Same shape as platform/eco-sync IPrincipalResolver (copied, not referenced: this lab owns only its folder).</summary>
public interface IPrincipalResolver { ValueTask<Principal?> ResolveAsync(string bearerToken, CancellationToken ct); }

/// <summary>
/// Resource-server side. Offline verification with a cached JWKS; revoked sessions come from a pulled feed refreshed
/// at most every <see cref="FeedMaxAge"/>. Worst-case acceptance of a revoked device = min(token exp, FeedMaxAge).
/// Fail closed: unknown kid, bad alg, bad aud/iss, expired, malformed -> null.
/// </summary>
public sealed class JwtPrincipalResolver : IPrincipalResolver
{
    private readonly string _iss, _aud;
    private readonly Func<DateTimeOffset> _now;
    private readonly Func<JsonObject> _fetchJwks;
    private readonly Func<(int, IReadOnlyCollection<string>)> _fetchFeed;
    private Dictionary<string, ECDsa> _keys = new();
    private HashSet<string> _revoked = new();
    private DateTimeOffset _jwksAt = DateTimeOffset.MinValue, _feedAt = DateTimeOffset.MinValue;
    public TimeSpan FeedMaxAge { get; init; } = TimeSpan.FromSeconds(30);
    public TimeSpan JwksMaxAge { get; init; } = TimeSpan.FromMinutes(10);
    public TimeSpan ClockSkew { get; init; } = TimeSpan.FromSeconds(30);
    public int JwksFetches { get; private set; }

    public JwtPrincipalResolver(string iss, string aud, Func<DateTimeOffset> now, Func<JsonObject> fetchJwks, Func<(int, IReadOnlyCollection<string>)> fetchFeed)
    { _iss = iss; _aud = aud; _now = now; _fetchJwks = fetchJwks; _fetchFeed = fetchFeed; }

    public ValueTask<Principal?> ResolveAsync(string token, CancellationToken ct) => ValueTask.FromResult(Validate(token));

    private void RefreshJwks() { _keys = Jwt.LoadJwks(_fetchJwks()); _jwksAt = _now(); JwksFetches++; }

    public Principal? Validate(string token)
    {
        try
        {
            if (string.IsNullOrEmpty(token) || token.Length > 8192) return null;
            var parts = token.Split('.');
            if (parts.Length != 3) return null;
            var header = JsonNode.Parse(B64.Dec(parts[0]))!.AsObject();
            // Algorithm is pinned by the verifier, never taken from the token (RFC 8725 3.1/3.2): no "none", no HS256-with-public-key.
            if (header["alg"]?.GetValue<string>() != "ES256") return null;
            if (header["typ"]?.GetValue<string>() != "at+jwt") return null; // RFC 9068, blocks confusion with other JWTs
            var kid = header["kid"]?.GetValue<string>();
            if (kid is null) return null;
            if (_jwksAt == DateTimeOffset.MinValue || _now() - _jwksAt > JwksMaxAge) RefreshJwks();
            if (!_keys.ContainsKey(kid)) { RefreshJwks(); if (!_keys.ContainsKey(kid)) return null; } // new key after rotation, once
            var sig = B64.Dec(parts[2]);
            if (!_keys[kid].VerifyData(Encoding.ASCII.GetBytes(parts[0] + "." + parts[1]), sig, HashAlgorithmName.SHA256)) return null;

            var c = JsonNode.Parse(B64.Dec(parts[1]))!.AsObject();
            if (c["iss"]?.GetValue<string>() != _iss) return null;
            if (!AudienceOk(c["aud"])) return null;
            var now = _now().ToUnixTimeSeconds();
            var skew = (long)ClockSkew.TotalSeconds;
            if (c["exp"] is null || now > c["exp"]!.GetValue<long>() + skew) return null;
            if (c["nbf"] is not null && now < c["nbf"]!.GetValue<long>() - skew) return null;
            var sub = c["sub"]?.GetValue<string>(); var sid = c["sid"]?.GetValue<string>();
            if (string.IsNullOrEmpty(sub) || string.IsNullOrEmpty(sid)) return null;

            if (_now() - _feedAt > FeedMaxAge) { _revoked = _fetchFeed().Item2.ToHashSet(); _feedAt = _now(); }
            if (_revoked.Contains(sid)) return null;

            var spaces = new Dictionary<string, SpaceAccess>(StringComparer.Ordinal);
            if (c["spaces"] is JsonObject so)
                foreach (var (k, v) in so)
                    spaces[k] = v?.GetValue<string>() switch { "rw" => SpaceAccess.ReadWrite, "r" => SpaceAccess.Read, _ => throw new FormatException() };
            return new Principal(sub, spaces, sid);
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException or CryptographicException or ArgumentException or NullReferenceException)
        { return null; }
    }

    // aud must be exactly our audience; an array is accepted only if it is [eco-sync] alone (no multi-audience tokens in this contract).
    private bool AudienceOk(JsonNode? a) => a switch
    {
        JsonValue v => v.TryGetValue<string>(out var s) && s == _aud,
        JsonArray arr => arr.Count == 1 && arr[0]?.GetValue<string>() == _aud,
        _ => false
    };
}
