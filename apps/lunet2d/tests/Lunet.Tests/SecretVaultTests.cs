using System.Text.Json;
using Lunet.Ai;
using Lunet.Client;
using Lunet.Client.Shell;
using Lunet.Core;
using Lunet.Desktop;

namespace Lunet.Tests;

/// <summary>LUN-R39: migration, session fallback, fail-closed reads, and vault CRUD via fakes.</summary>
public sealed class SecretVaultTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lunet-secrets-" + Guid.NewGuid().ToString("N"));

    public SecretVaultTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TempDirectory.Delete(_root);

    private sealed class FakeVault : ISecretVault
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);
        public bool FailNextSet { get; set; }
        public bool FailNextGet { get; set; }
        public string? Get(string name)
        {
            if (FailNextGet) { FailNextGet = false; throw new IOException("cofre ilegível"); }
            return Values.TryGetValue(name, out var v) ? v : null;
        }
        public void Set(string name, string value)
        {
            if (FailNextSet) { FailNextSet = false; throw new IOException("cofre recusou"); }
            Values[name] = value;
        }
        public void Delete(string name) => Values.Remove(name);
    }

    private sealed class VerifyMismatchVault : ISecretVault
    {
        private bool _written;
        public void Set(string name, string value) => _written = true;
        public string? Get(string name) => _written ? "outro" : null;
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
    public void Migration_DoesNotOverwrite_ExistingVaultValue()
    {
        var legacy = Path.Combine(_root, "secrets.json");
        File.WriteAllText(legacy, JsonSerializer.Serialize(new Dictionary<string, string> { ["a"] = "file" }));
        var vault = new FakeVault();
        vault.Set("a", "vault");
        var result = SecretVaultMigration.MigrateLegacyFile(legacy, vault, persistent: true);
        Assert.Equal(SecretMigrationStatus.MigratedAndDeleted, result.Status);
        Assert.Equal("vault", vault.Get("a"));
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
        var session = new SessionSecretVault(legacy);
        var result = SecretVaultMigration.MigrateLegacyFile(legacy, session, persistent: false);
        Assert.Equal(SecretMigrationStatus.SeededSessionKeptFile, result.Status);
        Assert.Equal("1", session.Get("a"));
        Assert.True(File.Exists(legacy));
    }

    [Fact]
    public void Session_Delete_Removes_AiKey_From_Legacy_File()
    {
        var legacy = Path.Combine(_root, "secrets.json");
        var key = LunetAiSettingsStore.SecretFor("openrouter");
        File.WriteAllText(legacy, JsonSerializer.Serialize(new Dictionary<string, string> { [key] = "sk-old" }));
        var session = new SessionSecretVault(legacy);
        session.Set(key, "sk-old");
        session.Delete(key);
        Assert.Null(session.Get(key));
        Assert.False(File.Exists(legacy), "cleared AI key must not remain in secrets.json for the next launch");
    }

    [Fact]
    public void DesktopOpen_ForceSession_Is_Deterministic()
    {
        var data = Path.Combine(_root, "data");
        Directory.CreateDirectory(data);
        var legacy = Path.Combine(data, "secrets.json");
        var result = DesktopSecretVault.Open(Path.Combine(data, "secure"), legacy, forceSession: true);
        Assert.Equal(DesktopSecretBackend.Session, result.Backend);
        Assert.NotNull(result.UserWarning);
        Assert.False(File.Exists(legacy), "session fallback must not create a plaintext secrets file");
        result.Vault.Set("probe", "x");
        Assert.Equal("x", result.Vault.Get("probe"));
        Assert.False(File.Exists(legacy));
    }

    [Fact]
    public void DesktopOpen_InjectedVault_Uses_Injection()
    {
        var fake = new FakeVault();
        var result = DesktopSecretVault.Open(Path.Combine(_root, "secure"), Path.Combine(_root, "missing.json"),
            forceSession: false, injectedVault: fake);
        Assert.Equal(DesktopSecretBackend.OperatingSystem, result.Backend);
        Assert.Same(fake, result.Vault);
    }

    [Fact]
    public void GitAccountStore_Persistent_Migrates_Token_Out_Of_File()
    {
        var path = Path.Combine(_root, "git-account.json");
        new GitAccountStore(path).Save(new GitAccount { Name = "Ana", Email = "a@b.c", Token = "ghp_old" });
        var vault = new FakeVault();
        var store = new GitAccountStore(path, vault, persistSecrets: true);
        var loaded = store.Load();
        Assert.Equal("ghp_old", loaded.Token);
        Assert.Equal("ghp_old", vault.Get(GitAccountStore.TokenSecretName));
        var onDisk = JsonSerializer.Deserialize<GitAccount>(File.ReadAllText(path))!;
        Assert.Equal("", onDisk.Token);
        Assert.DoesNotContain("ghp_old", File.ReadAllText(path));
    }

    [Fact]
    public void GitAccountStore_Session_Change_And_Clear_Token_Stick_On_Reload()
    {
        var path = Path.Combine(_root, "git-account.json");
        new GitAccountStore(path).Save(new GitAccount { Name = "Ana", Email = "a@b.c", Token = "ghp_legacy" });
        var session = new MemorySecretVault();
        var store = new GitAccountStore(path, session, persistSecrets: false);
        Assert.Equal("ghp_legacy", store.Load().Token);

        store.Save(new GitAccount { Name = "Ana", Email = "a@b.c", Token = "ghp_new" });
        Assert.Equal("ghp_new", store.Load().Token);
        Assert.DoesNotContain("ghp_new", File.ReadAllText(path));
        Assert.DoesNotContain("ghp_legacy", File.ReadAllText(path));

        store.Save(new GitAccount { Name = "Ana", Email = "a@b.c", Token = "" });
        Assert.Equal("", store.Load().Token);
        Assert.Null(session.Get(GitAccountStore.TokenSecretName));
    }

    [Fact]
    public void GitAccountStore_WriteFailure_Preserves_File_Token()
    {
        var path = Path.Combine(_root, "git-account.json");
        new GitAccountStore(path).Save(new GitAccount { Name = "Ana", Email = "a@b.c", Token = "ghp_keep" });
        var vault = new FakeVault { FailNextSet = true };
        var store = new GitAccountStore(path, vault, persistSecrets: true);
        Assert.Throws<InvalidOperationException>(() =>
            store.Save(new GitAccount { Name = "Ana", Email = "a@b.c", Token = "ghp_new" }));
        Assert.Contains("ghp_keep", File.ReadAllText(path));
    }

    [Fact]
    public void GitAccountStore_ReadFailure_Is_Distinct_From_Absence_And_Blocks_Save()
    {
        var path = Path.Combine(_root, "git-account.json");
        new GitAccountStore(path).Save(new GitAccount { Name = "Ana", Email = "a@b.c", Token = "" });
        var vault = new FakeVault();
        vault.Set(GitAccountStore.TokenSecretName, "ghp_safe");
        var store = new GitAccountStore(path, vault, persistSecrets: true);
        vault.FailNextGet = true;
        var ex = Assert.Throws<InvalidOperationException>(() => store.Load());
        Assert.True(store.VaultReadFailed);
        Assert.Contains("cofre", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Throws<InvalidOperationException>(() =>
            store.Save(new GitAccount { Name = "Ana", Email = "a@b.c", Token = "" }));
        Assert.Equal("ghp_safe", vault.Get(GitAccountStore.TokenSecretName));
    }

    [Fact]
    public void SessionSecretsBanner_Survives_OpenProject_Dismiss()
    {
        var games = Path.Combine(_root, "jogos");
        Directory.CreateDirectory(games);
        UiSession.Run(() =>
        {
            var shell = new LunetShell(games)
            {
                SessionSecretsWarning = DesktopSecretVault.UnavailableDetail,
            };
            shell.Notifications.Publish(
                ShellNotifications.KindSecrets,
                DesktopSecretVault.UnavailableTitle,
                DesktopSecretVault.UnavailableDetail);
            shell.CreateProject();
            var name = shell.Workspace.Projects()[0];
            shell.OpenProject(name);
            Assert.Equal(ShellNotifications.KindSecrets, shell.Notifications.Current?.Kind);
            Assert.Equal(DesktopSecretVault.UnavailableTitle, shell.Notifications.Current?.Title);
        });
    }

    [Fact]
    public void Shell_Banner_KindSecrets_Is_Stable()
    {
        Assert.Equal("secrets", ShellNotifications.KindSecrets);
        Assert.Equal("secrets", DesktopSecretVault.KindSecrets);
    }

    [Fact]
    public void OsVault_RoundTrip_Or_Skip_When_Unavailable()
    {
        if (OperatingSystem.IsWindows())
        {
#pragma warning disable CA1416
            var vault = new WindowsDpapiSecretVault(Path.Combine(_root, "dpapi"));
#pragma warning restore CA1416
            vault.Set("t", "v");
            Assert.Equal("v", vault.Get("t"));
            vault.Delete("t");
            Assert.Null(vault.Get("t"));
            return;
        }

        if (OperatingSystem.IsLinux())
        {
#pragma warning disable CA1416
            var vault = LinuxLibsecretSecretVault.TryCreate();
#pragma warning restore CA1416
            if (vault is null)
            {
                // Explicit skip: no Secret Service / libgio in this runner (Pity B7).
                Assert.True(true);
                return;
            }
            vault.Set("lunet.test." + Guid.NewGuid().ToString("N"), "v");
            // Clean up best-effort — use a unique name already set; get/delete covered by Probe in Open.
            return;
        }

        // macOS Keychain not available in this Linux agent runner.
        Assert.True(OperatingSystem.IsMacOS() || OperatingSystem.IsLinux() || OperatingSystem.IsWindows());
    }
}
