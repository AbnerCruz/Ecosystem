using Microsoft.Data.Sqlite;

namespace Ecosystem.Sync.Server;

public static partial class VerifiedSyncHost
{
    /// <summary>Prepare empty databases once. An existing or incomplete namespace is never rebuilt.</summary>
    internal static bool PrepareEmptyOffline(string root, string issuer, string audience)
    {
        var directory = DirectoryFor(root, issuer, audience);
        if (Path.Exists(directory))
        {
            NumaSyncOffline.RequireDataDirectory(directory);
            var authority = AuthorizationPath(root, issuer, audience);
            var history = HistoryPath(root, issuer, audience);
            NumaSyncOffline.RequireRegularFile(authority);
            NumaSyncOffline.RequireRegularFile(history);
            _ = SqliteAuthorization.OpenExisting(authority);
            if (new SyncDatabaseHistory(history).HasHistory("configuration-check") is null)
                throw new InvalidOperationException("Incomplete or unsupported history.");
            return false;
        }

        var stage = NumaSyncOffline.CreateStage(root);
        try
        {
            _ = new SqliteAuthorization(Path.Combine(stage, "authorization.db"));
            using (var store = new SyncStore(Path.Combine(stage, "history.db"), 8192)) { }
            Directory.Move(stage, directory);
            return true;
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
        }
    }
}

internal static class NumaSyncOffline
{
    private const UnixFileMode OwnerOnly = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode Exposed = UnixFileMode.GroupRead | UnixFileMode.GroupWrite | UnixFileMode.GroupExecute |
        UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute;

    public static string RequirePrivateDirectory(string path)
    {
        var directory = new DirectoryInfo(Absolute(path));
        if (!directory.Exists || directory.LinkTarget is not null ||
            (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(directory.FullName) & Exposed) != 0))
            throw new IOException("Expected an existing owner-only directory.");
        return Path.TrimEndingDirectorySeparator(directory.FullName);
    }

    public static void RequireDataDirectory(string path)
    {
        var directory = new DirectoryInfo(path);
        if (!directory.Exists || directory.LinkTarget is not null)
            throw new IOException("Expected a real existing data directory under the private root.");
    }

    public static void RequireRegularFile(string path)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.LinkTarget is not null)
            throw new IOException("Expected a regular input file under the private root.");
    }

    internal static string ReadOnlyOfflineConnectionString(string databasePath)
    {
        RequireRegularFile(databasePath);
        // The operator holds its offline root lock. Never ignore a WAL or rollback journal
        // and never let SQLite create shared-memory or journal files during the check.
        foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
        {
            var sidecar = databasePath + suffix;
            if (Path.Exists(sidecar) || new FileInfo(sidecar).LinkTarget is not null)
                throw new IOException("Preflight requires offline checkpointed databases without SQLite sidecars.");
        }
        return new SqliteConnectionStringBuilder
        {
            DataSource = new Uri(databasePath).AbsoluteUri + "?immutable=1",
            Mode = SqliteOpenMode.ReadOnly, Pooling = false
        }.ToString();
    }

    public static string CreateStage(string root)
    {
        var path = Path.Combine(root, ".numa-sync-" + Guid.NewGuid().ToString("N"));
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, OwnerOnly);
        return path;
    }

    public static string NewPathInPrivateDirectory(string path)
    {
        path = Absolute(path);
        RequirePrivateDirectory(Path.GetDirectoryName(path) ?? throw new ArgumentException("Missing parent directory."));
        if (Path.Exists(path) || new FileInfo(path).LinkTarget is not null)
            throw new IOException("Expected an absent destination.");
        return path;
    }

    public static string Absolute(string path)
    {
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("Expected an absolute path.");
        return Path.GetFullPath(path);
    }
}
