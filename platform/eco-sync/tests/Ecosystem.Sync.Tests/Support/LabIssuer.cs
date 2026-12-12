using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// P11 (#1113) TEST-ONLY issuer: the smallest standard OAuth 2.0 / OIDC surface needed to exercise a real login journey
/// (authorization code + PKCE S256, refresh rotation with reuse detection, RFC 7009 revocation, JWKS, RFC 9068 access tokens)
/// on loopback. It is NOT an identity provider candidate and chooses none (DEC-0074): there are no passwords, the "user" is
/// a synthetic subject given as login_hint, and everything lives in memory. A session ended here is reported through
/// <see cref="SessionEnded"/>, the stand-in for OIDC back-channel logout to the resource server.
/// </summary>
public sealed class LabIssuer : IAsyncDisposable
{
    public const string Audience = "eco-sync";
    public const string ClientId = "numa-lab";
    public static readonly Uri RedirectUri = new("http://127.0.0.1/callback");

    private readonly WebApplication _app;
    private readonly RsaSecurityKey _key = new(RSA.Create(2048)) { KeyId = "lab-1" };
    private readonly ConcurrentDictionary<string, Code> _codes = new();
    private readonly ConcurrentDictionary<string, Refresh> _refresh = new();
    private readonly ConcurrentDictionary<string, bool> _sessions = new();   // sid -> active

    private sealed record Code(string Subject, string Challenge, string Sid, DateTimeOffset Expires) { public int Used; }
    private sealed record Refresh(string Subject, string Sid) { public bool Used; }

    public string Url { get; }
    public TimeSpan AccessLifetime { get; init; } = TimeSpan.FromMinutes(5);
    public Action<string>? SessionEnded { get; set; }
    public RsaSecurityKey PublicKey => new(_key.Rsa.ExportParameters(false)) { KeyId = _key.KeyId };

    public Ecosystem.Identity.Client.IssuerEndpoints Endpoints => new(new Uri(Url + "/authorize"), new Uri(Url + "/token"), new Uri(Url + "/revoke"), ClientId, RedirectUri);

    private LabIssuer(int port)
    {
        Url = $"http://127.0.0.1:{port}";
        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls(Url);
        builder.Logging.ClearProviders();
        _app = builder.Build();
        _app.MapGet("/authorize", Authorize);
        _app.MapPost("/token", Token);
        _app.MapPost("/revoke", Revoke);
    }

    public static async Task<LabIssuer> StartAsync(CancellationToken ct)
    {
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); var port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        var issuer = new LabIssuer(port);
        await issuer._app.StartAsync(ct);
        return issuer;
    }

    public async ValueTask DisposeAsync() { await _app.StopAsync(CancellationToken.None); await _app.DisposeAsync(); }

    public bool IsActive(string sid) => _sessions.TryGetValue(sid, out var a) && a;

    private void EndSession(string sid)
    {
        if (_sessions.TryUpdate(sid, false, true)) SessionEnded?.Invoke(sid);
        foreach (var (token, r) in _refresh) if (r.Sid == sid) _refresh.TryRemove(token, out _);
    }

    private static string Random() => Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));

    private IResult Authorize(HttpRequest r)
    {
        string Q(string k) => r.Query[k].ToString();
        if (Q("client_id") != ClientId || Q("redirect_uri") != RedirectUri.ToString()) return Results.BadRequest();   // never redirect to an unregistered place
        var back = (string query) => Results.Redirect(RedirectUri + "?" + query + "&state=" + Uri.EscapeDataString(Q("state")));
        if (Q("response_type") != "code") return back("error=unsupported_response_type");
        if (Q("code_challenge_method") != "S256" || Q("code_challenge").Length < 43) return back("error=invalid_request");
        var subject = Q("login_hint");
        if (subject.Length == 0) return back("error=login_required");
        var sid = Random();
        _sessions[sid] = true;
        var code = Random();
        _codes[code] = new Code(subject, Q("code_challenge"), sid, DateTimeOffset.UtcNow.AddMinutes(1));
        return back("code=" + Uri.EscapeDataString(code));
    }

    private static IResult Error(string error) => Results.Json(new Dictionary<string, string> { ["error"] = error }, statusCode: 400);

    private async Task<IResult> Token(HttpRequest r)
    {
        var f = await r.ReadFormAsync(r.HttpContext.RequestAborted);
        string F(string k) => f[k].ToString();
        if (F("client_id") != ClientId) return Results.Json(new Dictionary<string, string> { ["error"] = "invalid_client" }, statusCode: 401);
        switch (F("grant_type"))
        {
            case "authorization_code":
            {
                if (!_codes.TryGetValue(F("code"), out var c)) return Error("invalid_grant");
                if (Interlocked.Increment(ref c.Used) > 1) { EndSession(c.Sid); return Error("invalid_grant"); }   // code replay ends the session
                var challenge = Base64UrlEncoder.Encode(SHA256.HashData(Encoding.ASCII.GetBytes(F("code_verifier"))));
                if (c.Expires < DateTimeOffset.UtcNow || F("redirect_uri") != RedirectUri.ToString() || challenge != c.Challenge || !IsActive(c.Sid))
                    return Error("invalid_grant");
                return Issue(c.Subject, c.Sid);
            }
            case "refresh_token":
            {
                if (!_refresh.TryGetValue(F("refresh_token"), out var old) || !IsActive(old.Sid)) return Error("invalid_grant");
                lock (old)
                {
                    if (old.Used) { EndSession(old.Sid); return Error("invalid_grant"); }      // a rotated token came back: end the whole session
                    old.Used = true;
                }
                return Issue(old.Subject, old.Sid);
            }
            default: return Error("unsupported_grant_type");
        }
    }

    private IResult Issue(string subject, string sid)
    {
        var now = DateTime.UtcNow;
        var access = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Url, Audience = Audience, TokenType = "at+jwt", IssuedAt = now, NotBefore = now, Expires = now + AccessLifetime,
            Claims = new Dictionary<string, object> { ["sub"] = subject, ["client_id"] = ClientId, ["sid"] = sid, ["jti"] = Random() },
            SigningCredentials = new SigningCredentials(_key, SecurityAlgorithms.RsaSha256),
        });
        var refresh = Random();
        _refresh[refresh] = new Refresh(subject, sid);
        return Results.Json(new Dictionary<string, object>
        {
            ["access_token"] = access, ["token_type"] = "Bearer", ["expires_in"] = (int)AccessLifetime.TotalSeconds, ["refresh_token"] = refresh,
        });
    }

    private async Task<IResult> Revoke(HttpRequest r)
    {
        var f = await r.ReadFormAsync(r.HttpContext.RequestAborted);
        if (_refresh.TryGetValue(f["token"].ToString(), out var t)) EndSession(t.Sid);
        return Results.Ok();   // RFC 7009: same answer for unknown tokens
    }
}
