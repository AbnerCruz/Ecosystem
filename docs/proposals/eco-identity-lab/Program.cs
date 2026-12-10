using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using EcoIdentityLab;

var now = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
Func<DateTimeOffset> clock = () => now;
int pass = 0, fail = 0;
void Check(string name, bool ok) { Console.WriteLine((ok ? "PASS " : "FAIL ") + name); if (ok) pass++; else fail++; }
bool Throws(Action a, string code) { try { a(); return false; } catch (OAuthError e) { return e.Code == code; } }

Idp NewIdp() { var i = new Idp(clock); i.SetGrants("ana", ("s1", "rw"), ("s2", "r")); return i; }
JwtPrincipalResolver NewRs(Idp i) => new(i.Issuer, i.Audience, clock, i.Jwks, i.RevocationFeed);

// --- local loopback native client: opens a 127.0.0.1 listener on an ephemeral port, runs the code flow with PKCE ---
async Task<TokenPair> LoginAsync(Idp idp, string device, string sub = "ana", bool tamperState = false, Func<string, string>? mutateVerifier = null)
{
    using var l = new HttpListener();
    var port = FreePort();
    l.Prefixes.Add($"http://127.0.0.1:{port}/cb/"); l.Start();
    var redirect = $"http://127.0.0.1:{port}/cb";
    var verifier = B64.Enc(RandomNumberGenerator.GetBytes(32));
    var challenge = B64.Enc(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
    var state = B64.Enc(RandomNumberGenerator.GetBytes(16));
    var url = idp.Authorize(Idp.Client, redirect, challenge, "S256", state, sub, device);   // "browser" follows it:
    var waiter = l.GetContextAsync();
    using var http = new HttpClient();
    _ = http.GetAsync(url);
    var ctx = await waiter;
    var q = System.Web.HttpUtility.ParseQueryString(ctx.Request.Url!.Query);
    ctx.Response.StatusCode = 200; ctx.Response.Close();
    if (q["state"] != state) throw new InvalidOperationException("state mismatch"); // client-side CSRF check
    return idp.ExchangeCode(Idp.Client, q["code"]!, mutateVerifier?.Invoke(verifier) ?? verifier, redirect);
}
int FreePort() { var t = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0); t.Start(); var p = ((IPEndPoint)t.LocalEndpoint).Port; t.Stop(); return p; }

// ===== 1. happy path =====
{
    var idp = NewIdp(); var rs = NewRs(idp);
    var t = await LoginAsync(idp, "phone");
    var p = rs.Validate(t.AccessToken);
    Check("loopback PKCE login yields a token the resolver accepts", p is not null && p.Id == "ana");
    Check("aud=eco-sync and space grants carried (s1=rw, s2=r)", p is not null && p.Spaces["s1"] == SpaceAccess.ReadWrite && p.Spaces["s2"] == SpaceAccess.Read && p.Spaces.Count == 2);
    var c = JsonNode.Parse(B64.Dec(t.AccessToken.Split('.')[1]))!;
    Check("token lifetime is bounded (<= 5 min)", c["exp"]!.GetValue<long>() - c["iat"]!.GetValue<long>() <= 300);
}

