using Institution.Core.Application;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Tests;

/// <summary>
/// R40 — schema migration with a consistent pre-migration backup (MAI-R40 / F1).
/// Proves upgrade, idempotency, failure isolation, and future-schema rejection.
/// </summary>
public sealed class SchemaMigrationTests
{
    [Fact]
    public void Existing_v1_database_migrates_to_current_with_verifiable_pre_migration_backup()
    {
        var dir = Directory.CreateTempSubdirectory("inst-mig-v1-").FullName;
        try
        {
            var dbPath = Path.Combine(dir, "institution.db");
            SeedVersion1Database(dbPath, out var orgId, out var marker);

            var backupPath = Migrations.PreMigrationBackupPath(dbPath, fromVersion: 1, toVersion: Migrations.Current);
            Assert.False(File.Exists(backupPath));

            var db = new Db(dbPath);
            Assert.Equal(Migrations.Current, ReadSchemaVersion(db));
            Assert.True(File.Exists(backupPath), "pre-migration backup must exist at the deterministic path");
            Assert.Equal(orgId, db.Read(c => (string?)Db.Scalar(c, null, "SELECT id FROM organizations WHERE name=$n", ("$n", "Seed Org"))));
            Assert.Equal(marker, db.Read(c => (string?)Db.Scalar(c, null, "SELECT value FROM settings WHERE key=$k", ("$k", "mig.seed"))));
            Assert.Equal(1L, db.Read(c => Convert.ToInt64(Db.Scalar(c, null, "SELECT COUNT(*) FROM schema_upgrade_log WHERE to_version=$v", ("$v", 2)))));

            // Backup itself is a readable SQLite file still at schema 1 with the same user data.
            using var backup = OpenRaw(backupPath);
            Assert.Equal(1, ReadSchemaVersion(backup));
            Assert.Equal(orgId, (string?)Db.Scalar(backup, null, "SELECT id FROM organizations WHERE name=$n", ("$n", "Seed Org")));
            Assert.Equal(marker, (string?)Db.Scalar(backup, null, "SELECT value FROM settings WHERE key=$k", ("$k", "mig.seed")));
            Assert.Null(Db.Scalar(backup, null, "SELECT name FROM sqlite_master WHERE type='table' AND name='schema_upgrade_log'"));
        }
        finally { TryDelete(dir); }
    }

    [Fact]
    public void Reopening_after_migration_is_idempotent()
    {
        var dir = Directory.CreateTempSubdirectory("inst-mig-idem-").FullName;
        try
        {
            var dbPath = Path.Combine(dir, "institution.db");
            SeedVersion1Database(dbPath, out var orgId, out _);

            var first = new Db(dbPath);
            Assert.Equal(Migrations.Current, ReadSchemaVersion(first));
            Assert.Equal(1L, first.Read(c => Convert.ToInt64(Db.Scalar(c, null, "SELECT COUNT(*) FROM organizations"))));
            Assert.Equal(1L, first.Read(c => Convert.ToInt64(Db.Scalar(c, null, "SELECT COUNT(*) FROM schema_upgrade_log WHERE to_version=2"))));

            var backupPath = Migrations.PreMigrationBackupPath(dbPath, 1, Migrations.Current);
            var backupWriteUtc = File.GetLastWriteTimeUtc(backupPath);

            var second = new Db(dbPath);
            Assert.Equal(Migrations.Current, ReadSchemaVersion(second));
            Assert.Equal(orgId, second.Read(c => (string?)Db.Scalar(c, null, "SELECT id FROM organizations WHERE name=$n", ("$n", "Seed Org"))));
            Assert.Equal(1L, second.Read(c => Convert.ToInt64(Db.Scalar(c, null, "SELECT COUNT(*) FROM organizations"))));
            Assert.Equal(1L, second.Read(c => Convert.ToInt64(Db.Scalar(c, null, "SELECT COUNT(*) FROM schema_upgrade_log WHERE to_version=2"))));

            Assert.Equal(backupWriteUtc, File.GetLastWriteTimeUtc(backupPath));
        }
        finally { TryDelete(dir); }
    }

