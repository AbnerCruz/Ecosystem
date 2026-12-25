using Microsoft.Data.Sqlite;

namespace Ecosystem.Sync.Server;

/// <summary>
/// P12 (#1113), LABORATORY: durable domain authorization for the OIDC resolver. Grants (subject → space, access) and
/// revocations (session, token, subject) live in their own SQLite file, apart from the sync history: the history never
/// decides who may read it. Every call reads the file (no cache), so a grant or revocation written by the operator tool in
/// another process takes effect on the next request of the running server. No HTTP surface: provisioning is an operator
/// action, the wire contract does not change.
/// </summary>
public sealed class SqliteAuthorization : ISpaceGrants, ISessionRevocations, IReadinessProbe
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS grants(
            subject TEXT NOT NULL, space TEXT NOT NULL, access TEXT NOT NULL CHECK(access IN ('r','rw')),
            granted_by TEXT NOT NULL, at TEXT NOT NULL, PRIMARY KEY(subject, space));
        CREATE TABLE IF NOT EXISTS owners(
            space TEXT NOT NULL PRIMARY KEY, owner TEXT NOT NULL, how TEXT NOT NULL CHECK(how IN ('created','assigned')),
            assigned_by TEXT NOT NULL, at TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS revocations(
            kind TEXT NOT NULL CHECK(kind IN ('session','token','subject')), value TEXT NOT NULL, at TEXT NOT NULL, PRIMARY KEY(kind, value));
        """;

    private readonly string _connectionString;

    // Provisioning is explicit. A running service must never recreate missing authority.
    public SqliteAuthorization(string databasePath) : this(databasePath, initialize: true) { }

    public static SqliteAuthorization OpenExisting(string databasePath) => new(databasePath, initialize: false);

    internal static SqliteAuthorization OpenForPreflight(string databasePath) =>
        new(new SqliteConnectionStringBuilder(NumaSyncOffline.ReadOnlyOfflineConnectionString(databasePath)));

    private SqliteAuthorization(SqliteConnectionStringBuilder settings)
    {
        _connectionString = settings.ToString();
        using var existing = Open();
        ValidateExisting(existing);
    }

    private SqliteAuthorization(string databasePath, bool initialize)
    {
        var path = Path.GetFullPath(databasePath);
        var settings = new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false,
            DefaultTimeout = SyncStore.BusySeconds
        };
        _connectionString = settings.ToString();
        if (initialize)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            settings.Mode = SqliteOpenMode.ReadWriteCreate;
            using var setup = Open(settings.ToString());
            Exec(setup, "PRAGMA journal_mode=WAL");
            Exec(setup, Schema);
        }
        else
        {
            using var existing = Open();
            ValidateExisting(existing);
        }
    }

    private static void ValidateExisting(SqliteConnection existing) =>
        Exec(existing, "SELECT subject, space, access FROM grants LIMIT 0; SELECT owner, space FROM owners LIMIT 0; SELECT kind, value FROM revocations LIMIT 0");

    internal SqliteConnection OpenReadinessConnection() => SyncStore.OpenReadinessConnection(_connectionString);

    public bool IsReady()
    {
        try
        {
            using var c = OpenReadinessConnection();
            // Include columns used by first activation, not just grant/revocation lookup.
            Exec(c, """
                SELECT subject, space, access, granted_by, at FROM grants LIMIT 0;
                SELECT owner, space, how, assigned_by, at FROM owners LIMIT 0;
                SELECT kind, value, at FROM revocations LIMIT 0;
                """);
            return true;
        }
        catch (SqliteException) { return false; }
    }

    internal SqliteConnection Open(string? connectionString = null)
    {
        var c = new SqliteConnection(connectionString ?? _connectionString);
        try
        {
            c.Open();
            Exec(c, "PRAGMA synchronous=FULL; PRAGMA busy_timeout=" + SyncStore.BusySeconds * 1000);
            return c;
        }
        catch
        {
            c.Dispose();
            throw;
        }
    }

    private static int Exec(SqliteConnection c, string sql, params (string Name, object? Value)[] p) =>
        Exec(c, null, sql, p);

    private static int Exec(SqliteConnection c, SqliteTransaction? tx, string sql, params (string Name, object? Value)[] p)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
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
        if (!Enum.IsDefined(access)) throw new ArgumentOutOfRangeException(nameof(access));
        if (!Validation.Token(space, 64)) throw new ArgumentException("espaço inválido", nameof(space));
        using var c = Open();
        using var tx = c.BeginTransaction();
        Exec(c, tx, "INSERT INTO grants(subject,space,access,granted_by,at) VALUES($s,$p,$a,$b,$n) ON CONFLICT(subject,space) DO UPDATE SET access=$a, granted_by=$b, at=$n",
            ("$s", subject), ("$p", space), ("$a", access == SpaceAccess.ReadWrite ? "rw" : "r"), ("$b", by), ("$n", Now()));
        SqliteNumaVaultBindings.InvalidateWithoutWriteAccess(tx, subject, space);
        tx.Commit();
    }

    /// <summary>
    /// Ownership is its own durable record, apart from the current grants: removing or changing grants never removes the owner,
    /// and the owner always has read-write. A space has at most one owner, and nothing here ever replaces one.
    /// Creates a new space for <paramref name="owner"/>. Refused when the space already has an owner, and also when the sync
    /// history already holds data for that space with no recognised owner: such history is never given to whoever asks first,
    /// it waits for an explicit <see cref="AssignOwner"/> by the operator. When the history cannot be read (missing or foreign
    /// database), the answer is <see cref="ProvisionResult.HistoryUnknown"/>, never "no history".
    /// </summary>
    public ProvisionResult Provision(string owner, string space, ISpaceHistory history)
    {
        RequireToken(owner, nameof(owner));
        if (!Validation.Token(space, 64)) throw new ArgumentException("espaço inválido", nameof(space));
        ArgumentNullException.ThrowIfNull(history);
        if (OwnerOf(space) is not null) return ProvisionResult.AlreadyOwned;
        switch (history.HasHistory(space))
        {
            case null: return ProvisionResult.HistoryUnknown;          // unknown is never read as "empty"
            case true: return ProvisionResult.HistoryWithoutOwner;
        }
        return InsertOwner(owner, space, "created", owner) ? ProvisionResult.Created : ProvisionResult.AlreadyOwned;
    }

    /// <summary>Explicit operator association of an owner to a space that has none (for example, preexisting history). Never replaces an owner.</summary>
    public bool AssignOwner(string owner, string space, string by)
    {
        RequireToken(owner, nameof(owner)); RequireToken(by, nameof(by));
        if (!Validation.Token(space, 64)) throw new ArgumentException("espaço inválido", nameof(space));
        return InsertOwner(owner, space, "assigned", by);
    }

    private bool InsertOwner(string owner, string space, string how, string by)
    {
        using var c = Open();
        return Exec(c, "INSERT OR IGNORE INTO owners(space,owner,how,assigned_by,at) VALUES($p,$o,$h,$b,$n)",
            ("$p", space), ("$o", owner), ("$h", how), ("$b", by), ("$n", Now())) == 1;
    }

    /// <summary>
    /// Spaces that have history but no owner, after a restore for example: they stay closed to everyone until an operator
    /// assigns them. Null when the history cannot be read (unknown, not "none").
    /// </summary>
    public IReadOnlyList<string>? Unowned(ISpaceHistory history)
    {
        var spaces = history.Spaces();
        if (spaces is null) return null;
        using var c = Open();
        var owned = new HashSet<string>(StringComparer.Ordinal);
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT space FROM owners";
            using var rd = cmd.ExecuteReader();
            while (rd.Read()) owned.Add(rd.GetString(0));
        }
        return spaces.Where(sp => !owned.Contains(sp)).ToList();
    }

    public string? OwnerOf(string space)
    {
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT owner FROM owners WHERE space=$p";
        cmd.Parameters.AddWithValue("$p", space);
        return cmd.ExecuteScalar() as string;
    }

    public bool Revoke(string subject, string space)
    {
        using var c = Open();
        using var tx = c.BeginTransaction();
        var revoked = Exec(c, tx, "DELETE FROM grants WHERE subject=$s AND space=$p", ("$s", subject), ("$p", space)) > 0;
        SqliteNumaVaultBindings.InvalidateWithoutWriteAccess(tx, subject, space);
        tx.Commit();
        return revoked;
    }

    public IReadOnlyDictionary<string, SpaceAccess> For(string subject)
    {
        var result = new Dictionary<string, SpaceAccess>(StringComparer.Ordinal);
        using var c = Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT space, access FROM grants WHERE subject=$s UNION ALL SELECT space, 'rw' FROM owners WHERE owner=$s";
        cmd.Parameters.AddWithValue("$s", subject);
        using var rd = cmd.ExecuteReader();
        while (rd.Read())
        {
            var space = rd.GetString(0);
            var access = rd.GetString(1) == "rw" ? SpaceAccess.ReadWrite : SpaceAccess.Read;
            if (access == SpaceAccess.ReadWrite || !result.ContainsKey(space)) result[space] = access;   // ownership wins over a read grant
        }
        return result;
    }

    public void RevokeSession(string sessionId) => AddRevocation("session", sessionId);
    public void RevokeToken(string tokenId) => AddRevocation("token", tokenId);
    public void RevokeSubject(string subject) => AddRevocation("subject", subject);

    private void AddRevocation(string kind, string value)
    {
        RequireToken(value, kind);
        using var c = Open();
        using var tx = c.BeginTransaction();
        Exec(c, tx, "INSERT OR IGNORE INTO revocations(kind,value,at) VALUES($k,$v,$n)", ("$k", kind), ("$v", value), ("$n", Now()));
        if (kind == "subject") SqliteNumaVaultBindings.InvalidateSubject(tx, value);
        tx.Commit();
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

public enum ProvisionResult { Created, AlreadyOwned, HistoryWithoutOwner, HistoryUnknown }

/// <summary>What the sync history holds. <c>null</c> means it could not be established, which callers must treat as unknown, not empty.</summary>
public interface ISpaceHistory
{
    bool? HasHistory(string space);
    /// <summary>Every space with any history, or null when the history cannot be read.</summary>
    IReadOnlyList<string>? Spaces();
}

/// <summary>
/// Reads the sync database read-only. A missing file, or one without the sync schema, is UNKNOWN (null): a mistyped path or a
/// restore that has not happened yet must not look like an empty history.
/// </summary>
public sealed class SyncDatabaseHistory(string syncDatabasePath) : ISpaceHistory
{
    private SqliteConnection? OpenKnown()
    {
        if (!File.Exists(syncDatabasePath)) return null;
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = syncDatabasePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = SyncStore.BusySeconds }.ToString());
        try
        {
            c.Open();
            if (HasKnownSchema(c)) return c;
        }
        catch (SqliteException) { }
        c.Dispose();
        return null;
    }

    internal static bool HasKnownSchema(SqliteConnection connection)
    {
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM sqlite_master WHERE type='table' AND name IN ('meta','spaces','records','log','receipts')";
        if (Convert.ToInt64(command.ExecuteScalar()) != 5) return false;
        command.CommandText = "SELECT v FROM meta WHERE k='schema'";
        return command.ExecuteScalar() is string value && int.TryParse(value, out var version) &&
               version is >= 1 and <= SyncStore.SchemaVersion;
    }

    public bool? HasHistory(string space)
    {
        using var c = OpenKnown();
        return c is null ? null : ReadHistory(c, space);
    }

    // On a stopped instance, an ordinary read-only WAL connection can create empty sidecars.
    // Reuse the offline preflight reader and reject any pending SQLite journal before opening.
    internal static void CheckOffline(string path)
    {
        using var history = new SqliteConnection(NumaSyncOffline.ReadOnlyOfflineConnectionString(path));
        history.Open();
        if (!HasKnownSchema(history) || ReadHistory(history, "configuration-check") is null)
            throw new InvalidOperationException("Missing or unsupported history schema.");
    }

    private static bool? ReadHistory(SqliteConnection c, string space)
    {
        try
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT 1 FROM log WHERE space=$p UNION ALL SELECT 1 FROM records WHERE space=$p UNION ALL SELECT 1 FROM receipts WHERE space=$p UNION ALL SELECT 1 FROM spaces WHERE space=$p AND head_seq > 0 LIMIT 1";
            cmd.Parameters.AddWithValue("$p", space);
            return cmd.ExecuteScalar() is not null;
        }
        catch (SqliteException) { return null; } // unreadable or incompatible columns are UNKNOWN, not empty
    }

    public IReadOnlyList<string>? Spaces()
    {
        using var c = OpenKnown();
        if (c is null) return null;
        try
        {
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT space FROM log UNION SELECT space FROM records UNION SELECT space FROM receipts UNION SELECT space FROM spaces WHERE head_seq > 0 ORDER BY 1";
            using var rd = cmd.ExecuteReader();
            var list = new List<string>();
            while (rd.Read())
            {
                if (rd.IsDBNull(0)) return null;
                list.Add(rd.GetString(0));
            }
            return list;
        }
        catch (SqliteException) { return null; }
    }
}
