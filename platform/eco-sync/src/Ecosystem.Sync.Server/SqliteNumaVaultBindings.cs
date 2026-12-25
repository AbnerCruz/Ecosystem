using Microsoft.Data.Sqlite;

namespace Ecosystem.Sync.Server;

public enum VaultBindResult { Created, AlreadyBound, LocalEditsNotApproved, NoEligibleOwnerGrant, Conflict }

/// <summary>Operator-managed opaque vault bindings in the verified host's authorization database.</summary>
public sealed class SqliteNumaVaultBindings(SqliteAuthorization authority) : INumaVaultBindings
{
    private const string Schema = """
        CREATE TABLE numa_vault_bindings(
            vault TEXT NOT NULL PRIMARY KEY, subject TEXT NOT NULL, space TEXT NOT NULL,
            issuance TEXT NOT NULL, bound_by TEXT NOT NULL,
            active INTEGER NOT NULL CHECK(active IN (0,1)))
        """;

    private const string WriteAccess = """
        EXISTS (SELECT 1 FROM grants g WHERE g.subject = b.subject AND g.space = b.space AND g.access = 'rw')
        AND EXISTS (SELECT 1 FROM owners o WHERE o.owner = b.subject AND o.space = b.space)
        AND NOT EXISTS (SELECT 1 FROM revocations r WHERE r.kind = 'subject' AND r.value = b.subject)
        """;

    /// <summary>Explicit, idempotent migration. Opening the authority never installs this schema.</summary>
    public void Migrate()
    {
        using var connection = authority.Open();
        using var tx = connection.BeginTransaction();
        if (!HasSchema(tx)) CreateSchema(tx);
        tx.Commit();
    }

    /// <summary>
    /// The operator explicitly approves local editing for this binding. It does not issue or persist a client-side
    /// offline authorization and does not create or change a space grant or its ownership.
    /// </summary>
    public VaultBindResult Bind(string subject, string vaultId, string space, string by, bool allowLocalEdits)
    {
        if (!allowLocalEdits) return VaultBindResult.LocalEditsNotApproved;
        RequireSubject(subject);
        RequireSubject(by);
        RequireToken(vaultId, nameof(vaultId));
        RequireToken(space, nameof(space));
        using var connection = authority.Open();
        using var tx = connection.BeginTransaction();
        if (!HasSchema(tx)) throw new NumaVaultSchemaException("Vault bindings must be migrated explicitly.");
        using var grant = Command(tx, $"SELECT 1 FROM (SELECT $s AS subject, $p AS space) b WHERE {WriteAccess}",
            ("$s", subject), ("$p", space));
        if (grant.ExecuteScalar() is null) return VaultBindResult.NoEligibleOwnerGrant;

        using var existing = Command(tx, """
            SELECT vault = $v AND subject = $s AND space = $p AND active = 1
              FROM numa_vault_bindings WHERE vault = $v OR (subject = $s AND active = 1)
            """, ("$s", subject), ("$v", vaultId), ("$p", space));
        using (var rows = existing.ExecuteReader())
        {
            if (rows.Read())
                return rows.GetInt32(0) == 1 && !rows.Read() ? VaultBindResult.AlreadyBound : VaultBindResult.Conflict;
        }

        using var insert = Command(tx, """
            INSERT INTO numa_vault_bindings(vault, subject, space, issuance, bound_by, active)
            VALUES ($v, $s, $p, $i, $b, 1)
            """, ("$v", vaultId), ("$s", subject), ("$p", space), ("$i", Guid.NewGuid().ToString("N")), ("$b", by));
        insert.ExecuteNonQuery();
        tx.Commit();
        return VaultBindResult.Created;
    }

