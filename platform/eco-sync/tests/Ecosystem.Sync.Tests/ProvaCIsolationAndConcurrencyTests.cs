using System.Diagnostics;
using System.Net;
using System.Text.Json.Nodes;
using Ecosystem.Sync.Server;
using Microsoft.Data.Sqlite;

namespace Ecosystem.Sync.Tests;

/// <summary>Prova C, lab only: grant changes in the middle of a session, cross-tenant guessing, parallel duplicate ops and SQLite lock behaviour.</summary>
public sealed class ProvaCIsolationAndConcurrencyTests
{
    private const string A = TestHost.TokenA, B = TestHost.TokenB;

    [Fact]
    public async Task ManyParallelClients_SameOpId_MakeExactlyOneRevisionAndOneLogRow()
    {
        await using var h = await TestHost.StartAsync();
        var op = W.Put("same-op", "n1", "corpo", null);
        var results = await Task.WhenAll(Enumerable.Range(0, 64).Select(async _ =>
        {
            using var http = h.NewClient();
            return (string)(await W.Push(http, A, "space-a", op)).Json!["outcome"]!;
        }));
        Assert.Equal(1, results.Count(r => r == "accepted"));
        Assert.Equal(63, results.Count(r => r == "duplicate"));
        var inv = Invariants.Check(h.DbPath);
        Assert.Equal((1, 1), (inv.LogRows, inv.Receipts));
    }

    [Fact]
    public async Task ManyParallelClients_SameOpId_DifferentContent_OneWins_TheRestAreKeyMismatch()
    {
        await using var h = await TestHost.StartAsync();
        var results = await Task.WhenAll(Enumerable.Range(0, 64).Select(async i =>
        {
            using var http = h.NewClient();
            return await W.Push(http, A, "space-a", W.Put("same-op", "n1", "variante " + i, null));
        }));
        Assert.Equal(1, results.Count(r => (string)r.Json!["outcome"]! == "accepted"));
        Assert.All(results.Where(r => (string)r.Json!["outcome"]! != "accepted"), r => Assert.Equal("keyMismatch", (string)r.Json!["reason"]!));
        Assert.Equal(1, Invariants.Check(h.DbPath).LogRows);
    }

    [Fact]
    public async Task SixtyFourClients_DistinctOps_NoLossNoGap_AndTheSameRecordHasOneWinnerPerRevision()
    {
        await using var h = await TestHost.StartAsync();
        var sw = Stopwatch.StartNew();
        await Task.WhenAll(Enumerable.Range(0, 64).Select(async w =>
        {
            using var http = h.NewClient();
            for (var i = 0; i < 10; i++)
                Assert.Equal("accepted", (string)(await W.Push(http, A, "space-a", W.Put($"p{w}-{i}", $"id{w}-{i}", "x" + i, null, replica: "w" + w))).Json!["outcome"]!);
        }));
        Assert.Equal(640, Invariants.Check(h.DbPath).LogRows);
        var (_, seed) = await W.Push(h.Http, A, "space-a", W.Put("seed", "hot", "base", null));
        var rev = (string)seed!["receipt"]!["revision"]!;
        var contenders = await Task.WhenAll(Enumerable.Range(0, 64).Select(async i =>
        {
            using var http = h.NewClient();
            return (string)(await W.Push(http, A, "space-a", W.Put("hot" + i, "hot", "v" + i, rev, replica: "c" + i))).Json!["outcome"]!;
        }));
        Assert.Equal(1, contenders.Count(o => o == "accepted"));
        Assert.Equal(63, contenders.Count(o => o == "conflict"));
        Invariants.Check(h.DbPath);
    }

