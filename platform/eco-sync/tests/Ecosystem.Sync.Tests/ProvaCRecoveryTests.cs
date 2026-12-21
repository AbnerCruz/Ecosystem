using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace Ecosystem.Sync.Tests;

/// <summary>Prova C, lab only: kill -9 in the middle of writes, restarts during paged pulls, online backup and restore into a fresh server.</summary>
public sealed class ProvaCRecoveryTests
{
    private const string T = ServerProcess.Token;

    private static string TempDb() => Path.Combine(Directory.CreateTempSubdirectory("eco-sync-recovery-").FullName, "eco-sync.db");
    private static void Cleanup(string db) { try { Directory.Delete(Path.GetDirectoryName(db)!, true); } catch (IOException) { } }

    private static async Task<JsonObject?> TryPush(HttpClient http, JsonObject op)
    {
        try { var (s, j) = await W.Push(http, T, "space-a", op); return s == HttpStatusCode.OK ? j : null; }
        catch (HttpRequestException) { return null; }
        catch (TaskCanceledException) { return null; }
    }

    [Fact]
    public async Task Kill9_MidWrites_RepeatedlyLeavesAConsistentDatabase_AndEveryAckedOpSurvives_AndRetriesNeverDouble()
    {
        var db = TempDb();
        using var server = new ServerProcess(db);
        try
        {
            // 24 workers each own a set of ops; unacked ones are retried after every restart with the very same opId
            var ops = Enumerable.Range(0, 24).ToDictionary(w => w, w => Enumerable.Range(0, 400).Select(i => W.Put($"w{w}-{i}", $"rec{w}-{i}", $"corpo {w}/{i} " + new string('x', 200), null, replica: "w" + w)).ToList());
            var acked = new ConcurrentDictionary<string, JsonObject>();
            var next = new int[24];
            var rounds = 4;
            for (var round = 0; round < rounds; round++)
            {
                await server.StartAsync();
                using var stop = new CancellationTokenSource();
                var workers = Enumerable.Range(0, 24).Select(w => Task.Run(async () =>
                {
                    using var http = new HttpClient { BaseAddress = server.Base, Timeout = TimeSpan.FromSeconds(10) };
                    while (!stop.IsCancellationRequested && next[w] < ops[w].Count)
                    {
                        var op = ops[w][next[w]];
                        var r = await TryPush(http, op);
                        if (r is null) { await Task.Delay(20); continue; } // connection died with the server: the op may or may not have been applied
                        acked[(string)op["opId"]!] = r;
                        next[w]++;
                    }
                }, TestContext.Current.CancellationToken)).ToArray();
                await Task.Delay(700 + round * 150, TestContext.Current.CancellationToken);
                server.Kill9();
                stop.Cancel();
                await Task.WhenAll(workers);

                // whatever state the file is in right now, it is consistent, and everything acknowledged is in it
                var inv = Invariants.Check(db);
                Assert.True(inv.LogRows >= acked.Count, $"round {round}: {acked.Count} acked, {inv.LogRows} rows");
                var ackedSeqs = acked.Values.Select(v => (long)v["receipt"]!["seq"]!).ToHashSet();
                Assert.Equal(ackedSeqs.Count, acked.Count); // a seq is never acknowledged twice
            }
            // final recovery: replay every op from the start (acked or not) with the same opIds
            await server.StartAsync();
            using var replay = new HttpClient { BaseAddress = server.Base, Timeout = TimeSpan.FromSeconds(30) };
            var outcomes = new ConcurrentBag<string>();
            await Task.WhenAll(ops.Select(kv => Task.Run(async () =>
            {
                foreach (var op in kv.Value.Take(next[kv.Key] + 5))
                {
                    var r = await TryPush(replay, op);
                    Assert.NotNull(r);
                    var outcome = (string)r["outcome"]!;
                    outcomes.Add(outcome);
                    Assert.True(outcome is "accepted" or "duplicate", $"{op["opId"]}: {outcome} {r}");
                    if (acked.TryGetValue((string)op["opId"]!, out var original) && outcome == "duplicate")
                        Assert.Equal(original["receipt"]!.ToJsonString(), r["receipt"]!.ToJsonString()); // the original receipt, byte for byte
                }
            }, TestContext.Current.CancellationToken)));
            server.Kill9();
            var final = Invariants.Check(db);
            var distinct = ops.Sum(kv => Math.Min(kv.Value.Count, next[kv.Key] + 5));
            Assert.Equal(distinct, final.LogRows); // exactly one row per op, however many times it was sent or killed
            TestContext.Current.SendDiagnosticMessage($"kill-9 lab: {rounds} kills, {acked.Count} acked before kills, {final.LogRows} ops final, {outcomes.Count(o => o == "duplicate")} duplicates on replay");
        }
        finally { server.Dispose(); Cleanup(db); }
    }

