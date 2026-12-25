using Microsoft.Data.Sqlite;

namespace Ecosystem.Sync.Server;

/// <summary>
/// The canonical history, one SQLite file in WAL mode with synchronous=FULL. Each push is one IMMEDIATE transaction that
/// checks the idempotency receipt, the expected revision and the key, then writes the head, the ordered log row (seq is
/// per space and allocated inside the same transaction) and the receipt together: a crash leaves all of it or none.
/// Writes are serialised by one writer connection; reads use their own connections (WAL readers never block the writer).
/// </summary>
public sealed class SyncStore : IDisposable, IReadinessProbe
{
    private const string Schema = """
        CREATE TABLE IF NOT EXISTS meta(k TEXT PRIMARY KEY, v TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS spaces(space TEXT PRIMARY KEY, head_seq INTEGER NOT NULL);
        CREATE TABLE IF NOT EXISTS records(
            space TEXT NOT NULL, type TEXT NOT NULL, id TEXT NOT NULL,
            revision TEXT NOT NULL, key TEXT, key_fold TEXT, body TEXT, body_hash TEXT, author TEXT,
            deleted INTEGER NOT NULL CHECK(deleted IN (0,1)), seq INTEGER NOT NULL,
            PRIMARY KEY(space, type, id), CHECK(deleted = (body IS NULL)));
        CREATE UNIQUE INDEX IF NOT EXISTS records_live_key ON records(space, type, key_fold) WHERE deleted = 0 AND key_fold IS NOT NULL;
        CREATE TABLE IF NOT EXISTS log(
            space TEXT NOT NULL, seq INTEGER NOT NULL, type TEXT NOT NULL, id TEXT NOT NULL,
            revision TEXT NOT NULL, key TEXT, body TEXT, deleted INTEGER NOT NULL, author TEXT,
            PRIMARY KEY(space, seq));
        CREATE TABLE IF NOT EXISTS receipts(
            space TEXT NOT NULL, replica TEXT NOT NULL, op TEXT NOT NULL, fingerprint TEXT NOT NULL,
            outcome TEXT NOT NULL, record_id TEXT NOT NULL, revision TEXT, seq INTEGER NOT NULL,
            canonical TEXT, reason TEXT, message TEXT, author TEXT,
            PRIMARY KEY(space, replica, op));
        """;

    /// <summary>How long a request waits for a lock held by someone else (another process) before giving up; the same value for the busy handler and the command timeout.</summary>
    public const int BusySeconds = 5;
    public const int SchemaVersion = 1;

    private readonly string _connectionString;
    private readonly SqliteConnection _writer;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly long _maxBody;

    public SyncStore(string databasePath, long maxBodyBytes) : this(databasePath, maxBodyBytes, false) { }

