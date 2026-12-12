using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Ecosystem.Sync.Server;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// P10 (#1113): access tokens from a standard OIDC issuer, checked locally (issuer, audience, lifetime, asymmetric signature),
/// with the stable subject as principal and authorization taken from the domain grants, not from the token.
/// Synthetic keys and tokens only; no identity provider is chosen here (DEC-0074).
/// </summary>
public sealed class OidcPrincipalTests
{
    private const string Issuer = "https://id.lab.invalid/realms/eco", Audience = "eco-sync";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private sealed class Issuing
    {
        public RsaSecurityKey Key { get; } = new(RSA.Create(2048)) { KeyId = "k1" };
        public RsaSecurityKey Other { get; } = new(RSA.Create(2048)) { KeyId = "k1" };   // same kid, another key: a forgery
        public InMemorySpaceGrants Grants { get; } = new();
        public InMemorySessionRevocations Revocations { get; } = new();
        public OidcAccessTokenResolver Resolver { get; }

        public Issuing()
        {
            var publicOnly = new RsaSecurityKey(Key.Rsa.ExportParameters(false)) { KeyId = "k1" };
            Resolver = new OidcAccessTokenResolver(new OidcResolverOptions { Issuer = Issuer, Audience = Audience, SigningKeys = [publicOnly] }, Grants, Revocations);
        }

        public string Token(string sub, string? sid = "s1", string? jti = null, string issuer = Issuer, string audience = Audience,
            TimeSpan? expiresIn = null, TimeSpan? notBeforeIn = null, SecurityKey? key = null, string alg = SecurityAlgorithms.RsaSha256, string client = "numa-android", string? typ = "at+jwt", bool withClientId = true, bool withJti = true, TimeSpan? issuedIn = null)
        {
            var now = DateTime.UtcNow;
            var claims = new Dictionary<string, object> { ["sub"] = sub, ["azp"] = client };
            if (withClientId) claims["client_id"] = client;
            if (withJti) claims["jti"] = jti ?? Guid.NewGuid().ToString("N");
            if (sid is not null) claims["sid"] = sid;
            var notBefore = now + (notBeforeIn ?? TimeSpan.FromMinutes(-1));
            var expires = now + (expiresIn ?? TimeSpan.FromMinutes(5));
            return new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
            {
                Issuer = issuer, Audience = audience, Claims = claims, TokenType = typ,
                IssuedAt = issuedIn is { } ii ? now + ii : notBefore < expires ? notBefore : expires.AddMinutes(-1), NotBefore = notBefore < expires ? notBefore : expires.AddMinutes(-1), Expires = expires,
                SigningCredentials = new SigningCredentials(key ?? Key, alg),
            });
        }

