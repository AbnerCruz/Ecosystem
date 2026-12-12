using System.Reflection;
using System.Text.Json.Nodes;
using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;

namespace Urbe.Core.Tests.Sync;

/// <summary>Rebuilding the working tables from the confirmed store plus the pending transactions, when the storage fails midway.</summary>
public sealed class TypedDataRebuildTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "urbe-typed-rebuild-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static readonly TypeDef Produto = new("Produto", 1,
    [
        new FieldDef("codigo", FieldKind.Text, Required: true, Unique: true),
        new FieldDef("preco", FieldKind.Number),
    ]);

    private static Dictionary<string, object?> V(params (string K, object? V)[] kv) => kv.ToDictionary(x => x.K, x => x.V);

    [Fact]
    public void ARefusalFollowedByAStorageFailureWhileRebuilding_DropsNothing_AndTheRetryDropsOnlyTheRefusedOne()
    {
        using (var s = SyncedTypedDataStore.Open(_dir))
        {
            s.Commit([DataOp.CreateType(Produto), DataOp.Insert("Produto", V(("codigo", "pao"), ("preco", 2.0)), id: "p1")]);
            s.Commit([DataOp.Insert("Produto", V(("codigo", "sal"), ("preco", 1.0)), id: "s1")]);
        }

        // Pending, in order: the first transaction, one that the data's rules refuse (same unique code as p1, as an earlier
        // double failure can leave it), and the last transaction.
        var path = Path.Combine(_dir, "sync.json");
        var journal = JsonNode.Parse(File.ReadAllText(path))!.AsObject();
        var pending = journal["pending"]!.AsArray();
        var last = pending[1]!.DeepClone();
        pending.RemoveAt(1);
        pending.Add(new JsonObject
        {
            ["txId"] = "tx-recusada", ["pushed"] = false, ["splittable"] = false,
            ["ops"] = new JsonArray(new JsonObject
            {
                ["opId"] = "op-recusada", ["kind"] = "Insert", ["type"] = "Produto", ["id"] = "p2",
                ["values"] = new JsonObject { ["codigo"] = "pao", ["preco"] = 3.0 },
            }),
        });
        pending.Add(last);
        File.WriteAllText(path, journal.ToJsonString());
        var before = File.ReadAllText(path);

        // the storage fails while the last transaction is replayed, after the refusal was found
        Assert.ThrowsAny<IOException>(() => SyncedTypedDataStore.Open(_dir, ops =>
        {
            if (ops.Any(o => o.Id == "s1")) throw new DataStoreException(DataErrorCode.Io, "falha de disco simulada");
        }));
        Assert.Equal(before, File.ReadAllText(path));               // nothing dropped and nothing noted: the journal is as it was

        using var reopened = SyncedTypedDataStore.Open(_dir);        // the storage works again
        Assert.Equal(2, reopened.PendingCount);                      // the two valid transactions stay pending
        Assert.Single(reopened.Notices, n => n.TxId == "tx-recusada"); // only the refused one leaves, with its notice
        Assert.NotNull(reopened.Get("Produto", "p1"));
        Assert.NotNull(reopened.Get("Produto", "s1"));
        Assert.Null(reopened.Get("Produto", "p2"));
    }

    private static object Field(SyncedTypedDataStore s, string name) =>
        typeof(SyncedTypedDataStore).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(s)!;

    private static void Rebuild(SyncedTypedDataStore s) =>
        typeof(SyncedTypedDataStore).GetMethod("Rebuild", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(s, null);

    [Fact]
    public void ARefusalFollowedByAStorageFailureInARebuildOfAnOpenStore_LeavesItsPendingAndNoticesAsTheyWere()
    {
        var failing = false;
        using var s = SyncedTypedDataStore.Open(_dir, ops =>
        {
            if (failing && ops.Any(o => o.Id == "s1")) throw new DataStoreException(DataErrorCode.Io, "falha de disco simulada");
        });
        DataOp[] create = [DataOp.CreateType(Produto)];
        s.Commit(create);
        s.Commit([DataOp.Insert("Produto", V(("codigo", "uva"), ("preco", 4.0)), id: "u1")]);
        s.Commit([DataOp.Insert("Produto", V(("codigo", "pao"), ("preco", 2.0)), id: "p2")]);
        s.Commit([DataOp.Insert("Produto", V(("codigo", "sal"), ("preco", 1.0)), id: "s1")]);
        Assert.Equal(4, s.PendingCount);

        // Another device's transaction reaches the confirmed store first and takes the code "pao", so p2 is now refused.
        var confirmed = (FileTypedDataStore)Field(s, "_confirmed");
        confirmed.Commit(create);
        confirmed.Commit([DataOp.Insert("Produto", V(("codigo", "pao"), ("preco", 9.0)), id: "x1")]);

        failing = true;                                              // the storage fails at s1, after p2 was found refused
        var e = Assert.Throws<TargetInvocationException>(() => Rebuild(s));
        Assert.IsAssignableFrom<IOException>(e.InnerException);
        Assert.Equal(4, s.PendingCount);                             // the open store keeps every pending transaction...
        Assert.Empty(s.Notices);                                     // ...and notes nothing
        Assert.NotNull(s.Get("Produto", "p2"));                      // its working tables are as they were
        Assert.Null(s.Get("Produto", "x1"));

        failing = false;                                             // the storage works again
        Rebuild(s);
        Assert.Equal(3, s.PendingCount);                             // only the refused one leaves...
        Assert.Single(s.Notices);                                    // ...with its notice
        Assert.Null(s.Get("Produto", "p2"));
        Assert.NotNull(s.Get("Produto", "s1"));
        Assert.Equal(9.0, s.Get("Produto", "x1")!.Values["preco"]!.GetValue<double>());
    }
}
