using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json.Nodes;
using Ecosystem.Sync.Server;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Ecosystem.Sync.Tests;

public sealed class NumaSyncHostTests : IDisposable
{
    private const string Base = "/eco-sync/v1";
    private const string Issuer = "https://id.lab.invalid/realms/eco", Audience = "sync-lab", Client = "numa-lab";
    private const string Space = "space-a", Vault = "vault-a";
    private static readonly Uri Origin = new("https://sync.lab.invalid/");
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("eco-numa-sync-host-");

    public void Dispose() => _root.Delete(true);

    [Fact]
    public async Task ExplicitHttpsHostDiscoversOnlyCurrentBindingAndProtectsBothOperations()
    {
        var ct = TestContext.Current.CancellationToken;
        var auth = new SqliteAuthorization(VerifiedSyncHost.AuthorizationPath(_root.FullName, Issuer, Audience));
        var bindings = new SqliteNumaVaultBindings(auth);
        bindings.Migrate();
        Assert.True(auth.AssignOwner("ana", Space, "operator"));
        auth.Grant("ana", Space, SpaceAccess.ReadWrite, "operator");
        auth.Grant("ana", "unbound", SpaceAccess.ReadWrite, "operator");
        Assert.Equal(VaultBindResult.Created, bindings.Bind("ana", Vault, Space, "operator", allowLocalEdits: true));
        using (var history = new SyncStore(VerifiedSyncHost.HistoryPath(_root.FullName, Issuer, Audience), 8192)) { }

        using var identity = RSA.Create(2048);
        var key = new RsaSecurityKey(identity) { KeyId = "test-key" };
        var publicKey = new RsaSecurityKey(identity.ExportParameters(false)) { KeyId = key.KeyId };
        using var tlsKey = RSA.Create(2048);
        var certRequest = new CertificateRequest("CN=localhost", tlsKey, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var tls = certRequest.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(5));
        var options = new NumaSyncHost.Options(Issuer, Audience, Client, Origin, "lab-instance", "history-two", "https://127.0.0.1:0");
        Assert.Throws<ArgumentException>(() => NumaSyncHost.CreateLaboratory(_root.FullName, options with { HistoryGeneration = "" }, [publicKey], tls));
        await using var app = NumaSyncHost.CreateLaboratory(_root.FullName, options, [publicKey], tls);
        await app.StartAsync(ct);
        using var http = new HttpClient(new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, received, _, _) => received?.Thumbprint == tls.Thumbprint
        })
        {
            BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single())
        };

        var phoneA = Token(key, "ana", "phone-a");
        var phoneB = Token(key, "ana", "phone-b");
        using var anonymous = await Send(http, HttpMethod.Get, "/me/vault", null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var stranger = await Send(http, HttpMethod.Get, "/me/vault", Token(key, "bea", "phone-c"));
        Assert.Equal(HttpStatusCode.NotFound, stranger.StatusCode);
        using var hub = await Send(http, HttpMethod.Get, "/me/vault", Token(key, "ana", "hub", "hub-lab"));
        Assert.Equal(HttpStatusCode.Unauthorized, hub.StatusCode);
        using var query = await Send(http, HttpMethod.Get, "/me/vault?vault=anything", phoneA);
        Assert.Equal(HttpStatusCode.BadRequest, query.StatusCode);

        using var found = await Send(http, HttpMethod.Get, "/me/vault", phoneA);
        Assert.Equal(HttpStatusCode.OK, found.StatusCode);
        Assert.True(found.Headers.CacheControl?.NoStore);
        var profile = await found.Content.ReadFromJsonAsync<JsonObject>(ct);
        Assert.NotNull(profile);
        Assert.Equal(10, profile.Count);
        Assert.Equal(Issuer, (string?)profile["issuer"]);
        Assert.Equal(Audience, (string?)profile["audience"]);
        Assert.Equal(Client, (string?)profile["client"]);
        Assert.Equal(Origin.AbsoluteUri, (string?)profile["serviceOrigin"]);
        Assert.Equal("lab-instance", (string?)profile["serviceInstance"]);
        Assert.Equal("ana", (string?)profile["subject"]);
        Assert.Equal(Vault, (string?)profile["vaultId"]);
        Assert.Equal(Space, (string?)profile["space"]);
        Assert.True((bool?)profile["allowLocalEdits"]);
        Assert.Equal("history-two", (string?)profile["historyGeneration"]);
        using var foundAgain = await Send(http, HttpMethod.Get, "/me/vault", phoneB);
        Assert.True(JsonNode.DeepEquals(profile, await foundAgain.Content.ReadFromJsonAsync<JsonObject>(ct)));

        var push = $"/spaces/{Space}/push";
        var pull = $"/spaces/{Space}/pull";
        using var wrongSpace = await Send(http, HttpMethod.Get, "/spaces/unbound/pull", phoneA, Vault, "history-two");
        Assert.Equal(HttpStatusCode.NotFound, wrongSpace.StatusCode);
        using var noHeaders = await Send(http, HttpMethod.Get, pull, phoneA);
        Assert.Equal(HttpStatusCode.Forbidden, noHeaders.StatusCode);
        using var oldGeneration = await Send(http, HttpMethod.Post, push, phoneA, Vault, "history-one", W.Put("old", "old-note", "old", null));
        Assert.Equal(HttpStatusCode.Conflict, oldGeneration.StatusCode);
        using var wrongVault = await Send(http, HttpMethod.Post, push, phoneA, "other-vault", "history-two", W.Put("wrong", "wrong-note", "wrong", null));
        Assert.Equal(HttpStatusCode.Forbidden, wrongVault.StatusCode);
        using var accepted = await Send(http, HttpMethod.Post, push, phoneA, Vault, "history-two", W.Put("one", "one-note", "one", null));
        Assert.Equal(HttpStatusCode.OK, accepted.StatusCode);
        using var visible = await Send(http, HttpMethod.Get, pull, phoneB, Vault, "history-two");
        Assert.Equal(HttpStatusCode.OK, visible.StatusCode);
        var page = await visible.Content.ReadFromJsonAsync<JsonObject>(ct);
        Assert.Equal("one-note", (string?)Assert.Single(page!["deltas"]!.AsArray())!["recordId"]);

        Assert.True(auth.Revoke("ana", Space));
        auth.Grant("ana", Space, SpaceAccess.ReadWrite, "operator");
        using var notRevived = await Send(http, HttpMethod.Get, "/me/vault", phoneA);
        Assert.Equal(HttpStatusCode.NotFound, notRevived.StatusCode);
        using var denied = await Send(http, HttpMethod.Post, push, phoneA, Vault, "history-two", W.Put("revoked", "revoked-note", "revoked", null));
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        Assert.Equal(VaultBindResult.Created, bindings.Bind("ana", "vault-new", Space, "operator", allowLocalEdits: true));
        using var oldBinding = await Send(http, HttpMethod.Post, push, phoneA, Vault, "history-two", W.Put("stale", "stale-note", "stale", null));
        Assert.Equal(HttpStatusCode.Forbidden, oldBinding.StatusCode);
        using var final = await Send(http, HttpMethod.Get, pull, phoneB, "vault-new", "history-two");
        Assert.Equal(HttpStatusCode.OK, final.StatusCode);
        var finalPage = await final.Content.ReadFromJsonAsync<JsonObject>(ct);
        Assert.True(JsonNode.DeepEquals(page, finalPage));
    }

    [Fact]
    public async Task FirstActivationIsExplicitPrivateConcurrentAndNeverReissuesWithdrawnAccess()
    {
        var ct = TestContext.Current.CancellationToken;
        var auth = new SqliteAuthorization(VerifiedSyncHost.AuthorizationPath(_root.FullName, Issuer, Audience));
        var bindings = new SqliteNumaVaultBindings(auth);
        bindings.Migrate();
        using (var history = new SyncStore(VerifiedSyncHost.HistoryPath(_root.FullName, Issuer, Audience), 8192)) { }
        using var identity = RSA.Create(2048);
        var key = new RsaSecurityKey(identity) { KeyId = "test-key" };
        var pub = new RsaSecurityKey(identity.ExportParameters(false)) { KeyId = key.KeyId };
        var options = new NumaSyncHost.Options(Issuer, Audience, Client, Origin, "lab-instance", "history-two", "http://127.0.0.1:0");
        await using var app = NumaSyncHost.CreateLaboratory(_root.FullName, options, [pub]);
        await app.StartAsync(ct);
        using var http = new HttpClient { BaseAddress = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single()) };
        var a = Token(key, "alice", "a");
        var b = Token(key, "alice", "b");
        var other = Token(key, "bob", "c");
        using var lookup = await Send(http, HttpMethod.Get, "/me/vault", a);
        Assert.Equal(HttpStatusCode.NotFound, lookup.StatusCode);
        Assert.Empty(auth.For("alice"));
        using var anonymous = await Send(http, HttpMethod.Post, "/me/vault/activate", null);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var wrongClient = await Send(http, HttpMethod.Post, "/me/vault/activate", Token(key, "alice", "hub", "hub-lab"));
        Assert.Equal(HttpStatusCode.Unauthorized, wrongClient.StatusCode);
        using var injected = await Send(http, HttpMethod.Post, "/me/vault/activate", a, requestBody: new { subject = "bob", space = "their-space" });
        Assert.Equal(HttpStatusCode.BadRequest, injected.StatusCode);
        using var injectedQuery = await Send(http, HttpMethod.Post, "/me/vault/activate?subject=bob", a);
        Assert.Equal(HttpStatusCode.BadRequest, injectedQuery.StatusCode);
        Assert.Empty(auth.For("alice"));

        var results = await Task.WhenAll(Enumerable.Range(0, 6).Select(i => Send(http, HttpMethod.Post, "/me/vault/activate", i % 2 == 0 ? a : b)));
        JsonObject? mine = null;
        foreach (var result in results)
        {
            using (result)
            {
                Assert.Equal(HttpStatusCode.OK, result.StatusCode);
                Assert.True(result.Headers.CacheControl?.NoStore);
                var current = await result.Content.ReadFromJsonAsync<JsonObject>(ct);
                Assert.NotNull(current);
                if (mine == null) mine = current;
                else Assert.True(JsonNode.DeepEquals(mine, current));
            }
        }
        Assert.NotNull(mine);
        var space = (string)mine["space"]!;
        var vault = (string)mine["vaultId"]!;
        Assert.NotEqual(space, vault);
        Assert.Equal("alice", auth.OwnerOf(space));
        Assert.Single(auth.For("alice"));
        Assert.Equal(SpaceAccess.ReadWrite, auth.For("alice")[space]);
        using var second = await Send(http, HttpMethod.Get, "/me/vault", b);
        Assert.True(JsonNode.DeepEquals(mine, await second.Content.ReadFromJsonAsync<JsonObject>(ct)));
        using var denied = await Send(http, HttpMethod.Get, $"/spaces/{space}/pull", other, vault, "history-two");
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
        using var otherActivation = await Send(http, HttpMethod.Post, "/me/vault/activate", other);
        Assert.Equal(HttpStatusCode.OK, otherActivation.StatusCode);
        var theirs = await otherActivation.Content.ReadFromJsonAsync<JsonObject>(ct);
        Assert.NotEqual(space, (string?)theirs!["space"]);
        Assert.NotEqual(vault, (string?)theirs["vaultId"]);

        auth.Revoke("alice", space);
        using var revoked = await Send(http, HttpMethod.Post, "/me/vault/activate", b);
        Assert.Equal(HttpStatusCode.NotFound, revoked.StatusCode);
        auth.Grant("alice", space, SpaceAccess.ReadWrite, "operator");
        using var stillRevoked = await Send(http, HttpMethod.Post, "/me/vault/activate", a);
        Assert.Equal(HttpStatusCode.NotFound, stillRevoked.StatusCode);
        Assert.Single(auth.For("alice"));
        auth.RevokeSubject("charlie");
        using var blocked = await Send(http, HttpMethod.Post, "/me/vault/activate", Token(key, "charlie", "d"));
        Assert.Equal(HttpStatusCode.Unauthorized, blocked.StatusCode);
        Assert.Empty(auth.For("charlie"));
    }

    [Fact]
    public async Task DefaultHostHasNoDiscoveryAndRequiresNoNumaHeader()
    {
        await using var defaultHost = await TestHost.StartAsync();
        using var absent = await Send(defaultHost.Http, HttpMethod.Get, "/me/vault", TestHost.TokenA);
        Assert.Equal(HttpStatusCode.NotFound, absent.StatusCode);
        using var standard = await Send(defaultHost.Http, HttpMethod.Get, "/spaces/space-a/pull", TestHost.TokenA);
        Assert.Equal(HttpStatusCode.OK, standard.StatusCode);
    }

    private static async Task<HttpResponseMessage> Send(HttpClient http, HttpMethod method, string path, string? token,
        string? vault = null, string? generation = null, object? requestBody = null)
    {
        using var request = new HttpRequestMessage(method, Base + path);
        if (token is not null) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (vault is not null) request.Headers.Add("X-Numa-Vault", vault);
        if (generation is not null) request.Headers.Add("X-Numa-History", generation);
        if (requestBody is not null) request.Content = JsonContent.Create(requestBody, options: Wire.Json);
        return await http.SendAsync(request, TestContext.Current.CancellationToken);
    }

    private static string Token(RsaSecurityKey key, string subject, string session, string client = Client)
    {
        var now = DateTime.UtcNow.AddSeconds(-1);
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = Issuer, Audience = Audience, TokenType = "at+jwt",
            Claims = new Dictionary<string, object> { ["sub"] = subject, ["sid"] = session, ["jti"] = Guid.NewGuid().ToString("N"), ["client_id"] = client },
            IssuedAt = now, NotBefore = now, Expires = now.AddMinutes(5),
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.RsaSha256)
        });
    }
}