    [Fact]
    public async Task GrantChanges_MidSession_TakeEffectOnTheNextRequest_WithUniformErrors()
    {
        await using var h = await TestHost.StartAsync();
        const string t = "session-token";
        h.Tokens.Add(t, "p", ("space-a", SpaceAccess.ReadWrite));
        Assert.Equal(HttpStatusCode.OK, (await W.Push(h.Http, t, "space-a", W.Put("o1", "n1", "um", null))).Status);

        h.Tokens.Add(t, "p", ("space-a", SpaceAccess.Read)); // reduced grant
        var denied = await W.Push(h.Http, t, "space-a", W.Put("o2", "n2", "dois", null));
        Assert.Equal(HttpStatusCode.Forbidden, denied.Status);
        Assert.Equal(HttpStatusCode.OK, (await W.Pull(h.Http, t, "space-a")).Status);

        h.Tokens.Add(t, "p", ("other", SpaceAccess.ReadWrite)); // space no longer granted: indistinguishable from a missing one
        var lost = await W.Pull(h.Http, t, "space-a");
        var missing = await W.Pull(h.Http, t, "never-existed");
        Assert.Equal(HttpStatusCode.NotFound, lost.Status);
        Assert.Equal(missing.Json!.ToJsonString(), lost.Json!.ToJsonString());

        h.Tokens.Revoke(t);
        foreach (var r in new[] { await W.Pull(h.Http, t, "space-a"), await W.Push(h.Http, t, "space-a", W.Put("o3", "n3", "tres", null)), await W.Pull(h.Http, t, "never-existed") })
        {
            Assert.Equal(HttpStatusCode.Unauthorized, r.Status);
            Assert.DoesNotContain(t, r.Json!.ToJsonString());
        }
        Assert.Equal(1, Invariants.Check(h.DbPath).LogRows); // nothing slipped in after the change
    }

    [Fact]
    public async Task RevocationDuringAPagedPull_StopsTheNextPage_AtOnce()
    {
        await using var h = await TestHost.StartAsync();
        for (var i = 0; i < 30; i++) await W.Push(h.Http, A, "space-a", W.Put("o" + i, "n" + i, "x", null));
        const string t = "short-lived";
        h.Tokens.Add(t, "p", ("space-a", SpaceAccess.Read));
        var (s1, p1) = await W.Pull(h.Http, t, "space-a", "?limit=10");
        Assert.Equal(HttpStatusCode.OK, s1);
        h.Tokens.Revoke(t);
        var (s2, p2) = await W.Pull(h.Http, t, "space-a", "?limit=10&cursor=" + Uri.EscapeDataString((string)p1!["nextCursor"]!));
        Assert.Equal(HttpStatusCode.Unauthorized, s2);
        Assert.DoesNotContain("deltas", p2!.ToJsonString());
    }

    [Fact]
    public async Task RevocationRacingWithWrites_NeverLetsAWriteThroughAfterTheRevokeReturned()
    {
        await using var h = await TestHost.StartAsync();
        const string t = "racer";
        h.Tokens.Add(t, "p", ("space-a", SpaceAccess.ReadWrite));
        long revokedAtTicks = long.MaxValue;
        var late = 0;
        var workers = Enumerable.Range(0, 8).Select(w => Task.Run(async () =>
        {
            using var http = h.NewClient();
            for (var i = 0; i < 400; i++)
            {
                var started = Stopwatch.GetTimestamp();
                var (s, _) = await W.Push(http, t, "space-a", W.Put($"o{w}-{i}", $"i{w}-{i}", "x", null, replica: "w" + w));
                // a request that *started* after Revoke() returned must be refused
                if (started > Interlocked.Read(ref revokedAtTicks) && s == HttpStatusCode.OK) Interlocked.Increment(ref late);
                if (s == HttpStatusCode.Unauthorized) break;
            }
        }, TestContext.Current.CancellationToken)).ToArray();
        await Task.Delay(150, TestContext.Current.CancellationToken);
        h.Tokens.Revoke(t);
        Interlocked.Exchange(ref revokedAtTicks, Stopwatch.GetTimestamp());
        await Task.WhenAll(workers);
        Assert.Equal(0, late);
        Invariants.Check(h.DbPath);
    }

