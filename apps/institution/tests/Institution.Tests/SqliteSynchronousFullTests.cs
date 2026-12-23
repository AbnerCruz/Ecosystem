using Institution.Core.Storage;

namespace Institution.Tests;

/// <summary>
/// F1 durability: WAL + synchronous=FULL so a committed pre-effect checkpoint
/// (state=started before Mode.External) survives power loss before the next
/// checkpoint. SQLite documents FULL as pragma value 2.
/// </summary>
public sealed class SqliteSynchronousFullTests
{
    [Fact]
    public void Every_connection_opened_by_Db_uses_synchronous_full()
    {
        var dir = Directory.CreateTempSubdirectory("inst-sync-full-").FullName;
        try
        {
            var db = new Db(Path.Combine(dir, "institution.db"));

            // Constructor already opened once (WAL + migrations); assert a fresh Open().
            using (var c = db.Open())
            {
                Assert.Equal(2L, Convert.ToInt64(Db.Scalar(c, null, "PRAGMA synchronous;")));
            }

            // Read/Write paths must also inherit FULL (they call Open()).
            Assert.Equal(2L, db.Read(c => Convert.ToInt64(Db.Scalar(c, null, "PRAGMA synchronous;"))));
            Assert.Equal(2L, db.Write((c, tx) => Convert.ToInt64(Db.Scalar(c, tx, "PRAGMA synchronous;"))));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* best-effort cleanup */ }
        }
    }
}
