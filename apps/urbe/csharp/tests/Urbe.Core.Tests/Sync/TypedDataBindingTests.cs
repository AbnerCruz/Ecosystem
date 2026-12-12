using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;

namespace Urbe.Core.Tests.Sync;

/// <summary>Whether a table store on disk has synced before (its journal is bound to a space), read without opening it.</summary>
public sealed class TypedDataBindingTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "urbe-typed-binding-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static readonly TypeDef Compras = new("Compras", 1, [new FieldDef("Item", FieldKind.Text, Required: true)]);

    [Fact]
    public void AStoreThatWasOnlyOpened_IsNotBound_AndAskingCreatesNothing()
    {
        Assert.False(SyncedTypedDataStore.HasBoundSpace(_dir));
        Assert.False(Directory.Exists(_dir));

        using (var s = SyncedTypedDataStore.Open(_dir))
            s.Commit([DataOp.CreateType(Compras), DataOp.Insert("Compras", new Dictionary<string, object?> { ["Item"] = "Caneta" }, id: "r1")]);
        Assert.True(Directory.Exists(_dir));
        Assert.False(SyncedTypedDataStore.HasBoundSpace(_dir));      // the folder and a waiting row are there, but it never synced
    }

    [Fact]
    public void AStoreThatSynced_IsBound_EvenWhenTheConnectionFailedAfterTheBinding()
    {
        var remote = new InMemorySyncAuthority { Offline = true };
        using (var s = SyncedTypedDataStore.Open(_dir))
        {
            s.Commit([DataOp.CreateType(Compras)]);
            Assert.True(s.Sync(remote, "espaco-a").Interrupted);
        }
        Assert.True(SyncedTypedDataStore.HasBoundSpace(_dir));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ quebrado")]
    [InlineData("{\"format\":\"numa.data.sync-journal/1\",\"replicaId\":\"typed-x\",\"space\":null}")]
    [InlineData("{\"format\":\"numa.data.sync-journal/1\",\"replicaId\":\"typed-x\",\"space\":7}")]
    public void AJournalThatIsMissingItsBindingOrUnreadable_IsNotBound(string journal)
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "sync.json"), journal);
        Assert.False(SyncedTypedDataStore.HasBoundSpace(_dir));
    }
}
