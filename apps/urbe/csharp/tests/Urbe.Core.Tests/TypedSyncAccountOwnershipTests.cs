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
    [InlineData("missing-format")]
    [InlineData("unknown-format")]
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
            switch (damage)
            {
                case "missing-pending": document.Remove("pending"); break;
                case "null-pending": document["pending"] = null; break;
                case "invalid-pending": document["pending"] = new JsonObject(); break;
                case "missing-format": document.Remove("format"); break;
                case "unknown-format": document["format"] = "numa.data.sync-journal/2"; break;
            }
            var damaged = document.ToJsonString();
            File.WriteAllText(journal, damaged);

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

    private sealed class NoNetwork : ISyncRecordAuthority
    {
        public long MaxBodyBytes() => throw new InvalidOperationException("Must not query service.");
        public RecordPushResult PushRecord(RecordPush push) => throw new InvalidOperationException("Must not send.");
        public RecordPage PullRecords(string recordType, string? cursor, int limit) => throw new InvalidOperationException("Must not receive.");
    }
}