        public async Task<Principal?> Resolve(string token) => await Resolver.ResolveAsync(token, Ct);
    }

    private static string B64(string json) => Base64UrlEncoder.Encode(Encoding.UTF8.GetBytes(json));

    [Fact]
    public async Task AValidToken_GivesTheStableSubject_AndOnlyTheGrantedSpaces()
    {
        var i = new Issuing();
        i.Grants.Grant("conta-a", "space-a", SpaceAccess.ReadWrite).Grant("conta-a", "space-r", SpaceAccess.Read);
        var p = await i.Resolve(i.Token("conta-a"));
        Assert.NotNull(p);
        Assert.Equal("conta-a", p.Id);
        Assert.Equal(SpaceAccess.ReadWrite, p.Spaces["space-a"]);
        Assert.Equal(SpaceAccess.Read, p.Spaces["space-r"]);
        Assert.Equal(2, p.Spaces.Count);
    }

    [Fact]
    public async Task TheSameAccount_FromTwoClients_AndTwoSessions_IsTheSamePrincipal()
    {
        var i = new Issuing();
        i.Grants.Grant("conta-a", "space-a", SpaceAccess.ReadWrite);
        var android = await i.Resolve(i.Token("conta-a", sid: "s-android", client: "numa-android"));
        var desktop = await i.Resolve(i.Token("conta-a", sid: "s-desktop", client: "numa-desktop"));
        Assert.Equal(android!.Id, desktop!.Id);
        Assert.Equal(android.Spaces, desktop.Spaces);
    }

    [Fact]
    public async Task AuthenticatedWithoutGrant_HasNoSpace()
    {
        var i = new Issuing();
        i.Grants.Grant("conta-a", "space-a", SpaceAccess.ReadWrite);
        var b = await i.Resolve(i.Token("conta-b"));
        Assert.NotNull(b);
        Assert.Empty(b.Spaces);
    }

    [Fact]
    public async Task TokensThatMustNotPass_AreRefused()
    {
        var i = new Issuing();
        i.Grants.Grant("conta-a", "space-a", SpaceAccess.ReadWrite);
        Assert.Null(await i.Resolve(i.Token("conta-a", audience: "outro-servico")));                               // another audience
        Assert.Null(await i.Resolve(i.Token("conta-a", issuer: "https://id.attacker.invalid/realms/eco")));         // another issuer
        Assert.Null(await i.Resolve(i.Token("conta-a", expiresIn: TimeSpan.FromMinutes(-5))));                      // expired beyond the skew
        Assert.Null(await i.Resolve(i.Token("conta-a", notBeforeIn: TimeSpan.FromMinutes(10), expiresIn: TimeSpan.FromMinutes(20)))); // not yet valid
        Assert.Null(await i.Resolve(i.Token("conta-a", key: i.Other)));                                              // forged with the same kid
        var shared = new SymmetricSecurityKey(RandomNumberGenerator.GetBytes(32)) { KeyId = "k1" };
        Assert.Null(await i.Resolve(i.Token("conta-a", key: shared, alg: SecurityAlgorithms.HmacSha256)));           // shared-secret algorithm
        var unsigned = B64("{\"alg\":\"none\",\"typ\":\"JWT\"}") + "." + B64($"{{\"iss\":\"{Issuer}\",\"aud\":\"{Audience}\",\"sub\":\"conta-a\",\"exp\":{DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds()}}}") + ".";
        Assert.Null(await i.Resolve(unsigned));                                                                      // alg none
        var good = i.Token("conta-a");
        var parts = good.Split('.');
        var tampered = parts[0] + "." + B64($"{{\"iss\":\"{Issuer}\",\"aud\":\"{Audience}\",\"sub\":\"conta-b\",\"exp\":{DateTimeOffset.UtcNow.AddMinutes(5).ToUnixTimeSeconds()}}}") + "." + parts[2];
        Assert.Null(await i.Resolve(tampered));                                                                      // payload swapped under a valid signature
        Assert.Null(await i.Resolve("isto-nao-e-um-token"));
        Assert.Null(await i.Resolve(""));
        Assert.Null(await i.Resolve(new string('a', 20_000)));
        Assert.NotNull(await i.Resolve(good));                                                                       // the control still passes
    }

    [Fact]
    public async Task OnlyTheAccessTokenProfile_AndTheExactAudience_Pass()
    {
        var i = new Issuing();
        i.Grants.Grant("conta-a", "space-a", SpaceAccess.ReadWrite);
        Assert.NotNull(await i.Resolve(i.Token("conta-a", typ: "at+jwt")));
        Assert.NotNull(await i.Resolve(i.Token("conta-a", typ: "application/at+jwt")));
        Assert.Null(await i.Resolve(i.Token("conta-a", typ: "JWT")));                 // a generic JWT (e.g. an ID token) from the same issuer
        Assert.Null(await i.Resolve(i.Token("conta-a", typ: null)));
        Assert.Null(await i.Resolve(i.Token("conta-a", audience: Audience + "/")));    // near-miss audience
        Assert.Null(await i.Resolve(i.Token("conta-a", audience: "ECO-SYNC")));
    }

    [Fact]
    public async Task TheFullAccessTokenProfile_IsRequired()
    {
        var i = new Issuing();
        Assert.NotNull(await i.Resolve(i.Token("conta-a")));
        Assert.Null(await i.Resolve(i.Token("conta-a", withClientId: false)));                         // no client_id
        Assert.Null(await i.Resolve(i.Token("conta-a", withJti: false)));                              // no jti
        Assert.Null(await i.Resolve(i.Token("conta-a", issuedIn: TimeSpan.FromMinutes(10), expiresIn: TimeSpan.FromMinutes(20))));   // issued in the future
        var azpOnly = new OidcAccessTokenResolver(new OidcResolverOptions
        {
            Issuer = Issuer, Audience = Audience, ClientIdClaim = "azp",
            SigningKeys = [new RsaSecurityKey(i.Key.Rsa.ExportParameters(false)) { KeyId = "k1" }],
        }, i.Grants, i.Revocations);
        Assert.NotNull(await azpOnly.ResolveAsync(i.Token("conta-a", withClientId: false), Ct));    // laboratory issuer that only emits azp
    }

    private static string Jwks(params RsaSecurityKey[] keys) => "{\"keys\":[" + string.Join(",", keys.Select(k =>
    {
        var p = k.Rsa.ExportParameters(false);
        return $"{{\"kty\":\"RSA\",\"use\":\"sig\",\"alg\":\"RS256\",\"kid\":\"{k.KeyId}\",\"n\":\"{Base64UrlEncoder.Encode(p.Modulus)}\",\"e\":\"{Base64UrlEncoder.Encode(p.Exponent)}\"}}";
    })) + "]}";

    [Fact]
    public async Task RotatedKeys_ApplyWithoutRestart_AndABadUpdateKeepsTheLastGoodKeys()
    {
        var i = new Issuing();
        var next = new RsaSecurityKey(RSA.Create(2048)) { KeyId = "k2" };
        var file = Path.Combine(Directory.CreateTempSubdirectory("eco-sync-jwks-").FullName, "jwks.json");
        await File.WriteAllTextAsync(file, Jwks(i.Key), Ct);
        var source = new JwksFileKeySource(file, TimeSpan.Zero);
        var r = new OidcAccessTokenResolver(new OidcResolverOptions { Issuer = Issuer, Audience = Audience, KeySource = source }, i.Grants, i.Revocations);
        var old = i.Token("conta-a");
        var fresh = i.Token("conta-a", key: next);
        Assert.NotNull(await r.ResolveAsync(old, Ct));
        Assert.Null(await r.ResolveAsync(fresh, Ct));

        await File.WriteAllTextAsync(file, Jwks(i.Key, next), Ct);                                  // overlap during rotation
        Assert.NotNull(await r.ResolveAsync(old, Ct));
        Assert.NotNull(await r.ResolveAsync(fresh, Ct));

        await File.WriteAllTextAsync(file, Jwks(next), Ct);                                         // old key retired
        Assert.Null(await r.ResolveAsync(old, Ct));
        Assert.NotNull(await r.ResolveAsync(fresh, Ct));

        await File.WriteAllTextAsync(file, "{ isto não é jwks", Ct);                               // broken update: ignored
        Assert.NotNull(await r.ResolveAsync(fresh, Ct));
        Assert.NotNull(source.LastError);
        await File.WriteAllTextAsync(file, "{\"keys\":[]}", Ct);                                  // keyless update: ignored
        Assert.NotNull(await r.ResolveAsync(fresh, Ct));
        Assert.Null(await r.ResolveAsync(old, Ct));

        var empty = Path.Combine(Path.GetDirectoryName(file)!, "vazio.json");
        await File.WriteAllTextAsync(empty, "{\"keys\":[]}", Ct);
        Assert.Throws<ArgumentException>(() => new JwksFileKeySource(empty));                       // fail closed at start
    }

    [Fact]
    public void RevocationCannotBeLeftOut()
    {
        var key = new RsaSecurityKey(RSA.Create(2048)) { KeyId = "k1" };
        var o = new OidcResolverOptions { Issuer = Issuer, Audience = Audience, SigningKeys = [key] };
        Assert.Throws<ArgumentNullException>(() => new OidcAccessTokenResolver(o, new InMemorySpaceGrants(), null!));
        Assert.Throws<ArgumentException>(() => new OidcAccessTokenResolver(o with { AccessTokenTypes = [] }, new InMemorySpaceGrants(), new InMemorySessionRevocations()));
    }

    [Fact]
    public async Task ATokenWithoutSubject_IsRefused()
    {
        var i = new Issuing();
        var now = DateTime.UtcNow;
        var token = new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer, Audience = Audience, IssuedAt = now.AddMinutes(-1), NotBefore = now.AddMinutes(-1), Expires = now.AddMinutes(5),
            TokenType = "at+jwt", Claims = new Dictionary<string, object> { ["azp"] = "numa-android", ["client_id"] = "numa-android", ["jti"] = "j-sem-sub" }, SigningCredentials = new SigningCredentials(i.Key, SecurityAlgorithms.RsaSha256),
        });
        Assert.Null(await i.Resolve(token));
    }

    [Fact]
    public async Task EndingASession_RevokingAToken_OrTheWholeAccount_StopsTheSignedTokenBeforeItExpires()
    {
        var i = new Issuing();
        i.Grants.Grant("conta-a", "space-a", SpaceAccess.ReadWrite);
        var android = i.Token("conta-a", sid: "s-android");
        var desktop = i.Token("conta-a", sid: "s-desktop", jti: "t-desktop");
        i.Revocations.RevokeSession("s-android");
        Assert.Null(await i.Resolve(android));
        Assert.NotNull(await i.Resolve(desktop));                       // only that session ended
        i.Revocations.RevokeToken("t-desktop");
        Assert.Null(await i.Resolve(desktop));
        Assert.NotNull(await i.Resolve(i.Token("conta-a", sid: "s-novo")));
        i.Revocations.RevokeSubject("conta-a");
        Assert.Null(await i.Resolve(i.Token("conta-a", sid: "s-depois")));
    }

    [Fact]
    public async Task OverHttp_AccountBNeedsAGrant_RevokingItClosesTheSpace_AndBadTokensAre401()
    {
        var i = new Issuing();
        i.Grants.Grant("conta-a", "space-a", SpaceAccess.ReadWrite);
        var dir = Directory.CreateTempSubdirectory("eco-sync-oidc-").FullName;
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); var port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        var app = EcoSyncServer.Create(new EcoSyncOptions { DatabasePath = Path.Combine(dir, "eco-sync.db"), Url = $"http://127.0.0.1:{port}" }, i.Resolver);
        await app.StartAsync(Ct);
        try
        {
            using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromSeconds(30) };
            var a = i.Token("conta-a");
            var b = i.Token("conta-b", sid: "s-b");

            var (s1, j1) = await W.Push(http, a, "space-a", W.Put("op1", "n1", "da conta A", null));
            Assert.Equal(HttpStatusCode.OK, s1);
            Assert.Equal("accepted", (string)j1!["outcome"]!);
            Assert.Equal("conta-a", (string)j1["receipt"]!["author"]!);               // authorship is the stable subject

            Assert.Equal(HttpStatusCode.NotFound, (await W.Pull(http, b, "space-a")).Status);   // B, no grant: the space does not exist for B
            Assert.Equal(HttpStatusCode.NotFound, (await W.Push(http, b, "space-a", W.Put("op2", "n2", "da conta B", null))).Status);

            i.Grants.Grant("conta-b", "space-a", SpaceAccess.Read);
            var (sp, page) = await W.Pull(http, b, "space-a");
            Assert.Equal(HttpStatusCode.OK, sp);
            Assert.Single(page!["deltas"]!.AsArray());
            Assert.Equal(HttpStatusCode.Forbidden, (await W.Push(http, b, "space-a", W.Put("op2", "n2", "da conta B", null))).Status);

            Assert.True(i.Grants.Revoke("conta-b", "space-a"));                        // same token, next request: closed
            Assert.Equal(HttpStatusCode.NotFound, (await W.Pull(http, b, "space-a")).Status);

            Assert.Equal(HttpStatusCode.Unauthorized, (await W.Pull(http, i.Token("conta-a", audience: "outro-servico"), "space-a")).Status);
            Assert.Equal(HttpStatusCode.Unauthorized, (await W.Pull(http, i.Token("conta-a", expiresIn: TimeSpan.FromMinutes(-5)), "space-a")).Status);
            i.Revocations.RevokeSession("s1");
            Assert.Equal(HttpStatusCode.Unauthorized, (await W.Pull(http, a, "space-a")).Status);
            Assert.Equal(HttpStatusCode.Unauthorized, (await W.Pull(http, null, "space-a")).Status);
        }
        finally
        {
            await app.StopAsync(Ct);
            await app.DisposeAsync();
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }
}
