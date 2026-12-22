using System.Text.Json.Nodes;
using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;

namespace Urbe.Core.Tests;

public sealed class TypedSyncAccountOwnershipTests
{
    private static readonly TypedSyncAccountScope Owner = new("https://issuer.example", "alice", "sync-1", "work");

    [Fact]
    public void ReopenRequiresTheOriginalAccountAndSpace()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            using (var store = SyncedTypedDataStore.OpenForAccount(path, Owner))
            {
                Assert.True(SyncedTypedDataStore.HasBoundSpace(path));
                store.Commit([DataOp.CreateType(new TypeDef("Item", 1, [new FieldDef("amount", FieldKind.Number)]))]);
            }

            Assert.Throws<IOException>(() => SyncedTypedDataStore.Open(path));
            Assert.Throws<IOException>(() => SyncedTypedDataStore.OpenForAccount(path, Owner with { Subject = "bob" }));
            Assert.Throws<IOException>(() => SyncedTypedDataStore.OpenForAccount(path, Owner with { Space = "different" }));
            Assert.Throws<IOException>(() => SyncedTypedDataStore.OpenForAccount(path, Owner with { ServiceInstance = "sync-2" }));

            using var reopened = SyncedTypedDataStore.OpenForAccount(path, Owner);
            Assert.Equal(1, reopened.PendingCount);
            Assert.NotNull(reopened.GetType("Item"));
            Assert.True(reopened.SyncForAccount(new NoNetwork(), Owner with { Subject = "bob" }).OtherSpace);
            Assert.Equal(1, reopened.PendingCount);
        }
        finally
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public void ExistingUnboundQueueCannotBeClaimedAutomatically()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
        try
        {
            using (var store = SyncedTypedDataStore.Open(path))
                store.Commit([DataOp.CreateType(new TypeDef("Item", 1, [new FieldDef("amount", FieldKind.Number)]))]);

            var journal = Path.Combine(path, "sync.json");
            var before = File.ReadAllText(journal);
            Assert.Throws<IOException>(() => SyncedTypedDataStore.OpenForAccount(path, Owner));
            Assert.Equal(before, File.ReadAllText(journal));

            using var stillLocal = SyncedTypedDataStore.Open(path);
            Assert.True(stillLocal.SyncForAccount(new NoNetwork(), Owner).OtherSpace);
            Assert.Equal(1, stillLocal.PendingCount);
            Assert.NotNull(stillLocal.GetType("Item"));
            Assert.False(SyncedTypedDataStore.HasBoundSpace(path));
        }
        finally
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public void BoundLocalV1QueueKeepsItsSpaceOnReopen()
    {
        var path = Directory.CreateTempSubdirectory("p25-local-space-").FullName;
        try
        {
            using (var store = SyncedTypedDataStore.Open(path))
                store.Commit([DataOp.CreateType(new TypeDef("Item", 1, [new FieldDef("amount", FieldKind.Number)]))]);

            var journal = Path.Combine(path, "sync.json");
            var document = JsonNode.Parse(File.ReadAllText(journal))!.AsObject();
            Assert.True(document.TryGetPropertyValue("space", out var unbound));
            Assert.Null(unbound);
            document["space"] = "0123456789abcdef0123456789abcdef";
            File.WriteAllText(journal, document.ToJsonString());

            using var reopened = SyncedTypedDataStore.Open(path);
            Assert.True(reopened.Sync(new NoNetwork(), "another-space").OtherSpace);
            Assert.Equal(1, reopened.PendingCount);
            Assert.NotNull(reopened.GetType("Item"));
        }
        finally { Directory.Delete(path, recursive: true); }
    }

    [Fact]
    public void MissingAccountJournalCannotTurnPendingTablesIntoAnEmptyLocalStore()
    {
        var path = Directory.CreateTempSubdirectory("p25-missing-journal-").FullName;
        try
        {
            using (var store = SyncedTypedDataStore.OpenForAccount(path, Owner))
                store.Commit([DataOp.CreateType(new TypeDef("Item", 1, [new FieldDef("amount", FieldKind.Number)]))]);

            var journal = Path.Combine(path, "sync.json");
            var original = File.ReadAllBytes(journal);
            File.Delete(journal);

            Assert.Throws<IOException>(() => SyncedTypedDataStore.OpenForAccount(path, Owner));
            Assert.Throws<IOException>(() => SyncedTypedDataStore.Open(path));
            Assert.False(File.Exists(journal));
            using (var working = FileTypedDataStore.Open(Path.Combine(path, "working")))
                Assert.NotNull(working.GetType("Item"));

            File.WriteAllBytes(journal, original);
            using var restored = SyncedTypedDataStore.OpenForAccount(path, Owner);
            Assert.Equal(1, restored.PendingCount);
            Assert.NotNull(restored.GetType("Item"));
        }
        finally { Directory.Delete(path, recursive: true); }
    }

    [Theory]
    [InlineData("missing-pending")]
    [InlineData("null-pending")]
    [InlineData("invalid-pending")]
    [InlineData("null-transaction")]
    [InlineData("empty-ops")]
    [InlineData("missing-op")]
    [InlineData("changed-op-id")]
    [InlineData("changed-tx-id")]
    [InlineData("missing-pushed")]
    [InlineData("missing-type-def")]
    [InlineData("unknown-kind")]
    [InlineData("missing-format")]
    [InlineData("unknown-format")]
    [InlineData("replica-number")]
    [InlineData("replica-oversized")]
    [InlineData("replica-empty")]
    [InlineData("replica-invalid")]
    [InlineData("cursor-number")]
    [InlineData("notices-object")]
    [InlineData("notice-null")]
    [InlineData("notice-incomplete")]
    [InlineData("notice-invalid-message")]
    [InlineData("missing-space")]
    [InlineData("empty-space")]
    [InlineData("wrong-space-type")]
    [InlineData("truncated-account-space")]
    [InlineData("unknown-space-prefix")]
    [InlineData("non-hex-space")]
    [InlineData("uppercase-space")]
    public void IncompleteOrUnknownJournalCannotEraseOfflineEdits(string damage)
    {
        var path = Directory.CreateTempSubdirectory("p25-invalid-journal-").FullName;
        try
        {
            using (var store = SyncedTypedDataStore.OpenForAccount(path, Owner))
                store.Commit([DataOp.CreateType(new TypeDef("Item", 1, [new FieldDef("amount", FieldKind.Number)]))]);

            var journal = Path.Combine(path, "sync.json");
            var original = File.ReadAllBytes(journal);
            var document = JsonNode.Parse(original)!.AsObject();
            var pending = document["pending"]!.AsArray();
            var tx = pending[0]!.AsObject();
            var ops = tx["ops"]!.AsArray();
            switch (damage)
            {
                case "missing-pending": document.Remove("pending"); break;
                case "null-pending": document["pending"] = null; break;
                case "invalid-pending": document["pending"] = new JsonObject(); break;
                case "null-transaction": pending[0] = null; break;
                case "empty-ops": ops.Clear(); break;
                case "missing-op": ops[0] = null; break;
                case "changed-op-id": ops[0]!["opId"] = DataOp.NewId(); break;
                case "changed-tx-id": tx["txId"] = "another-transaction"; break;
                case "missing-pushed": tx.Remove("pushed"); break;
                case "missing-type-def": ops[0]!.AsObject().Remove("typeDef"); break;
                case "unknown-kind": ops[0]!["kind"] = "FutureOperation"; break;
                case "missing-format": document.Remove("format"); break;
                case "unknown-format": document["format"] = "numa.data.sync-journal/2"; break;
                case "replica-number": document["replicaId"] = 42; break;
                case "replica-oversized": document["replicaId"] = new string('a', 65); break;
                case "replica-empty": document["replicaId"] = ""; break;
                case "replica-invalid": document["replicaId"] = "typed-123 4"; break;
                case "cursor-number": document["cursor"] = 9; break;
                case "notices-object": document["notices"] = new JsonObject(); break;
                case "notice-null": document["notices"]!.AsArray().Add((JsonNode?)null); break;
                case "notice-incomplete": document["notices"]!.AsArray().Add(new JsonObject()); break;
                case "notice-invalid-message":
                    document["notices"]!.AsArray().Add(new JsonObject { ["txId"] = "id", ["code"] = "code", ["message"] = false });
                    break;
                case "missing-space": document.Remove("space"); break;
                case "empty-space": document["space"] = ""; break;
                case "wrong-space-type": document["space"] = 42; break;
                case "truncated-account-space": document["space"] = document["space"]!.GetValue<string>()[..^1]; break;
                case "unknown-space-prefix": document["space"] = "eco-account/2:" + new string('a', 32); break;
                case "non-hex-space": document["space"] = new string('x', 32); break;
                case "uppercase-space": document["space"] = new string('A', 32); break;
            }
            var damaged = document.ToJsonString();
            File.WriteAllText(journal, damaged);

            // A missing binding must not turn the account queue into a local queue
            // that Sync could bind to an unrelated destination.
            var localError = Assert.Throws<DataStoreException>(() =>
            {
                using var unexpected = SyncedTypedDataStore.Open(path);
            });
            Assert.Equal(DataErrorCode.Corrupt, localError.Code);
            var error = Assert.Throws<DataStoreException>(() =>
            {
                using var unexpected = SyncedTypedDataStore.OpenForAccount(path, Owner);
            });
            Assert.Equal(DataErrorCode.Corrupt, error.Code);
            Assert.Equal(damaged, File.ReadAllText(journal));
            using (var working = FileTypedDataStore.Open(Path.Combine(path, "working")))
                Assert.NotNull(working.GetType("Item"));

            File.WriteAllBytes(journal, original);
            using var restored = SyncedTypedDataStore.OpenForAccount(path, Owner);
            Assert.Equal(1, restored.PendingCount);
            Assert.NotNull(restored.GetType("Item"));
        }
        finally { Directory.Delete(path, recursive: true); }
    }

    [Fact]
    public void V1PreservesValidReplicaAndNoticeMetadata()
    {
        var path = Directory.CreateTempSubdirectory("p25-metadata-").FullName;
        try
        {
            using (SyncedTypedDataStore.OpenForAccount(path, Owner)) { }
            var journal = Path.Combine(path, "sync.json");
            var document = JsonNode.Parse(File.ReadAllText(journal))!;
            var replica = "A.1_:-" + new string('b', 58);
            document["replicaId"] = replica;
            document["cursor"] = "opaque-1";
            document["notices"]!.AsArray().Add(new JsonObject { ["txId"] = "tx-a", ["code"] = "conflict", ["message"] = "Aviso" });
            var original = document.ToJsonString();
            File.WriteAllText(journal, original);
            using var restored = SyncedTypedDataStore.OpenForAccount(path, Owner);
            Assert.Equal(replica, restored.ReplicaId);
            Assert.Equal(new TypedSyncNotice("tx-a", "conflict", "Aviso"), Assert.Single(restored.Notices));
            Assert.Equal(original, File.ReadAllText(journal));
        }
        finally { Directory.Delete(path, recursive: true); }
    }

    [Fact]
    public void V1WithoutSplittableReplaysTheEntireOfflineTransaction()
    {
        var path = Directory.CreateTempSubdirectory("p25-v1-").FullName;
        try
        {
            string before;
            using (var store = SyncedTypedDataStore.OpenForAccount(path, Owner))
            {
                store.Commit([
                    DataOp.CreateType(new TypeDef("Item", 1, [new FieldDef("amount", FieldKind.Number)])),
                    DataOp.Migrate("Item", 1, [new MigrationStep(MigrationKind.AddField, new FieldDef("name", FieldKind.Text))]),
                    DataOp.Insert("Item", new Dictionary<string, object?> { ["amount"] = 2 }, "a"),
                    DataOp.Update("Item", "a", 1, new Dictionary<string, object?> { ["name"] = "Livro" }),
                    DataOp.Insert("Item", new Dictionary<string, object?>(), "b"),
                    DataOp.Delete("Item", "b", 1)
                ]);
                before = store.ExportCanonical();
            }

            var journal = Path.Combine(path, "sync.json");
            var document = JsonNode.Parse(File.ReadAllText(journal))!;
            Assert.True(document["pending"]![0]!.AsObject().Remove("splittable"));
            File.WriteAllText(journal, document.ToJsonString());
            using var reopened = SyncedTypedDataStore.OpenForAccount(path, Owner);
            Assert.Equal(1, reopened.PendingCount);
            Assert.Empty(reopened.Notices);
            Assert.Equal(before, reopened.ExportCanonical());
            Assert.Equal("Livro", reopened.Get("Item", "a")!.Values["name"]!.GetValue<string>());
            Assert.Null(reopened.Get("Item", "b"));
        }
        finally { Directory.Delete(path, recursive: true); }
    }

    private sealed class NoNetwork : ISyncRecordAuthority
    {
        public long MaxBodyBytes() => throw new InvalidOperationException("Must not query service.");
        public RecordPushResult PushRecord(RecordPush push) => throw new InvalidOperationException("Must not send.");
        public RecordPage PullRecords(string recordType, string? cursor, int limit) => throw new InvalidOperationException("Must not receive.");
    }
}