    [Fact]
    public async Task ServerKilledAndRestartedDuringAPagedPull_TheClientResumesFromItsCursorWithoutGapOrRepeat()
    {
        var db = TempDb();
        using var server = new ServerProcess(db);
        try
        {
            await server.StartAsync();
            using (var http = new HttpClient { BaseAddress = server.Base })
                for (var i = 1; i <= 250; i++) Assert.Equal("accepted", (string)(await W.Push(http, T, "space-a", W.Put("o" + i, "r" + i, "t" + i, null)))!.Json!["outcome"]!);
            var seen = new List<long>();
            string? cursor = null;
            var killed = 0;
            using var client = new HttpClient { BaseAddress = server.Base, Timeout = TimeSpan.FromSeconds(5) };
            while (true)
            {
                JsonObject? page;
                try { page = (await W.Pull(client, T, "space-a", "?limit=20" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)))).Json; }
                catch (HttpRequestException) { page = null; }
                if (page is null || page["deltas"] is null) { await Task.Delay(50, TestContext.Current.CancellationToken); continue; }
                seen.AddRange(page["deltas"]!.AsArray().Select(d => (long)d!["seq"]!));
                cursor = (string)page["nextCursor"]!;
                if (seen.Count is 60 or 140 && killed < 2) { server.Kill9(); killed++; await server.StartAsync(); } // same port, same file
                if (!(bool)page["hasMore"]!) break;
            }
            Assert.Equal(2, killed);
            Assert.Equal(Enumerable.Range(1, 250).Select(i => (long)i), seen);
            // the cursor kept before the kills is still valid after them
            var (_, tail) = await W.Pull(client, T, "space-a", "?cursor=" + Uri.EscapeDataString(cursor!));
            Assert.Empty(tail!["deltas"]!.AsArray());
        }
        finally { server.Dispose(); Cleanup(db); }
    }

    [Fact]
    public async Task OnlineBackup_WhileWriting_IsConsistentAndVerifiable_AndRestoresIntoAFreshServer()
    {
        await using var h = await TestHost.StartAsync();
        var stop = new CancellationTokenSource();
        var writers = Enumerable.Range(0, 8).Select(w => Task.Run(async () =>
        {
            using var http = h.NewClient();
            for (var i = 0; !stop.IsCancellationRequested; i++)
            {
                var (s, _) = await W.Push(http, TestHost.TokenA, "space-a", W.Put($"w{w}-{i}", $"r{w}-{i % 50}", $"v{i} " + new string('y', 500), null, replica: "w" + w));
                Assert.Equal(HttpStatusCode.OK, s);
            }
        })).ToArray();
        await Task.Delay(500, TestContext.Current.CancellationToken);

        var backup = Path.Combine(h.Dir, "backup.db");
        using (var src = new SqliteConnection($"Data Source={h.DbPath};Mode=ReadOnly;Pooling=False"))
        using (var dst = new SqliteConnection($"Data Source={backup};Pooling=False"))
        {
            src.Open(); dst.Open();
            src.BackupDatabase(dst); // SQLite online backup API: a point-in-time image, taken while the writers keep going
        }
        stop.Cancel();
        await Task.WhenAll(writers.Select(async t => { try { await t; } catch (Exception) { } }));

        // verify the artefact itself before trusting it
        var inv = Invariants.Check(backup);
        Assert.True(inv.LogRows > 0);
        var backupHead = inv.Heads["space-a"];
        var live = Invariants.Check(h.DbPath);
        Assert.True(live.Heads["space-a"] >= backupHead);

        // restore into a fresh server, exactly as the runbook says: stop, replace the file, drop stale -wal/-shm, start
        await using var restoredHost = await TestHost.StartAsync();
        await restoredHost.RestartWithAsync(db =>
        {
            File.Copy(backup, db, overwrite: true);
            foreach (var ext in new[] { "-wal", "-shm" }) if (File.Exists(db + ext)) File.Delete(db + ext);
        });
        var seqs = new List<long>(); string? cursor = null;
        while (true)
        {
            var (_, page) = await W.Pull(restoredHost.Http, TestHost.TokenA, "space-a", "?limit=500" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)));
            seqs.AddRange(page!["deltas"]!.AsArray().Select(d => (long)d!["seq"]!));
            cursor = (string)page["nextCursor"]!;
            if (!(bool)page["hasMore"]!) break;
        }
        Assert.Equal(Enumerable.Range(1, (int)backupHead).Select(i => (long)i), seqs);

        // history continues from the restored head
        var (_, next) = await W.Push(restoredHost.Http, TestHost.TokenA, "space-a", W.Put("after-restore", "fresh", "novo", null));
        Assert.Equal(backupHead + 1, (long)next!["receipt"]!["seq"]!);
        // an op that was already in the backup is a duplicate; one that was lost after the backup is simply accepted again (client replay)
        var (_, dup) = await W.Push(restoredHost.Http, TestHost.TokenA, "space-a", W.Put("w0-0", "r0-0", "v0 " + new string('y', 500), null, replica: "w0"));
        Assert.Equal("duplicate", (string)dup!["outcome"]!);
        // a client whose cursor came from the newer, lost history is told so instead of silently skipping ops
        var (stale, err) = await W.Pull(restoredHost.Http, TestHost.TokenA, "space-a", "?cursor=" + Uri.EscapeDataString("c1." + (live.Heads["space-a"] + 1000)));
        Assert.Equal(HttpStatusCode.BadRequest, stale);
        Assert.Contains("cursor", (string)err!["error"]!["message"]!);
        Invariants.Check(restoredHost.DbPath);
    }

    [Fact]
    public async Task VacuumIntoSnapshot_IsAValidBackupToo_AndACorruptedFileIsRefusedNotRecreated()
    {
        await using var h = await TestHost.StartAsync();
        for (var i = 0; i < 30; i++) await W.Push(h.Http, TestHost.TokenA, "space-a", W.Put("o" + i, "n" + i, "x" + i, null));
        var snap = Path.Combine(h.Dir, "snap.db");
        using (var c = new SqliteConnection($"Data Source={h.DbPath};Mode=ReadOnly;Pooling=False"))
        {
            c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = $"VACUUM INTO '{snap}'"; cmd.ExecuteNonQuery();
        }
        Assert.Equal(30, Invariants.Check(snap).LogRows);

        // a truncated / garbage file is never silently replaced by an empty history
        var bad = Path.Combine(h.Dir, "bad.db");
        File.WriteAllBytes(bad, [.. File.ReadAllBytes(snap).Take(5000), .. new byte[2000].Select(_ => (byte)0x5A)]);
        var before = File.ReadAllBytes(bad);
        Assert.ThrowsAny<SqliteException>(() => { using var s = new Ecosystem.Sync.Server.SyncStore(bad, 1024); });
        Assert.Equal(before, File.ReadAllBytes(bad)); // untouched: the operator restores from backup
        File.WriteAllBytes(bad, [.. "not a database at all"u8.ToArray()]);
        Assert.ThrowsAny<SqliteException>(() => { using var s = new Ecosystem.Sync.Server.SyncStore(bad, 1024); });
        Assert.Equal("not a database at all"u8.ToArray(), File.ReadAllBytes(bad));
    }

    [Fact]
    public async Task MeasuredLocalLimits_SixtyFourClients_MaxBody_AndDatabaseGrowth()
    {
        await using var h = await TestHost.StartAsync();
        long Size() => new[] { "", "-wal" }.Sum(e => File.Exists(h.DbPath + e) ? new FileInfo(h.DbPath + e).Length : 0);
        var baseline = Size();
        var body = new string('x', 1024);
        var sw = Stopwatch.StartNew();
        var latencies = new ConcurrentBag<double>();
        await Task.WhenAll(Enumerable.Range(0, 64).Select(async w =>
        {
            using var http = h.NewClient();
            for (var i = 0; i < 40; i++)
            {
                var t = Stopwatch.StartNew();
                var (s, j) = await W.Push(http, TestHost.TokenA, "space-a", W.Put($"p{w}-{i}", $"r{w}-{i}", body + w + i, null, replica: "w" + w));
                latencies.Add(t.Elapsed.TotalMilliseconds);
                Assert.Equal("accepted", (string)j!["outcome"]!);
            }
        }));
        var rate = 64 * 40 / sw.Elapsed.TotalSeconds;
        var sorted = latencies.OrderBy(x => x).ToArray();
        var p50 = sorted[sorted.Length / 2]; var p99 = sorted[(int)(sorted.Length * 0.99)];
        var growthPerOp = (Size() - baseline) / (64.0 * 40);

        // largest body (default 1 MiB), a few in a row
        var big = new string('B', 1024 * 1024);
        sw.Restart();
        for (var i = 0; i < 5; i++) Assert.Equal(HttpStatusCode.OK, (await W.Push(h.Http, TestHost.TokenA, "space-a", W.Put("big" + i, "big" + i, big, null))).Status);
        var bigMs = sw.Elapsed.TotalMilliseconds / 5;
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await W.Push(h.Http, TestHost.TokenA, "space-a", W.Put("big-over", "big-over", big + "x", null))).Status);
        Invariants.Check(h.DbPath);

        var line = $"LOCAL-LIMITS 64 clients x 40 pushes of 1 KiB: {rate:F0} ops/s, latency p50={p50:F0} ms p99={p99:F0} ms; db growth {growthPerOp:F0} bytes/op (1 KiB body, WAL included); 1 MiB body push {bigMs:F0} ms avg; {Environment.ProcessorCount} cpu, container, loopback, sqlite wal synchronous=FULL";
        TestContext.Current.SendDiagnosticMessage(line);
        Console.WriteLine(line);
        if (Environment.GetEnvironmentVariable("ECO_SYNC_LIMITS_OUT") is { Length: > 0 } path) File.WriteAllText(path, line + "\n");
        Assert.True(rate > 5);
    }
}
