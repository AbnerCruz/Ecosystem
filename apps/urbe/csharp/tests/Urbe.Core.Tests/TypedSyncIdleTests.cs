using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;

namespace Urbe.Core.Tests;

public sealed class TypedSyncIdleTests
{
    private static readonly TypedSyncAccountScope Owner = new("https://issuer.example", "alice", "sync-1", "work");

    private sealed class Feed : ISyncRecordAuthority
    {
        public string Next = "one";
        public string? Seen;
        public RecordPush? Accepted;
        public bool Echo;
        public long MaxBodyBytes() => 1048576;
        public RecordPushResult PushRecord(RecordPush push)
        {
            Assert.Null(Accepted); // an acknowledged transaction must not be sent twice
            Accepted = push;
            return new RecordPushResult.Accepted(1, push.Revision);
        }
        public RecordPage PullRecords(string recordType, string? cursor, int limit)
        {
            Seen = cursor;
            return new RecordPage(Echo && Accepted is { } p
                ? [new RecordDelta(1, recordType, p.RecordId, p.Revision, null, false, p.Body)]
                : [], Next, false);
        }
    }

    [Fact]
    public void EmptyUnchangedPageLeavesJournalUntouchedButCursorAndReceiptsSurviveReopen()
    {
        var path = Directory.CreateTempSubdirectory().FullName;
        var file = Path.Combine(path, "sync.json");
        var feed = new Feed();
        SyncedTypedDataStore Open() => SyncedTypedDataStore.OpenForAccount(path, Owner);
        try
        {
            using (var store = Open())
            {
                Assert.Null(store.SyncForAccount(feed, Owner).Error);
                File.SetLastWriteTimeUtc(file, new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
                var stamp = File.GetLastWriteTimeUtc(file);
                Assert.Null(store.SyncForAccount(feed, Owner).Error);
                Assert.Equal("one", feed.Seen);
                Assert.Equal(stamp, File.GetLastWriteTimeUtc(file));
                feed.Next = "two";
                Assert.Null(store.SyncForAccount(feed, Owner).Error);
                Assert.NotEqual(stamp, File.GetLastWriteTimeUtc(file));
            }
            using (var store = Open())
            {
                Assert.Null(store.SyncForAccount(feed, Owner).Error);
                Assert.Equal("two", feed.Seen);
                store.Commit([DataOp.CreateType(new TypeDef("Item", 1, [new FieldDef("amount", FieldKind.Number)]))]);
            }
            using (var store = Open())
            {
                Assert.Equal(1, store.PendingCount);
                Assert.Equal(1, store.SyncForAccount(feed, Owner).Pushed);
            }
            using (var store = Open())
            {
                feed.Echo = true;
                feed.Next = "three";
                Assert.Equal(1, store.SyncForAccount(feed, Owner).Pulled);
            }
            using var final = Open();
            Assert.Equal(0, final.PendingCount);
            Assert.NotNull(final.GetType("Item"));
        }
        finally { Directory.Delete(path, true); }
    }

    [Fact]
    public void EmptyPageStillRetriesAnInterruptedCursorWrite()
    {
        var path = Directory.CreateTempSubdirectory().FullName;
        var partial = Path.Combine(path, "sync.json.partial");
        var feed = new Feed();
        try
        {
            using (var store = SyncedTypedDataStore.OpenForAccount(path, Owner))
            {
                Directory.CreateDirectory(partial);
                Assert.True(store.SyncForAccount(feed, Owner).Interrupted);
                Directory.Delete(partial);
                Assert.Null(store.SyncForAccount(feed, Owner).Error);
            }
            using var reopened = SyncedTypedDataStore.OpenForAccount(path, Owner);
            Assert.Null(reopened.SyncForAccount(feed, Owner).Error);
            Assert.Equal("one", feed.Seen);
        }
        finally { Directory.Delete(path, true); }
    }
}
