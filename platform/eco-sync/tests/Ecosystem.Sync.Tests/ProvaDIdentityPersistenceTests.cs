using System.Net;
using Ecosystem.Sync.MiniClient;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// Prova D, second slice: the independent client (written from the schema alone, no Numa, no server reference) against the real
/// server in process, for what a second consumer must also be able to rely on: who wrote what (identity), what survives a restart
/// (persistence) and what a lost answer does (sync). What this does NOT prove: AI execution through this contract (the AI side runs
/// in Institution with a scripted model and has its own tests) and real credentials; tokens here are lab tokens.
/// </summary>
public sealed class ProvaDIdentityPersistenceTests
{
    private static MiniClient.MiniClient Mini(TestHost h, string token, string replica, HttpMessageHandler? handler = null) =>
        new(handler is null ? h.NewClient() : new HttpClient(handler) { BaseAddress = h.BaseAddress }, "space-a", () => token, replica);

    [Fact]
    public async Task AuthorIsStampedByTheServerFromTheTokenForTheIndependentClientToo()
    {
        await using var h = await TestHost.StartAsync();
        var ct = TestContext.Current.CancellationToken;
        var mini = Mini(h, TestHost.TokenA, "tenant-b"); // a replica label that looks like another principal is only a device label
        mini.Set("t1", "feito por A");
        await mini.PushAsync(ct);
        var (status, page) = await W.Pull(h.Http, TestHost.TokenA, "space-a", "?limit=50&type=" + MiniClient.MiniClient.RecordType);
        Assert.Equal(HttpStatusCode.OK, status);
        var delta = Assert.Single(page!["deltas"]!.AsArray())!;
        Assert.Equal("tenant-a", (string?)delta["author"]);
    }

    [Fact]
    public async Task AReadOnlyGrantReadsButItsWritesStayPendingAndNothingIsStored_AndARevokedTokenIsRefused()
    {
        await using var h = await TestHost.StartAsync();
        var ct = TestContext.Current.CancellationToken;
        var owner = Mini(h, TestHost.TokenA, "owner");
        owner.Set("t1", "do dono"); await owner.PushAsync(ct);

        var reader = Mini(h, TestHost.TokenReader, "reader");
        Assert.Equal(1, await reader.PullAsync(ct));
        reader.Set("t2", "o leitor tenta escrever");
        var denied = await Assert.ThrowsAsync<HttpRequestException>(() => reader.PushAsync(ct));
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Equal(1, reader.Pending);                                   // the write is kept, never reported as sent
        Assert.False(reader.Replica.ContainsKey("t2"));
        var (_, page) = await W.Pull(h.Http, TestHost.TokenA, "space-a", "?limit=50&type=" + MiniClient.MiniClient.RecordType);
        Assert.Single(page!["deltas"]!.AsArray());                         // the server holds only the owner's record

        Assert.True(h.Tokens.Revoke(TestHost.TokenA));
        owner.Set("t3", "depois de revogar");
        var revoked = await Assert.ThrowsAsync<HttpRequestException>(() => owner.PushAsync(ct));
        Assert.Equal(HttpStatusCode.Unauthorized, revoked.StatusCode);
        Assert.Equal(1, owner.Pending);
    }

    [Fact]
    public async Task WhatWasAcknowledgedSurvivesAServerRestart_AndTheSameReplicaKeepsSyncingAfterIt()
    {
        await using var h = await TestHost.StartAsync();
        var ct = TestContext.Current.CancellationToken;
        var one = Mini(h, TestHost.TokenA, "mini-1");
        one.Set("t1", "antes do reinício"); one.Set("t2", "também"); one.Set("t1", "antes do reinício, editado");
        Assert.Equal(3, await one.PushAsync(ct));

        await h.RestartAsync();

        var fresh = Mini(h, TestHost.TokenA, "mini-fresh");
        Assert.Equal(3, await fresh.PullAsync(ct));                        // the stream carries every revision, in order
        Assert.Equal("antes do reinício, editado", fresh.Replica["t1"].Text);
        Assert.Equal("também", fresh.Replica["t2"].Text);

        // the client that lived through the restart continues from its own cursor, with a new HttpClient to the same address
        var survivor = Mini(h, TestHost.TokenA, "mini-1");
        survivor.Set("t3", "depois do reinício");
        Assert.Equal(1, await survivor.PushAsync(ct));
        Assert.Equal(1, await fresh.PullAsync(ct));
        Assert.Equal("depois do reinício", fresh.Replica["t3"].Text);
    }

    [Fact]
    public async Task ALostAnswer_RetriedWithTheSameOperation_IsADuplicateAndMakesNoSecondRevision()
    {
        await using var h = await TestHost.StartAsync();
        var ct = TestContext.Current.CancellationToken;
        var drop = new DropFirstAnswerHandler();
        var mini = Mini(h, TestHost.TokenA, "mini-lost", drop);
        mini.Set("t1", "uma vez só");
        await Assert.ThrowsAsync<HttpRequestException>(() => mini.PushAsync(ct));   // the server applied it; the answer never arrived
        Assert.Equal(1, mini.Pending);

        Assert.Equal(1, await mini.PushAsync(ct));                                  // same op id again
        Assert.Equal(["duplicate"], mini.Outcomes);
        Assert.Equal(0, mini.Pending);

        var other = Mini(h, TestHost.TokenA, "mini-other");
        Assert.Equal(1, await other.PullAsync(ct));                                 // one revision in the stream, not two
        Assert.Equal("uma vez só", other.Replica["t1"].Text);
    }

    private sealed class DropFirstAnswerHandler : DelegatingHandler
    {
        private int _calls;
        public DropFirstAnswerHandler() : base(new HttpClientHandler()) { }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var response = await base.SendAsync(request, ct);
            if (Interlocked.Increment(ref _calls) == 1) { response.Dispose(); throw new HttpRequestException("resposta perdida"); }
            return response;
        }
    }
}
