using Microsoft.Data.Sqlite;

namespace Institution.Core.Storage;

/// <summary>
/// SQLite state store (ADR-0052). One process, WAL, busy timeout,
/// and a single writer gate: every mutation runs in one IMMEDIATE transaction that
/// also writes its events (outbox) — never two independent writes.
/// </summary>
public sealed class Db
{
    private readonly string _cs;
    private readonly SemaphoreSlim _writer = new(1, 1);
    public string Path { get; }

    public Db(string path) : this(path, schemaTarget: null, beforeApplyingStep: null) { }

    /// <summary>
    /// Test-only open that stops at <paramref name="schemaTarget"/> and/or injects a failure
    /// after a step's DDL (inside the open transaction, before Commit). Per-instance so parallel
    /// tests cannot race the build ceiling.
    /// </summary>
    internal Db(string path, int? schemaTarget, Action<int>? beforeApplyingStep)
    {
        Path = path;
        _cs = new SqliteConnectionStringBuilder { DataSource = path, Pooling = true, DefaultTimeout = 30 }.ToString();
        using var c = Open();
        Exec(c, null, "PRAGMA journal_mode=WAL;");
        Migrations.Apply(c, path, schemaTarget ?? Migrations.Current, beforeApplyingStep);
    }

    public SqliteConnection Open()
    {
        var c = new SqliteConnection(_cs);
        c.Open();
        Exec(c, null, "PRAGMA busy_timeout=10000; PRAGMA foreign_keys=ON; PRAGMA synchronous=FULL;");
        return c;
    }

    public T Read<T>(Func<SqliteConnection, T> f) { using var c = Open(); return f(c); }

    public T Write<T>(Func<SqliteConnection, SqliteTransaction, T> f)
    {
        _writer.Wait();
        try
        {
            using var c = Open();
            using var tx = c.BeginTransaction(deferred: false);
            var r = f(c, tx);
            tx.Commit();
            return r;
        }
        finally { _writer.Release(); }
    }

    public static int Exec(SqliteConnection c, SqliteTransaction? tx, string sql, params (string, object?)[] p)
    {
        using var cmd = Cmd(c, tx, sql, p);
        return cmd.ExecuteNonQuery();
    }

    public static object? Scalar(SqliteConnection c, SqliteTransaction? tx, string sql, params (string, object?)[] p)
    {
        using var cmd = Cmd(c, tx, sql, p);
        var v = cmd.ExecuteScalar();
        return v is DBNull ? null : v;
    }

    public static List<Dictionary<string, object?>> Rows(SqliteConnection c, SqliteTransaction? tx, string sql, params (string, object?)[] p)
    {
        using var cmd = Cmd(c, tx, sql, p);
        using var r = cmd.ExecuteReader();
        var list = new List<Dictionary<string, object?>>();
        while (r.Read())
        {
            var d = new Dictionary<string, object?>(StringComparer.Ordinal);
            for (int i = 0; i < r.FieldCount; i++) d[r.GetName(i)] = r.IsDBNull(i) ? null : r.GetValue(i);
            list.Add(d);
        }
        return list;
    }

    public static Dictionary<string, object?>? Row(SqliteConnection c, SqliteTransaction? tx, string sql, params (string, object?)[] p)
        => Rows(c, tx, sql, p).FirstOrDefault();

    private static SqliteCommand Cmd(SqliteConnection c, SqliteTransaction? tx, string sql, (string, object?)[] p)
    {
        var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        cmd.Transaction = tx;
        foreach (var (k, v) in p) cmd.Parameters.AddWithValue(k, v ?? DBNull.Value);
        return cmd;
    }

    /// <summary>Consistent online snapshot (VACUUM INTO) used by backups.</summary>
    public void SnapshotTo(string file)
    {
        if (File.Exists(file)) File.Delete(file);
        using var c = Open();
        Exec(c, null, "VACUUM INTO $f", ("$f", file));
    }
}

public static class Migrations
{
    /// <summary>Highest schema this build can open or produce. Fresh installs land here; existing DBs upgrade step by step.</summary>
    public const int Current = 3;