    [Fact]
    public void Injected_failure_during_migration_keeps_db_and_pre_migration_backup_intact()
    {
        var dir = Directory.CreateTempSubdirectory("inst-mig-fail-").FullName;
        try
        {
            var dbPath = Path.Combine(dir, "institution.db");
            SeedVersion1Database(dbPath, out var orgId, out var marker);

            // Hook runs inside the transaction after ApplyStep's DDL and before Commit,
            // so Rollback must undo schema_upgrade_log and leave schema_version at 1.
            var sawPartialDdl = false;
            var ex = Assert.Throws<InvalidOperationException>(() =>
                new Db(dbPath, Migrations.Current, step =>
                {
                    if (step != 2) return;
                    sawPartialDdl = true;
                    throw new InvalidOperationException("injected migration failure");
                }));
            Assert.Contains("injected migration failure", ex.Message);
            Assert.True(sawPartialDdl, "hook must run after ApplyStep so Rollback is exercised");

            var backupPath = Migrations.PreMigrationBackupPath(dbPath, 1, Migrations.Current);
            Assert.True(File.Exists(backupPath), "pre-migration backup must remain after a failed upgrade");

            using (var live = OpenRaw(dbPath))
            {
                Assert.Equal(1, ReadSchemaVersion(live));
                Assert.Equal(orgId, (string?)Db.Scalar(live, null, "SELECT id FROM organizations WHERE name=$n", ("$n", "Seed Org")));
                Assert.Equal(marker, (string?)Db.Scalar(live, null, "SELECT value FROM settings WHERE key=$k", ("$k", "mig.seed")));
                Assert.Null(Db.Scalar(live, null, "SELECT name FROM sqlite_master WHERE type='table' AND name='schema_upgrade_log'"));
            }

            using (var backup = OpenRaw(backupPath))
            {
                Assert.Equal(1, ReadSchemaVersion(backup));
                Assert.Equal(orgId, (string?)Db.Scalar(backup, null, "SELECT id FROM organizations WHERE name=$n", ("$n", "Seed Org")));
                Assert.Equal(marker, (string?)Db.Scalar(backup, null, "SELECT value FROM settings WHERE key=$k", ("$k", "mig.seed")));
                Assert.Null(Db.Scalar(backup, null, "SELECT name FROM sqlite_master WHERE type='table' AND name='schema_upgrade_log'"));
            }

            // A later open without the hook completes the upgrade from the intact v1 state.
            var recovered = new Db(dbPath);
            Assert.Equal(Migrations.Current, ReadSchemaVersion(recovered));
            Assert.Equal(orgId, recovered.Read(c => (string?)Db.Scalar(c, null, "SELECT id FROM organizations WHERE name=$n", ("$n", "Seed Org"))));
        }
        finally { TryDelete(dir); }
    }

