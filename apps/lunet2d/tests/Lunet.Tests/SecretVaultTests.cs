using System.Text.Json;
using Lunet.Ai;
using Lunet.Client.Shell;
using Lunet.Core;
using Lunet.Desktop;

namespace Lunet.Tests;

/// <summary>LUN-R39: migration, session fallback and vault CRUD via a fake store.</summary>
public sealed class SecretVaultTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lunet-secrets-" + Guid.NewGuid().ToString("N"));

    public SecretVaultTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TempDirectory.Delete(_root);

    private sealed class FakeVault : ISecretVault
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);
        public bool FailNextSet { get; set; }
        public string? Get(string name) => Values.TryGetValue(name, out var v) ? v : null;
        public void Set(string name, string value)
        {
            if (FailNextSet) { FailNextSet = false; throw new IOException("cofre recusou"); }
            Values[name] = value;
        }
        public void Delete(string name) => Values.Remove(name);
    }

    private sealed class VerifyMismatchVault : ISecretVault
    {
        public void Set(string name, string value) { }
        public string? Get(string name) => "outro";
        public void Delete(string name) { }
    }

    [Fact]
    public void FakeVault_Supports_Get_Set_Delete()
    {
        var vault = new FakeVault();
        Assert.Null(vault.Get("k"));
        vault.Set("k", "v");
        Assert.Equal("v", vault.Get("k"));
        vault.Delete("k");
        Assert.Null(vault.Get("k"));
    }

    [Fact]
    public void Migration_Success_Deletes_Legacy_File()
    {
        var legacy = Path.Combine(_root, "secrets.json");
        File.WriteAllText(legacy, JsonSerializer.Serialize(new Dictionary<string, string>
        {
            ["lunet.ai.apiKey.openrouter"] = "sk-test",
        }));
        var vault = new FakeVault();
        var result = SecretVaultMigration.MigrateLegacyFile(legacy, vault, persistent: true);
        Assert.Equal(SecretMigrationStatus.MigratedAndDeleted, result.Status);
        Assert.Equal(1, result.EntryCount);
        Assert.Equal("sk-test", vault.Get("lunet.ai.apiKey.openrouter"));
        Assert.False(File.Exists(legacy));
    }

    [Fact]
    public void Migration_WriteFailure_Preserves_Legacy_File()
    {
        var legacy = Path.Combine(_root, "secrets.json");
        var payload = JsonSerializer.Serialize(new Dictionary<string, string> { ["a"] = "1" });
        File.WriteAllText(legacy, payload);
        var vault = new FakeVault { FailNextSet = true };
        var result = SecretVaultMigration.MigrateLegacyFile(legacy, vault, persistent: true);
        Assert.Equal(SecretMigrationStatus.FailedPreserved, result.Status);
        Assert.True(File.Exists(legacy));
        Assert.Equal(payload, File.ReadAllText(legacy));
        Assert.Empty(vault.Values);
    }

    [Fact]
    public void Migration_VerifyMismatch_Preserves_Legacy_File()
    {
        var legacy = Path.Combine(_root, "secrets.json");
        File.WriteAllText(legacy, JsonSerializer.Serialize(new Dictionary<string, string> { ["a"] = "1" }));
        var result = SecretVaultMigration.MigrateLegacyFile(legacy, new VerifyMismatchVault(), persistent: true);
        Assert.Equal(SecretMigrationStatus.FailedPreserved, result.Status);
        Assert.True(File.Exists(legacy));
    }

    [Fact]
    public void Migration_SessionVault_Seeds_Memory_And_Keeps_File()
    {
        var legacy = Path.Combine(_root, "secrets.json");
        File.WriteAllText(legacy, JsonSerializer.Serialize(new Dictionary<string, string> { ["a"] = "1" }));
        var session = new MemorySecretVault();
        var result = SecretVaultMigration.MigrateLegacyFile(legacy, session, persistent: false);
        Assert.Equal(SecretMigrationStatus.SeededSessionKeptFile, result.Status);
        Assert.Equal("1", session.Get("a"));
        Assert.True(File.Exists(legacy));
    }

    [Fact]
    public void DesktopOpen_WithoutOsVault_UsesSession_AndDoesNotWritePlaintext()
    {
        // This Linux agent has no Secret Service in the usual case; Open must not create secrets.json.
        var data = Path.Combine(_root, "data");
        Directory.CreateDirectory(data);
        var legacy = Path.Combine(data, "secrets.json");
        var result = DesktopSecretVault.Open(Path.Combine(data, "secure"), legacy);
        Assert.Equal(DesktopSecretBackend.Session, result.Backend);
        Assert.NotNull(result.UserWarning);
        Assert.False(File.Exists(legacy), "session fallback must not create a plaintext secrets file");
        result.Vault.Set("probe", "x");
        Assert.Equal("x", result.Vault.Get("probe"));
        Assert.False(File.Exists(legacy));
        var secure = Path.Combine(data, "secure");
        Assert.True(!Directory.Exists(secure) || !Directory.EnumerateFileSystemEntries(secure).Any());
    }

    [Fact]
    public void GitAccountVaultStore_Persistent_Migrates_Token_Out_Of_File()
    {
        var path = Path.Combine(_root, "git-account.json");
        new GitAccountStore(path).Save(new GitAccount { Name = "Ana", Email = "a@b.c", Token = "ghp_old" });
        var vault = new FakeVault();
        var loaded = GitAccountVaultStore.Load(path, vault, persistentVault: true);
        Assert.Equal("ghp_old", loaded.Token);
        Assert.Equal("ghp_old", vault.Get(GitAccountVaultStore.TokenSecretName));
        var onDisk = JsonSerializer.Deserialize<GitAccount>(File.ReadAllText(path))!;
        Assert.Equal("", onDisk.Token);
        Assert.DoesNotContain("ghp_old", File.ReadAllText(path));
    }

    [Fact]
    public void GitAccountVaultStore_Session_DoesNotWrite_New_Token_As_Plaintext()
    {
        var path = Path.Combine(_root, "git-account.json");
        new GitAccountStore(path).Save(new GitAccount { Name = "Ana", Email = "a@b.c", Token = "ghp_legacy" });
        var session = new MemorySecretVault();
        GitAccountVaultStore.Save(path, new GitAccount { Name = "Ana", Email = "a@b.c", Token = "ghp_new" },
            session, persistentVault: false);
        Assert.Equal("ghp_new", session.Get(GitAccountVaultStore.TokenSecretName));
        var onDisk = JsonSerializer.Deserialize<GitAccount>(File.ReadAllText(path))!;
        Assert.Equal("ghp_legacy", onDisk.Token); // legacy kept; new token not written as plaintext
        Assert.DoesNotContain("ghp_new", File.ReadAllText(path));
    }

    [Fact]
    public void GitAccountVaultStore_WriteFailure_Preserves_File_Token()
    {
        var path = Path.Combine(_root, "git-account.json");
        new GitAccountStore(path).Save(new GitAccount { Name = "Ana", Email = "a@b.c", Token = "ghp_keep" });
        var vault = new FakeVault { FailNextSet = true };
        Assert.Throws<IOException>(() =>
            GitAccountVaultStore.Save(path, new GitAccount { Name = "Ana", Email = "a@b.c", Token = "ghp_new" },
                vault, persistentVault: true));
        Assert.Contains("ghp_keep", File.ReadAllText(path));
    }

    [Fact]
    public void Shell_Banner_KindSecrets_Is_Stable()
    {
        Assert.Equal("secrets", ShellNotifications.KindSecrets);
        Assert.Equal("secrets", DesktopSecretVault.KindSecrets);
    }
}