// ===== 2. authorization-code / PKCE defenses =====
{
    var idp = NewIdp();
    Check("wrong PKCE verifier rejected", await ThrowsAsync(() => LoginAsync(idp, "x", mutateVerifier: v => v + "x"), "invalid_grant"));
    string ch = B64.Enc(SHA256.HashData(Encoding.ASCII.GetBytes("v")));
    Check("redirect to https/remote host rejected", Throws(() => idp.Authorize(Idp.Client, "https://evil.example/cb", ch, "S256", "s", "ana", "d"), "invalid_redirect_uri"));
    Check("redirect to 'localhost' name rejected (IP literal only)", Throws(() => idp.Authorize(Idp.Client, "http://localhost:1234/cb", ch, "S256", "s", "ana", "d"), "invalid_redirect_uri"));
    Check("redirect with other path rejected", Throws(() => idp.Authorize(Idp.Client, "http://127.0.0.1:1234/other", ch, "S256", "s", "ana", "d"), "invalid_redirect_uri"));
    Check("PKCE method 'plain' rejected", Throws(() => idp.Authorize(Idp.Client, "http://127.0.0.1:1234/cb", "v", "plain", "s", "ana", "d"), "invalid_request"));
    Check("missing code_challenge rejected", Throws(() => idp.Authorize(Idp.Client, "http://127.0.0.1:1234/cb", "", "S256", "s", "ana", "d"), "invalid_request"));
    var url = idp.Authorize(Idp.Client, "http://127.0.0.1:1234/cb", ch, "S256", "s", "ana", "d");
    var code = System.Web.HttpUtility.ParseQueryString(new Uri(url).Query)["code"]!;
    idp.ExchangeCode(Idp.Client, code, "v", "http://127.0.0.1:1234/cb");
    Check("authorization code is single-use (replay rejected)", Throws(() => idp.ExchangeCode(Idp.Client, code, "v", "http://127.0.0.1:1234/cb"), "invalid_grant"));
    url = idp.Authorize(Idp.Client, "http://127.0.0.1:1234/cb", ch, "S256", "s", "ana", "d");
    code = System.Web.HttpUtility.ParseQueryString(new Uri(url).Query)["code"]!;
    now += TimeSpan.FromSeconds(61);
    Check("expired authorization code rejected", Throws(() => idp.ExchangeCode(Idp.Client, code, "v", "http://127.0.0.1:1234/cb"), "invalid_grant"));
    now -= TimeSpan.FromSeconds(61);
}
async Task<bool> ThrowsAsync(Func<Task> f, string code) { try { await f(); return false; } catch (OAuthError e) { return e.Code == code; } }

// ===== 3. refresh rotation + reuse detection =====
{
    var idp = NewIdp(); var rs = NewRs(idp);
    var t1 = await LoginAsync(idp, "laptop");
    var t2 = idp.Refresh(Idp.Client, t1.RefreshToken);
    Check("refresh rotates: new refresh token differs and new access works", t2.RefreshToken != t1.RefreshToken && rs.Validate(t2.AccessToken) is not null);
    Check("replayed (already rotated) refresh token rejected", Throws(() => idp.Refresh(Idp.Client, t1.RefreshToken), "invalid_grant"));
    Check("reuse detection killed the whole session: the legit newest refresh token fails too", Throws(() => idp.Refresh(Idp.Client, t2.RefreshToken), "invalid_grant"));
    now += TimeSpan.FromSeconds(31); // feed refresh interval
    Check("...and its access token is rejected once the feed refreshes", rs.Validate(t2.AccessToken) is null);
    Check("unknown refresh token rejected", Throws(() => idp.Refresh(Idp.Client, "garbage"), "invalid_grant"));
    now -= TimeSpan.FromSeconds(31);
}

// ===== 4. per-device sessions and revoke =====
{
    var idp = NewIdp(); var rs = NewRs(idp);
    var phone = await LoginAsync(idp, "phone"); var pc = await LoginAsync(idp, "desktop");
    var list = idp.Sessions("ana");
    Check("two device sessions listed with names", list.Count == 2 && list.Any(s => s.DeviceName == "phone") && list.Any(s => s.DeviceName == "desktop"));
    Check("resolver accepts both before revoke", rs.Validate(phone.AccessToken) is not null && rs.Validate(pc.AccessToken) is not null);
    Check("another user cannot revoke ana's device", !idp.RevokeSession("bob", list.First(s => s.DeviceName == "phone").Sid));
    Check("owner revokes 'phone'", idp.RevokeSession("ana", list.First(s => s.DeviceName == "phone").Sid));
    // bound: with a fresh feed the revoked token dies immediately; with a stale feed, at most FeedMaxAge (30 s) later
    now += TimeSpan.FromSeconds(10);
    var staleAccepted = rs.Validate(phone.AccessToken) is not null; // feed fetched <30s ago before the revoke: still accepted (documented window)
    now += TimeSpan.FromSeconds(21);
    Check("revoked device: accepted only inside the feed window (<=30 s), then rejected", staleAccepted && rs.Validate(phone.AccessToken) is null);
    Check("other device unaffected", rs.Validate(pc.AccessToken) is not null);
    Check("revoked device cannot refresh", Throws(() => idp.Refresh(Idp.Client, phone.RefreshToken), "invalid_grant"));
    // worst case without a feed at all: token exp bounds it
    var rsNoFeed = new JwtPrincipalResolver(idp.Issuer, idp.Audience, clock, idp.Jwks, () => (0, Array.Empty<string>())) ;
    var t = await LoginAsync(idp, "tablet"); idp.RevokeSession("ana", idp.Sessions("ana").First(s => s.DeviceName == "tablet").Sid);
    Check("no feed at all: revoked token still accepted until exp (the hard upper bound)", rsNoFeed.Validate(t.AccessToken) is not null);
    now += idp.AccessTtl + TimeSpan.FromSeconds(31);
    Check("...and rejected after exp+skew", rsNoFeed.Validate(t.AccessToken) is null);
}

