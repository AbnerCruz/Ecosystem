using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;

namespace Ecosystem.Sync.Server;

/// <summary>
/// P13 (#1113), PREPARATION under the current choices (SQLite prototype, ADR-0055; the production database stays DEC-0074):
/// one backup SET of the sync history and of the laboratory authorization file taken together, with a manifest that lets the
/// copy be checked anywhere (off the host included) before anyone relies on it, and a restore that refuses to overwrite.
/// <list type="bullet">
/// <item>Each file is copied with the SQLite online backup API (consistent while the server writes, never a <c>cp</c> of a live file),
/// then switched to a single file with no WAL, checked with <c>integrity_check</c> and hashed.</item>
/// <item>The manifest records, per space, the head and the number of log rows and records: verify checks them against the copy,
/// and checks that every head equals the last log row, so a truncated or edited copy is refused.</item>
/// <item>A copy whose schema is newer than this program knows is refused (no rollback onto an unknown format).</item>
/// <item>Restore writes only to paths that do not exist yet (with no stale <c>-wal</c>/<c>-shm</c>): the live file is moved aside by the
/// operator, never replaced here. Revocations only grow: the ones in the moved-aside authorization file can be carried into the
/// restored one, so a session revoked after the backup stays revoked. Grants given or removed after the backup are NOT replayed:
/// the operator reviews them (the command says so).</item>
/// </list>
/// Nothing here schedules, retains, encrypts or ships backups off the host: that is operation, decided with the deployment (P61).
/// </summary>
public static class BackupSet
{
    public const string Format = "eco-sync-backup/1";
    public const string SyncFile = "eco-sync.db", AuthzFile = "eco-sync-authz.db", ManifestFile = "manifest.json";