    public static string PreMigrationBackupDir(string dbPath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dbPath))!, "backups", "pre-migration");

    public static string PreMigrationBackupPath(string dbPath, int fromVersion, int toVersion) =>
        Path.Combine(PreMigrationBackupDir(dbPath), $"institution-pre-v{fromVersion}-to-v{toVersion}.db");

    public static void Apply(SqliteConnection c, string dbPath) => Apply(c, dbPath, Current, null);

    public static void Apply(SqliteConnection c, string dbPath, int target, Action<int>? beforeApplyingStep)
    {
        Db.Exec(c, null, "CREATE TABLE IF NOT EXISTS schema_version(version INTEGER NOT NULL)");
        var v = Convert.ToInt32(Db.Scalar(c, null, "SELECT COALESCE(MAX(version),0) FROM schema_version"));
        if (v > target)
            throw new InvalidOperationException($"Database schema {v} is newer than this build ({target}). Roll forward or restore a backup made before the upgrade with its matching build. No automatic downgrade.");
        if (v == target) return;

        // Existing user data (schema >= 1): consistent online snapshot before any pending step.
        // Fresh install (v == 0) has nothing to preserve — no pre-migration backup.
        var backupPath = v >= 1 ? SaveSnapshot(c, dbPath, v, target) : null;

        while (v < target)
        {
            var next = v + 1;
            using var tx = c.BeginTransaction();
            try
            {
                ApplyStep(c, tx, next, backupPath);
                // Test hook after partial DDL is visible in the open transaction, before Commit —
                // so a throw here exercises tx.Rollback() undoing that DDL.
                beforeApplyingStep?.Invoke(next);
                Db.Exec(c, tx, "INSERT INTO schema_version(version) VALUES ($v)", ("$v", next));
                tx.Commit();
            }
            catch
            {
                try { tx.Rollback(); } catch { /* connection may already be broken */ }
                throw;
            }
            v = next;
        }
    }

    private static string SaveSnapshot(SqliteConnection source, string dbPath, int from, int to)
    {
        Directory.CreateDirectory(PreMigrationBackupDir(dbPath));
        var path = PreMigrationBackupPath(dbPath, from, to);
        // A retry may follow a failed step and new writes by the previous build.
        // Preserve the first recovery point and snapshot the current input too.
        if (File.Exists(path)) path = Path.ChangeExtension(path, $"retry-{Guid.NewGuid():N}.db");
        var staged = path + $".{Guid.NewGuid():N}.tmp";
        try
        {
            Db.Exec(source, null, "VACUUM INTO $f", ("$f", staged));
            using (var file = File.Open(staged, FileMode.Open, FileAccess.Write, FileShare.None))
                file.Flush(flushToDisk: true);
            using (var copy = new SqliteConnection(new SqliteConnectionStringBuilder {
                DataSource = staged, Mode = SqliteOpenMode.ReadOnly, Pooling = false
            }.ToString()))
            {
                copy.Open();
                if (Db.Scalar(copy, null, "PRAGMA quick_check") as string != "ok" ||
                    Db.Scalar(copy, null, "SELECT MAX(version) FROM schema_version") as long? != from)
                    throw new InvalidDataException($"Cannot verify pre-migration backup for schema {from}.");
            }
            File.Move(staged, path, overwrite: false);
            return path;
        }
        finally
        {
            if (File.Exists(staged)) File.Delete(staged);
        }
    }

    static void ApplyStep(SqliteConnection c, SqliteTransaction tx, int version, string? backupPath)
    {
        switch (version)
        {
            case 1:
                Db.Exec(c, tx, V1);
                break;
            case 2:
                // Synthetic V2 (MAI-R40): bookkeeping for upgrades; proves 1→2 without rewriting V1 tables.
                Db.Exec(c, tx, """
CREATE TABLE schema_upgrade_log(
  id INTEGER PRIMARY KEY AUTOINCREMENT,
  from_version INTEGER NOT NULL,
  to_version INTEGER NOT NULL,
  backup_path TEXT,
  applied_at TEXT NOT NULL
);
""");
                Db.Exec(c, tx,
                    "INSERT INTO schema_upgrade_log(from_version,to_version,backup_path,applied_at) VALUES(1,2,$b,$t)",
                    ("$b", backupPath), ("$t", DateTimeOffset.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'")));
                break;
            case 3:
                // Existing descriptions are baselines, not evidence of who last edited them.
                Db.Exec(c, tx, """
                    CREATE TABLE mission_guidance(
                        mission_id TEXT NOT NULL REFERENCES missions(id), revision INTEGER NOT NULL,
                        content TEXT NOT NULL, author_id TEXT, changed_at TEXT,
                        PRIMARY KEY(mission_id,revision));
                    INSERT INTO mission_guidance(mission_id,revision,content,author_id,changed_at)
                        SELECT id,1,description,CASE WHEN version=1 THEN created_by END,
                            CASE WHEN version=1 THEN created_at END FROM missions WHERE description!='';
                    INSERT INTO schema_upgrade_log(from_version,to_version,backup_path,applied_at)
                        VALUES(2,3,$b,$t);
                    """,("$b",backupPath),("$t",DateTimeOffset.UtcNow.ToString("O")));
                break;
            default:
                throw new InvalidOperationException($"No migration step defined for schema version {version}.");
        }
    }

    // Typed columns for identity, integrity and authorization; JSON only for extension data.
    private const string V1 = """
CREATE TABLE settings(key TEXT PRIMARY KEY, value TEXT NOT NULL);
CREATE TABLE principals(id TEXT PRIMARY KEY, kind TEXT NOT NULL CHECK(kind IN ('human','agent','service')), name TEXT NOT NULL,
  is_owner INTEGER NOT NULL DEFAULT 0, state TEXT NOT NULL DEFAULT 'active', created_at TEXT NOT NULL, updated_at TEXT NOT NULL, version INTEGER NOT NULL DEFAULT 1);
CREATE TABLE tokens(id TEXT PRIMARY KEY, principal_id TEXT NOT NULL REFERENCES principals(id), hash TEXT NOT NULL UNIQUE, label TEXT,
  created_at TEXT NOT NULL, expires_at TEXT, revoked_at TEXT, last_used_at TEXT);
CREATE TABLE organizations(id TEXT PRIMARY KEY, name TEXT NOT NULL, description TEXT NOT NULL DEFAULT '', parent_id TEXT REFERENCES organizations(id),
  state TEXT NOT NULL DEFAULT 'active', metadata TEXT NOT NULL DEFAULT '{}', created_by TEXT NOT NULL, created_at TEXT NOT NULL, updated_at TEXT NOT NULL, version INTEGER NOT NULL DEFAULT 1);
CREATE TABLE relations(id TEXT PRIMARY KEY, from_id TEXT NOT NULL, to_id TEXT NOT NULL, type TEXT NOT NULL, scope TEXT NOT NULL DEFAULT '', metadata TEXT NOT NULL DEFAULT '{}',
  valid_until TEXT, created_by TEXT NOT NULL, created_at TEXT NOT NULL, version INTEGER NOT NULL DEFAULT 1);
CREATE TABLE memberships(id TEXT PRIMARY KEY, principal_id TEXT NOT NULL REFERENCES principals(id), organization_id TEXT NOT NULL REFERENCES organizations(id),
  role TEXT NOT NULL DEFAULT 'member', valid_until TEXT, created_by TEXT NOT NULL, created_at TEXT NOT NULL, version INTEGER NOT NULL DEFAULT 1, UNIQUE(principal_id, organization_id, role));
CREATE TABLE agents(id TEXT PRIMARY KEY REFERENCES principals(id), home_org_id TEXT REFERENCES organizations(id), description TEXT NOT NULL DEFAULT '',
  instructions TEXT NOT NULL DEFAULT '', instructions_version INTEGER NOT NULL DEFAULT 1, provider_id TEXT, model TEXT, tools TEXT NOT NULL DEFAULT '[]',
  activation TEXT NOT NULL DEFAULT '{"on_message":true,"on_mission":true}', max_steps INTEGER NOT NULL DEFAULT 12, state TEXT NOT NULL DEFAULT 'active',
  created_by TEXT NOT NULL, created_at TEXT NOT NULL, updated_at TEXT NOT NULL, version INTEGER NOT NULL DEFAULT 1);
CREATE TABLE grants(id TEXT PRIMARY KEY, subject_id TEXT NOT NULL REFERENCES principals(id), action TEXT NOT NULL, scope TEXT NOT NULL,
  delegable INTEGER NOT NULL DEFAULT 0, requires_approval INTEGER NOT NULL DEFAULT 0, limits TEXT NOT NULL DEFAULT '{}', expires_at TEXT,
  granted_by TEXT NOT NULL, parent_grant_id TEXT, revoked_at TEXT, created_at TEXT NOT NULL);
CREATE TABLE approvals(id TEXT PRIMARY KEY, requester_id TEXT NOT NULL, action TEXT NOT NULL, scope TEXT NOT NULL, params_hash TEXT NOT NULL, params TEXT NOT NULL,
  reason TEXT NOT NULL DEFAULT '', state TEXT NOT NULL DEFAULT 'pending', decided_by TEXT, decided_at TEXT, expires_at TEXT, used_at TEXT, execution_id TEXT,
  created_at TEXT NOT NULL, version INTEGER NOT NULL DEFAULT 1);
CREATE TABLE conversations(id TEXT PRIMARY KEY, title TEXT NOT NULL, kind TEXT NOT NULL DEFAULT 'group', organization_id TEXT, created_by TEXT NOT NULL, created_at TEXT NOT NULL, last_seq INTEGER NOT NULL DEFAULT 0);
CREATE TABLE participants(conversation_id TEXT NOT NULL REFERENCES conversations(id), principal_id TEXT NOT NULL REFERENCES principals(id), PRIMARY KEY(conversation_id, principal_id));
CREATE TABLE messages(id TEXT PRIMARY KEY, conversation_id TEXT NOT NULL REFERENCES conversations(id), seq INTEGER NOT NULL, sender_id TEXT NOT NULL REFERENCES principals(id),
  body TEXT NOT NULL, refs TEXT NOT NULL DEFAULT '[]', correlation_id TEXT, created_at TEXT NOT NULL, UNIQUE(conversation_id, seq));
CREATE TABLE missions(id TEXT PRIMARY KEY, organization_id TEXT REFERENCES organizations(id), goal_id TEXT, parent_id TEXT, title TEXT NOT NULL, description TEXT NOT NULL DEFAULT '',
  acceptance TEXT NOT NULL DEFAULT '', requires_evidence INTEGER NOT NULL DEFAULT 0, requires_human_acceptance INTEGER NOT NULL DEFAULT 0, assignee_id TEXT, priority INTEGER NOT NULL DEFAULT 0, due_at TEXT,
  state TEXT NOT NULL DEFAULT 'open', result TEXT, evidence TEXT NOT NULL DEFAULT '[]', created_by TEXT NOT NULL, created_at TEXT NOT NULL, updated_at TEXT NOT NULL, version INTEGER NOT NULL DEFAULT 1);
CREATE TABLE mission_deps(mission_id TEXT NOT NULL REFERENCES missions(id), depends_on TEXT NOT NULL REFERENCES missions(id), PRIMARY KEY(mission_id, depends_on));
CREATE TABLE goals(id TEXT PRIMARY KEY, organization_id TEXT, title TEXT NOT NULL, description TEXT NOT NULL DEFAULT '', priority INTEGER NOT NULL DEFAULT 0, state TEXT NOT NULL DEFAULT 'active',
  created_by TEXT NOT NULL, created_at TEXT NOT NULL, version INTEGER NOT NULL DEFAULT 1);
CREATE TABLE executions(id TEXT PRIMARY KEY, agent_id TEXT NOT NULL, mission_id TEXT, trigger TEXT NOT NULL, correlation_id TEXT NOT NULL, depth INTEGER NOT NULL DEFAULT 0,
  provider_id TEXT, model TEXT, state TEXT NOT NULL DEFAULT 'queued', wait_reason TEXT, step INTEGER NOT NULL DEFAULT 0, checkpoint TEXT NOT NULL DEFAULT '{}',
  result TEXT, usage TEXT NOT NULL DEFAULT '{}', error TEXT, created_at TEXT NOT NULL, updated_at TEXT NOT NULL, version INTEGER NOT NULL DEFAULT 1);
CREATE TABLE exec_log(id INTEGER PRIMARY KEY AUTOINCREMENT, execution_id TEXT NOT NULL, kind TEXT NOT NULL, data TEXT NOT NULL, at TEXT NOT NULL);
CREATE TABLE jobs(id TEXT PRIMARY KEY, kind TEXT NOT NULL, payload TEXT NOT NULL, dedupe_key TEXT UNIQUE, state TEXT NOT NULL DEFAULT 'queued', priority INTEGER NOT NULL DEFAULT 0,
  run_at TEXT NOT NULL, attempts INTEGER NOT NULL DEFAULT 0, max_attempts INTEGER NOT NULL DEFAULT 5, lease_owner TEXT, lease_until TEXT, fence INTEGER NOT NULL DEFAULT 0,
  last_error TEXT, created_at TEXT NOT NULL, updated_at TEXT NOT NULL);
CREATE TABLE events(seq INTEGER PRIMARY KEY AUTOINCREMENT, id TEXT NOT NULL UNIQUE, type TEXT NOT NULL, subject_id TEXT, organization_id TEXT, actor_id TEXT,
  correlation_id TEXT, causation_depth INTEGER NOT NULL DEFAULT 0, payload TEXT NOT NULL, at TEXT NOT NULL);
CREATE TABLE triggers(id TEXT PRIMARY KEY, agent_id TEXT NOT NULL, kind TEXT NOT NULL CHECK(kind IN ('interval','daily','event')), spec TEXT NOT NULL, prompt TEXT NOT NULL,
  enabled INTEGER NOT NULL DEFAULT 1, next_at TEXT, last_fired_at TEXT, created_by TEXT NOT NULL, created_at TEXT NOT NULL, version INTEGER NOT NULL DEFAULT 1);
CREATE TABLE tools(name TEXT PRIMARY KEY, description TEXT NOT NULL, owner_id TEXT NOT NULL, active_version INTEGER, created_at TEXT NOT NULL);
CREATE TABLE tool_versions(tool_name TEXT NOT NULL REFERENCES tools(name), version INTEGER NOT NULL, kind TEXT NOT NULL CHECK(kind IN ('script','http')),
  input_schema TEXT NOT NULL, output_schema TEXT NOT NULL, spec TEXT NOT NULL, effects TEXT NOT NULL DEFAULT 'none', state TEXT NOT NULL DEFAULT 'draft', test_result TEXT, content_hash TEXT NOT NULL,
  created_by TEXT NOT NULL, created_at TEXT NOT NULL, PRIMARY KEY(tool_name, version));
CREATE TABLE tool_invocations(id TEXT PRIMARY KEY, tool TEXT NOT NULL, version INTEGER, caller_id TEXT NOT NULL, execution_id TEXT, idempotency_key TEXT UNIQUE, args TEXT NOT NULL,
  state TEXT NOT NULL, result TEXT, duration_ms INTEGER, created_at TEXT NOT NULL, finished_at TEXT);
CREATE TABLE nodes(id TEXT PRIMARY KEY, name TEXT NOT NULL, capabilities TEXT NOT NULL, health TEXT NOT NULL, last_seen_at TEXT, created_at TEXT NOT NULL);
CREATE TABLE workspaces(id TEXT PRIMARY KEY, owner_id TEXT NOT NULL, mission_id TEXT, node_id TEXT NOT NULL, locator TEXT NOT NULL, state TEXT NOT NULL DEFAULT 'active', created_at TEXT NOT NULL);
CREATE TABLE providers(id TEXT PRIMARY KEY, name TEXT NOT NULL, kind TEXT NOT NULL DEFAULT 'openai-chat', base_url TEXT NOT NULL, secret_ref TEXT, default_model TEXT,
  supports_tools INTEGER NOT NULL DEFAULT 1, currency TEXT, price_in_per_mtok TEXT, price_out_per_mtok TEXT, cost_policy TEXT NOT NULL DEFAULT 'unknown',
  state TEXT NOT NULL DEFAULT 'active', cooldown_until TEXT, last_error TEXT, created_at TEXT NOT NULL, updated_at TEXT NOT NULL, version INTEGER NOT NULL DEFAULT 1);
CREATE TABLE artifacts(id TEXT PRIMARY KEY, name TEXT NOT NULL, version INTEGER NOT NULL, organization_id TEXT, owner_id TEXT NOT NULL, mission_id TEXT, media_type TEXT NOT NULL,
  sha256 TEXT NOT NULL, size INTEGER NOT NULL, blob TEXT NOT NULL, source TEXT NOT NULL, classification TEXT NOT NULL DEFAULT 'org', created_at TEXT NOT NULL);
CREATE TABLE knowledge(id TEXT PRIMARY KEY, key TEXT NOT NULL, version INTEGER NOT NULL, scope TEXT NOT NULL, author_id TEXT NOT NULL, title TEXT NOT NULL, content TEXT NOT NULL,
  source TEXT NOT NULL DEFAULT '', kind TEXT NOT NULL DEFAULT 'fact', created_at TEXT NOT NULL, UNIQUE(key, version));
CREATE VIRTUAL TABLE knowledge_fts USING fts5(title, content, content='knowledge', content_rowid='rowid');
CREATE TRIGGER knowledge_ai AFTER INSERT ON knowledge BEGIN INSERT INTO knowledge_fts(rowid,title,content) VALUES (new.rowid,new.title,new.content); END;
CREATE TABLE resource_accounts(id TEXT PRIMARY KEY, scope TEXT NOT NULL, unit TEXT NOT NULL, kind TEXT NOT NULL DEFAULT 'limit', balance TEXT NOT NULL, reserved TEXT NOT NULL DEFAULT '0',
  hard INTEGER NOT NULL DEFAULT 1, state TEXT NOT NULL DEFAULT 'active', created_by TEXT NOT NULL, created_at TEXT NOT NULL, version INTEGER NOT NULL DEFAULT 1, UNIQUE(scope, unit));
CREATE TABLE reservations(id TEXT PRIMARY KEY, account_id TEXT NOT NULL REFERENCES resource_accounts(id), amount TEXT NOT NULL, execution_id TEXT, state TEXT NOT NULL DEFAULT 'held', created_at TEXT NOT NULL, settled_at TEXT);
CREATE TABLE usage_entries(id TEXT PRIMARY KEY, account_id TEXT, unit TEXT NOT NULL, amount TEXT NOT NULL, kind TEXT NOT NULL, execution_id TEXT, source TEXT NOT NULL, note TEXT, at TEXT NOT NULL);
CREATE TABLE audit(seq INTEGER PRIMARY KEY AUTOINCREMENT, actor_id TEXT, action TEXT NOT NULL, scope TEXT, params TEXT, outcome TEXT NOT NULL, correlation_id TEXT, at TEXT NOT NULL);
CREATE TABLE idempotency(key TEXT PRIMARY KEY, principal_id TEXT NOT NULL, command TEXT NOT NULL, result TEXT NOT NULL, at TEXT NOT NULL);
CREATE TRIGGER audit_no_update BEFORE UPDATE ON audit BEGIN SELECT RAISE(ABORT,'audit is append-only'); END;
CREATE TRIGGER audit_no_delete BEFORE DELETE ON audit BEGIN SELECT RAISE(ABORT,'audit is append-only'); END;
CREATE INDEX ix_messages_conv ON messages(conversation_id, seq);
CREATE INDEX ix_jobs_ready ON jobs(state, run_at);
CREATE INDEX ix_events_type ON events(type);
CREATE INDEX ix_missions_state ON missions(state, assignee_id);
CREATE INDEX ix_org_parent ON organizations(parent_id);
""";
}