    [Fact]
    public async Task CrossTenant_IdGuessing_OnRecordsAndBlobs_RevealsNothing_AndNeverCollidesAcrossSpaces()
    {
        await using var h = await TestHost.StartAsync();
        var (_, mine) = await W.Push(h.Http, A, "space-a", W.Put("a1", "doc-1", "segredo de A", null, key: "notas/privado.md", type: "numa.note"));
        var rev = (string)mine!["receipt"]!["revision"]!;
        await W.Push(h.Http, A, "space-a", W.Put("a2", "hash123", "bGVnaXRpbQ==", null, type: "numa.blob:ab"));

        // B guesses the ids, the blob prefix type, the revision and the key inside its own space: it only ever sees its own namespace
        var same = await W.Push(h.Http, B, "space-b", W.Put("b1", "doc-1", "corpo de B", null, key: "notas/privado.md", type: "numa.note"));
        Assert.Equal("accepted", (string)same.Json!["outcome"]!); // no key collision with A: keys are per space
        var guess = await W.Push(h.Http, B, "space-b", W.Put("b2", "doc-1", "tomada", rev, type: "numa.note", replica: "r2")); // A's revision is not B's
        Assert.Equal("conflict", (string)guess.Json!["outcome"]!);
        Assert.DoesNotContain("segredo", guess.Json!.ToJsonString());
        var unknown = await W.Push(h.Http, B, "space-b", W.Put("b3", "hash123", "x", rev, type: "numa.blob:ab", replica: "r2"));
        Assert.Equal("rejected", (string)unknown.Json!["outcome"]!);
        Assert.Equal("invalid", (string)unknown.Json!["reason"]!); // "unknown record": same answer whether A has it or nobody does
        var nobody = await W.Push(h.Http, B, "space-b", W.Put("b4", "nunca-existiu", "x", rev, type: "numa.blob:ab", replica: "r2"));
        Assert.Equal(unknown.Json!["message"]!.ToString(), nobody.Json!["message"]!.ToString());

        foreach (var space in new[] { "space-a", "A", "space-a ", "shared-name2" })
        {
            var pull = await W.Pull(h.Http, B, space, "?type=numa.blob:ab");
            var push = await W.Push(h.Http, B, space, W.Put("zz", "hash123", "x", null, type: "numa.blob:ab"));
            Assert.Equal(HttpStatusCode.NotFound, pull.Status);
            Assert.Equal(HttpStatusCode.NotFound, push.Status);
            Assert.DoesNotContain("hash123", pull.Json!.ToJsonString() + push.Json!.ToJsonString());
        }
        var (_, bPage) = await W.Pull(h.Http, B, "space-b");
        Assert.Equal(new[] { "corpo de B" }, bPage!["deltas"]!.AsArray().Select(d => (string)d!["body"]!).ToArray());
        var (_, aPage) = await W.Pull(h.Http, A, "space-a");
        Assert.Equal(new[] { "segredo de A", "bGVnaXRpbQ==" }, aPage!["deltas"]!.AsArray().Select(d => (string)d!["body"]!).ToArray());
        Invariants.Check(h.DbPath);
    }