    public sealed record FileEntry(string Name, long Bytes, string Sha256);
    public sealed record SpaceEntry(string Space, long Head, long LogRows, long Records);
    public sealed record Manifest(string Format, string CreatedAt, int SyncSchema, List<FileEntry> Files, List<SpaceEntry> Spaces);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower, WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private static string Cs(string path, SqliteOpenMode mode) =>
        new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false, DefaultTimeout = SyncStore.BusySeconds }.ToString();

    /// <summary>Takes the set into <paramref name="destination"/>, which must not exist or be empty. <paramref name="authzDb"/> is skipped when null or absent.</summary>
    public static Manifest Create(string syncDb, string? authzDb, string destination, TimeProvider? clock = null)
    {
        if (!File.Exists(syncDb)) throw new BackupException($"histórico de sincronização ausente: {syncDb}");
        if (Directory.Exists(destination) && Directory.EnumerateFileSystemEntries(destination).Any())
            throw new BackupException($"destino não está vazio: {destination}");
        Directory.CreateDirectory(destination);

        var files = new List<FileEntry> { Copy(syncDb, Path.Combine(destination, SyncFile)) };
        if (authzDb is not null && File.Exists(authzDb)) files.Add(Copy(authzDb, Path.Combine(destination, AuthzFile)));

        var syncCopy = Path.Combine(destination, SyncFile);
        var manifest = new Manifest(Format, (clock ?? TimeProvider.System).GetUtcNow().ToString("O"), ReadSchema(syncCopy) ?? 0, files, ReadSpaces(syncCopy));
        var problems = CheckContent(destination, manifest);
        if (problems.Count > 0) throw new BackupException("a cópia não passou na verificação: " + string.Join("; ", problems));
        File.WriteAllText(Path.Combine(destination, ManifestFile), JsonSerializer.Serialize(manifest, Json));
        return manifest;
    }

    private static FileEntry Copy(string source, string target)
    {
        using (var src = new SqliteConnection(Cs(source, SqliteOpenMode.ReadOnly)))
        using (var dst = new SqliteConnection(Cs(target, SqliteOpenMode.ReadWriteCreate)))
        {
            src.Open(); dst.Open();
            src.BackupDatabase(dst);                     // one step: a consistent snapshot even while the server writes
            using var cmd = dst.CreateCommand();
            cmd.CommandText = "PRAGMA journal_mode=DELETE";  // the copy is one self-contained file
            cmd.ExecuteNonQuery();
        }
        SqliteConnection.ClearAllPools();
        return new FileEntry(Path.GetFileName(target), new FileInfo(target).Length, Hash(target));
    }

    private static string Hash(string path)
    {
        using var f = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(f)).ToLowerInvariant();
    }

    /// <summary>Everything wrong with the set at <paramref name="directory"/>; empty when it can be restored.</summary>
    public static IReadOnlyList<string> Verify(string directory)
    {
        var manifestPath = Path.Combine(directory, ManifestFile);
        if (!File.Exists(manifestPath)) return ["manifesto ausente"];
        Manifest? manifest;
        try { manifest = JsonSerializer.Deserialize<Manifest>(File.ReadAllText(manifestPath), Json); }
        catch (JsonException) { return ["manifesto ilegível"]; }
        if (manifest is null || manifest.Format != Format || manifest.Files is null || manifest.Spaces is null) return ["manifesto de formato desconhecido"];

        var problems = new List<string>();
        if (manifest.Files.Any(f => f is null) || manifest.Files.Select(f => f.Name).Distinct().Count() != manifest.Files.Count)
            return ["entradas de arquivo inválidas ou duplicadas"];
        if (manifest.Files.All(f => f.Name != AuthzFile) && File.Exists(Path.Combine(directory, AuthzFile)))
            return ["arquivo de autorização ausente do manifesto"];
        if (manifest.Files.All(f => f.Name != SyncFile)) problems.Add("o conjunto não tem o histórico de sincronização");
        foreach (var f in manifest.Files)
        {
            if (f.Name is not (SyncFile or AuthzFile)) { problems.Add($"arquivo inesperado no manifesto: {f.Name}"); continue; }
            var path = Path.Combine(directory, f.Name);
            if (!File.Exists(path)) { problems.Add($"{f.Name} ausente"); continue; }
            if (new FileInfo(path).Length != f.Bytes || Hash(path) != f.Sha256) problems.Add($"{f.Name} não confere com o manifesto (alterado ou incompleto)");
        }
        if (problems.Count > 0) return problems;
        problems.AddRange(CheckContent(directory, manifest));
        return problems;
    }

    private static List<string> CheckContent(string directory, Manifest manifest)
    {
        var problems = new List<string>();
        foreach (var f in manifest.Files)
        {
            var path = Path.Combine(directory, f.Name);
            try
            {
                using var c = new SqliteConnection(Cs(path, SqliteOpenMode.ReadOnly));
                c.Open();
                using var cmd = c.CreateCommand();
                cmd.CommandText = "PRAGMA integrity_check";
                if (cmd.ExecuteScalar() as string != "ok") problems.Add($"{f.Name}: integrity_check falhou");
            }
            catch (SqliteException e) { problems.Add($"{f.Name}: não abre ({e.SqliteErrorCode})"); }
        }
        if (problems.Count > 0) return problems;

        var sync = Path.Combine(directory, SyncFile);
        var schema = ReadSchema(sync);
        if (schema is null) { problems.Add("histórico sem versão de esquema"); return problems; }
        if (schema > SyncStore.SchemaVersion) { problems.Add($"esquema {schema} é mais novo que o deste programa ({SyncStore.SchemaVersion})"); return problems; }
        if (schema != manifest.SyncSchema) problems.Add("versão de esquema não confere com o manifesto");

        var actual = ReadSpaces(sync).ToDictionary(s => s.Space, StringComparer.Ordinal);
        foreach (var s in actual.Values.Where(s => s.Head != s.LogRows))
            problems.Add($"espaço {s.Space}: cabeça {s.Head} diferente do log ({s.LogRows} linhas)");
        var expected = manifest.Spaces.ToDictionary(s => s.Space, StringComparer.Ordinal);
        foreach (var name in expected.Keys.Union(actual.Keys).Order(StringComparer.Ordinal))
            if (!expected.TryGetValue(name, out var e) || !actual.TryGetValue(name, out var a) || e != a)
                problems.Add($"espaço {name}: conteúdo não confere com o manifesto");
        using (var c = new SqliteConnection(Cs(sync, SqliteOpenMode.ReadOnly)))
        {
            c.Open();
            using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM records r LEFT JOIN spaces s ON s.space=r.space WHERE s.space IS NULL OR r.seq > s.head_seq";
            if ((long)cmd.ExecuteScalar()! != 0) problems.Add("há registros além da cabeça do espaço");
        }
        SqliteConnection.ClearAllPools();
        return problems;
    }

    private static int? ReadSchema(string syncDb)
    {
        using var c = new SqliteConnection(Cs(syncDb, SqliteOpenMode.ReadOnly));
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT v FROM meta WHERE k='schema'";
        try { return cmd.ExecuteScalar() is string v && int.TryParse(v, out var n) ? n : null; }
        catch (SqliteException) { return null; }
    }

    private static List<SpaceEntry> ReadSpaces(string syncDb)
    {
        using var c = new SqliteConnection(Cs(syncDb, SqliteOpenMode.ReadOnly));
        c.Open();
        using var cmd = c.CreateCommand();
        cmd.CommandText = """
            SELECT s.space, s.head_seq,
                   (SELECT COUNT(*) FROM log l WHERE l.space=s.space),
                   (SELECT COUNT(*) FROM records r WHERE r.space=s.space)
            FROM spaces s ORDER BY s.space
            """;
        var list = new List<SpaceEntry>();
        using var r = cmd.ExecuteReader();
        while (r.Read()) list.Add(new SpaceEntry(r.GetString(0), r.GetInt64(1), r.GetInt64(2), r.GetInt64(3)));
        return list;
    }

    public sealed record RestoreResult(int RevocationsCarried, bool AuthzRestored);

    /// <summary>
    /// Restores a verified set to paths that must not exist. <paramref name="carryRevocationsFrom"/> is the moved-aside authorization
    /// file, when readable: its revocations are added to the restored one (revocations only grow).
    /// </summary>
    public static RestoreResult Restore(string directory, string syncDb, string authzDb, string? carryRevocationsFrom = null) =>
        RestoreCore(directory, syncDb, authzDb, carryRevocationsFrom,
            static (staged, target) => File.Move(staged, target, overwrite: false));

    internal static RestoreResult RestoreCore(string directory, string syncDb, string authzDb, string? carryRevocationsFrom,
        Action<string, string> publish)
    {
        var problems = Verify(directory);
        if (problems.Count > 0) throw new BackupException("conjunto recusado: " + string.Join("; ", problems));
        syncDb = Path.GetFullPath(syncDb);
        authzDb = Path.GetFullPath(authzDb);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        var targets = new[] { syncDb, authzDb };
        var paths = targets.SelectMany(target => new[] { target, target + "-wal", target + "-shm", target + "-journal" }).ToArray();
        if (paths.Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal).Count() != paths.Length ||
            targets.Any(target => paths.Any(other => target.StartsWith(other + Path.DirectorySeparatorChar, comparison))))
            throw new BackupException("os caminhos de restauração e seus arquivos auxiliares precisam ser distintos");

        foreach (var p in paths)
            if (Path.Exists(p)) throw new BackupException($"já existe {p}: mova o caminho atual para outro lugar antes de restaurar (nada é sobrescrito)");
        foreach (var target in targets)
            for (var parent = Path.GetDirectoryName(target); parent is not null; parent = Path.GetDirectoryName(parent))
                if (File.Exists(parent))
                    throw new BackupException($"o destino {target} está abaixo de um arquivo existente: {parent}");

        if (carryRevocationsFrom is not null && !File.Exists(carryRevocationsFrom))
            throw new BackupException($"arquivo de revogações não encontrado: {carryRevocationsFrom}");

        var hasAuthz = File.Exists(Path.Combine(directory, AuthzFile));
        var stagedSync = StagingPath(syncDb);
        var stagedAuthz = StagingPath(authzDb);
        var authzPublished = false;
        var carried = 0;
        try
        {
            StageCopy(Path.Combine(directory, SyncFile), stagedSync);
            if (hasAuthz) StageCopy(Path.Combine(directory, AuthzFile), stagedAuthz);
            if (carryRevocationsFrom is not null)
                carried = CarryRevocations(carryRevocationsFrom, stagedAuthz);
            else if (hasAuthz)
            {
                using var staged = new SqliteConnection(Cs(stagedAuthz, SqliteOpenMode.ReadWrite));
                staged.Open();
                using var snapshot = staged.BeginTransaction();
                SqliteNumaVaultBindings.PreserveRestoreIntersection(snapshot, null);
                snapshot.Commit();
            }
            SqliteConnection.ClearAllPools();

            if (hasAuthz || carryRevocationsFrom is not null)
            {
                // Closed SQLite connections must checkpoint and remove sidecars before renaming.
                if (Path.Exists(stagedAuthz + "-wal") || Path.Exists(stagedAuthz + "-shm") || Path.Exists(stagedAuthz + "-journal"))
                    throw new BackupException("a autorização preparada ainda possui arquivos auxiliares");
                using (var f = new FileStream(stagedAuthz, FileMode.Open, FileAccess.ReadWrite)) f.Flush(flushToDisk: true);
                publish(stagedAuthz, authzDb);
                authzPublished = true;
            }
            // The operator must keep the service stopped. Publishing history last and rolling back
            // authorization on a handled publication failure is not a crash-atomic two-file move.
            publish(stagedSync, syncDb);
            return new RestoreResult(carried, hasAuthz);
        }
        catch (NumaVaultSchemaException e)
        {
            throw new BackupException(e.Message);
        }
        catch
        {
            if (authzPublished) File.Delete(authzDb);
            throw;
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            foreach (var path in new[] { stagedSync, stagedAuthz, stagedAuthz + "-wal", stagedAuthz + "-shm", stagedAuthz + "-journal" })
                if (File.Exists(path)) File.Delete(path);
        }
    }

    private static int CarryRevocations(string carryRevocationsFrom, string stagedAuthz)
    {
        var carried = 0;
        _ = new SqliteAuthorization(stagedAuthz);   // creates the schema when the set had no authorization file
        using var src = new SqliteConnection(Cs(carryRevocationsFrom, SqliteOpenMode.ReadOnly));
        using var dst = new SqliteConnection(Cs(stagedAuthz, SqliteOpenMode.ReadWrite));
        src.Open(); dst.Open();
        using var tx = dst.BeginTransaction();
        using var current = src.BeginTransaction(deferred: true);
        using var read = src.CreateCommand();
        read.Transaction = current;
        read.CommandText = "SELECT kind, value, at FROM revocations";
        using (var r = read.ExecuteReader())
        while (r.Read())
        {
            using var ins = dst.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = "INSERT OR IGNORE INTO revocations(kind, value, at) VALUES($k, $v, $a)";
            ins.Parameters.AddWithValue("$k", r.GetString(0)); ins.Parameters.AddWithValue("$v", r.GetString(1)); ins.Parameters.AddWithValue("$a", r.GetString(2));
            carried += ins.ExecuteNonQuery();
        }
        SqliteNumaVaultBindings.PreserveRestoreIntersection(tx, current);
        tx.Commit();
        return carried;
    }

    private static string StagingPath(string target) =>
        Path.Combine(Path.GetDirectoryName(target)!, "." + Path.GetFileName(target) + "." + Guid.NewGuid().ToString("N") + ".restoring");

    private static void StageCopy(string source, string stage)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(stage)!);
        File.Copy(source, stage);
        using (var f = new FileStream(stage, FileMode.Open, FileAccess.ReadWrite)) f.Flush(flushToDisk: true);
        if (Hash(stage) != Hash(source)) throw new BackupException("cópia preparada não confere");
    }
}

