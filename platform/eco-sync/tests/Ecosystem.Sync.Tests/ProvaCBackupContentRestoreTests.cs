using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// Prova C, backup of the sync service's own database (what the Numa ZIP does not cover). The mechanism is the one in the runbook
/// (docs/proposals/eco-sync-defensive/prova-c-recuperacao-e-limites.md §3): SQLite online backup API of the Microsoft.Data.Sqlite package
/// (the runbook's alternatives, the sqlite3 CLI and VACUUM INTO, are not installed here / are covered by ProvaCRecoveryTests). Synthetic data only,
/// loopback, lab tokens, no service is invented.
///
/// What ProvaCRecoveryTests already proved: the backup is consistent while writers run, the restored history has no gaps, the head continues,
/// one old op is a duplicate and a cursor beyond the head is refused. What this adds: the restored CONTENT equals the original (every delta in full:
/// body, record revision, kind, author), several authors in one space, edits/deletes/conflicts, replay of every op by its own principal answers
/// "duplicate" with the original seq and author, a lost op after the backup is accepted again, and a backup from earlier is a strict prefix
/// (so the comparison is not vacuous). Reopening the same database (Prova D) is NOT restoration and is not what is tested here.
/// </summary>
public sealed class ProvaCBackupContentRestoreTests
{
    private const string Space = "shared-name";   // both lab principals (tenant-a, tenant-b) have read/write here

    private sealed record Sent(string Token, JsonObject Op);

    private static async Task<(JsonObject Receipt, string Outcome)> Do(TestHost h, Sent s)
    {
        var (status, json) = await W.Push(h.Http, s.Token, Space, s.Op);
        Assert.Equal(HttpStatusCode.OK, status);
        return ((JsonObject)json!["receipt"]!, (string)json["outcome"]!);
    }

