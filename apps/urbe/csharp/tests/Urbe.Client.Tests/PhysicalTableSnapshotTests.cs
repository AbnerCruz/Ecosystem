using System.Security.Cryptography;
using System.Text;
using Urbe.Client;
using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;
using Xunit;
namespace Urbe.Client.Tests;
public sealed class PhysicalTableSnapshotTests : IDisposable
{
    private readonly string _root=Path.Combine(Path.GetTempPath(),"numa-tables-"+Guid.NewGuid().ToString("N"));
    private CancellationToken Token=>TestContext.Current.CancellationToken;
    private string Receipt=>Path.Combine(_root,"private","receipt.json");
    [Fact]
    public async Task PortableGenerationContainsRowsWithoutPrivateOpLedger()
    {
        using var store=SyncedTypedDataStore.OpenForAccount(Path.Combine(_root,"private","tables"),new("issuer","owner","instance","space"));
        store.Commit([DataOp.CreateType(new TypeDef("Estoque",1,[new("Item",FieldKind.Text)]),"private-op"),
            DataOp.Insert("Estoque",new Dictionary<string,object?>{["Item"]="Caneta"},id:"r1")]);
        var snapshot=store.PortableSnapshot(); Assert.DoesNotContain("private-op",Encoding.UTF8.GetString(snapshot));
        var disk=new FakePhysical(); await new PhysicalTableSnapshotPublisher(disk,"original",Receipt).PublishAsync(snapshot,Token);
        var written=Assert.Single(disk.Files).Value; Assert.Equal(snapshot,written);
        FileTypedDataStore.RestoreSnapshot(written,Path.Combine(_root,"fresh"));
        using var restored=FileTypedDataStore.Open(Path.Combine(_root,"fresh"));
        Assert.Equal("Caneta",(string?)restored.Get("Estoque","r1")!.Values["Item"]); Assert.Equal(1,store.PendingCount);
    }
    [Fact]
    public async Task TornWritePreservesLastVerifiedGenerationAndCanRetry()
    {
        var disk=new FakePhysical(); var publisher=new PhysicalTableSnapshotPublisher(disk,"original",Receipt);
        await publisher.PublishAsync([1,2],Token); var original=Assert.Single(disk.Files); var before=File.ReadAllBytes(Receipt);
        disk.Tear=true; await Assert.ThrowsAsync<IOException>(()=>publisher.PublishAsync([3,4],Token));
        Assert.Equal(before,File.ReadAllBytes(Receipt)); Assert.Equal(new byte[]{1,2},disk.Files[original.Key]);
        disk.Tear=false; await new PhysicalTableSnapshotPublisher(disk,"original",Receipt).PublishAsync([3,4],Token);
        Assert.Contains(disk.Files.Values,bytes=>bytes.SequenceEqual(new byte[]{3,4}));
    }
    [Fact]
    public async Task ChangedGenerationIsNeverReplacedAndDifferentScopeDenied()
    {
        var disk=new FakePhysical(); var publisher=new PhysicalTableSnapshotPublisher(disk,"original",Receipt);
        await publisher.PublishAsync([1],Token); var original=Assert.Single(disk.Files).Key;
        disk.Files[original]=[99]; await publisher.PublishAsync([1],Token); await publisher.PublishAsync([2],Token);
        Assert.Equal(new byte[]{99},disk.Files[original]); disk.Identity="other";
        await Assert.ThrowsAsync<IOException>(()=>publisher.PublishAsync([3],Token));
    }
    [Fact]
    public async Task KeepsTwoGenerationsAndDeduplicatesUnchangedCopy()
    {
        var disk=new FakePhysical(); var publisher=new PhysicalTableSnapshotPublisher(disk,"original",Receipt);
        await publisher.PublishAsync([1],Token); await publisher.PublishAsync([1],Token); Assert.Single(disk.Files);
        await publisher.PublishAsync([2],Token); await publisher.PublishAsync([3],Token); Assert.Equal(2,disk.Files.Count);
    }
    [Fact]
    public async Task SessionLocalCommitPublishesAutomaticallyWithoutNetwork()
    {
        var disk=new FakePhysical(); var scope=new TypedSyncAccountScope("issuer","owner","instance","space"); var queue=Path.Combine(_root,"private","queue");
        await using var session=new TypedSyncAccountSession(Path.Combine(queue,"tables"), new(scope,new Uri("https://invalid.invalid/"),_=>throw new InvalidOperationException(),
            new BoundDocuments(queue,"owner","vault","generation",(_,_,_,_)=>false,disk)));
        await AwaitPhysical();
        session.OnDevice(store=>store.Commit([DataOp.CreateType(new TypeDef("Estoque",1,[new("Item",FieldKind.Text)])),
            DataOp.Insert("Estoque",new Dictionary<string,object?>{["Item"]="Caneta"},id:"r1")]));
        await AwaitPhysical(); Assert.True(session.HasPending);
        Assert.Contains(disk.Files.Values,bytes=>Encoding.UTF8.GetString(bytes).Contains("Caneta",StringComparison.Ordinal));
        async Task AwaitPhysical(){using var timeout=CancellationTokenSource.CreateLinkedTokenSource(Token);timeout.CancelAfter(TimeSpan.FromSeconds(5));
            while(session.PhysicalTablesStatus!="Cópia de tabelas verificada na pasta Numa.") await Task.Delay(20,timeout.Token);}
    }
    [Fact]
    public async Task OrderlyAccountCloseDrainsLatestOfflineCommitBeforeDisposingStore()
    {
        var disk=new FakePhysical { Pause=new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var queue=Path.Combine(_root,"private","queue"); var scope=new TypedSyncAccountScope("issuer","owner","instance","space");
        var session=new TypedSyncAccountSession(Path.Combine(queue,"tables"),new(scope,new Uri("https://invalid.invalid/"),
            _=>throw new InvalidOperationException(),new BoundDocuments(queue,"owner","vault","generation",(_,_,_,_)=>false,disk)));
        await disk.Started.Task.WaitAsync(Token);
        session.OnDevice(store=>store.Commit([DataOp.CreateType(new TypeDef("Estoque",1,[new("Item",FieldKind.Text)])),
            DataOp.Insert("Estoque",new Dictionary<string,object?>{["Item"]="Caneta pendente"},id:"r1")]));
        var closing=session.DisposeAsync().AsTask();
        await Task.WhenAny(closing,Task.Delay(150,Token));
        disk.Pause.SetResult();
        await closing.WaitAsync(Token);
        Assert.Contains(disk.Files.Values,bytes=>Encoding.UTF8.GetString(bytes).Contains("Caneta pendente",StringComparison.Ordinal));
        using var reopened=SyncedTypedDataStore.OpenForAccount(Path.Combine(queue,"tables"),scope);
        Assert.Equal(1,reopened.PendingCount);
        Assert.Equal("Caneta pendente",(string?)reopened.Get("Estoque","r1")!.Values["Item"]);
    }
    [Fact]
    public async Task DeadlineDoesNotDiscardLatestCopyAndCompletionSealsQueue()
    {
        var disk=new FakePhysical { Pause=new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var loop=new PhysicalTablePublicationLoop(new PhysicalTableSnapshotPublisher(disk,"original",Receipt));
        loop.Queue([1]); await disk.Started.Task.WaitAsync(Token); loop.Queue([2]);
        using var deadline=new CancellationTokenSource(); deadline.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>loop.DrainAsync(deadline.Token));
        Assert.NotEqual("Cópia de tabelas verificada na pasta Numa.",loop.Status);
        var closing=loop.CompleteAsync(Token); loop.Queue([99]); disk.Pause.SetResult();
        Assert.True(await closing); Assert.Contains(disk.Files.Values,bytes=>bytes.SequenceEqual(new byte[]{2}));
        Assert.DoesNotContain(disk.Files.Values,bytes=>bytes.SequenceEqual(new byte[]{99}));
    }
    [Fact]
    public async Task LocalStoreCannotStartSecondPublisherWhileOldGenerationDrains()
    {
        var disk=new FakePhysical { Pause=new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var loop=new PhysicalTablePublicationLoop(new PhysicalTableSnapshotPublisher(disk,"original",Receipt));
        loop.Queue([1]);await disk.Started.Task.WaitAsync(Token);loop.Queue([2]);
        var directory=Path.Combine(_root,"local"); var drain=loop.CompleteAsync(Token);
        LocalTablePublicationFence.Track(directory,drain);
        Assert.True(LocalTablePublicationFence.IsDraining(directory));
        Assert.False(LocalTablePublicationFence.IsDraining(Path.Combine(_root,"different-local")));
        disk.Pause.SetResult(); await drain;
        Assert.False(LocalTablePublicationFence.IsDraining(directory));
        Assert.Contains(disk.Files.Values,bytes=>bytes.SequenceEqual(new byte[]{2}));
    }
    [Fact]
    public async Task OlderInFlightCopyCannotHideFailureToCaptureLatestCommit()
    {
        var disk=new FakePhysical { Pause=new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var loop=new PhysicalTablePublicationLoop(new PhysicalTableSnapshotPublisher(disk,"original",Receipt));
        loop.Queue([1]); await disk.Started.Task.WaitAsync(Token); loop.MarkCaptureFailed(); disk.Pause.SetResult();
        Assert.False(await loop.DrainAsync(Token)); Assert.Contains("não confirmada",loop.Status);
        loop.Queue([2]); Assert.True(await loop.CompleteAsync(Token));
    }
    [Fact]
    public async Task SameScopeVerifiedGenerationRecoversOnlyLocalRowsAndNeverOverwrites()
    {
        var source=Path.Combine(_root,"source"); byte[] bytes; byte[] nonPortable;
        using(var store=FileTypedDataStore.Open(source))
        {
            store.Commit([DataOp.CreateType(new TypeDef("Estoque",1,[new("Item",FieldKind.Text)]),"private-ledger"),
                DataOp.Insert("Estoque",new Dictionary<string,object?>{["Item"]="Caneta"},id:"r1")]);
            bytes=store.PortableSnapshot(); nonPortable=store.ConsistentSnapshot();
        }
        var disk=new FakePhysical(); var publisher=new PhysicalTableSnapshotPublisher(disk,"original",Receipt);
        await publisher.PublishAsync(bytes,Token);
        Assert.Equal(bytes,await publisher.ReadVerifiedLatestAsync(Token));
        disk.Identity="other"; await Assert.ThrowsAsync<IOException>(()=>publisher.ReadVerifiedLatestAsync(Token)); disk.Identity="original";
        var generation=Assert.Single(disk.Files).Key; disk.Files[generation]=[1,2,3];
        await Assert.ThrowsAsync<IOException>(()=>publisher.ReadVerifiedLatestAsync(Token)); disk.Files[generation]=bytes;
        var local=Path.Combine(_root,"local"); Directory.CreateDirectory(Path.Combine(local,"physical-tables"));
        FileTypedDataStore.RecoverPortableSnapshotToEmptyLocalStore(await publisher.ReadVerifiedLatestAsync(Token),local);
        using(var recovered=FileTypedDataStore.Open(local))
        { Assert.Equal("Caneta",(string?)recovered.Get("Estoque","r1")!.Values["Item"]); Assert.DoesNotContain("private-ledger",recovered.ExportCanonical()); }
        Assert.False(File.Exists(Path.Combine(local,"sync.json")));
        Assert.Throws<DataStoreException>(()=>FileTypedDataStore.RecoverPortableSnapshotToEmptyLocalStore(bytes,local));
        Assert.Throws<DataStoreException>(()=>FileTypedDataStore.VerifyPortableSnapshot(nonPortable));
        Assert.Throws<DataStoreException>(()=>FileTypedDataStore.VerifyPortableSnapshot(bytes[..^1]));
        // Explicit portable import is possible without the private receipt, but still only local content.
        File.Delete(Receipt);
        var afterReinstall=Path.Combine(_root,"empty-local");
        FileTypedDataStore.RecoverPortableSnapshotToEmptyLocalStore(bytes,afterReinstall);
        using var imported=FileTypedDataStore.Open(afterReinstall);
        Assert.Equal("Caneta",(string?)imported.Get("Estoque","r1")!.Values["Item"]);
    }
    private sealed class FakePhysical:IPhysicalTypedSnapshotStorage
    {
        public string Identity="original"; public bool Tear; public Dictionary<string,byte[]> Files=[];
        public TaskCompletionSource? Pause;
        public TaskCompletionSource Started=new(TaskCreationOptions.RunContinuationsAsynchronously);
        public string? PhysicalSnapshotIdentity=>Identity;
        private void Check(string id,string path,CancellationToken t){t.ThrowIfCancellationRequested();if(id!=Identity)throw new IOException("scope");PhysicalTableSnapshotPath.Validate(path);}
        public Task<string?> HashPhysicalSnapshotAsync(string id,string p,CancellationToken t){Check(id,p,t);return Task.FromResult(Files.TryGetValue(p,out var bytes)?Convert.ToHexStringLower(SHA256.HashData(bytes)):null);}
        public Task<byte[]?> ReadPhysicalSnapshotAsync(string id,string p,CancellationToken t)
        {Check(id,p,t);return Task.FromResult(Files.TryGetValue(p,out var bytes)?bytes.ToArray():null);}
        public async Task CreatePhysicalSnapshotAsync(string id,string p,byte[] snapshot,CancellationToken t)
        {Check(id,p,t);Started.TrySetResult();if(Pause is { } wait)await wait.Task.WaitAsync(t);Check(id,p,t);Files.Add(p,Tear?snapshot[..1]:snapshot.ToArray());if(Tear)throw new IOException("torn");}
        public Task DeletePhysicalSnapshotIfUnchangedAsync(string id,string p,string hash,CancellationToken t){Check(id,p,t);if(Files.TryGetValue(p,out var bytes)&&Convert.ToHexStringLower(SHA256.HashData(bytes))==hash)Files.Remove(p);return Task.CompletedTask;}
    }
    public void Dispose(){if(Directory.Exists(_root))Directory.Delete(_root,true);}
}
