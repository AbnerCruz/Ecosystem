using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Ecosystem.Sync.Server;
using Microsoft.Data.Sqlite;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// P13 (#1113), preparation: a backup SET (sync history + laboratory authorization) taken while the server writes, checked by its
/// manifest anywhere, restored only onto empty paths, with revocations carried forward. Synthetic data, loopback, lab tokens.
/// </summary>
public sealed class BackupSetTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string NewDir(string name) => Path.Combine(Directory.CreateTempSubdirectory("eco-sync-p13-").FullName, name);

    private static async Task<List<string>> Dump(TestHost h, string token, string space)
    {
        var all = new List<string>(); string? cursor = null;
        while (true)
        {
            var (status, page) = await W.Pull(h.Http, token, space, "?limit=50" + (cursor is null ? "" : "&cursor=" + Uri.EscapeDataString(cursor)));
            Assert.Equal(HttpStatusCode.OK, status);
            all.AddRange(page!["deltas"]!.AsArray().Select(d => d!.ToJsonString()));
            cursor = (string)page["nextCursor"]!;
            if (!(bool)page["hasMore"]!) break;
        }
        return all;
    }

    private static async Task Write(TestHost h, string prefix, int count)
    {
        for (var i = 0; i < count; i++)
        {
            var (status, _) = await W.Push(h.Http, TestHost.TokenA, "space-a", W.Put($"{prefix}{i}", $"{prefix}-n{i}", $"texto {prefix} {i}", null));
            Assert.Equal(HttpStatusCode.OK, status);
        }
    }

    [Fact]
    public async Task ASetTakenWhileWriting_VerifiesAndRestoresTheSameHistoryGrantsAndRevocations()
    {
        await using var original = await TestHost.StartAsync();
        var authzPath = Path.Combine(original.Dir, "authz.db");
        var authz = new SqliteAuthorization(authzPath);
        authz.Grant("conta-b", "space-a", SpaceAccess.ReadWrite, "operador");
        authz.RevokeSession("sid-antigo");
        await Write(original, "pre", 10);
        await W.Push(original.Http, TestHost.TokenB, "space-b", W.Put("b0", "b-n0", "do B", null, replica: "rb"));

        var writer = Write(original, "during", 60);                                   // the server keeps writing while the set is taken
        var set = NewDir("conjunto");
        var manifest = BackupSet.Create(original.DbPath, authzPath, set);
        await writer;

        Assert.Empty(BackupSet.Verify(set));
        Assert.Equal(2, manifest.Files.Count);
        var headA = manifest.Spaces.Single(s => s.Space == "space-a").Head;
        Assert.InRange(headA, 10, 70);

        await using var restored = await TestHost.StartAsync();
        var restoredAuthz = Path.Combine(restored.Dir, "authz.db");
        BackupSet.RestoreResult? result = null;
        await restored.RestartWithAsync(db =>
        {
            foreach (var p in new[] { db, db + "-wal", db + "-shm" }) if (File.Exists(p)) File.Delete(p);   // a fresh machine: nothing at the target
            result = BackupSet.Restore(set, db, restoredAuthz);
        });
        Assert.True(result!.AuthzRestored);

        var before = await Dump(original, TestHost.TokenA, "space-a");
        var after = await Dump(restored, TestHost.TokenA, "space-a");
        Assert.Equal(headA, after.Count);
        Assert.Equal(before.Take(after.Count), after);                                  // the restored history is exactly a prefix, content included
        Assert.Single(await Dump(restored, TestHost.TokenB, "space-b"));

        var back = new SqliteAuthorization(restoredAuthz);
        Assert.Equal(SpaceAccess.ReadWrite, back.For("conta-b")["space-a"]);
        Assert.True(back.IsRevoked("qualquer", "sid-antigo", null));
        Assert.Equal(0, BackupCommand.Run(restored.DbPath, restoredAuthz, ["verify", set], TextWriter.Null, TextWriter.Null));
    }

    [Fact]
    public async Task Restore_CarriesCommittedRevocationFromWalBeforePublishingDestinations()
    {
        await using var original = await TestHost.StartAsync();
        await Write(original, "wal", 1);
        var oldAuthz = Path.Combine(original.Dir, "snapshot-authz.db");
        new SqliteAuthorization(oldAuthz).RevokeSession("sid-snapshot");
        var set = NewDir("conjunto");
        BackupSet.Create(original.DbPath, oldAuthz, set);
        Assert.Empty(BackupSet.Verify(set));

        var current = Path.Combine(original.Dir, "current-authz.db");
        var authorization = new SqliteAuthorization(current);
        authorization.RevokeSession("sid-prior");
        using var keeper = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = current, Pooling = false
        }.ToString());
        keeper.Open();
        using var query = keeper.CreateCommand();
        query.CommandText = "PRAGMA journal_mode=WAL;";
        Assert.Equal("wal", Convert.ToString(query.ExecuteScalar()));
        query.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
        using (var checkpoint = query.ExecuteReader())
        {
            Assert.True(checkpoint.Read());
            Assert.Equal(0, checkpoint.GetInt32(0));
        }

        var before = File.ReadAllBytes(current);
        authorization.RevokeSession("sid-only-in-wal");
        Assert.True(authorization.IsRevoked("any-user", "sid-only-in-wal", null));
        Assert.True(new FileInfo(current + "-wal").Length > 32);
        Assert.Equal(before, File.ReadAllBytes(current));

        var destination = NewDir("restored");
        var restoredSync = Path.Combine(destination, "sync.db");
        var restoredAuthz = Path.Combine(destination, "authz.db");
        var result = BackupSet.Restore(set, restoredSync, restoredAuthz, current);

        Assert.True(result.AuthzRestored);
        Assert.True(File.Exists(restoredSync));
        Assert.Equal(before, File.ReadAllBytes(current));
        Assert.Empty(BackupSet.Verify(set));
        var restored = new SqliteAuthorization(restoredAuthz);
        Assert.True(restored.IsRevoked("any-user", "sid-snapshot", null));
        Assert.True(restored.IsRevoked("any-user", "sid-prior", null));
        Assert.True(restored.IsRevoked("any-user", "sid-only-in-wal", null));
    }

    [Fact]
    public async Task MissingRevocationSource_RefusesBeforePublishingEitherDatabase()
    {
        await using var original = await TestHost.StartAsync();
        var sourceAuthz = Path.Combine(original.Dir, "authz.db");
        new SqliteAuthorization(sourceAuthz).RevokeSession("sid-antigo");
        await Write(original, "preflight", 1);
        var set = NewDir("conjunto");
        BackupSet.Create(original.DbPath, sourceAuthz, set);
        var targetDir = NewDir("destino");
        var sync = Path.Combine(targetDir, "sync.db");
        var authz = Path.Combine(targetDir, "authz.db");

        Assert.Throws<BackupException>(() =>
            BackupSet.Restore(set, sync, authz, Path.Combine(targetDir, "ausente.db")));
        Assert.False(File.Exists(sync));
        Assert.False(File.Exists(authz));
    }

    [Theory]
    [InlineData("mesmo")]
    [InlineData("diretorio")]
    [InlineData("pai-arquivo")]
    [InlineData("sobreposto")]
    public async Task ConflictingRestorePaths_RefuseBeforePublishingHistory(string collision)
    {
        await using var original = await TestHost.StartAsync();
        var sourceAuthz = Path.Combine(original.Dir, "authz.db");
        new SqliteAuthorization(sourceAuthz).RevokeSession("sid-antigo");
        await Write(original, "paths", 1);
        var set = NewDir("conjunto");
        BackupSet.Create(original.DbPath, sourceAuthz, set);
        var targetDir = NewDir("destino");
        Directory.CreateDirectory(targetDir);
        var sync = Path.Combine(targetDir, "sync.db");
        var authz = Path.Combine(targetDir, "authz.db");
        switch (collision)
        {
            case "mesmo":
                authz = Path.Combine(targetDir, ".", "sync.db");
                break;
            case "diretorio":
                Directory.CreateDirectory(authz);
                break;
            case "pai-arquivo":
                File.WriteAllText(authz, "manter");
                authz = Path.Combine(authz, "child.db");
                break;
            case "sobreposto":
                authz = Path.Combine(sync, "child.db");
                break;
        }

        Assert.Throws<BackupException>(() => BackupSet.Restore(set, sync, authz));
        Assert.False(Path.Exists(sync));
        if (collision == "diretorio") Assert.True(Directory.Exists(authz));
        if (collision == "pai-arquivo") Assert.Equal("manter", File.ReadAllText(Path.GetDirectoryName(authz)!));
    }

    [Fact]
    public async Task InvalidRevocationDatabase_DoesNotPublishEitherRestoreTarget()
    {
        await using var original = await TestHost.StartAsync();
        var sourceAuthz = Path.Combine(original.Dir, "authz.db");
        new SqliteAuthorization(sourceAuthz).RevokeSession("sid-antigo");
        await Write(original, "staging", 1);
        var set = NewDir("conjunto");
        BackupSet.Create(original.DbPath, sourceAuthz, set);
        var invalid = Path.Combine(original.Dir, "revocations-corrupt.db");
        File.WriteAllText(invalid, "not a SQLite database");
        var targetDir = NewDir("destino");
        var sync = Path.Combine(targetDir, "sync.db");
        var authz = Path.Combine(targetDir, "authz.db");

        Assert.Equal(1, BackupCommand.Run(sync, authz,
            ["restore", set, "--carry-revocations", invalid], TextWriter.Null, TextWriter.Null));
        Assert.False(Path.Exists(sync));
        Assert.False(Path.Exists(authz));
        Assert.Empty(Directory.EnumerateFileSystemEntries(targetDir));
        Assert.Equal("not a SQLite database", File.ReadAllText(invalid));
        Assert.Empty(BackupSet.Verify(set));
    }

    [Fact]
    public async Task SecondPublishFailure_RollsBackAuthorizationAndPreservesExistingHistoryPath()
    {
        await using var original = await TestHost.StartAsync();
        var sourceAuthz = Path.Combine(original.Dir, "authz.db");
        new SqliteAuthorization(sourceAuthz).RevokeSession("sid-antigo");
        await Write(original, "publication", 1);
        var set = NewDir("conjunto");
        BackupSet.Create(original.DbPath, sourceAuthz, set);
        var targetDir = NewDir("destino");
        var sync = Path.Combine(targetDir, "sync.db");
        var authz = Path.Combine(targetDir, "authz.db");
        var attempts = new List<string>();

        Assert.ThrowsAny<IOException>(() => BackupSet.RestoreCore(set, sync, authz, null, (staged, target) =>
        {
            attempts.Add(target);
            if (target == sync)
            {
                Assert.True(File.Exists(authz));
                File.WriteAllText(sync, "não sobrescrever");
            }
            File.Move(staged, target, overwrite: false);
        }));

        Assert.Equal(new[] { authz, sync }, attempts);
        Assert.False(Path.Exists(authz));
        Assert.Equal("não sobrescrever", File.ReadAllText(sync));
        Assert.Equal(new[] { sync }, Directory.GetFileSystemEntries(targetDir));
        Assert.Empty(BackupSet.Verify(set));
    }

    [Fact]
    public async Task VerifyRefuses_AnEditedCopy_AnEditedManifest_AMissingFile_AndANewerSchema()
    {
        await using var h = await TestHost.StartAsync();
        var authzPath = Path.Combine(h.Dir, "authz.db");
        new SqliteAuthorization(authzPath).Grant("conta-b", "space-a", SpaceAccess.Read, "operador");
        await Write(h, "x", 5);
        var set = NewDir("conjunto");
        BackupSet.Create(h.DbPath, authzPath, set);

        string Variant(string name, Action<string> damage)
        {
            var dir = NewDir(name);
            Directory.CreateDirectory(dir);
            foreach (var f in Directory.GetFiles(set)) File.Copy(f, Path.Combine(dir, Path.GetFileName(f)));
            damage(dir);
            return dir;
        }

        var flipped = Variant("byte", d => { var p = Path.Combine(d, BackupSet.SyncFile); var b = File.ReadAllBytes(p); b[^100] ^= 0x5a; File.WriteAllBytes(p, b); });
        Assert.Contains(BackupSet.Verify(flipped), p => p.Contains("não confere com o manifesto"));

        var edited = Variant("manifesto", d =>
        {
            var p = Path.Combine(d, BackupSet.ManifestFile);
            var json = JsonNode.Parse(File.ReadAllText(p))!;
            json["spaces"]![0]!["head"] = 999;
            File.WriteAllText(p, json.ToJsonString());
        });
        Assert.Contains(BackupSet.Verify(edited), p => p.Contains("conteúdo não confere"));

        var missing = Variant("faltando", d => File.Delete(Path.Combine(d, BackupSet.AuthzFile)));
        Assert.Contains(BackupSet.Verify(missing), p => p.Contains("ausente"));

        var unlisted = Variant("sem-entrada", d =>
        {
            var path = Path.Combine(d, BackupSet.ManifestFile);
            var json = JsonNode.Parse(File.ReadAllText(path))!;
            var files = json["files"]!.AsArray();
            files.Remove(files.Single(f => (string)f!["name"]! == BackupSet.AuthzFile));
            File.WriteAllText(path, json.ToJsonString());
        });
        Assert.Contains(BackupSet.Verify(unlisted), p => p.Contains("ausente do manifesto"));

        var newer = Variant("esquema", d =>
        {
            var p = Path.Combine(d, BackupSet.SyncFile);
            using (var c = new SqliteConnection($"Data Source={p};Pooling=False"))
            {
                c.Open();
                using var cmd = c.CreateCommand(); cmd.CommandText = "UPDATE meta SET v='2' WHERE k='schema'"; cmd.ExecuteNonQuery();
            }
            var m = Path.Combine(d, BackupSet.ManifestFile);                         // re-sign the file so only the schema is wrong
            var json = JsonNode.Parse(File.ReadAllText(m))!;
            var entry = json["files"]!.AsArray().First(f => (string)f!["name"]! == BackupSet.SyncFile)!;
            entry["bytes"] = new FileInfo(p).Length;
            using (var f = File.OpenRead(p)) entry["sha256"] = Convert.ToHexString(SHA256.HashData(f)).ToLowerInvariant();
            File.WriteAllText(m, json.ToJsonString());
        });
        Assert.Contains(BackupSet.Verify(newer), p => p.Contains("mais novo"));
        var store = Path.Combine(NewDir("store"), "eco-sync.db");
        Directory.CreateDirectory(Path.GetDirectoryName(store)!);
        File.Copy(Path.Combine(newer, BackupSet.SyncFile), store);
        Assert.Throws<InvalidOperationException>(() => new SyncStore(store, 1024));     // this program refuses to open a newer format
        Assert.Throws<BackupException>(() => BackupSet.Restore(newer, Path.Combine(NewDir("r"), "s.db"), Path.Combine(NewDir("r"), "a.db")));

        Assert.Equal(1, BackupCommand.Run(h.DbPath, authzPath, ["verify", flipped], TextWriter.Null, TextWriter.Null));
        Assert.Equal(64, BackupCommand.Run(h.DbPath, authzPath, ["verify"], TextWriter.Null, TextWriter.Null));
    }

    [Fact]
    public async Task RestoreNeverOverwrites_AndCarriesRevocationsMadeAfterTheBackup()
    {
        await using var h = await TestHost.StartAsync();
        var authzPath = Path.Combine(h.Dir, "authz.db");
        var authz = new SqliteAuthorization(authzPath);
        authz.RevokeToken("jti-antes");
        await Write(h, "y", 3);
        var set = NewDir("conjunto");
        BackupSet.Create(h.DbPath, authzPath, set);
        Assert.Throws<BackupException>(() => BackupSet.Create(h.DbPath, authzPath, set));       // the destination is not empty

        authz.RevokeSession("sid-depois");                                                     // after the backup

        Assert.Throws<BackupException>(() => BackupSet.Restore(set, h.DbPath, Path.Combine(NewDir("a"), "a.db")));   // live file: refused
        Assert.True(File.Exists(h.DbPath));

        var target = NewDir("novo");
        var sync = Path.Combine(target, "eco-sync.db"); var az = Path.Combine(target, "eco-sync-authz.db");
        var r = BackupSet.Restore(set, sync, az, carryRevocationsFrom: authzPath);
        Assert.Equal(1, r.RevocationsCarried);                                                  // only the one the set did not have
        var back = new SqliteAuthorization(az);
        Assert.True(back.IsRevoked("x", "sid-depois", null));
        Assert.True(back.IsRevoked("x", null, "jti-antes"));
        using var store = new SyncStore(sync, 1024);                                            // the restored history opens normally
    }
}