public sealed class BackupException(string message) : Exception(message);

/// <summary>P13 (#1113): operator commands for backup sets. Exit 0 ok, 1 refused, 64 usage.</summary>
public static class BackupCommand
{
    public const string Usage = "uso: backup create <pasta> | backup verify <pasta> | backup restore <pasta> [--carry-revocations <arquivo-authz-antigo>]";

    public static int Run(string syncDb, string authzDb, string[] args, TextWriter output, TextWriter error)
    {
        try
        {
            switch (args)
            {
                case ["create", var dir]:
                    var m = BackupSet.Create(syncDb, authzDb, dir);
                    output.WriteLine($"ok: {m.Files.Count} arquivo(s), {m.Spaces.Count} espaço(s), esquema {m.SyncSchema}. Copie a pasta inteira para fora deste servidor e rode 'backup verify' lá.");
                    return 0;
                case ["verify", var dir]:
                    var problems = BackupSet.Verify(dir);
                    foreach (var p in problems) error.WriteLine(p);
                    if (problems.Count == 0) output.WriteLine("ok: conjunto íntegro e restaurável por este programa");
                    return problems.Count == 0 ? 0 : 1;
                case ["restore", var dir]:
                    return Restored(BackupSet.Restore(dir, syncDb, authzDb), output);
                case ["restore", var dir, "--carry-revocations", var old]:
                    return Restored(BackupSet.Restore(dir, syncDb, authzDb, old), output);
                default:
                    error.WriteLine(Usage);
                    return 64;
            }
        }
        catch (BackupException e)
        {
            error.WriteLine(e.Message);
            return 1;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SqliteException)
        {
            error.WriteLine("restauração ou cópia recusada: falha de leitura/gravação no armazenamento local");
            return 1;
        }
    }

    private static int Restored(BackupSet.RestoreResult r, TextWriter output)
    {
        output.WriteLine($"ok: restaurado{(r.AuthzRestored ? " com autorização" : " sem arquivo de autorização no conjunto")}; {r.RevocationsCarried} revogação(ões) trazida(s) do arquivo antigo.");
        output.WriteLine("Permissões dadas ou retiradas depois do backup NÃO foram refeitas: revise com 'authz show' antes de abrir o serviço. Clientes com cursor novo recebem 400 e refazem o pull.");
        return 0;
    }
}
