using Microsoft.Data.Sqlite;

namespace Ecosystem.Sync.Server;

/// <summary>
/// P12 (#1113), CANDIDATE: durable domain authorization for the OIDC resolver. Grants (subject → space, access) and
/// revocations (session, token, subject) live in their own SQLite file, apart from the sync history: the history never
/// decides who may read it. Every call reads the file (no cache), so a grant or revocation written by the operator tool in
/// another process takes effect on the next request of the running server. No HTTP surface: provisioning is an operator
/// action, the wire contract does not change.
/// </summary>
public sealed class SqliteAuthorization : ISpaceGrants, ISessionRevocations
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS grants(
            subject TEXT NOT NULL, space TEXT NOT NULL, access TEXT NOT NULL CHECK(access IN ('r','rw')),
            granted_by TEXT NOT NULL, at TEXT NOT NULL, PRIMARY KEY(subject, space));
        CREATE TABLE IF NOT EXISTS revocations(
            kind TEXT NOT NULL CHECK(kind IN ('session','token','subject')), value TEXT NOT NULL, at TEXT NOT NULL, PRIMARY KEY(kind, value));
        """;

    private readonly string _connectionString;

    public SqliteAuthorization(string databasePath)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        if (dir is not null) Directory.CreateDirectory(dir);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false, DefaultTimeout = SyncStore.BusySeconds }.ToString();
        using var c = Open();
        Exec(c, "PRAGMA journal_mode=WAL");
        Exec(c, Schema);
    }

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        Exec(c, "PRAGMA synchronous=FULL; PRAGMA busy_timeout=" + SyncStore.BusySeconds * 1000);
        return c;
    }

    private static int Exec(SqliteConnection c, string sql, params (string Name, object? Value)[] p)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (n, v) in p) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
        return cmd.ExecuteNonQuery();
    }

    private static string Now() => DateTimeOffset.UtcNow.ToString("O");

    private static void RequireToken(string value, string what)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 256) throw new ArgumentException($"{what} inválido", what);
    }

    /// <summary>Gives (or changes) a subject's access to a space. <paramref name="by"/> is who did it, for the audit.</summary>
    public void Grant(string subject, string space, SpaceAccess access, string by)
    {
        RequireToken(subject, nameof(subject)); RequireToken(by, nameof(by));
        if (!Validation.Token(space, 64)) throw new ArgumentException("espaço inválido", nameof(space));
        using var c = Open();
        Exec(c, "INSERT INTO grants(subject,space,access,granted_by,at) VALUES($s,$p,$a,$b,$n) ON CONFLICT(subject,space) DO UPDATE SET access=$a, granted_by=$b, at=$n",
            ("$s", subject), ("$p", space), ("$a", access == SpaceAccess.ReadWrite ? "rw" : "r"), ("$b", by), ("$n", Now()));
    }

    /// <summary>
    /// Creates a space for its first owner: grants read-write only if nobody holds any grant on that space yet. Answers false
    /// when the space already has someone, so a second account can never take over an existing space by provisioning it.
    /// </summary>
    public bool Provision(string owner, string space)
    {
        RequireToken(owner, nameof(owner));
        if (!Validation.Token(space, 64)) throw new ArgumentException("espaço inválido", nameof(space));
        using var c = Open();
        using var tx = c.BeginTransaction(deferred: false);
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT 1 FROM grants WHERE space=$p LIMIT 1";
            cmd.Parameters.AddWithValue("$p", space);
            if (cmd.ExecuteScalar() is not null) return false;
        }
        using (var cmd = c.CreateCommand())
        {
            cmd.Transaction = tx;
            cmd.CommandText = "INSERT INTO grants(subject,space,access,granted_by,at) VALUES($s,$p,'rw',$s,$n)";
            cmd.Parameters.AddWithValue("$s", owner); cmd.Parameters.AddWithValue("$p", space); cmd.Parameters.AddWithValue("$n", Now());
            cmd.ExecuteNonQuery();
        }
        tx.Commit();
        return true;
    }

    public bool Revoke(string subject, string space)
    {
        using var c = Open();
        return Exec(c, "DELETE FROM grants WHERE subject=$s AND space=$p", ("$s", subject), ("$p", space)) > 0;
    }

    public IReadOnlyDictionary<string, SpaceAccess> For(string subject)
    {
        var result = new Dictionary<string, SpaceAccess>(StringComparer.Ordinal);
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT space, access FROM grants WHERE subject=$s";
        cmd.Parameters.AddWithValue("$s", subject);
        using var rd = cmd.ExecuteReader();
        while (rd.Read()) result[rd.GetString(0)] = rd.GetString(1) == "rw" ? SpaceAccess.ReadWrite : SpaceAccess.Read;
        return result;
    }

    public void RevokeSession(string sessionId) => AddRevocation("session", sessionId);
    public void RevokeToken(string tokenId) => AddRevocation("token", tokenId);
    public void RevokeSubject(string subject) => AddRevocation("subject", subject);

    private void AddRevocation(string kind, string value)
    {
        RequireToken(value, kind);
        using var c = Open();
        Exec(c, "INSERT OR IGNORE INTO revocations(kind,value,at) VALUES($k,$v,$n)", ("$k", kind), ("$v", value), ("$n", Now()));
    }

    public bool IsRevoked(string subject, string? sessionId, string? tokenId)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM revocations WHERE (kind='subject' AND value=$s) OR (kind='session' AND value=$i) OR (kind='token' AND value=$t) LIMIT 1";
        cmd.Parameters.AddWithValue("$s", subject);
        cmd.Parameters.AddWithValue("$i", (object?)sessionId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$t", (object?)tokenId ?? DBNull.Value);
        return cmd.ExecuteScalar() is not null;
    }
}
