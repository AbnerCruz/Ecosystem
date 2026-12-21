using System.Net;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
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
        public LabAccessTokenResolver Resolver { get; }

        public Issuing()
        {
            var publicOnly = new RsaSecurityKey(Key.Rsa.ExportParameters(false)) { KeyId = "k1" };
            Resolver = new LabAccessTokenResolver(Issuer, Audience, publicOnly, ["numa-android", "numa-desktop"], Grants, Revocations);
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
        Assert.Null(await i.Resolve(i.Token("conta-a", client: "NUMA-ANDROID")));
        Assert.Null(await i.Resolve(i.Token("conta-a", withClientId: false)));                         // no client_id
        Assert.Null(await i.Resolve(i.Token("conta-a", withJti: false)));                              // no jti
        Assert.Null(await i.Resolve(i.Token("conta-a", issuedIn: TimeSpan.FromMinutes(10), expiresIn: TimeSpan.FromMinutes(20))));   // issued in the future
    }

    [Fact]
    public async Task SignedClaimsMustHaveTheRequiredTypesAndTimes()
    {
        var i = new Issuing();
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var claims = new Dictionary<string, object>
        {
            ["iss"] = Issuer, ["aud"] = Audience, ["sub"] = "conta-a", ["client_id"] = "numa-android",
            ["jti"] = "token", ["sid"] = "session", ["iat"] = now, ["exp"] = now + 300
        };
        string Sign(Dictionary<string, object> body) =>
            new JsonWebTokenHandler { SetDefaultTimesOnTokenCreation = false }.CreateToken(new SecurityTokenDescriptor
            {
                TokenType = "at+jwt", Claims = body,
                SigningCredentials = new SigningCredentials(i.Key, SecurityAlgorithms.RsaSha256)
            });

        Assert.NotNull(await i.Resolve(Sign(claims)));
        foreach (var field in new[] { "sub", "client_id", "jti", "iat", "exp" })
        {
            var missing = new Dictionary<string, object>(claims);
            missing.Remove(field);
            Assert.Null(await i.Resolve(Sign(missing)));
        }
        foreach (var field in new[] { "sub", "client_id", "jti", "sid" })
            Assert.Null(await i.Resolve(Sign(new(claims) { [field] = 123 })));
        Assert.Null(await i.Resolve(Sign(new(claims) { ["iat"] = now.ToString() })));
        Assert.Null(await i.Resolve(Sign(new(claims) { ["exp"] = (now + 300).ToString() })));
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

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OverHttp_AccountBNeedsAGrant_RevokingItClosesTheSpace_AndBadTokensAre401(bool persistent)
    {
        var i = new Issuing();
        var dir = Directory.CreateTempSubdirectory("eco-sync-oidc-").FullName;
        var path = VerifiedSyncHost.AuthorizationPath(dir, Issuer, Audience);
        var publicKey = new RsaSecurityKey(i.Key.Rsa.ExportParameters(false)) { KeyId = i.Key.KeyId };
        Microsoft.AspNetCore.Builder.WebApplication Compose(string issuer = Issuer, string audience = Audience) =>
            VerifiedSyncHost.CreateLaboratory(dir, issuer, audience, [publicKey], ["numa-android", "numa-desktop"]);
        if (persistent)
        {
            Assert.Throws<InvalidOperationException>(() => Compose());
            Assert.Empty(Directory.EnumerateFileSystemEntries(dir));
        }
        var provisioned = persistent ? new SqliteAuthorization(path) : null;
        void Grant(string subject, SpaceAccess access)
        {
            if (provisioned is null) i.Grants.Grant(subject, "space-a", access);
            else provisioned.Grant(subject, "space-a", access, "test-operator");
        }
        Grant("conta-a", SpaceAccess.ReadWrite);
        if (persistent)
        {
            Assert.Throws<InvalidOperationException>(() => Compose(Issuer + "/other"));
            Assert.Throws<InvalidOperationException>(() => Compose(audience: Audience + "-other"));
            Assert.Throws<ArgumentException>(() => VerifiedSyncHost.CreateLaboratory(dir, Issuer, Audience, [publicKey], []));
            Assert.Throws<InvalidOperationException>(() => Compose());
            Assert.False(File.Exists(VerifiedSyncHost.HistoryPath(dir, Issuer, Audience)));
            using var initial = new SyncStore(VerifiedSyncHost.HistoryPath(dir, Issuer, Audience), 1024);
        }
        var app = persistent ? Compose() : EcoSyncServer.CreateLaboratory(new EcoSyncOptions
            { DatabasePath = Path.Combine(dir, "eco-sync.db"), Url = "http://127.0.0.1:0" }, i.Resolver);
        await app.StartAsync(Ct);
        try
        {
            var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
            using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
                { BaseAddress = new Uri(Assert.Single(addresses.Addresses)), Timeout = TimeSpan.FromSeconds(30) };
            Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("health/ready", Ct)).StatusCode);
            var unexpectedClient = i.Token("conta-a", client: "other-lab");
            Assert.Equal(HttpStatusCode.Unauthorized, (await W.Push(http, unexpectedClient, "space-a", W.Put("op1", "n1", "denied", null))).Status);
            var a = i.Token("conta-a");
            var b = i.Token("conta-b", sid: "s-b");

            var (s1, j1) = await W.Push(http, a, "space-a", W.Put("op1", "n1", "da conta A", null));
            Assert.Equal(HttpStatusCode.OK, s1);
            Assert.Equal("accepted", (string)j1!["outcome"]!);
            Assert.Equal("conta-a", (string)j1["receipt"]!["author"]!);               // authorship is the stable subject

            Assert.Equal(HttpStatusCode.NotFound, (await W.Pull(http, b, "space-a")).Status);   // B, no grant: the space does not exist for B
            Assert.Equal(HttpStatusCode.NotFound, (await W.Push(http, b, "space-a", W.Put("op2", "n2", "da conta B", null))).Status);

            Grant("conta-b", SpaceAccess.Read);
            var (sp, page) = await W.Pull(http, b, "space-a");
            Assert.Equal(HttpStatusCode.OK, sp);
            Assert.Single(page!["deltas"]!.AsArray());
            Assert.Equal(HttpStatusCode.Forbidden, (await W.Push(http, b, "space-a", W.Put("op2", "n2", "da conta B", null))).Status);

            Assert.True((provisioned?.Revoke("conta-b", "space-a") ?? i.Grants.Revoke("conta-b", "space-a")));                        // same token, next request: closed
            Assert.Equal(HttpStatusCode.NotFound, (await W.Pull(http, b, "space-a")).Status);

            Assert.Equal(HttpStatusCode.Unauthorized, (await W.Pull(http, i.Token("conta-a", audience: "outro-servico"), "space-a")).Status);
            Assert.Equal(HttpStatusCode.Unauthorized, (await W.Pull(http, i.Token("conta-a", expiresIn: TimeSpan.FromMinutes(-5)), "space-a")).Status);
            if (provisioned is null) i.Revocations.RevokeSession("s1");
            else provisioned.RevokeSession("s1");
            Assert.Equal(HttpStatusCode.Unauthorized, (await W.Pull(http, a, "space-a")).Status);
            Assert.Equal(HttpStatusCode.Unauthorized, (await W.Pull(http, null, "space-a")).Status);
            if (persistent)
            {
                File.Move(path, path + ".offline");
                Assert.Equal(HttpStatusCode.ServiceUnavailable, (await http.GetAsync("health/ready", Ct)).StatusCode);
                Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("health/live", Ct)).StatusCode);
                Assert.Equal(HttpStatusCode.ServiceUnavailable, (await W.Pull(http, i.Token("conta-a", sid: "fresh"), "space-a")).Status);
                Assert.False(File.Exists(path));
            }
        }
        finally
        {
            await app.StopAsync(Ct);
            await app.DisposeAsync();
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task OfflineRecovery_ReopensTheVerifiedPairWithoutRollingBackAccess()
    {
        var root = Directory.CreateTempSubdirectory("eco-recovery-").FullName;
        var source = Path.Combine(root, "original");
        var target = Path.Combine(root, "restored");
        var backup = Path.Combine(root, "set");
        var issuing = new Issuing();
        var key = new RsaSecurityKey(issuing.Key.Rsa.ExportParameters(false)) { KeyId = issuing.Key.KeyId };
        var writer = issuing.Token("writer", sid: "valid");
        var revoked = issuing.Token("writer", sid: "lost");
        var removed = issuing.Token("removed");
        var reader = issuing.Token("reader");
        async Task Run(string instance, Func<HttpClient, Task> exercise)
        {
            await using var app = VerifiedSyncHost.CreateLaboratory(instance, Issuer, Audience, [key], ["numa-android"]);
            await app.StartAsync(Ct);
            try
            {
                var endpoints = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!;
                using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
                    { BaseAddress = new Uri(Assert.Single(endpoints.Addresses)) };
                await exercise(http);
            }
            finally { await app.StopAsync(Ct); }
        }
        try
        {
            var authority = new SqliteAuthorization(VerifiedSyncHost.AuthorizationPath(source, Issuer, Audience));
            var originalHistory = VerifiedSyncHost.HistoryPath(source, Issuer, Audience);
            using (var history = new SyncStore(originalHistory, 1024)) { }
            Assert.True(authority.AssignOwner("writer", "space-a", "operator"));
            foreach (var account in new[] { "reader", "removed" })
                authority.Grant(account, "space-a", SpaceAccess.ReadWrite, "operator");
            authority.RevokeToken("old-token");
            await Run(source, async http =>
                Assert.Equal(HttpStatusCode.OK, (await W.Push(http, writer, "space-a", W.Put("op1", "n1", "before", null))).Status));
            var receipt = VerifiedSyncHost.BackupOffline(source, Issuer, Audience, backup);
            authority.RevokeSession("lost");
            Assert.True(authority.Revoke("removed", "space-a"));
            authority.Grant("reader", "space-a", SpaceAccess.Read, "operator");
            authority.Grant("later", "space-a", SpaceAccess.ReadWrite, "operator");
            Assert.Throws<BackupException>(() => VerifiedSyncHost.RestoreOffline(source, Issuer, Audience + "-other", backup, receipt, target));
            Assert.Throws<BackupException>(() => VerifiedSyncHost.RestoreOffline(source, Issuer, Audience, backup,
                receipt with { ManifestSha256 = "" }, target));
            Assert.False(Directory.Exists(target));
            var result = VerifiedSyncHost.RestoreOffline(source, Issuer, Audience, backup, receipt, target);
            Assert.Equal(1, result.RevocationsCarried);
            Assert.True(result.AuthzRestored);
            Assert.Throws<BackupException>(() => VerifiedSyncHost.RestoreOffline(source, Issuer, Audience, backup, receipt, target));
            var restored = SqliteAuthorization.OpenExisting(VerifiedSyncHost.AuthorizationPath(target, Issuer, Audience));
            Assert.Equal("writer", restored.OwnerOf("space-a"));
            Assert.True(restored.IsRevoked("writer", null, "old-token"));
            await Run(target, async http =>
            {
                Assert.Equal(HttpStatusCode.Unauthorized, (await W.Pull(http, revoked, "space-a")).Status);
                Assert.Equal(HttpStatusCode.NotFound, (await W.Pull(http, removed, "space-a")).Status);
                Assert.Equal(HttpStatusCode.NotFound, (await W.Pull(http, issuing.Token("later"), "space-a")).Status);
                Assert.Equal(HttpStatusCode.Forbidden, (await W.Push(http, reader, "space-a", W.Put("op2", "n2", "denied", null))).Status);
                Assert.Equal(HttpStatusCode.OK, (await W.Push(http, writer, "space-a", W.Put("op1", "n1", "before", null))).Status);
                var (status, page) = await W.Pull(http, reader, "space-a");
                Assert.Equal(HttpStatusCode.OK, status);
                Assert.Equal("before", (string)Assert.Single(page!["deltas"]!.AsArray())!["body"]!);
            });
            Assert.Empty(BackupSet.Verify(backup));
        }
        finally { Directory.Delete(root, true); }
    }
}
