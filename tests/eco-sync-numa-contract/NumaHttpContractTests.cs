using System.Net;
using Urbe.Core;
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
        using var source = new DisposableCoreVault();
        using var destination = new DisposableCoreVault();
        const string id = "doc_01234567-89ab-cdef-0123-456789abcdef";
        const string path = "Lab/Interview.md";
        source.Save(new VaultWriteDocument(id, path, "draft"));
        source.Save(new VaultWriteDocument(id, path, body));
        var note = Assert.Single(source.Reopen().Documents);
        Assert.Equal(id, note.Id);
        Assert.Equal(body, note.Text);
        Assert.Empty(destination.Reopen().Documents);
        var localBody = Assert.IsType<string>(note.Text);
        var edit = new SyncPushRequest("replica-lab", Guid.NewGuid(), note.Id, SyncOperationKind.Edit,
            null, note.Path, SyncRevision.HashContent(localBody), localBody);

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
        Assert.Empty(destination.Reopen().Documents);

        destination.Save(new VaultWriteDocument(row.NoteId, row.Path!, Assert.IsType<string>(row.Content)));
        var reopened = Assert.Single(destination.Reopen().Documents);
        Assert.Equal(note.Id, reopened.Id);
        Assert.Equal(note.Path, reopened.Path);
        Assert.Equal(note.Text, reopened.Text);
    }

    private sealed class DisposableCoreVault : IDisposable
    {
        private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("eco-p00-numa-");

        private VaultFile[] Load() => Directory.EnumerateFiles(_root.FullName, "*", SearchOption.AllDirectories)
            .Select(path => new VaultFile(Path.GetRelativePath(_root.FullName, path).Replace('\\', '/'), File.ReadAllBytes(path)))
            .ToArray();

        public VaultSnapshot Reopen() => VaultReader.Read(Load());

        public void Save(VaultWriteDocument note)
        {
            var plan = VaultWriter.Plan(new VaultWriteRequest { Files = Load(), Documents = [note] });
            Assert.True(plan.Writable);
            foreach (var operation in plan.Operations)
            {
                var path = Path.Combine(_root.FullName, operation.Path);
                if (operation.Kind == VaultOperationKind.Remove) { File.Delete(path); continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, operation.Bytes!.Value.ToArray());
            }
        }

        public void Dispose() => _root.Delete(recursive: true);
    }
}
