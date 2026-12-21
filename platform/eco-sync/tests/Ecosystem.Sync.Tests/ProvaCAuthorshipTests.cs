using System.Net;
using System.Text.Json.Nodes;

namespace Ecosystem.Sync.Tests;

/// <summary>Authorship is stamped by the server from the authenticated principal; nothing in the payload can set, spoof or poison it.</summary>
public sealed class ProvaCAuthorshipTests
{
    private const string A = TestHost.TokenA, B = TestHost.TokenB;

    private static async Task<List<(long Seq, string Id, string? Author)>> PullAll(HttpClient h, string token, string space, int limit)
    {
        var all = new List<(long, string, string?)>(); string? cursor = null;
        while (true)
        {
            var (_, page) = await W.Pull(h, token, space, $"?limit={limit}" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)));
            all.AddRange(page!["deltas"]!.AsArray().Select(d => ((long)d!["seq"]!, (string)d["recordId"]!, (string?)d["author"])));
            cursor = (string)page["nextCursor"]!;
            if (!(bool)page["hasMore"]!) return all;
        }
    }

    [Fact]
    public async Task Author_IsThePrincipalOfTheToken_InReceiptsAndPulls_AndAClientCannotSetIt()
    {
        await using var h = await TestHost.StartAsync();
        var (_, r) = await W.Push(h.Http, A, "shared-name", W.Put("o1", "n1", "um", null));
        Assert.Equal("tenant-a", (string)r!["receipt"]!["author"]!);
        // forging attempts: an author member, a replicaId that looks like another principal, a lookalike in other members
        var forged = W.Put("o2", "n2", "dois", null); forged["author"] = "tenant-b";
        Assert.Equal(HttpStatusCode.BadRequest, (await W.Push(h.Http, A, "shared-name", forged)).Status);
        foreach (var name in new[] { "Author", "authorId", "principal", "principalId", "createdBy" })
        {
            var f = W.Put("o3" + name, "n3", "tres", null); f[name] = "tenant-b";
            Assert.Equal(HttpStatusCode.BadRequest, (await W.Push(h.Http, A, "shared-name", f)).Status);
        }
        var (_, viaReplica) = await W.Push(h.Http, A, "shared-name", W.Put("o4", "n4", "quatro", null, replica: "tenant-b"));
        Assert.Equal("tenant-a", (string)viaReplica!["receipt"]!["author"]!); // replicaId is a device label, never an identity
        var (_, byB) = await W.Push(h.Http, B, "shared-name", W.Put("o5", "n5", "cinco", null, replica: "tenant-a"));
        Assert.Equal("tenant-b", (string)byB!["receipt"]!["author"]!);
        var rows = await PullAll(h.Http, B, "shared-name", 100);
        Assert.Equal(new[] { ("n1", "tenant-a"), ("n4", "tenant-a"), ("n5", "tenant-b") }, rows.Select(x => (x.Id, x.Author!)).ToArray());
    }

    [Fact]
    public async Task TwoPrincipalsInOneSpace_KeepDistinctAuthorship_AfterConflict_Restart_AndPagedPull()
    {
        await using var h = await TestHost.StartAsync();
        var (_, first) = await W.Push(h.Http, A, "shared-name", W.Put("a1", "doc", "base", null));
        var rev = (string)first!["receipt"]!["revision"]!;
        // both edit from the same revision: B wins the race, A conflicts and its authorship must not appear on the canonical head
        var (_, bWin) = await W.Push(h.Http, B, "shared-name", W.Put("b1", "doc", "edicao de B", rev, replica: "same-device"));
        var (_, aLose) = await W.Push(h.Http, A, "shared-name", W.Put("a2", "doc", "edicao de A", rev, replica: "same-device"));
        Assert.Equal("accepted", (string)bWin!["outcome"]!);
        Assert.Equal("conflict", (string)aLose!["outcome"]!);
        Assert.Null(aLose["receipt"]!["author"]); // a conflict wrote nothing, so it claims no authorship
        var (_, aThen) = await W.Push(h.Http, A, "shared-name", W.Put("a3", "doc", "A resolve", (string)bWin["receipt"]!["revision"]!, replica: "same-device"));
        for (var i = 0; i < 6; i++)
            await W.Push(h.Http, i % 2 == 0 ? A : B, "shared-name", W.Put("m" + i, "extra" + i, "x", null, replica: "same-device"));

        void Expect(List<(long Seq, string Id, string? Author)> rows) =>
            Assert.Equal(new[] { "tenant-a", "tenant-b", "tenant-a", "tenant-a", "tenant-b", "tenant-a", "tenant-b", "tenant-a", "tenant-b" }, rows.Select(r => r.Author!).ToArray());
        Expect(await PullAll(h.Http, A, "shared-name", 2)); // small pages
        await h.RestartAsync();
        Expect(await PullAll(h.Http, B, "shared-name", 3));
        Expect(await PullAll(h.Http, A, "shared-name", 500));
        // the same device label and the same opId from both principals are two different operations, not one receipt shared between them
        var (_, a) = await W.Push(h.Http, A, "shared-name", W.Put("same-op", "own-a", "de A", null, replica: "same-device"));
        var (_, b) = await W.Push(h.Http, B, "shared-name", W.Put("same-op", "own-b", "de B", null, replica: "same-device"));
        Assert.Equal(("accepted", "tenant-a"), ((string)a!["outcome"]!, (string)a["receipt"]!["author"]!));
        Assert.Equal(("accepted", "tenant-b"), ((string)b!["outcome"]!, (string)b["receipt"]!["author"]!)); // not "keyMismatch", not A's receipt
        var (_, again) = await W.Push(h.Http, A, "shared-name", W.Put("same-op", "own-a", "de A", null, replica: "same-device"));
        Assert.Equal(("duplicate", "tenant-a"), ((string)again!["outcome"]!, (string)again["receipt"]!["author"]!));
        Invariants.Check(h.DbPath);
    }

    [Fact]
    public async Task APrincipal_CannotPoisonOrReadAnotherPrincipalsIdempotencyKey()
    {
        await using var h = await TestHost.StartAsync();
        // B squats on A's future (replica, op) with different content, in the shared space
        await W.Push(h.Http, B, "shared-name", W.Put("victim-op", "squat", "lixo", null, replica: "dev1"));
        var (_, a) = await W.Push(h.Http, A, "shared-name", W.Put("victim-op", "real", "conteudo real", null, replica: "dev1"));
        Assert.Equal("accepted", (string)a!["outcome"]!);
        // B replaying A's exact op does not receive A's receipt: it is a new operation of B's
        var (_, replay) = await W.Push(h.Http, B, "shared-name", W.Put("victim-op", "real", "conteudo real", null, replica: "dev1"));
        Assert.NotEqual("duplicate", (string)replay!["outcome"]!);
        Assert.NotEqual("tenant-a", (string?)replay["receipt"]?["author"]);
    }

    [Fact]
    public async Task DatabaseWrittenBeforeAuthorship_IsUpgradedInPlace_RowsKeepNoAuthor_AndLegacyReceiptsStayIdempotent()
    {
        await using var h = await TestHost.StartAsync();
        await W.Push(h.Http, A, "space-a", W.Put("new1", "n1", "recente", null));
        // turn the file into a pre-authorship one: no author columns, plain replica keys
        await h.RestartWithAsync(db =>
        {
            using var c = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={db};Pooling=False");
            c.Open();
            foreach (var sql in new[]
            {
                "UPDATE receipts SET replica='r1'", "UPDATE receipts SET author=NULL", "UPDATE log SET author=NULL", "UPDATE records SET author=NULL",
                "ALTER TABLE receipts DROP COLUMN author", "ALTER TABLE log DROP COLUMN author", "ALTER TABLE records DROP COLUMN author",
            })
            { using var cmd = c.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery(); }
        });
        var (_, page) = await W.Pull(h.Http, A, "space-a");
        Assert.Null(page!["deltas"]![0]!["author"]); // honest: unknown, not guessed
        var (_, dup) = await W.Push(h.Http, A, "space-a", W.Put("new1", "n1", "recente", null)); // retry across the upgrade: still the same op
        Assert.Equal("duplicate", (string)dup!["outcome"]!);
        var (_, fresh) = await W.Push(h.Http, B, "shared-name", W.Put("x", "x", "x", null));
        Assert.Equal("tenant-b", (string)fresh!["receipt"]!["author"]!);
        Invariants.Check(h.DbPath);
    }
}
