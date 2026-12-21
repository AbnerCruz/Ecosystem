using Ecosystem.Sync.MiniClient;

namespace Ecosystem.Sync.Tests;

/// <summary>Prova D (seed): a second consumer, written from the schema alone and syncing a record type that is not a note.</summary>
public sealed class ProvaDTests
{
    [Fact]
    public async Task AnIndependentClient_SyncsNonNoteRecords_ThroughTheSameServer()
    {
        await using var h = await TestHost.StartAsync();
        var ct = TestContext.Current.CancellationToken;
        var one = new MiniClient.MiniClient(h.NewClient(), "space-a", () => TestHost.TokenA, "mini-1");
        var two = new MiniClient.MiniClient(h.NewClient(), "space-a", () => TestHost.TokenA, "mini-2");

        one.Set("t1", "comprar leite"); one.Set("t2", "ligar para a escola"); one.Set("t1", "comprar leite e pão");
        Assert.Equal(3, await one.PushAsync(ct));
        Assert.Equal(3, await two.PullAsync(ct)); // the stream carries every revision (t1 twice)
        Assert.Equal("comprar leite e pão", two.Replica["t1"].Text);

        two.Set("t2", "ligar para a escola às 9h");
        two.Remove("t1");
        await two.PushAsync(ct);
        await one.PullAsync(ct);
        Assert.Equal("ligar para a escola às 9h", one.Replica["t2"].Text);
        Assert.True(one.Replica["t1"].Deleted);

        // conflict: both edit t2 from the same base
        one.Set("t2", "versão de um"); two.Set("t2", "versão de dois");
        await one.PushAsync(ct); await two.PushAsync(ct);
        Assert.Contains("conflict", two.Outcomes);
        await two.PullAsync(ct);
        Assert.Equal("versão de um", two.Replica["t2"].Text);
        // another tenant's client cannot even see the space
        var intruder = new MiniClient.MiniClient(h.NewClient(), "space-a", () => TestHost.TokenB, "mini-x");
        await Assert.ThrowsAsync<HttpRequestException>(() => intruder.PullAsync(ct));
    }
}
