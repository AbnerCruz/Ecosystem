using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace EcoIdentityLab;

public sealed record TokenPair(string AccessToken, string RefreshToken, int ExpiresIn);
public sealed class OAuthError(string code) : Exception(code) { public string Code { get; } = code; }
public sealed record DeviceSession(string Sid, string Sub, string DeviceName, DateTimeOffset CreatedAt, DateTimeOffset LastUsedAt, bool Revoked);

/// <summary>
/// Minimal in-memory authorization server: authorization code + PKCE (S256 only), loopback redirect (RFC 8252 7.3),
/// rotating refresh tokens with reuse detection (RFC 9700 4.14), per-device sessions, JWKS with key rotation.
/// LAB ONLY: no persistence, no real user authentication (the "user" is passed in), no rate limiting, no TLS.
/// </summary>
public sealed class Idp
{
    public const string Client = "eco-native"; // public client, no secret
    public string Issuer { get; } = "https://id.eco.invalid"; // placeholder issuer, never resolved
    public string Audience { get; } = "eco-sync";
    public TimeSpan AccessTtl { get; init; } = TimeSpan.FromMinutes(5);
    public TimeSpan RefreshTtl { get; init; } = TimeSpan.FromDays(30);
    public TimeSpan CodeTtl { get; init; } = TimeSpan.FromSeconds(60);

    private readonly Func<DateTimeOffset> _now;
    private readonly object _lock = new();
    private readonly List<(SigningKey Key, bool Published)> _keys = new();
    private readonly Dictionary<string, Code> _codes = new();
    private readonly Dictionary<string, RefreshRec> _refresh = new(); // key: sha256(token)
    private readonly Dictionary<string, Sess> _sessions = new();
    private readonly Dictionary<string, Dictionary<string, string>> _grants = new(); // sub -> space -> "r"|"rw"
    public int RevocationVersion { get; private set; }

    private sealed record Code(string Sub, string Device, string Challenge, string RedirectUri, DateTimeOffset Expires, bool Used);
    private sealed class RefreshRec { public string Sid = ""; public DateTimeOffset Expires; public bool Used; }
    private sealed class Sess { public string Sub = "", Device = ""; public DateTimeOffset Created, LastUsed; public bool Revoked; }

    public Idp(Func<DateTimeOffset> now) { _now = now; _keys.Add((new SigningKey(), true)); }

    public void SetGrants(string sub, params (string Space, string Access)[] g) =>
        _grants[sub] = g.ToDictionary(x => x.Space, x => x.Access);

    // ---- authorization endpoint (user already authenticated by the caller; lab) ----
    public string Authorize(string clientId, string redirectUri, string codeChallenge, string method, string state, string sub, string deviceName)
    {
        if (clientId != Client) throw new OAuthError("unauthorized_client");
        if (!IsLoopback(redirectUri)) throw new OAuthError("invalid_redirect_uri");
        if (method != "S256" || string.IsNullOrEmpty(codeChallenge)) throw new OAuthError("invalid_request"); // no plain, PKCE mandatory
        if (string.IsNullOrEmpty(state)) throw new OAuthError("invalid_request");
        var code = B64.Enc(RandomNumberGenerator.GetBytes(32));
        lock (_lock) _codes[code] = new Code(sub, deviceName, codeChallenge, redirectUri, _now() + CodeTtl, false);
        return redirectUri + "?code=" + code + "&state=" + Uri.EscapeDataString(state);
    }

    // RFC 8252 7.3: http loopback IP literal, any port, fixed path. "localhost" refused (RFC 8252 8.3 recommends IP literal).
    private static bool IsLoopback(string uri) =>
        Uri.TryCreate(uri, UriKind.Absolute, out var u) && u.Scheme == "http" && (u.Host == "127.0.0.1" || u.Host == "[::1]")
        && u.AbsolutePath == "/cb" && string.IsNullOrEmpty(u.Query) && string.IsNullOrEmpty(u.Fragment);

