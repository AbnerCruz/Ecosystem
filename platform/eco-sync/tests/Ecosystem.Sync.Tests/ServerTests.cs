using System.Net;
using System.Text.Json.Nodes;
using Ecosystem.Sync.MiniClient;
using Microsoft.Data.Sqlite;

namespace Ecosystem.Sync.Tests;

public sealed class ServerTests
{
    private const string A = TestHost.TokenA;
    private static string Outcome(JsonObject? j) => (string)j!["outcome"]!;

    [Fact]
    public async Task PushThenPull_PagesInOrder_AndFiltersByType()
    {
        await using var h = await TestHost.StartAsync();
        for (var i = 1; i <= 7; i++)
        {
            var (s, j) = await W.Push(h.Http, A, "space-a", W.Put("op" + i, "id" + i, "texto " + i, null, type: i % 2 == 0 ? "test.even" : "test.odd"));
            Assert.Equal(HttpStatusCode.OK, s);
            Assert.Equal("accepted", Outcome(j));
            Assert.Equal(i, (long)j!["receipt"]!["seq"]!); // per space, gapless, transactional
        }
        var seen = new List<long>();
        string? cursor = null;
        while (true)
        {
            var (s, page) = await W.Pull(h.Http, A, "space-a", "?limit=3" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)));
            Assert.Equal(HttpStatusCode.OK, s);
            seen.AddRange(page!["deltas"]!.AsArray().Select(d => (long)d!["seq"]!));
            cursor = (string)page["nextCursor"]!;
            if (!(bool)page["hasMore"]!) break;
        }
        Assert.Equal([1, 2, 3, 4, 5, 6, 7], seen);
        var (_, evens) = await W.Pull(h.Http, A, "space-a", "?type=test.even");
        Assert.Equal([2, 4, 6], evens!["deltas"]!.AsArray().Select(d => (long)d!["seq"]!));
        // a cursor taken after the end returns nothing new, and later pushes show up after it
        var (_, end) = await W.Pull(h.Http, A, "space-a", "?cursor=" + Uri.EscapeDataString(cursor!));
        Assert.Empty(end!["deltas"]!.AsArray());
        await W.Push(h.Http, A, "space-a", W.Put("op8", "id8", "oitavo", null));
        var (_, more) = await W.Pull(h.Http, A, "space-a", "?cursor=" + Uri.EscapeDataString(cursor!));
        Assert.Equal(8, (long)more!["deltas"]![0]!["seq"]!);
    }

    [Fact]
    public async Task RepeatedOp_IsADuplicate_WithTheOriginalReceipt_AndNoSecondRevision()
    {
        await using var h = await TestHost.StartAsync();
        var op = W.Put("op1", "n1", "um", null);
        var (_, first) = await W.Push(h.Http, A, "space-a", op);
        var (_, again) = await W.Push(h.Http, A, "space-a", op);
        Assert.Equal("accepted", Outcome(first));
        Assert.Equal("duplicate", Outcome(again));
        Assert.Equal(first!["receipt"]!.ToJsonString(), again!["receipt"]!.ToJsonString());
        var (_, page) = await W.Pull(h.Http, A, "space-a");
        Assert.Single(page!["deltas"]!.AsArray());
        // same key, different content: refused
        var (_, mismatch) = await W.Push(h.Http, A, "space-a", W.Put("op1", "n1", "outro", null));
        Assert.Equal("rejected", Outcome(mismatch));
        Assert.Equal("keyMismatch", (string)mismatch!["reason"]!);
    }

    [Fact]
    public async Task StaleExpectedRevision_IsAConflict_AndWritesNothing_AndReplaysTheSame()
    {
        await using var h = await TestHost.StartAsync();
        var (_, first) = await W.Push(h.Http, A, "space-a", W.Put("op1", "n1", "base", null));
        var rev1 = (string)first!["receipt"]!["revision"]!;
        var (_, second) = await W.Push(h.Http, A, "space-a", W.Put("op2", "n1", "do A", rev1, replica: "A"));
        Assert.Equal("accepted", Outcome(second));
        var stale = W.Put("op3", "n1", "do B", rev1, replica: "B");
        var (_, conflict) = await W.Push(h.Http, A, "space-a", stale);
        Assert.Equal("conflict", Outcome(conflict));
        Assert.Equal((string)second!["receipt"]!["revision"]!, (string)conflict!["canonicalRevision"]!);
        var (_, replay) = await W.Push(h.Http, A, "space-a", stale);
        Assert.Equal(conflict.ToJsonString(), replay!.ToJsonString());
        var (_, page) = await W.Pull(h.Http, A, "space-a");
        Assert.Equal(2, page!["deltas"]!.AsArray().Count);
        // creating an id that already exists (expected null) is a conflict too
        var (_, dup) = await W.Push(h.Http, A, "space-a", W.Put("op4", "n1", "novo", null));
        Assert.Equal("conflict", Outcome(dup));
    }

    [Fact]
    public async Task Tombstone_IsFinal_ShownInPull_AndReleasesTheKey()
    {
        await using var h = await TestHost.StartAsync();
        var (_, c) = await W.Push(h.Http, A, "space-a", W.Put("op1", "n1", "texto", null, key: "Pasta/Nota.md"));
        var (_, d) = await W.Push(h.Http, A, "space-a", W.Delete("op2", "n1", (string)c!["receipt"]!["revision"]!));
        Assert.Equal("accepted", Outcome(d));
        var (_, page) = await W.Pull(h.Http, A, "space-a");
        var last = page!["deltas"]![1]!;
        Assert.True((bool)last["deleted"]!);
        Assert.Null(last["body"]);
        Assert.Equal("Pasta/Nota.md", (string)last["key"]!);
        // nothing resurrects it
        var (_, back) = await W.Push(h.Http, A, "space-a", W.Put("op3", "n1", "volta", (string)d!["receipt"]!["revision"]!));
        Assert.Equal("rejected", Outcome(back));
        Assert.Equal("tombstoned", (string)back!["reason"]!);
        var (_, again) = await W.Push(h.Http, A, "space-a", W.Put("op4", "n1", "volta", null));
        Assert.Equal("tombstoned", (string)again!["reason"]!);
        // the key is free for another record
        var (_, other) = await W.Push(h.Http, A, "space-a", W.Put("op5", "n2", "outro", null, key: "pasta/nota.md"));
        Assert.Equal("accepted", Outcome(other));
    }

    [Fact]
    public async Task Key_IsUniqueIgnoringCase_AmongLiveRecords_AndRekeyMovesWithoutABody()
    {
        await using var h = await TestHost.StartAsync();
        await W.Push(h.Http, A, "space-a", W.Put("op1", "n1", "um", null, key: "Nota.md"));
        var (_, clash) = await W.Push(h.Http, A, "space-a", W.Put("op2", "n2", "dois", null, key: "NOTA.md"));
        Assert.Equal("keyCollision", (string)clash!["reason"]!);
        var (_, ok) = await W.Push(h.Http, A, "space-a", W.Put("op3", "n2", "dois", null, key: "Outra.md"));
        var rev2 = (string)ok!["receipt"]!["revision"]!;
        var rekey = new JsonObject
        {
            ["replicaId"] = "r1", ["opId"] = "op4", ["recordType"] = "test.rec", ["recordId"] = "n2", ["kind"] = "rekey",
            ["expectedRevision"] = rev2, ["revision"] = "rev-moved", ["key"] = "Movida.md", ["bodyHash"] = W.Hash("dois"),
        };
        var (_, moved) = await W.Push(h.Http, A, "space-a", rekey);
        Assert.Equal("accepted", Outcome(moved));
        var (_, page) = await W.Pull(h.Http, A, "space-a");
        var d = page!["deltas"]!.AsArray().Last()!;
        Assert.Equal("dois", (string)d["body"]!);
        Assert.Equal("Movida.md", (string)d["key"]!);
        rekey["opId"] = "op5"; rekey["expectedRevision"] = "rev-moved"; rekey["bodyHash"] = W.Hash("adulterado");
        var (_, bad) = await W.Push(h.Http, A, "space-a", rekey);
        Assert.Equal("invalid", (string)bad!["reason"]!);
    }

    [Fact]
    public async Task ServerRestart_LosesNothing_KeepsReceiptsAndSeq()
    {
        await using var h = await TestHost.StartAsync();
        var op = W.Put("op1", "n1", "durável", null);
        var (_, first) = await W.Push(h.Http, A, "space-a", op);
        for (var i = 2; i <= 20; i++) await W.Push(h.Http, A, "space-a", W.Put("op" + i, "n" + i, "texto " + i, null));
        await h.RestartAsync();
        var (_, page) = await W.Pull(h.Http, A, "space-a", "?limit=100");
        Assert.Equal(20, page!["deltas"]!.AsArray().Count);
        Assert.Equal("durável", (string)page["deltas"]![0]!["body"]!);
        var (_, dup) = await W.Push(h.Http, A, "space-a", op);          // a retry that crossed the restart
        Assert.Equal("duplicate", Outcome(dup));
        Assert.Equal(first!["receipt"]!.ToJsonString(), dup!["receipt"]!.ToJsonString());
        var (_, next) = await W.Push(h.Http, A, "space-a", W.Put("op21", "n21", "depois", null));
        Assert.Equal(21, (long)next!["receipt"]!["seq"]!);
        // the file is a real WAL database, kept with full sync
        await h.StopAsync();
        using var c = new SqliteConnection($"Data Source={h.DbPath};Mode=ReadOnly");
        c.Open();
        using var cmd = c.CreateCommand(); cmd.CommandText = "PRAGMA journal_mode"; 
        Assert.Equal("wal", (string)cmd.ExecuteScalar()!);
    }

    [Fact]
    public async Task ConcurrentIdenticalOps_MakeExactlyOneRevision()
    {
        await using var h = await TestHost.StartAsync();
        var op = W.Put("opX", "n1", "corrida", null);
        var results = await Task.WhenAll(Enumerable.Range(0, 32).Select(_ => W.Push(h.NewClient(), A, "space-a", op)));
        Assert.All(results, r => Assert.Equal(HttpStatusCode.OK, r.Status));
        Assert.Equal(1, results.Count(r => Outcome(r.Json) == "accepted"));
        Assert.Equal(31, results.Count(r => Outcome(r.Json) == "duplicate"));
        Assert.Single(results.Select(r => r.Json!["receipt"]!.ToJsonString()).Distinct());
        var (_, page) = await W.Pull(h.Http, A, "space-a");
        Assert.Single(page!["deltas"]!.AsArray());
    }

    [Fact]
    public async Task ConcurrentWritersToTheSameRecord_OnlyOneWinsEachRevision()
    {
        await using var h = await TestHost.StartAsync();
        var (_, first) = await W.Push(h.Http, A, "space-a", W.Put("base", "n1", "base", null));
        var rev = (string)first!["receipt"]!["revision"]!;
        var results = await Task.WhenAll(Enumerable.Range(0, 16).Select(i => W.Push(h.NewClient(), A, "space-a", W.Put("w" + i, "n1", "escrita " + i, rev, replica: "r" + i))));
        Assert.Equal(1, results.Count(r => Outcome(r.Json) == "accepted"));
        Assert.Equal(15, results.Count(r => Outcome(r.Json) == "conflict"));
    }

    [Fact]
    public async Task CrossTenant_IsDenied_WithoutRevealingExistence_AndDataNeverLeaks()
    {
        await using var h = await TestHost.StartAsync();
        await W.Push(h.Http, A, "space-a", W.Put("op1", "segredo", "só do tenant A", null));
        await W.Push(h.Http, TestHost.TokenB, "space-b", W.Put("op1", "dele", "só do tenant B", null));

        // B tries A's space: read and write
        var (readStatus, readBody) = await W.Pull(h.Http, TestHost.TokenB, "space-a");
        var (writeStatus, _) = await W.Push(h.Http, TestHost.TokenB, "space-a", W.Put("x", "segredo", "invasão", null));
        Assert.Equal(HttpStatusCode.NotFound, readStatus);
        Assert.Equal(HttpStatusCode.NotFound, writeStatus);
        Assert.DoesNotContain("tenant A", readBody!.ToJsonString());
        // same answer as a space that does not exist anywhere
        var (ghostStatus, ghostBody) = await W.Pull(h.Http, TestHost.TokenB, "space-fantasma");
        Assert.Equal(readStatus, ghostStatus);
        Assert.Equal(readBody.ToJsonString(), ghostBody!.ToJsonString());
        // a hostile space name is just "not found"
        var (weird, _) = await W.Pull(h.Http, A, "..%2Fspace-b");
        Assert.True(weird is HttpStatusCode.NotFound or HttpStatusCode.BadRequest);
        // A's data is untouched and B's stream holds only B's
        var (_, a) = await W.Pull(h.Http, A, "space-a");
        Assert.Equal("só do tenant A", (string)a!["deltas"]![0]!["body"]!);
        var (_, b) = await W.Pull(h.Http, TestHost.TokenB, "space-b");
        Assert.Equal(["dele"], b!["deltas"]!.AsArray().Select(d => (string)d!["recordId"]!));
        // the same space name granted to both tenants is still ONE shared space by design of the grant: ids do not collide across different spaces
        var (_, ida) = await W.Push(h.Http, A, "space-a", W.Put("op2", "dele", "id igual, outro espaço", null));
        Assert.Equal("accepted", Outcome(ida)); // 'dele' exists only in space-b, so it is new here
        // a read-only grant cannot write
        var (ro, _) = await W.Push(h.Http, TestHost.TokenReader, "space-a", W.Put("r1", "z", "x", null));
        Assert.Equal(HttpStatusCode.Forbidden, ro);
        var (rr, _) = await W.Pull(h.Http, TestHost.TokenReader, "space-a");
        Assert.Equal(HttpStatusCode.OK, rr);
        // unauthenticated variants
        Assert.Equal(HttpStatusCode.Unauthorized, (await W.Pull(h.Http, null, "space-a")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await W.Pull(h.Http, "token-qualquer", "space-a")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await W.Push(h.Http, "", "space-a", W.Put("u", "z", "x", null))).Status);
    }

    [Fact]
    public async Task RevokedToken_IsDeniedAtOnce()
    {
        await using var h = await TestHost.StartAsync();
        Assert.Equal(HttpStatusCode.OK, (await W.Pull(h.Http, A, "space-a")).Status);
        Assert.True(h.Tokens.Revoke(A));
        Assert.Equal(HttpStatusCode.Unauthorized, (await W.Pull(h.Http, A, "space-a")).Status);
        Assert.Equal(HttpStatusCode.Unauthorized, (await W.Push(h.Http, A, "space-a", W.Put("op", "n", "x", null))).Status);
        var (_, page) = await W.Pull(h.Http, TestHost.TokenReader, "space-a");
        Assert.Empty(page!["deltas"]!.AsArray()); // nothing was written after the revocation
    }

    [Fact]
    public async Task InvalidAndOversizedPayloads_AreRefused_AndNothingIsWritten()
    {
        await using var h = await TestHost.StartAsync(maxBody: 2048);
        async Task<HttpStatusCode> Status(string raw) => (await W.PushRaw(h.Http, A, "space-a", raw)).Status;
        Assert.Equal(HttpStatusCode.BadRequest, await Status("{não é json"));
        Assert.Equal(HttpStatusCode.BadRequest, await Status("null"));
        Assert.Equal(HttpStatusCode.BadRequest, await Status("[]"));
        var good = W.Put("op1", "n1", "ok", null);
        var extra = (JsonObject)good.DeepClone(); extra["campoNovo"] = 1;
        Assert.Equal(HttpStatusCode.BadRequest, await Status(extra.ToJsonString()));
        foreach (var (field, value) in new (string, JsonNode?)[] { ("kind", "explodir"), ("opId", "tem espaço"), ("opId", new string('x', 65)), ("recordType", null),
                     ("recordId", "a\u0001b"), ("recordId", new string('i', 129)), ("revision", null), ("key", new string('k', 1025)), ("bodyHash", "ZZ" + new string('0', 62)), ("body", null) })
        {
            var bad = (JsonObject)good.DeepClone(); bad[field] = value;
            Assert.Equal(HttpStatusCode.BadRequest, await Status(bad.ToJsonString()));
        }
        var deleteWithBody = W.Delete("op2", "n1", null); deleteWithBody["body"] = "x";
        Assert.Equal(HttpStatusCode.BadRequest, await Status(deleteWithBody.ToJsonString()));
        // the hash must match the body: refused as invalid, not stored
        var wrongHash = W.Put("op3", "n1", "texto", null); wrongHash["bodyHash"] = W.Hash("outro texto");
        var (s, j) = await W.Push(h.Http, A, "space-a", wrongHash);
        Assert.Equal(HttpStatusCode.OK, s);
        Assert.Equal("invalid", (string)j!["reason"]!);
        // oversized body (by UTF-8 bytes, not characters) and oversized request
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await W.Push(h.Http, A, "space-a", W.Put("op4", "n1", new string('é', 1100), null))).Status);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await W.Push(h.Http, A, "space-a", W.Put("op5", "n1", new string('a', 300_000), null))).Status);
        Assert.Equal(HttpStatusCode.OK, (await W.Push(h.Http, A, "space-a", W.Put("op6", "n1", new string('a', 2048), null))).Status); // exactly at the limit
        // pull parameters
        Assert.Equal(HttpStatusCode.BadRequest, (await W.Pull(h.Http, A, "space-a", "?cursor=lixo")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await W.Pull(h.Http, A, "space-a", "?limit=0")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await W.Pull(h.Http, A, "space-a", "?limit=501")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await W.Pull(h.Http, A, "space-a", "?type=a%20b")).Status);
        var (_, page) = await W.Pull(h.Http, A, "space-a");
        Assert.Single(page!["deltas"]!.AsArray()); // only op6
    }

    [Fact]
    public async Task Info_IsPublic_AndDeclaresTheContractAndLimits()
    {
        await using var h = await TestHost.StartAsync();
        var info = JsonNode.Parse(await h.Http.GetStringAsync("eco-sync/v1/info", TestContext.Current.CancellationToken))!;
        Assert.Equal("eco-sync", (string)info["contract"]!);
        Assert.Equal("1.0", (string)info["version"]!);
        Assert.Equal(1024 * 1024, (long)info["maxBodyBytes"]!);
    }

    [Fact]
    public async Task SpaceStream_SurvivesInterleavedSpaces_WithIndependentSeq()
    {
        await using var h = await TestHost.StartAsync();
        await W.Push(h.Http, A, "space-a", W.Put("op1", "n1", "a1", null));
        await W.Push(h.Http, A, "shared-name", W.Put("op1", "n1", "compartilhado", null));
        var (_, again) = await W.Push(h.Http, A, "space-a", W.Put("op2", "n2", "a2", null));
        Assert.Equal(2, (long)again!["receipt"]!["seq"]!);
        var (_, other) = await W.Pull(h.Http, A, "shared-name");
        Assert.Equal(1, (long)other!["deltas"]![0]!["seq"]!);
    }
}