    [Fact]
    public void Pre_migration_snapshot_restores_old_build_compatibility_after_new_schema_is_rejected()
    {
        var dir = Directory.CreateTempSubdirectory("inst-mig-rollback-").FullName;
        try
        {
            var upgradedPath = Path.Combine(dir, "upgraded", "institution.db");
            SeedVersion1Database(upgradedPath, out var orgId, out var marker);

            var upgraded = new Db(upgradedPath);
            Assert.Equal(Migrations.Current, ReadSchemaVersion(upgraded));
            var rejected = Assert.Throws<InvalidOperationException>(() =>
                new Db(upgradedPath, schemaTarget: 1, beforeApplyingStep: null));
            Assert.Contains($"newer than this build (1)", rejected.Message);

            // Operational rollback restores into a distinct root. Prove the snapshot is not
            // merely readable SQLite: an old build ceiling can open and use it unchanged.
            var restoredDir = Path.Combine(dir, "restored");
            Directory.CreateDirectory(restoredDir);
            var restoredPath = Path.Combine(restoredDir, "institution.db");
            File.Copy(Migrations.PreMigrationBackupPath(upgradedPath, 1, Migrations.Current), restoredPath);

            var oldBuild = new Db(restoredPath, schemaTarget: 1, beforeApplyingStep: null);
            Assert.Equal(1, ReadSchemaVersion(oldBuild));
            Assert.Equal(orgId, oldBuild.Read(c => (string?)Db.Scalar(c, null,
                "SELECT id FROM organizations WHERE name=$n", ("$n", "Seed Org"))));
            Assert.Equal(marker, oldBuild.Read(c => (string?)Db.Scalar(c, null,
                "SELECT value FROM settings WHERE key=$k", ("$k", "mig.seed"))));
            Assert.Null(oldBuild.Read(c => Db.Scalar(c, null,
                "SELECT name FROM sqlite_master WHERE type='table' AND name='schema_upgrade_log'")));

            // The portable restored copy can also roll forward again without losing identity.
            var rolledForward = new Db(restoredPath);
            Assert.Equal(Migrations.Current, ReadSchemaVersion(rolledForward));
            Assert.Equal(orgId, rolledForward.Read(c => (string?)Db.Scalar(c, null,
                "SELECT id FROM organizations WHERE name=$n", ("$n", "Seed Org"))));
            Assert.Equal(marker, rolledForward.Read(c => (string?)Db.Scalar(c, null,
                "SELECT value FROM settings WHERE key=$k", ("$k", "mig.seed"))));
        }
        finally { TryDelete(dir); }
    }

    [Fact]
    public void Future_schema_is_rejected_with_explicit_diagnosis()
    {
        var dir = Directory.CreateTempSubdirectory("inst-mig-future-").FullName;
        try
        {
            var dbPath = Path.Combine(dir, "institution.db");
            SeedVersion1Database(dbPath, out _, out _);
            using (var c = OpenRaw(dbPath))
                Db.Exec(c, null, "INSERT INTO schema_version(version) VALUES ($v)", ("$v", Migrations.Current + 7));

            var ex = Assert.Throws<InvalidOperationException>(() => new Db(dbPath));
            Assert.Contains($"newer than this build ({Migrations.Current})", ex.Message);
            Assert.Contains((Migrations.Current + 7).ToString(), ex.Message);
            Assert.Contains("Roll forward or restore a backup", ex.Message);
        }
        finally { TryDelete(dir); }
    }

    [Fact]
    public void Fresh_install_reaches_current_without_pre_migration_backup()
    {
        var dir = Directory.CreateTempSubdirectory("inst-mig-fresh-").FullName;
        try
        {
            var dbPath = Path.Combine(dir, "institution.db");
            var db = new Db(dbPath);
            Assert.Equal(Migrations.Current, ReadSchemaVersion(db));
            Assert.False(Directory.Exists(Migrations.PreMigrationBackupDir(dbPath)));
            // Platform bootstrap path still works on a migrated schema.
            var p = new Platform(new PlatformOptions { DataDir = dir });
            Assert.NotNull(p.PrepareInstall());
        }
        finally { TryDelete(dir); }
    }

