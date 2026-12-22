using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.IdentityModel.Tokens;
using Ecosystem.Sync.Server;
using Microsoft.Data.Sqlite;

namespace Ecosystem.Sync.Tests;

public sealed class NumaVaultOperatorCommandTests : IDisposable
{
    private const string Issuer = "https://issuer.lab.invalid/realms/eco", Audience = "sync-lab";
    private const string Subject = "ana", Space = "space-a", Vault = "vault-a";
    private readonly DirectoryInfo _sandbox = Directory.CreateTempSubdirectory("eco-numa-operator-");

    public void Dispose() => _sandbox.Delete(true);

    private string PathFor(string relative) => Path.Combine(_sandbox.FullName, relative);

    [Fact]
    public async Task OperatorCanResumeAnExistingSetupAfterPreparingEmptyDatabases()
    {
        var root = NumaSyncOffline.CreateStage(_sandbox.FullName);
        var authz = VerifiedSyncHost.AuthorizationPath(root, Issuer, Audience);
        Assert.Equal(0, (await Invoke(root, "prepare")).Code);
        var authority = SqliteAuthorization.OpenExisting(authz);
        Assert.Null(authority.OwnerOf(Space));
        Assert.Empty(authority.For(Subject));
        Assert.Equal(0, UserVersion(authz));
        Assert.Equal(2, (await Invoke(root, "grant-rw", Subject, Space, "operator")).Code);
        Assert.Equal(0, (await Invoke(root, "migrate")).Code);
        Assert.Equal(0, (await Invoke(root, "migrate")).Code);
        Assert.Equal(1, UserVersion(authz));
        Assert.Equal(0, (await Invoke(root, "owner-assign", Subject, Space, "operator")).Code);
        Assert.Equal(0, (await Invoke(root, "owner-assign", Subject, Space, "operator")).Code);
        Assert.Equal(2, (await Invoke(root, "owner-assign", "bea", Space, "operator")).Code);
        Assert.Equal(1, (await Invoke(root, "bind", Subject, Vault, Space, "operator", "--allow-local-edits")).Code);
        Assert.Equal(0, (await Invoke(root, "grant-rw", Subject, Space, "operator")).Code);
        Assert.Equal(64, (await Invoke(root, "bind", Subject, Vault, Space, "operator")).Code);
        Assert.Equal(0, (await Invoke(root, "bind", Subject, Vault, Space, "operator", "--allow-local-edits")).Code);
        Assert.Equal(0, (await Invoke(root, "prepare")).Code);
        Assert.Equal(Vault, new SqliteNumaVaultBindings(authority).FindCanonicalVault(Subject));

        var history = VerifiedSyncHost.HistoryPath(root, Issuer, Audience);
        File.Move(history, history + ".operator-saved");
        Assert.Equal(2, (await Invoke(root, "prepare")).Code);
        Assert.False(File.Exists(history));
        Assert.True(File.Exists(history + ".operator-saved"));
        Assert.Equal(Subject, authority.OwnerOf(Space));
    }

    [Fact]
    public async Task VerifiedRestoreKeepsRealHistoryAndExcludesAnOwnersWithdrawnExplicitGrant()
    {
        var root = NumaSyncOffline.CreateStage(_sandbox.FullName);
        var newRoot = NumaSyncOffline.CreateStage(_sandbox.FullName);
        var copy = PathFor("offsite-fixture");
        var receipt = PathFor("receipt.json");
        foreach (var command in new[]
        {
            new[] { "prepare" }, new[] { "migrate" }, new[] { "owner-assign", Subject, Space, "operator" },
            new[] { "grant-rw", Subject, Space, "operator" },
            new[] { "bind", Subject, Vault, Space, "operator", "--allow-local-edits" }
        })
            Assert.Equal(0, (await Invoke(root, command)).Code);
        var history = VerifiedSyncHost.HistoryPath(root, Issuer, Audience);
        using (var store = new SyncStore(history, 8192))
        {
            var input = new PushRequest
            {
                ReplicaId = "replica-a", OpId = "one", Kind = PushKind.Put, RecordType = "note", RecordId = "note-a",
                Revision = "revision-a", Body = "synthetic text", BodyHash = Wire.Sha256Hex("synthetic text")
            };
            Assert.Equal(PushOutcome.Accepted, store.Push(Space, input, Subject).Outcome);
        }
        var result = await Invoke(root, "backup", copy, receipt);
        Assert.Equal(0, result.Code);
        Assert.Equal(0, (await Invoke(root, "verify-backup", copy, receipt)).Code);
        Assert.Equal(2, (await Invoke(root, "backup", copy, receipt)).Code);
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(receipt));

        var manifest = Path.Combine(copy, BackupSet.ManifestFile);
        var trustedManifest = await File.ReadAllTextAsync(manifest, TestContext.Current.CancellationToken);
        await File.AppendAllTextAsync(manifest, "\n", TestContext.Current.CancellationToken);
        Assert.Equal(2, (await Invoke(root, "verify-backup", copy, receipt)).Code);
        Assert.Equal(2, (await Invoke(root, "restore", copy, receipt, newRoot, "g1", "g2")).Code);
        Assert.Empty(Directory.EnumerateFileSystemEntries(newRoot));
        await File.WriteAllTextAsync(manifest, trustedManifest, TestContext.Current.CancellationToken);
        Assert.Equal(2, (await Invoke(root, "restore", copy, receipt, newRoot, "g1", "g1")).Code);
        Assert.Empty(Directory.EnumerateFileSystemEntries(newRoot));

