using System.Net;
using System.Security.Cryptography;
using Ecosystem.Sync.Server;
using Microsoft.IdentityModel.Tokens;

namespace Ecosystem.Sync.Tests;

public sealed partial class SqliteAuthorizationTests
{
    // Change authority once, deterministically between the initial authenticated
    // snapshot and the effect. All decisions still come from the real resolver.
    private sealed class AfterSnapshot(IPrincipalResolver inner, Action change) : IPrincipalResolver
    {
        private Action? _once = change;
        public async ValueTask<Principal?> ResolveAsync(string token, CancellationToken ct)
        {
            var snapshot = await inner.ResolveAsync(token, ct);
            if (snapshot is not null) Interlocked.Exchange(ref _once, null)?.Invoke();
            return snapshot;
        }
    }

    [Theory]
    [InlineData("remove", HttpStatusCode.NotFound)]
    [InlineData("read", HttpStatusCode.Forbidden)]
    [InlineData("session", HttpStatusCode.Unauthorized)]
    public async Task ProvaD_RevokedDuringPush_PreservesOutboxAcrossRestart(string change, HttpStatusCode expected)
    {
        var dir = Directory.CreateTempSubdirectory("eco-p12-revoke-");
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "test" };
        var port = FreePort();
        var authority = new SqliteAuthorization(Path.Combine(dir.FullName, "authz.db"));
        authority.Grant("a", "space-a", SpaceAccess.ReadWrite, "operator");
        authority.Grant("b", "space-a", SpaceAccess.ReadWrite, "operator");
        var reader = Token(key, "a", "a1");
        var bearer = Token(key, "b", "b1");
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
        MiniClient.MiniClient Consumer() => new(http, "space-a", () => bearer, "replica-b");
        void Change()
        {
            if (change == "session") authority.RevokeSession("b1");
            else if (change == "read") authority.Grant("b", "space-a", SpaceAccess.Read, "operator");
            else Assert.True(authority.Revoke("b", "space-a"));
        }
        async Task Denied(MiniClient.MiniClient client)
        {
            var before = client.ExportState();
            var error = await Assert.ThrowsAsync<HttpRequestException>(() => client.PushAsync(Ct));
            Assert.Equal(expected, error.StatusCode);
            Assert.Equal(before, client.ExportState());
            Assert.Empty(client.Outcomes);
            var (status, page) = await W.Pull(http, reader, "space-a");
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Empty(page!["deltas"]!.AsArray());
        }

        var app = await StartAsync(dir.FullName, port, key, Change);
        var state = Path.Combine(dir.FullName, "local.json");
        try
        {
            var client = Consumer();
            client.Set("one", "pending");
            await Denied(client);
            await File.WriteAllTextAsync(state, client.ExportState(), Ct);
        }
        finally { await StopAsync(app); }

        var resumed = Consumer();
        resumed.ImportState(await File.ReadAllTextAsync(state, Ct));
        Assert.Equal(1, resumed.Pending);
        resumed.Set("two", "offline");
        Assert.Equal(2, resumed.Pending);
        app = await StartAsync(dir.FullName, port, key);
        try
        {
            await Denied(resumed);
            if (change == "session") bearer = Token(key, "b", "b2");
            else authority.Grant("b", "space-a", SpaceAccess.ReadWrite, "operator");
            Assert.Equal(2, await resumed.PushAsync(Ct));
            Assert.Equal(["accepted", "accepted"], resumed.Outcomes);
            Assert.Equal(0, resumed.Pending);
            var observer = new MiniClient.MiniClient(http, "space-a", () => reader, "replica-a");
            Assert.Equal(2, await observer.PullAsync(Ct));
            Assert.Equal("pending", observer.Replica["one"].Text);
            Assert.Equal("offline", observer.Replica["two"].Text);
            var (status, history) = await W.Pull(http, reader, "space-a");
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal([1L, 2L], history!["deltas"]!.AsArray().Select(d => (long)d!["seq"]!));
        }
        finally { await StopAsync(app); dir.Delete(recursive: true); }
    }

    [Fact]
    public async Task ProvaD_GrantRemovedDuringPull_DoesNotPublishOrAdvanceCursor()
    {
        var dir = Directory.CreateTempSubdirectory("eco-p12-pull-");
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "test" };
        var port = FreePort();
        var authority = new SqliteAuthorization(Path.Combine(dir.FullName, "authz.db"));
        authority.Grant("a", "space-a", SpaceAccess.ReadWrite, "operator");
        authority.Grant("b", "space-a", SpaceAccess.Read, "operator");
        using var http = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/") };
        var ownerToken = Token(key, "a", "a1");
        var bearer = Token(key, "b", "b1");
        var app = await StartAsync(dir.FullName, port, key);
        try
        {
            var owner = new MiniClient.MiniClient(http, "space-a", () => ownerToken, "replica-a");
            owner.Set("one", "private");
            Assert.Equal(1, await owner.PushAsync(Ct));
        }
        finally { await StopAsync(app); }
        app = await StartAsync(dir.FullName, port, key, () => Assert.True(authority.Revoke("b", "space-a")));
        try
        {
            var client = new MiniClient.MiniClient(http, "space-a", () => bearer, "replica-b");
            var before = client.ExportState();
            var denied = await Assert.ThrowsAsync<HttpRequestException>(() => client.PullAsync(Ct));
            Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
            Assert.Equal(before, client.ExportState());
            authority.Grant("b", "space-a", SpaceAccess.Read, "operator");
            Assert.Equal(1, await client.PullAsync(Ct));
            Assert.Equal("private", client.Replica["one"].Text);
        }
        finally { await StopAsync(app); dir.Delete(recursive: true); }
    }
}