    // The authenticated first-activation endpoint is the only online writer for new
    // namespaces. Keep all three rows in one authority transaction; an old binding
    // (including inactive/reserved) is a permanent barrier to automatic reissuance.
    internal async Task<bool?> ActivateFirstAsync(string subject, ISpaceHistory history,
        Func<CancellationToken, ValueTask<Principal?>> verify, CancellationToken ct)
    {
        RequireSubject(subject);
        using var connection = authority.Open();
        using var tx = connection.BeginTransaction(deferred: false);
        if (!HasSchema(tx)) throw new NumaVaultSchemaException("Vault bindings must be migrated explicitly.");
        // Serialize the final authentication/revocation check with every authority change.
        if (await verify(ct) is not { } principal || principal.Id != subject) return false;
        ct.ThrowIfCancellationRequested();
        using (var previous = Command(tx, """
            SELECT 1 WHERE EXISTS(SELECT 1 FROM numa_vault_bindings WHERE subject=$s)
                OR EXISTS(SELECT 1 FROM grants WHERE subject=$s)
                OR EXISTS(SELECT 1 FROM owners WHERE owner=$s)
            """, ("$s", subject)))
            if (previous.ExecuteScalar() is not null) return false;
        var vault = "vault-" + Guid.NewGuid().ToString("N");
        var space = "space-" + Guid.NewGuid().ToString("N");
        // Never claim existing history or authority, even after an unlikely random ID collision.
        using (var collision = Command(tx, """
            SELECT 1 WHERE EXISTS(SELECT 1 FROM numa_vault_bindings WHERE vault=$v OR space=$p)
                OR EXISTS(SELECT 1 FROM grants WHERE space=$p)
                OR EXISTS(SELECT 1 FROM owners WHERE space=$p)
            """, ("$v", vault), ("$p", space)))
            if (collision.ExecuteScalar() is not null) return null;
        if (history.HasHistory(space) != false) return null;
        ct.ThrowIfCancellationRequested();
        const string policy = "numa-self-activation";
        var now = DateTimeOffset.UtcNow.ToString("O");
        using (var insert = Command(tx, """
            INSERT INTO owners(space,owner,how,assigned_by,at) VALUES($p,$s,'created',$b,$n);
            INSERT INTO grants(subject,space,access,granted_by,at) VALUES($s,$p,'rw',$b,$n);
            INSERT INTO numa_vault_bindings(vault,subject,space,issuance,bound_by,active)
                VALUES($v,$s,$p,$i,$b,1);
            """, ("$s", subject), ("$p", space), ("$v", vault), ("$b", policy), ("$n", now),
            ("$i", Guid.NewGuid().ToString("N"))))
            insert.ExecuteNonQuery();
        tx.Commit();
        return true;
    }

    public bool Revoke(string subject, string vaultId)
    {
        RequireSubject(subject);
        RequireToken(vaultId, nameof(vaultId));
        using var connection = authority.Open();
        using var tx = connection.BeginTransaction();
        if (!HasSchema(tx)) return false;
        using var command = Command(tx, """
            UPDATE numa_vault_bindings SET active = 0 WHERE subject = $s AND vault = $v AND active = 1
            """, ("$s", subject), ("$v", vaultId));
        var revoked = command.ExecuteNonQuery() == 1;
        tx.Commit();
        return revoked;
    }

    public string? FindCanonicalVault(string subject) => Find(subject, null);

    public ValueTask<string?> FindSpaceAsync(string authenticatedSubject, string vaultId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.FromResult(Validation.Token(vaultId, 64) ? Find(authenticatedSubject, vaultId) : null);
    }

    private string? Find(string subject, string? vaultId)
    {
        if (!ValidSubject(subject)) return null;
        using var connection = authority.Open();
        using var tx = connection.BeginTransaction(deferred: true);
        if (!HasSchema(tx)) return null;
        using var command = Command(tx, $"""
            SELECT b.vault, b.space, ({WriteAccess}) FROM numa_vault_bindings b
            WHERE b.subject = $s AND b.active = 1
            LIMIT 2
            """, ("$s", subject));
        using var rows = command.ExecuteReader();
        if (!rows.Read()) return null;
        var vault = rows.GetString(0);
        var space = rows.GetString(1);
        if (rows.GetInt32(2) != 1 || rows.Read() || !Validation.Token(vault, 64) || !Validation.Token(space, 64)) return null;
        return vaultId is null ? vault : vaultId == vault ? space : null;
    }

    internal static void InvalidateWithoutWriteAccess(SqliteTransaction tx, string subject, string space)
    {
        if (!HasSchema(tx)) return;
        using var command = Command(tx, $"""
            UPDATE numa_vault_bindings AS b SET active = 0
            WHERE b.subject = $s AND b.space = $p AND b.active = 1 AND NOT ({WriteAccess})
            """, ("$s", subject), ("$p", space));
        command.ExecuteNonQuery();
    }

    internal static void InvalidateSubject(SqliteTransaction tx, string subject)
    {
        if (!HasSchema(tx)) return;
        using var command = Command(tx, "UPDATE numa_vault_bindings SET active = 0 WHERE subject = $s AND active = 1",
            ("$s", subject));
        command.ExecuteNonQuery();
    }