    internal SyncStore(string databasePath, long maxBodyBytes, bool requireExisting)
    {
        if (requireExisting && !File.Exists(databasePath))
            throw new InvalidOperationException("Missing history. Provision a new instance or recover offline.");
        _maxBody = maxBodyBytes;
        var dir = Path.GetDirectoryName(Path.GetFullPath(databasePath));
        if (dir is not null) Directory.CreateDirectory(dir);
        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = requireExisting ? SqliteOpenMode.ReadWrite : SqliteOpenMode.ReadWriteCreate, Pooling = false, DefaultTimeout = BusySeconds }.ToString();
        _writer = Open();
        try
        {
            using (var cmd = _writer.CreateCommand())
            {
                if (requireExisting)
                {
                    cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('meta','spaces','log','records','receipts')";
                    if ((long)cmd.ExecuteScalar()! != 5) throw new InvalidOperationException("Incomplete history.");
                }
                cmd.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='meta'";
                if (cmd.ExecuteScalar() is not null)
                {
                    cmd.CommandText = "SELECT v FROM meta WHERE k='schema'";
                    var version = cmd.ExecuteScalar();
                    if (requireExisting && version is null) throw new InvalidOperationException("Missing history schema.");
                    if (version is not null && (version is not string value || !int.TryParse(value, out var number) ||
                        number < 1 || number > SchemaVersion))
                        throw new InvalidOperationException("Formato do histórico SQLite não suportado.");
                }
            }
            Exec(_writer, "PRAGMA journal_mode=WAL");
            Exec(_writer, Schema);
            foreach (var table in new[] { "records", "log", "receipts" }) EnsureAuthorColumn(table); // databases created before authorship keep their rows, with author NULL
            Exec(_writer, "INSERT OR IGNORE INTO meta(k,v) VALUES('schema','1')");
        }
        catch
        {
            _writer.Dispose();
            throw;
        }
    }

    private void EnsureAuthorColumn(string table)
    {
        using (var cmd = _writer.CreateCommand())
        {
            cmd.CommandText = $"SELECT 1 FROM pragma_table_info('{table}') WHERE name='author'";
            if (cmd.ExecuteScalar() is not null) return;
        }
        Exec(_writer, $"ALTER TABLE {table} ADD COLUMN author TEXT");
    }

    private SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        Exec(c, "PRAGMA synchronous=FULL; PRAGMA busy_timeout=" + BusySeconds * 1000);
        return c;
    }

    private static void Exec(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public void Dispose()
    {
        _writeLock.Wait();
        try { _writer.Dispose(); }
        finally { _writeLock.Release(); }
        SqliteConnection.ClearAllPools();
    }

    // A new read-only connection checks the selected file, not the existing writer's handle.
    // Missing history is not a reason to create a fresh database or run a migration.
    internal static SqliteConnection OpenReadinessConnection(string connectionString)
    {
        var settings = new SqliteConnectionStringBuilder(connectionString)
        {
            Mode = SqliteOpenMode.ReadOnly, Pooling = false, DefaultTimeout = 1
        };
        var c = new SqliteConnection(settings.ToString());
        try { c.Open(); return c; }
        catch { c.Dispose(); throw; }
    }

    public bool IsReady()
    {
        try
        {
            if (_writer.State != System.Data.ConnectionState.Open) return false;
            using var c = OpenReadinessConnection(_connectionString);
            using var tx = c.BeginTransaction(deferred: true);
            using var cmd = c.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('meta','spaces','records','log','receipts')";
            if (Convert.ToInt64(cmd.ExecuteScalar()) != 5) return false;
            cmd.CommandText = "SELECT v FROM meta WHERE k='schema'";
            if (cmd.ExecuteScalar() is not string value || !int.TryParse(value, out var version) || version != SchemaVersion)
                return false;
            cmd.CommandText = """
                SELECT space, head_seq FROM spaces LIMIT 0;
                SELECT space, type, id, revision, key, key_fold, body, body_hash, author, deleted, seq FROM records LIMIT 0;
                SELECT space, seq, type, id, revision, key, body, deleted, author FROM log LIMIT 0;
                SELECT space, replica, op, fingerprint, outcome, record_id, revision, seq, canonical, reason, message, author FROM receipts LIMIT 0;
                """;
            cmd.ExecuteNonQuery();
            return true;
        }
        catch (SqliteException) { return false; }
        catch (ObjectDisposedException) { return false; }
    }

    private static string ScopedReplica(string author, string replica) => author + "/" + replica; // replica ids have no '/', so the split is unambiguous

    private sealed record Head(string Revision, string? Key, string? BodyHash, string? Body, bool Deleted, long Seq);

    /// <param name="author">The authenticated principal id: the only source of authorship. Nothing the client sends can set or change it.</param>
    public PushResponse Push(string space, PushRequest r, string author)
    {
        _writeLock.Wait();
        try
        {
            using var tx = _writer.BeginTransaction(deferred: false); // BEGIN IMMEDIATE: one writer, no lost updates
            var response = PushInTransaction(space, r, author);
            tx.Commit();
            return response;
        }
        finally { _writeLock.Release(); }
    }

    // Recheck after both queues (this process and SQLite), before even looking up a receipt.
    // The callback consults local authority only. A denial leaves the transaction uncommitted.
    internal async Task<PushResponse?> PushAuthorizedAsync(string space, PushRequest request, string author,
        Func<Task<bool>> stillAuthorized, CancellationToken ct)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            using var tx = _writer.BeginTransaction(deferred: false);
            if (!await stillAuthorized()) return null;
            ct.ThrowIfCancellationRequested();
            var response = PushInTransaction(space, request, author);
            tx.Commit();
            return response;
        }
        finally { _writeLock.Release(); }
    }

    private PushResponse PushInTransaction(string space, PushRequest r, string author)
    {
        var fingerprint = r.Fingerprint();
        // idempotency receipts are scoped to the authenticated principal: another principal cannot read, replay or poison them by reusing a replicaId/opId.
        // Receipts written before authorship existed (author NULL, plain replica key) are still honoured so retries across an upgrade stay idempotent.
        foreach (var (replicaKey, legacy) in new[] { (ScopedReplica(author, r.ReplicaId!), false), (r.ReplicaId!, true) })
        {
            using var cmd = _writer.CreateCommand();
            cmd.CommandText = "SELECT fingerprint,outcome,revision,seq,canonical,reason,message,author FROM receipts WHERE space=$s AND replica=$r AND op=$o" + (legacy ? " AND author IS NULL" : "");
            cmd.Parameters.AddWithValue("$s", space); cmd.Parameters.AddWithValue("$r", replicaKey); cmd.Parameters.AddWithValue("$o", r.OpId);
            using var rd = cmd.ExecuteReader();
            if (!rd.Read()) continue;
            if (rd.GetString(0) != fingerprint)
                return Rejected(RejectReason.KeyMismatch, "mesma chave de idempotência, conteúdo diferente");
            var outcome = rd.GetString(1);
            var receiptAuthor = rd.IsDBNull(7) ? null : rd.GetString(7);
            var receipt = new Receipt(r.OpId!, r.RecordId!, rd.IsDBNull(2) ? "" : rd.GetString(2), rd.GetInt64(3), outcome == PushOutcome.Accepted ? receiptAuthor : null);
            return outcome switch
            {
                PushOutcome.Accepted => new PushResponse { Outcome = PushOutcome.Duplicate, Receipt = receipt },
                PushOutcome.Conflict => new PushResponse { Outcome = PushOutcome.Conflict, Receipt = receipt, CanonicalRevision = rd.GetString(4) },
                _ => Rejected(rd.GetString(5), rd.GetString(6)),
            };
        }

        // payload that does not match what it claims: refused, not remembered (the client may fix and retry with the same key only if identical)
        if (r.Kind == PushKind.Put && Wire.Sha256Hex(r.Body!) != r.BodyHash) return Rejected(RejectReason.Invalid, "bodyHash não confere com o body");

        var head = LoadHead(space, r.RecordType!, r.RecordId!);
        if (head is { Deleted: true }) return Remember(space, r, author, fingerprint, Rejected(RejectReason.Tombstoned, "registro excluído"), head.Seq);
        if (head is null && (r.Kind != PushKind.Put || r.ExpectedRevision is not null))
            return Rejected(RejectReason.Invalid, "registro desconhecido");
        var current = HeadSeq(space);
        if (head is not null && r.ExpectedRevision != head.Revision)
            return Remember(space, r, author, fingerprint, new PushResponse
            {
                Outcome = PushOutcome.Conflict,
                Receipt = new Receipt(r.OpId!, r.RecordId!, head.Revision, current),
                CanonicalRevision = head.Revision,
            }, current);

        string? body, bodyHash;
        if (r.Kind == PushKind.Rekey)
        {
            if (head!.BodyHash != r.BodyHash) return Rejected(RejectReason.Invalid, "bodyHash não confere com o registro");
            (body, bodyHash) = (head.Body, head.BodyHash);
        }
        else if (r.Kind == PushKind.Put) (body, bodyHash) = (r.Body, r.BodyHash);
        else (body, bodyHash) = (null, null);

        var key = r.Kind == PushKind.Delete ? head!.Key : r.Key;
        if (r.Kind != PushKind.Delete && key is not null && KeyTaken(space, r.RecordType!, r.RecordId!, key.ToLowerInvariant()))
            return Remember(space, r, author, fingerprint, Rejected(RejectReason.KeyCollision, "chave em uso"), current);

        var seq = current + 1;
        Upsert(space, r, author, key, r.Kind == PushKind.Delete ? null : key?.ToLowerInvariant(), body, bodyHash, r.Kind == PushKind.Delete, seq);
        var accepted = new PushResponse { Outcome = PushOutcome.Accepted, Receipt = new Receipt(r.OpId!, r.RecordId!, r.Revision!, seq, author) };
        return Remember(space, r, author, fingerprint, accepted, seq);
    }

    private static PushResponse Rejected(string reason, string message) =>
        new() { Outcome = PushOutcome.Rejected, Reason = reason, Message = message };

    private PushResponse Remember(string space, PushRequest r, string author, string fingerprint, PushResponse response, long seq)
    {
        using var cmd = _writer.CreateCommand();
        cmd.CommandText = "INSERT INTO receipts(space,replica,op,fingerprint,outcome,record_id,revision,seq,canonical,reason,message,author) VALUES($s,$r,$o,$f,$out,$id,$rev,$seq,$can,$rea,$msg,$au)";
        cmd.Parameters.AddWithValue("$s", space); cmd.Parameters.AddWithValue("$r", ScopedReplica(author, r.ReplicaId!)); cmd.Parameters.AddWithValue("$o", r.OpId);
        cmd.Parameters.AddWithValue("$au", author);
        cmd.Parameters.AddWithValue("$f", fingerprint); cmd.Parameters.AddWithValue("$out", response.Outcome); cmd.Parameters.AddWithValue("$id", r.RecordId);
        cmd.Parameters.AddWithValue("$rev", (object?)response.Receipt?.Revision ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$seq", seq);
        cmd.Parameters.AddWithValue("$can", (object?)response.CanonicalRevision ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$rea", (object?)response.Reason ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$msg", (object?)response.Message ?? DBNull.Value);
        cmd.ExecuteNonQuery();
        return response;
    }

    private Head? LoadHead(string space, string type, string id)
    {
        using var cmd = _writer.CreateCommand();
        cmd.CommandText = "SELECT revision,key,body_hash,body,deleted,seq FROM records WHERE space=$s AND type=$t AND id=$i";
        cmd.Parameters.AddWithValue("$s", space); cmd.Parameters.AddWithValue("$t", type); cmd.Parameters.AddWithValue("$i", id);
        using var rd = cmd.ExecuteReader();
        return rd.Read()
            ? new Head(rd.GetString(0), rd.IsDBNull(1) ? null : rd.GetString(1), rd.IsDBNull(2) ? null : rd.GetString(2), rd.IsDBNull(3) ? null : rd.GetString(3), rd.GetInt64(4) == 1, rd.GetInt64(5))
            : null;
    }

    private long HeadSeq(string space)
    {
        using var cmd = _writer.CreateCommand();
        cmd.CommandText = "SELECT head_seq FROM spaces WHERE space=$s";
        cmd.Parameters.AddWithValue("$s", space);
        return cmd.ExecuteScalar() is long l ? l : 0;
    }

    private bool KeyTaken(string space, string type, string selfId, string fold)
    {
        using var cmd = _writer.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM records WHERE space=$s AND type=$t AND deleted=0 AND key_fold=$k AND id<>$i LIMIT 1";
        cmd.Parameters.AddWithValue("$s", space); cmd.Parameters.AddWithValue("$t", type); cmd.Parameters.AddWithValue("$k", fold); cmd.Parameters.AddWithValue("$i", selfId);
        return cmd.ExecuteScalar() is not null;
    }

    private void Upsert(string space, PushRequest r, string author, string? key, string? fold, string? body, string? bodyHash, bool deleted, long seq)
    {
        using (var cmd = _writer.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO spaces(space,head_seq) VALUES($s,$q) ON CONFLICT(space) DO UPDATE SET head_seq=$q";
            cmd.Parameters.AddWithValue("$s", space); cmd.Parameters.AddWithValue("$q", seq);
            cmd.ExecuteNonQuery();
        }
        using (var cmd = _writer.CreateCommand())
        {
            cmd.CommandText = """
                INSERT INTO records(space,type,id,revision,key,key_fold,body,body_hash,deleted,seq,author) VALUES($s,$t,$i,$rev,$k,$kf,$b,$bh,$d,$q,$au)
                ON CONFLICT(space,type,id) DO UPDATE SET revision=$rev,key=$k,key_fold=$kf,body=$b,body_hash=$bh,deleted=$d,seq=$q,author=$au
                """;
            Bind(cmd, space, r, author, key, fold, body, bodyHash, deleted, seq);
            cmd.ExecuteNonQuery();
        }
        using (var cmd = _writer.CreateCommand())
        {
            cmd.CommandText = "INSERT INTO log(space,seq,type,id,revision,key,body,deleted,author) VALUES($s,$q,$t,$i,$rev,$k,$b,$d,$au)";
            Bind(cmd, space, r, author, key, fold, body, bodyHash, deleted, seq);
            cmd.ExecuteNonQuery();
        }
    }

    private static void Bind(SqliteCommand cmd, string space, PushRequest r, string author, string? key, string? fold, string? body, string? bodyHash, bool deleted, long seq)
    {
        cmd.Parameters.AddWithValue("$s", space); cmd.Parameters.AddWithValue("$t", r.RecordType); cmd.Parameters.AddWithValue("$i", r.RecordId);
        cmd.Parameters.AddWithValue("$au", author);
        cmd.Parameters.AddWithValue("$rev", r.Revision); cmd.Parameters.AddWithValue("$q", seq); cmd.Parameters.AddWithValue("$d", deleted ? 1 : 0);
        cmd.Parameters.AddWithValue("$k", (object?)key ?? DBNull.Value);
        if (cmd.CommandText.Contains("$kf")) cmd.Parameters.AddWithValue("$kf", (object?)fold ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$b", (object?)body ?? DBNull.Value);
        if (cmd.CommandText.Contains("$bh")) cmd.Parameters.AddWithValue("$bh", (object?)bodyHash ?? DBNull.Value);
    }

    /// <summary>One page of the ordered stream after <paramref name="after"/>, optionally for one record type.</summary>
    /// <summary>Null when <paramref name="after"/> is beyond the space head: such a cursor was not issued by this history (tampering, or a restore from an older backup) and honouring it would silently skip future operations.</summary>
    public PullResponse? Pull(string space, long after, int limit, string? type)
    {
        using var c = Open();
        using var tx = c.BeginTransaction(deferred: true); // one snapshot for the page and the head it reports
        long head;
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT head_seq FROM spaces WHERE space=$s";
            cmd.Parameters.AddWithValue("$s", space);
            head = cmd.ExecuteScalar() is long l ? l : 0;
        }
        if (after > head) return null;
        var deltas = new List<Delta>();
        using (var cmd = c.CreateCommand())
        {
            cmd.CommandText = "SELECT seq,type,id,revision,key,deleted,body,author FROM log WHERE space=$s AND seq>$a AND ($t IS NULL OR type=$t) ORDER BY seq LIMIT $n";
            cmd.Parameters.AddWithValue("$s", space); cmd.Parameters.AddWithValue("$a", after);
            cmd.Parameters.AddWithValue("$t", (object?)type ?? DBNull.Value); cmd.Parameters.AddWithValue("$n", limit + 1);
            using var rd = cmd.ExecuteReader();
            while (rd.Read())
                deltas.Add(new Delta(rd.GetInt64(0), rd.GetString(1), rd.GetString(2), rd.GetString(3), rd.IsDBNull(4) ? null : rd.GetString(4), rd.GetInt64(5) == 1, rd.IsDBNull(6) ? null : rd.GetString(6), rd.IsDBNull(7) ? null : rd.GetString(7)));
        }
        var more = deltas.Count > limit;
        if (more) deltas.RemoveAt(deltas.Count - 1);
        // when nothing more matches, the cursor jumps to the head the page was read at, so other types' rows are not rescanned
        var next = more ? deltas[^1].Seq : Math.Max(head, after);
        return new PullResponse(deltas, Cursor.Encode(next), more);
    }
}

/// <summary>Cursors are opaque to clients; here they carry a version and the last seq.</summary>
public static class Cursor
{
    public static string Encode(long seq) => "c1." + seq;

    public static bool TryDecode(string? cursor, out long seq)
    {
        seq = 0;
        if (cursor is null) return true;
        // digits only, canonical form (no sign, blanks, leading zeros or non-ASCII digits): one spelling per cursor
        var digits = cursor.AsSpan(cursor.StartsWith("c1.", StringComparison.Ordinal) ? 3 : cursor.Length);
        return digits.Length is > 0 and <= 18 && (digits.Length == 1 || digits[0] != '0') && digits.ToString().All(char.IsAsciiDigit)
            && long.TryParse(digits, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out seq);
    }
}
