using Ecosystem.Sync.MiniClient;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// Prova D, fatia 4: the second consumer survives ITS OWN restart. The state is kept in a file by the test (MiniClient.ExportState /
/// ImportState are test support, not a product store): replica, cursor and operations not yet acknowledged. Proves the wire contract
/// is enough to resume; it does not prove any product's local storage.
/// </summary>
public sealed class ProvaDLocalPersistenceTests
{
    private static MiniClient.MiniClient Mini(HttpClient http, string replica) => new(http, "space-a", () => TestHost.TokenA, replica);

    [Fact]
    public async Task AClientRestartedFromItsFile_ResumesFromItsCursorAndSendsItsPendingWork()
    {
        await using var h = await TestHost.StartAsync();
        var ct = TestContext.Current.CancellationToken;
        var file = Path.Combine(h.Dir, "mini-1.state.json");

        var other = Mini(h.NewClient(), "mini-other");
        other.Set("t1", "do outro"); other.Set("t2", "também do outro");
        await other.PushAsync(ct);

        var first = Mini(h.NewClient(), "mini-1");
        Assert.Equal(2, await first.PullAsync(ct));
        first.Set("t3", "escrito offline, ainda não enviado");                // never pushed: lives only in the outbox
        File.WriteAllText(file, first.ExportState());                          // "the process is killed here"

        other.Set("t1", "do outro, editado"); await other.PushAsync(ct);      // the world moves on while the client is down

        var restarted = Mini(h.NewClient(), "mini-1");
        restarted.ImportState(File.ReadAllText(file));
        Assert.Equal(1, restarted.Pending);
        Assert.Equal("do outro", restarted.Replica["t1"].Text);               // what it knew, before talking to the server
        Assert.Equal(1, await restarted.PullAsync(ct));                       // from its cursor: only what it had not seen
        Assert.Equal("do outro, editado", restarted.Replica["t1"].Text);
        Assert.Equal(1, await restarted.PushAsync(ct));
        Assert.Equal(0, restarted.Pending);

        await other.PullAsync(ct);
        Assert.Equal("escrito offline, ainda não enviado", other.Replica["t3"].Text);
    }

    [Fact]
    public async Task AnOperationSentJustBeforeTheKill_AndRetriedFromTheFile_IsADuplicateNotASecondRevision()
    {
        await using var h = await TestHost.StartAsync();
        var ct = TestContext.Current.CancellationToken;
        var file = Path.Combine(h.Dir, "mini-2.state.json");

        var before = Mini(h.NewClient(), "mini-2");
        before.Set("t1", "enviada uma vez");
        File.WriteAllText(file, before.ExportState());                         // saved with the operation still pending...
        Assert.Equal(1, await before.PushAsync(ct));                           // ...then sent and acknowledged, and the process dies before saving again

        var restarted = Mini(h.NewClient(), "mini-2");
        restarted.ImportState(File.ReadAllText(file));
        Assert.Equal(1, restarted.Pending);
        Assert.Equal(1, await restarted.PushAsync(ct));
        Assert.Equal(["duplicate"], restarted.Outcomes);                       // the server recognised the very same operation id

        var reader = Mini(h.NewClient(), "mini-reader");
        Assert.Equal(1, await reader.PullAsync(ct));                           // a single revision in the stream
        Assert.Equal("enviada uma vez", reader.Replica["t1"].Text);
    }

    [Fact]
    public void TheStateFileHoldsNoToken()
    {
        var c = new MiniClient.MiniClient(new HttpClient(), "space-a", () => "segredo-de-laboratorio", "mini-3");
        c.Set("t1", "x");
        Assert.DoesNotContain("segredo-de-laboratorio", c.ExportState());
    }
}
