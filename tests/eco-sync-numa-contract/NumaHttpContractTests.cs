using System.Net;
using Urbe.Core.Sync;

namespace Ecosystem.Sync.Tests;

public sealed class NumaHttpContractTests
{
    [Fact]
    public async Task NumaCoreConsumesTheVersionedWireOverRealLoopback()
    {
        await using var service = await TestHost.StartAsync();
        using var secondConnection = service.NewClient();
        var writer = new HttpSyncAuthority(service.Http, "space-a", () => TestHost.TokenA);
        var reader = new HttpSyncAuthority(secondConnection, "space-a", () => TestHost.TokenReader);
        const string body = "eco-p00 synthetic note";
        var edit = new SyncPushRequest("replica-lab", Guid.NewGuid(), "note-lab", SyncOperationKind.Edit,
            null, "Lab/Interview.md", SyncRevision.HashContent(body), body);

        var accepted = Assert.IsType<SyncPushResult.Accepted>(writer.Push(edit));
        var duplicate = Assert.IsType<SyncPushResult.Duplicate>(writer.Push(edit));
        Assert.Equal(accepted.Receipt, duplicate.Receipt);
        var page = reader.Pull(null, 10);
        var row = Assert.Single(page.Deltas);
        Assert.Equal(edit.NoteId, row.NoteId);
        Assert.Equal(edit.Path, row.Path);
        Assert.Equal(body, row.Content);
        Assert.Equal(accepted.Receipt.Revision, row.Revision);

        var wrong = new HttpSyncAuthority(secondConnection, "space-a", () => TestHost.TokenB);
        var denied = Assert.Throws<HttpRequestException>(() => wrong.Pull(null, 10));
        Assert.Equal(HttpStatusCode.NotFound, denied.StatusCode);
    }
}