    /// <summary>The whole history of the space, every page, each delta exactly as the server serialises it.</summary>
    private static async Task<List<string>> Dump(TestHost h, string token)
    {
        var all = new List<string>(); string? cursor = null;
        while (true)
        {
            var (status, page) = await W.Pull(h.Http, token, Space, "?limit=7" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)));
            Assert.Equal(HttpStatusCode.OK, status);
            all.AddRange(page!["deltas"]!.AsArray().Select(d => d!.ToJsonString()));
            cursor = (string)page["nextCursor"]!;
            if (!(bool)page["hasMore"]!) break;
        }
        return all;
    }

    private static void Backup(TestHost h, string file)
    {
        using var src = new SqliteConnection($"Data Source={h.DbPath};Mode=ReadOnly;Pooling=False");
        using var dst = new SqliteConnection($"Data Source={file};Pooling=False");
        src.Open(); dst.Open();
        src.BackupDatabase(dst);
        using var chk = dst.CreateCommand(); chk.CommandText = "PRAGMA integrity_check"; Assert.Equal("ok", (string)chk.ExecuteScalar()!);
    }

    private static async Task<TestHost> RestoreInto(string backup)
    {
        var restored = await TestHost.StartAsync();
        await restored.RestartWithAsync(db =>
        {
            File.Copy(backup, db, overwrite: true);
            foreach (var ext in new[] { "-wal", "-shm" }) if (File.Exists(db + ext)) File.Delete(db + ext);   // runbook step 3
        });
        return restored;
    }

    /// <summary>A small realistic history: two authors, a chain of revisions, a delete, a refused stale edit, unicode and a 20 kB body.</summary>
    private static List<Sent> History()
    {
        var a = TestHost.TokenA; var b = TestHost.TokenB;
        string Rev(string t) => "rev-" + W.Hash(t)[..12];
        const string v1 = "# Cálculo\nA derivada de $x^2$ é $2x$ 🙂", v2 = v1 + "\n(revisado por B)";
        var big = new string('ç', 10_000) + "\n" + new string('z', 10_000);
        return
        [
            new(a, W.Put("a1", "nota-1", v1, null, replica: "phone-a")),
            new(b, W.Put("b1", "nota-1", v2, Rev(v1), replica: "laptop-b")),            // B edits on top of A's revision
            new(a, W.Put("a2", "nota-2", "rascunho", null, replica: "phone-a")),
            new(b, W.Delete("b2", "nota-2", Rev("rascunho"), replica: "laptop-b")),       // B deletes A's record
            new(a, W.Put("a3", "nota-3", big, null, replica: "phone-a")),
            new(a, W.Put("a4", "nota-1", "edição velha de A", Rev(v1), replica: "phone-a")), // stale: v1 is no longer the head -> conflict
            new(b, W.Put("b3", "nota-4", "só do B", null, replica: "laptop-b")),
        ];
    }

    [Fact]
    public async Task ARestoredBackupHoldsTheSameContentAuthorsAndRevisionsAsTheOriginal_AndReplayIsIdempotentPerPrincipal()
    {
        await using var origin = await TestHost.StartAsync();
        var history = History();
        var original = new List<(JsonObject Receipt, string Outcome)>();
        foreach (var s in history) original.Add(await Do(origin, s));
        Assert.Contains(original, r => r.Outcome == "conflict");                  // the stale edit really was refused (nothing in the log for it)
        var authors = (await Dump(origin, TestHost.TokenA)).Select(d => (string?)JsonNode.Parse(d)!["author"]).Distinct().OrderBy(x => x).ToArray();
        Assert.Equal(["tenant-a", "tenant-b"], authors);

        var backupFile = Path.Combine(origin.Dir, "backup.db");
        Backup(origin, backupFile);
        var before = await Dump(origin, TestHost.TokenA);

        // the backup is not the place where the original lives: more history on the original after it, then restore elsewhere
        var later = new Sent(TestHost.TokenA, W.Put("a5", "nota-5", "depois do backup", null, replica: "phone-a"));
        await Do(origin, later);

        await using var restored = await RestoreInto(backupFile);
        Invariants.Check(restored.DbPath);

        // 1. same content, in full, for both principals (each sees the same history through its own token)
        Assert.Equal(before, await Dump(restored, TestHost.TokenA));
        Assert.Equal(before, await Dump(restored, TestHost.TokenB));
        Assert.DoesNotContain(await Dump(restored, TestHost.TokenA), d => d.Contains("depois do backup"));

        // 2. replay every op as its own principal: each is a duplicate carrying the ORIGINAL seq and author; nothing is written
        var head = before.Count;
        for (var i = 0; i < history.Count; i++)
        {
            var (receipt, outcome) = await Do(restored, history[i]);
            if (original[i].Outcome == "conflict") continue;                      // a refused op was never recorded: it is judged again, below
            Assert.Equal("duplicate", outcome);
            Assert.Equal((long)original[i].Receipt["seq"]!, (long)receipt["seq"]!);
            Assert.Equal((string?)original[i].Receipt["author"], (string?)receipt["author"]);
        }
        Assert.Equal(before, await Dump(restored, TestHost.TokenA));

        // 3. the op lost with the original after the backup is accepted again, right after the restored head, with its author
        var (lost, lostOutcome) = await Do(restored, later);
        Assert.Equal("accepted", lostOutcome);
        Assert.Equal(head + 1, (long)lost["seq"]!);
        Assert.Equal("tenant-a", (string?)lost["author"]);

        // 4. a client of the lost history is told so (400), not silently skipped
        var (stale, _) = await W.Pull(restored.Http, TestHost.TokenA, Space, "?cursor=" + Uri.EscapeDataString("c1." + (head + 1000)));
        Assert.Equal(HttpStatusCode.BadRequest, stale);
    }

    [Fact]
    public async Task AnEarlierBackupIsAStrictPrefixOfTheOriginal_SoTheContentComparisonIsNotVacuous()
    {
        await using var origin = await TestHost.StartAsync();
        var history = History();
        foreach (var s in history.Take(3)) await Do(origin, s);
        var early = Path.Combine(origin.Dir, "early.db");
        Backup(origin, early);
        foreach (var s in history.Skip(3)) await Do(origin, s);
        var full = await Dump(origin, TestHost.TokenA);

        await using var restored = await RestoreInto(early);
        var back = await Dump(restored, TestHost.TokenA);

        Assert.True(back.Count < full.Count);
        Assert.Equal(full.Take(back.Count), back);          // same history up to the backup...
        Assert.NotEqual(full, back);                        // ...and the comparison does tell the two apart
        // the ops after the backup replay as new (client replay), then both histories agree again op for op
        foreach (var s in history.Skip(3)) await Do(restored, s);
        Assert.Equal(full, await Dump(restored, TestHost.TokenA));
    }
}
