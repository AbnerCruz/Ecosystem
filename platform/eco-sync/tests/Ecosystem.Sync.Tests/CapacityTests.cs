using System.Diagnostics;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// A local, indicative number only: this container, loopback, SQLite WAL with synchronous=FULL (an fsync per commit),
/// 1 KiB bodies. It says nothing about any production host. The floor asserted is deliberately tiny.
/// </summary>
public sealed class CapacityTests
{
    [Fact]
    public async Task MeasuredLocalCapacity_PushOpsPerSecond()
    {
        await using var h = await TestHost.StartAsync();
        var body = new string('x', 1024);
        const int sequential = 200, parallel = 16, perWorker = 25;

        var sw = Stopwatch.StartNew();
        for (var i = 0; i < sequential; i++)
            Assert.Equal("accepted", (string)(await W.Push(h.Http, TestHost.TokenA, "space-a", W.Put("s" + i, "seq" + i, body + i, null))).Json!["outcome"]!);
        var seqRate = sequential / sw.Elapsed.TotalSeconds;

        sw.Restart();
        await Task.WhenAll(Enumerable.Range(0, parallel).Select(async w =>
        {
            using var http = h.NewClient();
            for (var i = 0; i < perWorker; i++)
                Assert.Equal("accepted", (string)(await W.Push(http, TestHost.TokenA, "space-a", W.Put($"p{w}-{i}", $"par{w}-{i}", body + i, null, replica: "w" + w))).Json!["outcome"]!);
        }));
        var parRate = parallel * perWorker / sw.Elapsed.TotalSeconds;

        var line = $"LOCAL-CAPACITY push 1KiB: sequential={seqRate:F0} ops/s, {parallel} parallel clients={parRate:F0} ops/s ({Environment.ProcessorCount} cpu, container, loopback, sqlite wal synchronous=FULL)";
        TestContext.Current.SendDiagnosticMessage(line);
        Console.WriteLine(line);
        if (Environment.GetEnvironmentVariable("ECO_SYNC_CAPACITY_OUT") is { Length: > 0 } path) File.WriteAllText(path, line + "\n");
        Assert.True(seqRate > 5 && parRate > 5);
    }
}