    // ---- token endpoint ----
    public TokenPair ExchangeCode(string clientId, string code, string verifier, string redirectUri)
    {
        lock (_lock)
        {
            if (clientId != Client || !_codes.TryGetValue(code, out var c)) throw new OAuthError("invalid_grant");
            _codes[code] = c with { Used = true };
            if (c.Used) { RevokeSessionsForCodeReuse(c); throw new OAuthError("invalid_grant"); } // single-use; reuse is hostile
            if (_now() > c.Expires || c.RedirectUri != redirectUri) throw new OAuthError("invalid_grant");
            var h = B64.Enc(SHA256.HashData(Encoding.ASCII.GetBytes(verifier ?? "")));
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(h), Encoding.ASCII.GetBytes(c.Challenge)))
                throw new OAuthError("invalid_grant");
            var sid = B64.Enc(RandomNumberGenerator.GetBytes(12));
            _sessions[sid] = new Sess { Sub = c.Sub, Device = c.Device, Created = _now(), LastUsed = _now() };
            return Issue(sid, c.Sub);
        }
    }

    private void RevokeSessionsForCodeReuse(Code c) { /* lab: a replayed code just fails; production would revoke tokens issued from it */ }

    public TokenPair Refresh(string clientId, string refreshToken)
    {
        lock (_lock)
        {
            if (clientId != Client) throw new OAuthError("invalid_grant");
            var key = Hash(refreshToken);
            if (!_refresh.TryGetValue(key, out var r)) throw new OAuthError("invalid_grant");
            var s = _sessions[r.Sid];
            if (r.Used)
            {   // reuse detection: someone presented an already-rotated token -> kill the whole session (device)
                if (!s.Revoked) { s.Revoked = true; RevocationVersion++; }
                throw new OAuthError("invalid_grant");
            }
            if (s.Revoked || _now() > r.Expires) throw new OAuthError("invalid_grant");
            r.Used = true;
            s.LastUsed = _now();
            return Issue(r.Sid, s.Sub);
        }
    }

    private TokenPair Issue(string sid, string sub)
    {
        var now = _now();
        var spaces = new JsonObject();
        if (_grants.TryGetValue(sub, out var g)) foreach (var (k, v) in g) spaces[k] = v;
        var claims = new JsonObject
        {
            ["iss"] = Issuer, ["sub"] = sub, ["aud"] = Audience, ["client_id"] = Client, ["sid"] = sid,
            ["iat"] = now.ToUnixTimeSeconds(), ["nbf"] = now.ToUnixTimeSeconds(),
            ["exp"] = (now + AccessTtl).ToUnixTimeSeconds(), ["jti"] = B64.Enc(RandomNumberGenerator.GetBytes(12)),
            ["spaces"] = spaces,
        };
        var access = Jwt.Sign(_keys.Last(k => k.Published).Key, claims); // newest published key signs
        var rt = B64.Enc(RandomNumberGenerator.GetBytes(32));
        _refresh[Hash(rt)] = new RefreshRec { Sid = sid, Expires = now + RefreshTtl };
        return new TokenPair(access, rt, (int)AccessTtl.TotalSeconds);
    }

    private static string Hash(string t) => B64.Enc(SHA256.HashData(Encoding.UTF8.GetBytes(t))); // refresh tokens stored hashed

    // ---- device sessions ----
    public IReadOnlyList<DeviceSession> Sessions(string sub)
    {
        lock (_lock)
            return _sessions.Where(x => x.Value.Sub == sub)
                .Select(x => new DeviceSession(x.Key, x.Value.Sub, x.Value.Device, x.Value.Created, x.Value.LastUsed, x.Value.Revoked)).ToList();
    }

    public bool RevokeSession(string sub, string sid)
    {
        lock (_lock)
        {
            if (!_sessions.TryGetValue(sid, out var s) || s.Sub != sub) return false; // cannot revoke someone else's device
            if (!s.Revoked) { s.Revoked = true; RevocationVersion++; }
            return true;
        }
    }

    /// <summary>Feed the resource server polls (or receives pushed). Only revoked session ids, nothing personal.</summary>
    public (int Version, IReadOnlyCollection<string> RevokedSids) RevocationFeed()
    {
        lock (_lock) return (RevocationVersion, _sessions.Where(x => x.Value.Revoked).Select(x => x.Key).ToList());
    }

    // ---- JWKS and rotation ----
    public JsonObject Jwks()
    {
        lock (_lock)
        {
            var a = new JsonArray();
            foreach (var (k, pub) in _keys) if (pub) a.Add(k.Jwk());
            return new JsonObject { ["keys"] = a };
        }
    }

    /// <summary>Adds a new signing key; the old one stays published until RetireOldKeys (>= AccessTtl later).</summary>
    public void RotateKey() { lock (_lock) _keys.Add((new SigningKey(), true)); }

    public void RetireOldKeys() { lock (_lock) { for (var i = 0; i < _keys.Count - 1; i++) _keys[i] = (_keys[i].Key, false); } }

    /// <summary>Test hook: signs arbitrary claims with the current key (used to forge-by-issuer scenarios such as wrong audience).</summary>
    public string SignRaw(JsonObject claims) { lock (_lock) return Jwt.Sign(_keys.Last(k => k.Published).Key, claims); }
}