    [Fact]
    public async Task ExistenceOfAnotherTenantsSpace_IsNotDistinguishableByStatus_BodyHeadersOrTiming()
    {
        await using var h = await TestHost.StartAsync();
        for (var i = 0; i < 50; i++) await W.Push(h.Http, TestHost.TokenB, "space-b", W.Put("o" + i, "n" + i, new string('b', 2000), null));
        async Task<(HttpStatusCode, string, string)> Probe(string space)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, $"eco-sync/v1/spaces/{space}/pull?limit=500");
            req.Headers.Authorization = new("Bearer", A);
            using var res = await h.Http.SendAsync(req, TestContext.Current.CancellationToken);
            var headers = string.Join(";", res.Headers.Concat(res.Content.Headers).Where(x => x.Key is not "Date").OrderBy(x => x.Key).Select(x => x.Key + "=" + string.Join(",", x.Value)));
            return (res.StatusCode, await res.Content.ReadAsStringAsync(TestContext.Current.CancellationToken), headers);
        }
        Assert.Equal(await Probe("never-existed"), await Probe("space-b"));
        var t = new Dictionary<string, List<double>> { ["space-b"] = [], ["never-existed"] = [] };
        for (var i = 0; i < 300; i++)
            foreach (var space in t.Keys.ToArray())
            {
                var sw = Stopwatch.StartNew(); await Probe(space); t[space].Add(sw.Elapsed.TotalMilliseconds);
            }
        double Median(List<double> l) { l.Sort(); return l[l.Count / 2]; }
        var (m1, m2) = (Median(t["space-b"]), Median(t["never-existed"]));
        // loose on purpose (shared CI box): this guards against a *gross* oracle such as scanning the other tenant's data, not against micro-timing
        Assert.True(Math.Abs(m1 - m2) < Math.Max(2.0, Math.Max(m1, m2) * 0.5), $"median ms: other tenant's space {m1:F2} vs missing {m2:F2}");
    }

    [Fact]
    public async Task ErrorBodies_NeverLeakTokensSpacesPathsOrSql()
    {
        await using var h = await TestHost.StartAsync();
        var bodies = new List<string>
        {
            (await W.Push(h.Http, "wrong-token-xyz", "space-a", W.Put("o", "i", "x", null))).Json!.ToJsonString(),
            (await W.Pull(h.Http, B, "space-a")).Json!.ToJsonString(),
            (await W.Push(h.Http, TestHost.TokenReader, "space-a", W.Put("o", "i", "x", null))).Json!.ToJsonString(),
            (await W.PushRaw(h.Http, A, "space-a", "{bad")).Json!.ToJsonString(),
            (await W.Push(h.Http, A, "space-a", W.Put("o", new string('i', 500), "x", null))).Json!.ToJsonString(),
            (await W.Pull(h.Http, A, "space-a", "?cursor=zzz")).Json!.ToJsonString(),
        };
        foreach (var b in bodies)
        {
            foreach (var secret in new[] { "wrong-token-xyz", TestHost.TokenA, TestHost.TokenB, h.DbPath, h.Dir, "SELECT", "INSERT", "sqlite", "Exception", "   at ", "tenant-a", "tenant-b", "space-b" })
                Assert.DoesNotContain(secret, b, StringComparison.OrdinalIgnoreCase);
            Assert.StartsWith("{\"error\":{\"code\":", b);
        }
    }

    [Fact]
    public async Task SqliteWriteLockHeldByAnotherProcess_GivesA503NotA500_ReadsKeepWorking_AndNothingIsLost()
    {
        await using var h = await TestHost.StartAsync();
        await W.Push(h.Http, A, "space-a", W.Put("o0", "n0", "antes", null));
        using var holder = new SqliteConnection($"Data Source={h.DbPath};Pooling=False");
        holder.Open();
        using (var cmd = holder.CreateCommand()) { cmd.CommandText = "BEGIN IMMEDIATE"; cmd.ExecuteNonQuery(); }

        var sw = Stopwatch.StartNew();
        var blocked = Task.Run(async () => { using var http = h.NewClient(); return await W.Push(http, A, "space-a", W.Put("o1", "n1", "durante", null)); }, TestContext.Current.CancellationToken);
        await Task.Delay(500, TestContext.Current.CancellationToken);
        var swr = Stopwatch.StartNew(); var (rs, page) = await W.Pull(h.Http, A, "space-a"); TestContext.Current.SendDiagnosticMessage("read ms " + swr.ElapsedMilliseconds); // WAL readers are not blocked by the writer lock
        Assert.Equal(HttpStatusCode.OK, rs);
        Assert.Single(page!["deltas"]!.AsArray());
        var result = await blocked; TestContext.Current.SendDiagnosticMessage("blocked ms " + sw.ElapsedMilliseconds + " " + result.Status);
        // a hang guard tied to the contract, not a speed test: the wait is the store's own busy timeout (BusySeconds, 5 s, the same
        // 5.3 s alone and 5.5 s with every core busy), so the limit is a multiple of that constant instead of a free-standing number
        Assert.True(sw.Elapsed < TimeSpan.FromSeconds(Ecosystem.Sync.Server.SyncStore.BusySeconds * 4), "the 503 took " + sw.Elapsed);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, result.Status);

        using (var cmd = holder.CreateCommand()) { cmd.CommandText = "ROLLBACK"; cmd.ExecuteNonQuery(); }
        var (s, j) = await W.Push(h.Http, A, "space-a", W.Put("o1", "n1", "durante", null)); // the same op can simply be retried
        Assert.Equal(HttpStatusCode.OK, s); Assert.Equal("accepted", (string)j!["outcome"]!);
        var inv = Invariants.Check(h.DbPath);
        Assert.Equal(2, inv.LogRows);
    }

    [Fact]
    public async Task ReadersHoldingASnapshot_DoNotBlockWritersOrCorruptThePage()
    {
        await using var h = await TestHost.StartAsync();
        for (var i = 0; i < 20; i++) await W.Push(h.Http, A, "space-a", W.Put("o" + i, "n" + i, "x", null));
        using var reader = new SqliteConnection($"Data Source={h.DbPath};Mode=ReadOnly;Pooling=False");
        reader.Open();
        using var tx = reader.BeginTransaction();
        using (var cmd = reader.CreateCommand()) { cmd.CommandText = "SELECT COUNT(*) FROM log"; Assert.Equal(20L, cmd.ExecuteScalar()); }
        for (var i = 20; i < 60; i++) Assert.Equal(HttpStatusCode.OK, (await W.Push(h.Http, A, "space-a", W.Put("o" + i, "n" + i, "x", null))).Status);
        using (var cmd = reader.CreateCommand()) { cmd.CommandText = "SELECT COUNT(*) FROM log"; Assert.Equal(20L, cmd.ExecuteScalar()); } // snapshot isolation
        tx.Commit();
        Assert.Equal(60, Invariants.Check(h.DbPath).LogRows);
    }
}
