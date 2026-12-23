using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace Ecosystem.Sync.Server;

public static partial class VerifiedSyncHost
{
    // Retain this receipt separately in trusted operator custody. It is not a signature.
    public sealed record RecoveryReceipt(string SourceDirectory, string ManifestSha256);

    private static string Digest(string directory)
    {
        using var stream = File.OpenRead(Path.Combine(directory, BackupSet.ManifestFile));
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static SqliteConnection Existing(string path)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = SqliteOpenMode.ReadWrite, Pooling = false,
            DefaultTimeout = SyncStore.BusySeconds
        }.ToString());
        try { db.Open(); return db; }
        catch { db.Dispose(); throw; }
    }

    internal static void VerifyReceipt(string root, string issuer, string audience, string directory, RecoveryReceipt receipt)
    {
        EnsureReceipt(root, issuer, audience, directory, receipt);
        var problems = BackupSet.Verify(directory);
        if (problems.Count != 0) throw new BackupException("O conjunto não passou na verificação.");
    }

    private static void EnsureReceipt(string root, string issuer, string audience, string directory, RecoveryReceipt receipt)
    {
        if (receipt.SourceDirectory != DirectoryFor(root, issuer, audience) ||
            Digest(directory) != receipt.ManifestSha256 || !File.Exists(Path.Combine(directory, BackupSet.AuthzFile)))
            throw new BackupException("Conjunto incompatível com a autoridade.");
    }

    // Offline only, in operator-controlled directories. Hold both writer reservations through
    // the two existing SQLite snapshots so no commit can separate the cuts.
    public static RecoveryReceipt BackupOffline(string root, string issuer, string audience, string directory)
    {
        var auth = AuthorizationPath(root, issuer, audience);
        var history = HistoryPath(root, issuer, audience);
        _ = SqliteAuthorization.OpenExisting(auth);
        using var a = Existing(auth);
        using var freezeAccess = a.BeginTransaction(deferred: false);
        using var h = Existing(history);
        using var freezeHistory = h.BeginTransaction(deferred: false);
        var manifest = BackupSet.Create(history, auth, directory);
        if (manifest.Files.Count != 2) throw new BackupException("Conjunto incompleto.");
        return new(DirectoryFor(root, issuer, audience), Digest(directory));
    }

    // The current, offline authority is mandatory. Never roll access back to the backup date.
    // Publish a single directory, leaving the source and any pre-existing destination alone.
    public static BackupSet.RestoreResult RestoreOffline(string root, string issuer, string audience,
        string directory, RecoveryReceipt receipt, string newRoot)
    {
        var destination = DirectoryFor(newRoot, issuer, audience);
        if (Path.Exists(destination)) throw new BackupException("O destino de restauração já existe.");
        EnsureReceipt(root, issuer, audience, directory, receipt);
        var current = AuthorizationPath(root, issuer, audience);
        _ = SqliteAuthorization.OpenExisting(current);
        using var db = Existing(current);
        using var freeze = db.BeginTransaction(deferred: false);
        var scratch = NumaSyncOffline.CreateStage(newRoot);
        try
        {
            var auth = Path.Combine(scratch, Path.GetFileName(current));
            var history = Path.Combine(scratch, Path.GetFileName(HistoryPath(root, issuer, audience)));
            var result = BackupSet.Restore(directory, history, auth, current);
            if (!result.AuthzRestored) throw new BackupException("Autorização ausente.");
            RestrictGrants(auth, db, freeze);
            _ = SqliteAuthorization.OpenExisting(auth);
            using (var check = new SyncStore(history, 1, requireExisting: true)) { }
            Directory.Move(scratch, destination);
            return result;
        }
        finally
        {
            if (Directory.Exists(scratch)) Directory.Delete(scratch, recursive: true);
        }
    }

    private static void RestrictGrants(string path, SqliteConnection current, SqliteTransaction snapshot)
    {
        using var db = Existing(path);
        using var tx = db.BeginTransaction();
        // Keep only privileges common to both cuts. Ownership cannot be reassigned by restore.
        using var command = db.CreateCommand();
        command.Transaction = tx;
        command.CommandText = """
            CREATE TEMP TABLE live_grants(subject TEXT, space TEXT, access TEXT, PRIMARY KEY(subject,space));
            CREATE TEMP TABLE live_owners(space TEXT PRIMARY KEY, owner TEXT);
            """;
        command.ExecuteNonQuery();
        CopyAuthorityRows(db, tx, current, snapshot, "SELECT subject,space,access FROM grants",
            "INSERT INTO live_grants VALUES($a,$b,$c)", 3);
        CopyAuthorityRows(db, tx, current, snapshot, "SELECT space,owner FROM owners",
            "INSERT INTO live_owners VALUES($a,$b)", 2);
        command.CommandText = """
            SELECT COUNT(*) FROM owners o WHERE NOT EXISTS
            (SELECT 1 FROM live_owners WHERE owner=o.owner AND space=o.space)
            """;
        if ((long)command.ExecuteScalar()! != 0) throw new BackupException("Titularidade divergente.");
        command.CommandText = """
            DELETE FROM grants WHERE NOT EXISTS
              (SELECT 1 FROM live_grants l WHERE l.subject=grants.subject AND l.space=grants.space);
            UPDATE grants SET access='r' WHERE EXISTS
              (SELECT 1 FROM live_grants l WHERE l.subject=grants.subject AND l.space=grants.space AND l.access='r');
            """;
        command.ExecuteNonQuery();
        tx.Commit();
    }

    private static void CopyAuthorityRows(SqliteConnection destination, SqliteTransaction destinationTransaction,
        SqliteConnection current, SqliteTransaction snapshot, string select, string insert, int columnCount)
    {
        using var read = current.CreateCommand();
        read.Transaction = snapshot;
        read.CommandText = select;
        using var rows = read.ExecuteReader();
        using var write = destination.CreateCommand();
        write.Transaction = destinationTransaction;
        write.CommandText = insert;
        for (var i = 0; i < columnCount; i++) write.Parameters.Add(new("$" + (char)('a' + i), SqliteType.Text));
        while (rows.Read())
        {
            for (var i = 0; i < columnCount; i++) write.Parameters[i].Value = rows.GetString(i);
            write.ExecuteNonQuery();
        }
    }
}