    [Fact]
    public void Schema3_retry_preserves_original_and_records_the_exact_recovery_point()
    {
        var dir = Directory.CreateTempSubdirectory("mai-retry-").FullName;
        try
        {
            var path = Path.Combine(dir, "institution.db");
            var old = new Db(path, 2, null);
            old.Write((c, tx) => Db.Exec(c, tx, """
                INSERT INTO missions(id,title,description,created_by,created_at,updated_at)
                VALUES('m','Catálogo','Inicial','p','t','t')
                """));
            var original = Migrations.PreMigrationBackupPath(path, 2, 3);
            Assert.Throws<OperationCanceledException>(() => new Db(path, 3, step => {
                Assert.Equal(3, step);
                Assert.True(File.Exists(original));
                throw new OperationCanceledException("after DDL");
            }));
            Assert.Equal(2, ReadSchemaVersion(old));
            Assert.Null(old.Read(c => Db.Scalar(c, null, "SELECT name FROM sqlite_master WHERE name='mission_guidance'")));
            Assert.Null(old.Read(c => Db.Scalar(c, null, "SELECT 1 FROM schema_upgrade_log WHERE to_version=3")));
            var bytes = File.ReadAllBytes(original);
            old.Write((c, tx) => Db.Exec(c, tx, "UPDATE missions SET description='Revisada',version=2 WHERE id='m'"));
            var current = new Db(path, 3, null);
            Assert.Equal(3, ReadSchemaVersion(current));
            var retry = current.Read(c => (string)Db.Scalar(c, null,
                "SELECT backup_path FROM schema_upgrade_log WHERE to_version=3")!);
            Assert.NotEqual(original, retry);
            Assert.Equal(bytes, File.ReadAllBytes(original));
            foreach (var (file, text) in new[] { (original, "Inicial"), (retry, "Revisada") })
            {
                var restored = Path.Combine(dir, text + ".db");
                File.Copy(file, restored);
                var previous = new Db(restored, 2, null);
                Assert.Equal(2, ReadSchemaVersion(previous));
                Assert.Equal(text, previous.Read(c => Db.Scalar(c, null, "SELECT description FROM missions WHERE id='m'")));
            }
            var error = Assert.Throws<InvalidOperationException>(() => new Db(path, 2, null));
            Assert.Contains("schema 3 is newer than this build (2)", error.Message);
            Assert.Contains("No automatic downgrade", error.Message);
            Assert.Equal("Revisada", current.Read(c => Db.Scalar(c, null, "SELECT content FROM mission_guidance WHERE mission_id='m'")));
            Assert.Empty(Directory.GetFiles(Migrations.PreMigrationBackupDir(path), "*.tmp*"));
        }
        finally { TryDelete(dir); }
    }

    [Fact]
    public void Schema3_snapshot_publish_failure_blocks_migration()
    {
        var dir = Directory.CreateTempSubdirectory("mai-snapshot-").FullName;
        try
        {
            var path = Path.Combine(dir, "institution.db");
            var old = new Db(path, 2, null);
            Directory.CreateDirectory(Migrations.PreMigrationBackupPath(path, 2, 3));
            Assert.ThrowsAny<IOException>(() => new Db(path, 3, null));
            Assert.Equal(2, ReadSchemaVersion(old));
            Assert.Null(old.Read(c => Db.Scalar(c, null, "SELECT name FROM sqlite_master WHERE name='mission_guidance'")));
            Assert.Empty(Directory.GetFiles(Migrations.PreMigrationBackupDir(path), "*.tmp*"));
        }
        finally { TryDelete(dir); }
    }

    static void SeedVersion1Database(string dbPath, out string orgId, out string marker)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(dbPath)!);
        orgId = "org_seed_r40";
        marker = "r40-seed-" + Guid.NewGuid().ToString("N")[..8];
        var seededOrgId = orgId;
        var seededMarker = marker;
        var db = new Db(dbPath, schemaTarget: 1, beforeApplyingStep: null);
        Assert.Equal(1, ReadSchemaVersion(db));
        var now = "2026-12-21T12:00:00Z";
        db.Write((c, tx) =>
        {
            Db.Exec(c, tx, "INSERT INTO settings(key,value) VALUES($k,$v)", ("$k", "mig.seed"), ("$v", seededMarker));
            Db.Exec(c, tx, "INSERT INTO organizations(id,name,description,state,metadata,created_by,created_at,updated_at,version) VALUES($i,$n,'', 'active','{}','owner',$t,$t,1)",
                ("$i", seededOrgId), ("$n", "Seed Org"), ("$t", now));
            return 0;
        });
    }

    static int ReadSchemaVersion(Db db) => db.Read(ReadSchemaVersion);
    static int ReadSchemaVersion(SqliteConnection c) =>
        Convert.ToInt32(Db.Scalar(c, null, "SELECT COALESCE(MAX(version),0) FROM schema_version"));

    static SqliteConnection OpenRaw(string path)
    {
        var c = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = path }.ToString());
        c.Open();
        Db.Exec(c, null, "PRAGMA foreign_keys=ON;");
        return c;
    }

    static void TryDelete(string dir)
    {
        try { Directory.Delete(dir, true); } catch { /* best-effort cleanup */ }
    }
}