// ===== 5. key rotation (JWKS) =====
{
    var idp = NewIdp(); var rs = NewRs(idp);
    var old = await LoginAsync(idp, "a");
    Check("token signed with key #1 accepted", rs.Validate(old.AccessToken) is not null);
    idp.RotateKey();
    var fresh = idp.Refresh(Idp.Client, old.RefreshToken);
    var fetchesBefore = rs.JwksFetches;
    Check("after rotation, token from key #2 accepted (unknown kid triggers one JWKS refetch)", rs.Validate(fresh.AccessToken) is not null && rs.JwksFetches == fetchesBefore + 1);
    Check("old-key token still accepted during overlap (both keys published)", rs.Validate(old.AccessToken) is not null);
    idp.RetireOldKeys();
    var rs2 = NewRs(idp);
    Check("after retiring key #1 from the JWKS, key #1 tokens are rejected", rs2.Validate(old.AccessToken) is null && rs2.Validate(fresh.AccessToken) is not null);
    Check("JWKS exposes public parts only (no 'd')", idp.Jwks().ToJsonString().Contains("\"d\"") == false);
}

// ===== 6. negative tests =====
{
    var idp = NewIdp(); var rs = NewRs(idp);
    long t0 = now.ToUnixTimeSeconds();
    JsonObject Claims(Action<JsonObject>? m = null)
    {
        var c = new JsonObject { ["iss"] = idp.Issuer, ["sub"] = "ana", ["aud"] = "eco-sync", ["sid"] = "sid1", ["iat"] = t0, ["nbf"] = t0, ["exp"] = t0 + 300,
            ["spaces"] = new JsonObject { ["s1"] = "r" } };
        m?.Invoke(c); return c;
    }
    Check("control: well-formed forged-by-issuer token accepted", rs.Validate(idp.SignRaw(Claims())) is not null);
    Check("wrong audience (other product) rejected", rs.Validate(idp.SignRaw(Claims(c => c["aud"] = "numa-api"))) is null);
    Check("audience array with extra audience rejected", rs.Validate(idp.SignRaw(Claims(c => c["aud"] = new JsonArray("eco-sync", "numa-api")))) is null);
    Check("missing audience rejected", rs.Validate(idp.SignRaw(Claims(c => c.Remove("aud")))) is null);
    Check("wrong issuer rejected", rs.Validate(idp.SignRaw(Claims(c => c["iss"] = "https://evil.example"))) is null);
    Check("expired (beyond skew) rejected", rs.Validate(idp.SignRaw(Claims(c => c["exp"] = t0 - 31))) is null);
    Check("expired within 30 s skew still accepted (documented tolerance)", rs.Validate(idp.SignRaw(Claims(c => c["exp"] = t0 - 10))) is not null);
    Check("not-yet-valid (nbf in future) rejected", rs.Validate(idp.SignRaw(Claims(c => c["nbf"] = t0 + 600))) is null);
    Check("missing exp rejected", rs.Validate(idp.SignRaw(Claims(c => c.Remove("exp")))) is null);
    Check("missing sid rejected", rs.Validate(idp.SignRaw(Claims(c => c.Remove("sid")))) is null);
    Check("unknown grant value rejected", rs.Validate(idp.SignRaw(Claims(c => c["spaces"] = new JsonObject { ["s1"] = "admin" }))) is null);

    string Part(JsonObject o) => B64.Enc(Encoding.UTF8.GetBytes(o.ToJsonString()));
    var good = idp.SignRaw(Claims()); var gp = good.Split('.');
    var kid = JsonNode.Parse(B64.Dec(gp[0]))!["kid"]!.GetValue<string>();
    var none = Part(new JsonObject { ["alg"] = "none", ["typ"] = "at+jwt", ["kid"] = kid }) + "." + Part(Claims()) + ".";
    Check("alg=none rejected", rs.Validate(none) is null);
    var noneSig = Part(new JsonObject { ["alg"] = "none", ["typ"] = "at+jwt", ["kid"] = kid }) + "." + Part(Claims()) + "." + gp[2];
    Check("alg=none with a signature attached rejected", rs.Validate(noneSig) is null);
    // algorithm confusion: HS256 using the public JWK coordinates as the HMAC secret
    var jwk = idp.Jwks()["keys"]![0]!;
    var hsHead = Part(new JsonObject { ["alg"] = "HS256", ["typ"] = "at+jwt", ["kid"] = kid });
    var hsInput = hsHead + "." + Part(Claims());
    var hs = hsInput + "." + B64.Enc(HMACSHA256.HashData(Encoding.UTF8.GetBytes(jwk["x"]!.GetValue<string>() + jwk["y"]!.GetValue<string>()), Encoding.ASCII.GetBytes(hsInput)));
    Check("alg confusion (HS256 keyed with the public key) rejected", rs.Validate(hs) is null);
    var otherAlg = Part(new JsonObject { ["alg"] = "ES384", ["typ"] = "at+jwt", ["kid"] = kid }) + "." + gp[1] + "." + gp[2];
    Check("different asymmetric alg than pinned rejected", rs.Validate(otherAlg) is null);
    Check("wrong typ (e.g. an ID token style 'JWT') rejected", rs.Validate(Part(new JsonObject { ["alg"] = "ES256", ["typ"] = "JWT", ["kid"] = kid }) + "." + gp[1] + "." + gp[2]) is null);
    // tampered claims, keep original signature: escalate read -> read/write and swap subject
    var esc = Claims(c => c["spaces"] = new JsonObject { ["s1"] = "rw", ["s9"] = "rw" });
    Check("tampered claims (grant escalation) with original signature rejected", rs.Validate(gp[0] + "." + Part(esc) + "." + gp[2]) is null);
    Check("tampered subject rejected", rs.Validate(gp[0] + "." + Part(Claims(c => c["sub"] = "bob")) + "." + gp[2]) is null);
    Check("truncated/garbled signature rejected", rs.Validate(gp[0] + "." + gp[1] + "." + gp[2][..^4] + "AAAA") is null);
    Check("unknown kid rejected", rs.Validate(Part(new JsonObject { ["alg"] = "ES256", ["typ"] = "at+jwt", ["kid"] = "nope" }) + "." + gp[1] + "." + gp[2]) is null);
    // signed by a foreign key that claims our kid
    var foreign = new SigningKey(); var f = Jwt.Sign(foreign, Claims()); var fp = f.Split('.');
    Check("token signed by an attacker key but carrying our kid rejected", rs.Validate(gp[0] + "." + fp[1] + "." + fp[2]) is null);
    Check("token signed by attacker key with its own kid rejected", rs.Validate(f) is null);
    Check("empty / garbage / 2-part / oversized tokens rejected", rs.Validate("") is null && rs.Validate("abc") is null && rs.Validate("a.b") is null && rs.Validate("a.b.c") is null && rs.Validate(new string('a', 9000)) is null);
}

Console.WriteLine($"\n{pass} passed, {fail} failed");
return fail == 0 ? 0 : 1;