    internal static void PreserveRestoreIntersection(SqliteTransaction staged, SqliteTransaction? current)
    {
        var hasStaged = HasSchema(staged);
        var hasCurrent = current is not null && HasSchema(current);
        if (!hasStaged && !hasCurrent) return;
        if (!hasStaged) CreateSchema(staged);

        // Load the immutable IDs from one current read snapshot. Both sources' IDs remain reserved.
        var currentRows = new Dictionary<string, RestoreBinding>(StringComparer.Ordinal);
        if (hasCurrent)
        {
            using var read = Command(current!, $"""
                SELECT vault, subject, space, issuance, bound_by, active = 1 AND ({WriteAccess})
                FROM numa_vault_bindings b
                """);
            using var rows = read.ExecuteReader();
            while (rows.Read())
                currentRows.Add(rows.GetString(0), new(rows.GetString(1), rows.GetString(2), rows.GetString(3),
                    rows.GetString(4), rows.GetInt32(5) == 1));
        }
        var invalidate = new List<string>();
        using (var read = Command(staged, $"""
            SELECT vault, subject, space, issuance, bound_by, ({WriteAccess})
            FROM numa_vault_bindings b WHERE active = 1
            """))
        using (var rows = read.ExecuteReader())
        {
            while (rows.Read())
            {
                var vault = rows.GetString(0);
                var binding = new RestoreBinding(rows.GetString(1), rows.GetString(2), rows.GetString(3), rows.GetString(4), true);
                if (rows.GetInt32(5) != 1 || !currentRows.TryGetValue(vault, out var currentBinding) || currentBinding != binding)
                    invalidate.Add(vault);
            }
        }
        foreach (var vault in invalidate)
        {
            using var update = Command(staged, "UPDATE numa_vault_bindings SET active = 0 WHERE vault = $v", ("$v", vault));
            update.ExecuteNonQuery();
        }
        foreach (var (vault, binding) in currentRows)
        {
            using var reserve = Command(staged, """
                INSERT OR IGNORE INTO numa_vault_bindings(vault, subject, space, issuance, bound_by, active)
                VALUES ($v, $s, $p, $i, $b, 0)
                """, ("$v", vault), ("$s", binding.Subject), ("$p", binding.Space), ("$i", binding.Issuance), ("$b", binding.BoundBy));
            reserve.ExecuteNonQuery();
        }
    }

    private sealed record RestoreBinding(string Subject, string Space, string Issuance, string BoundBy, bool Active);

    private static void CreateSchema(SqliteTransaction tx)
    {
        using var command = Command(tx, Schema + "; PRAGMA user_version=1");
        command.ExecuteNonQuery();
    }

    internal void RequireMigrated()
    {
        using var connection = authority.Open();
        using var transaction = connection.BeginTransaction(deferred: true);
        if (!HasSchema(transaction)) throw new NumaVaultSchemaException("Vault bindings must be migrated explicitly.");
    }

    internal bool IsReady()
    {
        try
        {
            using var connection = authority.OpenReadinessConnection();
            using var tx = connection.BeginTransaction(deferred: true);
            return HasSchema(tx);
        }
        catch (Exception e) when (e is SqliteException or NumaVaultSchemaException) { return false; }
    }

    private static bool HasSchema(SqliteTransaction tx)
    {
        using var versionQuery = Command(tx, "PRAGMA user_version");
        var version = Convert.ToInt32(versionQuery.ExecuteScalar());
        using var command = Command(tx, """
            SELECT type, sql FROM sqlite_schema
            WHERE name = 'numa_vault_bindings' COLLATE NOCASE OR
                  (tbl_name = 'numa_vault_bindings' COLLATE NOCASE AND sql IS NOT NULL)
            """);
        using var rows = command.ExecuteReader();
        if (!rows.Read() && version == 0) return false;
        if (version != 1 || !rows.HasRows || rows.GetString(0) != "table" || rows.IsDBNull(1) || rows.GetString(1) != Schema || rows.Read())
            throw new NumaVaultSchemaException("Unsupported Numa vault binding schema.");
        return true;
    }

    private static SqliteCommand Command(SqliteTransaction tx, string sql, params (string Name, object Value)[] values)
    {
        var command = tx.Connection!.CreateCommand();
        command.Transaction = tx;
        command.CommandText = sql;
        foreach (var (name, value) in values) command.Parameters.AddWithValue(name, value);
        return command;
    }

    private static bool ValidSubject(string subject) => Validation.Free(subject, 256) && !string.IsNullOrWhiteSpace(subject);

    private static void RequireSubject(string subject)
    {
        if (!ValidSubject(subject)) throw new ArgumentException("Invalid subject or operator.");
    }

    private static void RequireToken(string value, string parameterName)
    {
        if (!Validation.Token(value, 64)) throw new ArgumentException("Invalid vault or space identifier.", parameterName);
    }
}

public sealed class NumaVaultSchemaException(string message) : InvalidOperationException(message);