        Assert.Equal(0, (await Invoke(root, "grant-revoke", Subject, Space)).Code);
        var restored = await Invoke(root, "restore", copy, receipt, newRoot, "g1", "g2");
        Assert.Equal(0, restored.Code);
        Assert.Contains("historyGeneration=g2", restored.Output);
        var originalAuthz = VerifiedSyncHost.AuthorizationPath(root, Issuer, Audience);
        var recoveredAuthz = VerifiedSyncHost.AuthorizationPath(newRoot, Issuer, Audience);
        var recovered = SqliteAuthorization.OpenExisting(recoveredAuthz);
        Assert.Equal(Subject, recovered.OwnerOf(Space));
        Assert.Equal(0, ExplicitGrants(originalAuthz));
        Assert.Equal(0, ExplicitGrants(recoveredAuthz));
        Assert.Null(new SqliteNumaVaultBindings(recovered).FindCanonicalVault(Subject));
        Assert.Equal(VaultBindResult.NoEligibleOwnerGrant,
            new SqliteNumaVaultBindings(recovered).Bind(Subject, "new-vault", Space, "operator", allowLocalEdits: true));
        using var recoveredStore = new SyncStore(VerifiedSyncHost.HistoryPath(newRoot, Issuer, Audience), 8192);
        var note = Assert.Single(recoveredStore.Pull(Space, 0, 10, null)!.Deltas);
        Assert.Equal("note-a", note.RecordId);
        Assert.Equal("synthetic text", note.Body);
        Assert.Equal(Subject, note.Author);
        Assert.Equal(2, (await Invoke(root, "restore", copy, receipt, newRoot, "g1", "g2")).Code);
    }

    [Fact]
    public async Task CheckRequiresExplicitMigrationAndNeverChangesOrCreatesDatabaseFiles()
    {
        var root = NumaSyncOffline.CreateStage(_sandbox.FullName);
        var keyFile = PathFor("public.json");
        using (var key = RSA.Create(2048))
        {
            var publicKey = key.ExportParameters(false);
            File.WriteAllText(keyFile, JsonSerializer.Serialize(new
            {
                keys = new[] { new
                {
                    kty = "RSA", kid = "check", n = Base64UrlEncoder.Encode(publicKey.Modulus),
                    e = Base64UrlEncoder.Encode(publicKey.Exponent)
                } }
            }));
        }

        var args = new[] { "numa-check", root, Issuer, Audience, "numa-lab", "https://sync.lab.invalid/",
            "instance-a", "history-a", keyFile, "http://127.0.0.1:5077" };
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(2, await NumaSyncCommand.RunAsync(args, output, error));
        Assert.Empty(Directory.EnumerateFileSystemEntries(root));

        Assert.Equal(0, (await Invoke(root, "prepare")).Code);
        var authorization = VerifiedSyncHost.AuthorizationPath(root, Issuer, Audience);
        var history = VerifiedSyncHost.HistoryPath(root, Issuer, Audience);
        Assert.Equal(2, await NumaSyncCommand.RunAsync(args, output, error));
        Assert.Equal(0, UserVersion(authorization));
        Assert.Equal(0, (await Invoke(root, "migrate")).Code);

        var beforeAuthority = await File.ReadAllBytesAsync(authorization, TestContext.Current.CancellationToken);
        var beforeHistory = await File.ReadAllBytesAsync(history, TestContext.Current.CancellationToken);
        var beforeFiles = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order().ToArray();
        Assert.Equal(0, (await Invoke(root, "prepare")).Code);
        Assert.Equal(0, await NumaSyncCommand.RunAsync(args, output, error));
        Assert.Equal(beforeFiles, Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Order().ToArray());
        Assert.Equal(beforeAuthority, await File.ReadAllBytesAsync(authorization, TestContext.Current.CancellationToken));
        Assert.Equal(beforeHistory, await File.ReadAllBytesAsync(history, TestContext.Current.CancellationToken));

        var journal = history + "-journal";
        await File.WriteAllTextAsync(journal, "incomplete", TestContext.Current.CancellationToken);
        Assert.Equal(2, await NumaSyncCommand.RunAsync(args, output, error));
        Assert.Equal("incomplete", await File.ReadAllTextAsync(journal, TestContext.Current.CancellationToken));
        File.Delete(journal);
        args[^1] = "http://192.0.2.1:5077";
        Assert.Equal(2, await NumaSyncCommand.RunAsync(args, output, error));
    }

    private static async Task<(int Code, string Output)> Invoke(string root, params string[] command)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var code = await NumaSyncCommand.RunAsync(["numa-vault", root, Issuer, Audience, .. command], output, error);
        return (code, output.ToString() + error);
    }

    private static long UserVersion(string path) => ReadScalar(path, "PRAGMA user_version");
    private static long ExplicitGrants(string path) => ReadScalar(path, "SELECT COUNT(*) FROM grants");

    private static long ReadScalar(string path, string sql)
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            { DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        connection.Open();
        using var query = connection.CreateCommand();
        query.CommandText = sql;
        return (long)query.ExecuteScalar()!;
    }
}
