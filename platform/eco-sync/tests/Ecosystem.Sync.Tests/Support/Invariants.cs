using Microsoft.Data.Sqlite;

namespace Ecosystem.Sync.Tests;

/// <summary>Structural checks on an eco-sync database file, opened read-only: no half-applied operation may be visible after any crash or restore.</summary>
public static class Invariants
{
    public sealed record Summary(long LogRows, long Receipts, long Records, Dictionary<string, long> Heads);

    public static Summary Check(string dbPath)
    {
        using var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        c.Open();
        Assert.Equal("ok", Scalar<string>(c, "PRAGMA integrity_check"));
        Assert.Equal(0, Rows(c, "PRAGMA foreign_key_check"));
        // seq is gapless per space and equals the head recorded for the space
        Assert.Equal(0, Rows(c, "SELECT space FROM log GROUP BY space HAVING MIN(seq)<>1 OR MAX(seq)<>COUNT(*)"));
        Assert.Equal(0, Rows(c, "SELECT l.space FROM (SELECT space, MAX(seq) m FROM log GROUP BY space) l LEFT JOIN spaces s ON s.space=l.space WHERE s.head_seq IS NOT l.m"));
        Assert.Equal(0, Rows(c, "SELECT space FROM spaces WHERE head_seq <> COALESCE((SELECT MAX(seq) FROM log WHERE log.space=spaces.space),0)"));
        // every head record is the newest log entry for that record, with the same revision and body
        Assert.Equal(0, Rows(c, """
            SELECT r.id FROM records r JOIN log l ON l.space=r.space AND l.seq=r.seq
            WHERE l.type<>r.type OR l.id<>r.id OR l.revision<>r.revision OR l.deleted<>r.deleted OR l.body IS NOT r.body
            """));
        Assert.Equal(0, Rows(c, "SELECT 1 FROM records r WHERE NOT EXISTS (SELECT 1 FROM log l WHERE l.space=r.space AND l.seq=r.seq)"));
        Assert.Equal(0, Rows(c, "SELECT 1 FROM records r WHERE r.seq <> (SELECT MAX(seq) FROM log l WHERE l.space=r.space AND l.type=r.type AND l.id=r.id)"));
        // every receipt that says "accepted" points to a log row of that record with that revision; none points past the head
        Assert.Equal(0, Rows(c, """
            SELECT 1 FROM receipts p WHERE p.outcome='accepted' AND NOT EXISTS
              (SELECT 1 FROM log l WHERE l.space=p.space AND l.seq=p.seq AND l.id=p.record_id AND l.revision=p.revision)
            """));
        Assert.Equal(0, Rows(c, "SELECT 1 FROM receipts p WHERE p.seq > COALESCE((SELECT head_seq FROM spaces s WHERE s.space=p.space),0)"));
        // exactly one accepted receipt per log row (no op applied twice, no row without its receipt)
        Assert.Equal(0, Rows(c, "SELECT 1 FROM log l WHERE (SELECT COUNT(*) FROM receipts p WHERE p.space=l.space AND p.seq=l.seq AND p.outcome='accepted') <> 1"));
        var heads = new Dictionary<string, long>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT space, head_seq FROM spaces";
            using var rd = cmd.ExecuteReader();
            while (rd.Read()) heads[rd.GetString(0)] = rd.GetInt64(1);
        }
        return new(Scalar<long>(c, "SELECT COUNT(*) FROM log"), Scalar<long>(c, "SELECT COUNT(*) FROM receipts"), Scalar<long>(c, "SELECT COUNT(*) FROM records"), heads);
    }

    private static T Scalar<T>(SqliteConnection c, string sql) { using var cmd = c.CreateCommand(); cmd.CommandText = sql; return (T)Convert.ChangeType(cmd.ExecuteScalar()!, typeof(T)); }

    private static int Rows(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand(); cmd.CommandText = sql;
        using var rd = cmd.ExecuteReader();
        var n = 0; while (rd.Read()) n++;
        return n;
    }
}
