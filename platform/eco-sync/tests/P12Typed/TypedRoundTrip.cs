using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Ecosystem.Sync.Server;
using Microsoft.IdentityModel.Tokens;
using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;

namespace Ecosystem.Sync.Tests;

public sealed partial class SqliteAuthorizationTests
{
    [Fact]
    public async Task P12_TypedEditsRoundTripWithRevokedGrant()
    {
        var root = Directory.CreateTempSubdirectory("p12-typed-");
        using var rsa = RSA.Create(2048);
        var key = new RsaSecurityKey(rsa) { KeyId = "typed" };
        var port = FreePort();
        using var http = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
            { BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromSeconds(10) };
        const string space = "typed-a";
        var binding = http.BaseAddress + "|" + space;
        var a = Token(key, "owner", "a1");
        var b = Token(key, "editor", "b1");
        var grants = new SqliteAuthorization(Path.Combine(root.FullName, "authz.db"));
        var owner = new HttpSyncAuthority(http, space, () => a);
        var editor = new HttpSyncAuthority(http, space, () => b);
        SyncedTypedDataStore Open(string name) => SyncedTypedDataStore.Open(Path.Combine(root.FullName, name));
        static double Price(SyncedTypedDataStore db) => db.Get("Produto", "p1")!.Values["preco"]!.GetValue<double>();
        static string Canon(SyncedTypedDataStore db)
        {
            var state = JsonNode.Parse(db.ExportCanonical())!.AsObject();
            state.Remove("seq"); // local log counter
            return state.ToJsonString();
        }
        static void Complete(TypedSyncSummary result)
        {
            Assert.False(result.Interrupted, result.Error);
            Assert.Null(result.Error);
            Assert.Equal(0, result.Pending);
            Assert.Equal(0, result.Rejected);
        }

        var server = await StartAsync(root.FullName, port, key);
        try
        {
            Assert.Equal(ProvisionResult.Created, grants.Provision("owner", space,
                new SyncDatabaseHistory(Path.Combine(root.FullName, "eco-sync.db"))));
            grants.Grant("editor", space, SpaceAccess.ReadWrite, "owner");
            using var first = Open("A");
            first.Commit([DataOp.CreateType(new TypeDef("Produto", 1,
                [new FieldDef("codigo", FieldKind.Text, Required: true, Unique: true),
                 new FieldDef("preco", FieldKind.Number)]))]);
            first.Commit([DataOp.Insert("Produto", new Dictionary<string, object?>
                { ["codigo"] = "café", ["preco"] = 7.5 }, id: "p1")]);
            Complete(first.Sync(owner, binding));
            using var second = Open("B");
            Complete(second.Sync(editor, binding));
            Assert.Equal(7.5, Price(second));
            Assert.Equal(Canon(first), Canon(second));
        }
        finally { await StopAsync(server); }

        // No server or transport in this phase. Commit and close the actual on-disk store.
        string offline;
        using (var second = Open("B"))
        {
            second.Commit([DataOp.Update("Produto", "p1", second.Get("Produto", "p1")!.Revision,
                new Dictionary<string, object?> { ["preco"] = 12.25 })]);
            Assert.Equal(1, second.PendingCount);
            offline = Canon(second);
        }
        Assert.True(grants.Revoke("editor", space));
        server = await StartAsync(root.FullName, port, key);
        try
        {
            using (var second = Open("B"))
            {
                Assert.Equal(offline, Canon(second));
                Assert.Equal(12.25, Price(second));
                var denied = second.Sync(editor, binding);
                Assert.True(denied.Interrupted);
                Assert.Contains("404", denied.Error);
                Assert.Equal(0, denied.Pushed);
                Assert.Equal(1, denied.Pending);
                Assert.Equal(offline, Canon(second));
            }
            using var first = Open("A");
            Complete(first.Sync(owner, binding));
            Assert.Equal(7.5, Price(first));
            var (status, before) = await W.Pull(http, a, space);
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal(2, before!["deltas"]!.AsArray().Count);
            grants.Grant("editor", space, SpaceAccess.ReadWrite, "owner");
            using (var second = Open("B"))
            {
                Assert.Equal(1, second.PendingCount);
                var sent = second.Sync(editor, binding);
                Complete(sent);
                Assert.Equal(1, sent.Pushed);
                Complete(first.Sync(owner, binding));
                Assert.Equal(offline, Canon(first));
                Assert.Equal(Canon(first), Canon(second));
            }
            using var reopened = Open("B");
            Assert.Equal(0, reopened.PendingCount);
            Assert.Equal(offline, Canon(reopened));
            Complete(reopened.Sync(editor, binding));
            var (ok, after) = await W.Pull(http, a, space);
            Assert.Equal(HttpStatusCode.OK, ok);
            var deltas = after!["deltas"]!.AsArray();
            Assert.Equal(["owner", "owner", "editor"], deltas.Select(d => (string)d!["author"]!));
            Assert.All(deltas, d => Assert.Equal("numa.data.tx", (string?)d!["recordType"]));
            Assert.Equal([1L, 2L, 3L], deltas.Select(d => (long)d!["seq"]!));

            // A clean outbox forces the consumer down its independent pull path.
            Assert.True(grants.Revoke("editor", space));
            first.Commit([DataOp.Update("Produto", "p1", first.Get("Produto", "p1")!.Revision,
                new Dictionary<string, object?> { ["preco"] = 15.75 })]);
            Complete(first.Sync(owner, binding));
            var blocked = reopened.Sync(editor, binding);
            Assert.True(blocked.Interrupted);
            Assert.Contains("404", blocked.Error);
            Assert.Equal(0, blocked.Pending);
            Assert.Equal(0, blocked.Pulled);
            Assert.Equal(offline, Canon(reopened));
            grants.Grant("editor", space, SpaceAccess.Read, "owner");
            var caughtUp = reopened.Sync(editor, binding);
            Complete(caughtUp);
            Assert.Equal(1, caughtUp.Applied);
            Assert.Equal(15.75, Price(reopened));
            Assert.Equal(Canon(first), Canon(reopened));
            Assert.Empty(reopened.Notices);
        }
        finally { await StopAsync(server); root.Delete(recursive: true); }
    }
}
