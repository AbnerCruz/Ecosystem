using System.Runtime.InteropServices;
using System.Text.Json;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Lunet.Ai;
using Lunet.Client;
using Lunet.Client.Shell;
using Lunet.Client.Views;
using Lunet.Core;
using Lunet.Desktop;

namespace Lunet.Tests;

/// <summary>LUN-R39: migration, session fallback, fail-closed reads, and vault CRUD.</summary>
public sealed class SecretVaultTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lunet-secrets-" + Guid.NewGuid().ToString("N"));

    public SecretVaultTests() => Directory.CreateDirectory(_root);

    public void Dispose() => TempDirectory.Delete(_root);

    /// <summary>Faithful fake: absence is null, read failures throw, writes and deletes can fail.</summary>
    private sealed class FakeVault : ISecretVault
    {
        public Dictionary<string, string> Values { get; } = new(StringComparer.Ordinal);
        public bool FailSet { get; set; }
        public bool FailGet { get; set; }
        public bool FailDelete { get; set; }
        public bool CorruptWrites { get; set; }
        public bool FailSetAfterProbe { get; set; }
        /// <summary>When set with <see cref="FailGet"/>, Get succeeds only for names written after FailGet turned on (verify-after-write).</summary>
        public bool AllowVerifyAfterSet { get; set; }
        private readonly HashSet<string> _readableAfterWrite = new(StringComparer.Ordinal);

        public string? Get(string name)
        {
            if (FailGet && !(AllowVerifyAfterSet && _readableAfterWrite.Contains(name)))
                throw new InvalidOperationException("cofre ilegível");
            return Values.TryGetValue(name, out var v) ? v : null;
        }

        public void Set(string name, string value)
        {
            if (FailSet || (FailSetAfterProbe && !name.StartsWith("lunet.secrets.probe.", StringComparison.Ordinal)))
                throw new IOException("cofre recusou");
            Values[name] = CorruptWrites ? "corrompido" : value;
            if (AllowVerifyAfterSet) _readableAfterWrite.Add(name);
        }

        public void Delete(string name)
        {
            if (FailDelete) throw new InvalidOperationException("cofre recusou apagar");
            Values.Remove(name);
            _readableAfterWrite.Remove(name);
        }
    }

    private string Legacy(params (string Name, string Value)[] entries)
    {
        var path = Path.Combine(_root, "secrets.json");
        File.WriteAllText(path, JsonSerializer.Serialize(entries.ToDictionary(e => e.Name, e => e.Value)));
        return path;
    }

    private string LegacyAccount(string token)
    {
        var path = Path.Combine(_root, "git-account.json");
        new GitAccountStore(path).Save(new GitAccount { Name = "Ana", Email = "a@b.c", Token = token });
        return path;
    }

    private static GitAccount Account(string token) => new() { Name = "Ana", Email = "a@b.c", Token = token };

    [Fact]
    public void FakeVault_Distinguishes_Absence_From_ReadError_And_RoundTrips()
    {
        var vault = new FakeVault();
        Assert.Null(vault.Get("k"));
        vault.Set("k", "v");
        Assert.Equal("v", vault.Get("k"));
        vault.FailGet = true;
        Assert.Throws<InvalidOperationException>(() => vault.Get("k"));
        vault.FailGet = false;
        vault.Delete("k");
        Assert.Null(vault.Get("k"));
    }

    [Fact]
    public void Migration_Success_Deletes_Legacy_File()
    {
        var legacy = Legacy(("lunet.ai.apiKey.openrouter", "chave-ficticia"));
        var vault = new FakeVault();
        var result = SecretVaultMigration.MigrateLegacyFile(legacy, vault, persistent: true);
        Assert.Equal(SecretMigrationStatus.MigratedAndDeleted, result.Status);
        Assert.Equal("chave-ficticia", vault.Get("lunet.ai.apiKey.openrouter"));
        Assert.False(File.Exists(legacy));
    }

    [Fact]
    public void Migration_DoesNotOverwrite_ExistingVaultValue()
    {
        var legacy = Legacy(("a", "arquivo"));
        var vault = new FakeVault();
        vault.Set("a", "cofre");
        Assert.Equal(SecretMigrationStatus.MigratedAndDeleted, SecretVaultMigration.MigrateLegacyFile(legacy, vault, true).Status);
        Assert.Equal("cofre", vault.Get("a"));
    }

    [Theory]
    [InlineData("set")]
    [InlineData("get")]
    [InlineData("corrupt")]
    public void Migration_Failure_Preserves_Legacy_File(string failure)
    {
        var legacy = Legacy(("a", "1"));
        var payload = File.ReadAllText(legacy);
        var vault = new FakeVault { FailSet = failure == "set", FailGet = failure == "get", CorruptWrites = failure == "corrupt" };
        var result = SecretVaultMigration.MigrateLegacyFile(legacy, vault, persistent: true);
        Assert.Equal(SecretMigrationStatus.FailedPreserved, result.Status);
        Assert.Equal(payload, File.ReadAllText(legacy));
        Assert.Empty(vault.Values);
    }

    [Fact]
    public void DesktopOpen_WithoutOsVault_UsesSession_AndWritesNoPlaintext()
    {
        var legacy = Path.Combine(_root, "secrets.json");
        var result = DesktopSecretVault.Open(legacy, () => null);
        Assert.Equal(DesktopSecretBackend.Session, result.Backend);
        Assert.Equal(DesktopSecretVault.UnavailableDetail, result.UserWarning);
        result.Vault.Set("k", "segredo-ficticio");
        Assert.Equal("segredo-ficticio", result.Vault.Get("k"));
        Assert.Empty(Directory.EnumerateFileSystemEntries(_root));
    }

    [Fact]
    public void DesktopOpen_BrokenOsVault_FallsBackToSession()
    {
        var result = DesktopSecretVault.Open(Path.Combine(_root, "secrets.json"), () => new FakeVault { FailGet = true });
        Assert.Equal(DesktopSecretBackend.Session, result.Backend);
    }

    [Fact]
    public void DesktopOpen_InjectedOsVault_IsUsed_AndMigrated()
    {
        var legacy = Legacy(("a", "1"));
        var fake = new FakeVault();
        var result = DesktopSecretVault.Open(legacy, () => fake);
        Assert.Equal(DesktopSecretBackend.OperatingSystem, result.Backend);
        Assert.Same(fake, result.Vault);
        Assert.Null(result.UserWarning);
        Assert.Equal(new Dictionary<string, string> { ["a"] = "1" }, fake.Values);
        Assert.False(File.Exists(legacy));
    }

    [Fact]
    public void Session_DeletedAiKey_DoesNotReturn_OnNextLaunch()
    {
        var key = LunetAiSettingsStore.SecretFor("openrouter");
        var other = LunetAiSettingsStore.SecretFor("openai");
        var legacy = Legacy((key, "chave-a"), (other, "chave-b"));
        var settings = Path.Combine(_root, "settings.json");

        var first = new LunetAiSettingsStore(settings, DesktopSecretVault.Open(legacy, () => null).Vault);
        Assert.Equal("chave-a", first.KeyFor("openrouter"));
        first.ClearKey("openrouter");
        Assert.Null(first.KeyFor("openrouter"));

        var next = new LunetAiSettingsStore(settings, DesktopSecretVault.Open(legacy, () => null).Vault);
        Assert.Null(next.KeyFor("openrouter"));
        Assert.Equal("chave-b", next.KeyFor("openai"));
    }

    [Fact]
    public void Session_ReplacedAiKey_IsNeverWritten_AndOldOneDoesNotReturn()
    {
        var key = LunetAiSettingsStore.SecretFor("openrouter");
        var legacy = Legacy((key, "chave-antiga"));
        var session = DesktopSecretVault.Open(legacy, () => null).Vault;
        session.Set(key, "chave-nova");
        Assert.Equal("chave-nova", session.Get(key));
        Assert.False(File.Exists(legacy));
        Assert.Null(DesktopSecretVault.Open(legacy, () => null).Vault.Get(key));
    }

    [Fact]
    public void Session_SharedLegacyAiKey_SurvivesLoading_UntilDeleted()
    {
        var legacy = Legacy((LunetAiSettingsStore.SecretName, "chave-compartilhada"));
        var settings = Path.Combine(_root, "settings.json");
        var first = new LunetAiSettingsStore(settings, DesktopSecretVault.Open(legacy, () => null).Vault);
        Assert.Equal("chave-compartilhada", first.Load().ApiKey);
        Assert.True(File.Exists(legacy));
        first.ClearKey(first.Load().Settings.ProviderId);
        var next = new LunetAiSettingsStore(settings, DesktopSecretVault.Open(legacy, () => null).Vault);
        Assert.Null(next.Load().ApiKey);
    }

    [Fact]
    public void AiSettings_ReadFailure_DoesNotOverwriteKey()
    {
        var vault = new FakeVault();
        var name = LunetAiSettingsStore.SecretFor("openrouter");
        vault.Set(name, "chave-guardada");
        vault.Set(LunetAiSettingsStore.SecretName, "chave-antiga");
        vault.FailGet = true;
        var store = new LunetAiSettingsStore(Path.Combine(_root, "settings.json"), vault);
        _ = store.Load();
        Assert.Throws<InvalidOperationException>(() => store.Save(LunetAiSettings.Default with { Model = "m" }, "outra"));
        Assert.Equal("chave-guardada", vault.Values[name]);
        Assert.False(File.Exists(Path.Combine(_root, "settings.json")));
    }

    [Fact]
    public void GitAccountStore_Persistent_Migrates_AndNeverSerializesToken()
    {
        var path = LegacyAccount("token-ficticio");
        var vault = new FakeVault();
        var store = new GitAccountStore(path, vault, persistSecrets: true);
        Assert.Equal("token-ficticio", store.Load().Token);
        Assert.Equal("token-ficticio", vault.Get(GitAccountStore.TokenSecretName));
        store.Save(Account("token-novo"));
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        Assert.False(json.RootElement.TryGetProperty("Token", out _));
        Assert.Equal("token-novo", store.Load().Token);
    }

    [Fact]
    public void GitAccountStore_WithoutVault_KeepsAndroidFileFormat()
    {
        var path = LegacyAccount("token-ficticio");
        Assert.Equal("token-ficticio", new GitAccountStore(path).Load().Token);
        Assert.DoesNotContain("TokenUnavailable", File.ReadAllText(path));
    }

    [Fact]
    public void GitAccountStore_Session_ChangeAndClear_Stick()
    {
        var path = LegacyAccount("token-legado");
        var session = new SessionSecretVault();
        var store = new GitAccountStore(path, session, persistSecrets: false);
        Assert.Equal("token-legado", store.Load().Token);

        store.Save(Account("token-legado")); // unchanged token keeps the legacy copy for a later migration
        Assert.Contains("token-legado", File.ReadAllText(path));

        store.Save(Account("token-novo"));
        Assert.Equal("token-novo", store.Load().Token);
        Assert.DoesNotContain("token-", File.ReadAllText(path));

        store.Save(Account(""));
        Assert.Equal("", store.Load().Token);
        Assert.Equal("", new GitAccountStore(path, new SessionSecretVault(), persistSecrets: false).Load().Token);
    }

    [Fact]
    public void GitAccountStore_Session_ClearingLegacyToken_Sticks()
    {
        var path = LegacyAccount("token-legado");
        var store = new GitAccountStore(path, new SessionSecretVault(), persistSecrets: false);
        Assert.Equal("token-legado", store.Load().Token);
        store.Save(Account(""));
        Assert.Equal("", store.Load().Token);
        Assert.DoesNotContain("token-legado", File.ReadAllText(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GitAccountStore_MigrationFailure_PreservesFileToken(bool corrupt)
    {
        var path = LegacyAccount("token-legado");
        var vault = new FakeVault { FailSet = !corrupt, CorruptWrites = corrupt };
        var store = new GitAccountStore(path, vault);
        Assert.Equal("token-legado", store.Load().Token);
        Assert.True(store.MigrationPending);
        Assert.Contains("token-legado", File.ReadAllText(path));
        Assert.Empty(vault.Values);
    }

    [Fact]
    public void GitAccountStore_WriteFailure_PreservesFile()
    {
        var path = LegacyAccount("token-legado");
        var before = File.ReadAllText(path);
        var store = new GitAccountStore(path, new FakeVault { FailSet = true });
        Assert.Throws<InvalidOperationException>(() => store.Save(Account("token-novo")));
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Fact]
    public void GitAccountStore_ReadFailure_IsDistinctFromAbsence_AndBlocksSave()
    {
        var path = Path.Combine(_root, "git-account.json");
        var vault = new FakeVault();
        var store = new GitAccountStore(path, vault);
        Assert.Equal("", store.Load().Token);
        store.Save(Account("token-guardado"));
        var before = File.ReadAllText(path);

        vault.FailGet = true;
        Assert.Throws<InvalidOperationException>(() => store.Load());
        var shown = store.LoadForDisplay();
        Assert.True(shown.TokenUnavailable);
        Assert.Equal("Ana", shown.Name);
        Assert.Throws<InvalidOperationException>(() => store.Save(Account("")));
        Assert.Throws<InvalidOperationException>(() => new GitAccountStore(path, vault).Save(Account("")));

        // Even after the vault recovers, a form filled while it was unreadable cannot overwrite it.
        vault.FailGet = false;
        _ = store.Load();
        Assert.Throws<InvalidOperationException>(() => store.Save(shown));
        Assert.Equal("token-guardado", vault.Get(GitAccountStore.TokenSecretName));
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Fact]
    public void GitView_ReadFailure_DisablesSaving_AndKeepsToken()
    {
        UiSession.Run(() =>
        {
            var vault = new FakeVault();
            vault.Set(GitAccountStore.TokenSecretName, "token-guardado");
            vault.FailGet = true;
            var shell = new LunetShell(Path.Combine(_root, "jogos")) { SecretVault = vault, SecretsPersistInOsVault = true };
            var window = new Window { Width = 412, Height = 915, Content = shell };
            window.Show();
            shell.CreateProject();
            var git = shell.WorkspaceView.OpenGit();
            git.Start();
            git.OpenAccount();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var save = git.GetVisualDescendants().OfType<Button>().First(b => b.Name == "SaveAccount");
            Assert.False(save.IsEnabled);
            git.SaveAccount(git.Account);
            Assert.StartsWith("Não foi possível", git.RemoteStatus);
            Assert.Equal("token-guardado", vault.Values[GitAccountStore.TokenSecretName]);
            window.Close();
        });
    }

    [Fact]
    public void SessionSecretsBanner_Persists_AcrossOpenProject_AndOtherErrors()
    {
        UiSession.Run(() =>
        {
            var shell = new LunetShell(Path.Combine(_root, "jogos")) { SecretVault = new SessionSecretVault() };
            var window = new Window { Width = 412, Height = 915, Content = shell };
            window.Show();
            shell.Notifications.Stand(new ShellError(DesktopSecretVault.UnavailableTitle, DesktopSecretVault.UnavailableDetail, [], ShellNotifications.KindSecrets));
            shell.CreateProject();
            shell.OpenProject(shell.Workspace.Projects()[0]);
            // OpenProject must not shrink the standing secrets notice — only Fechar does.
            Assert.Equal(ShellNotifications.KindSecrets, shell.Notifications.Current?.Kind);
            Assert.True(shell.Notifications.IsShowingStanding);
            Assert.False(shell.Notifications.StandingMinimized);
            Assert.Equal(DesktopSecretVault.UnavailableTitle, shell.Notifications.Current?.Title);

            shell.Notifications.Publish(ShellNotifications.KindSave, "Falha", "detalhe");
            Assert.Equal(ShellNotifications.KindSave, shell.Notifications.Current?.Kind);
            shell.Notifications.Dismiss();
            Assert.Equal(ShellNotifications.KindSecrets, shell.Notifications.Current?.Kind);
            Assert.True(shell.Notifications.IsShowingStanding);
            Assert.False(shell.Notifications.StandingMinimized);

            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.True(window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "ErrorBannerClose").IsVisible);
            shell.Notifications.ShrinkStanding();
            Assert.True(shell.Notifications.StandingMinimized);
            Assert.Equal("Segredos só nesta sessão", shell.Notifications.Current?.Title);
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.False(window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "ErrorBannerClose").IsVisible);
            shell.Notifications.Dismiss(); // compact form stays while session mode holds
            Assert.True(shell.Notifications.IsShowingStanding);
            window.Close();
        });
    }

    [Fact]
    public void AiSettingsView_SaysSessionOnly_OnlyForSessionVault()
    {
        UiSession.Run(() =>
        {
            string Text(ISecretVault vault)
            {
                var view = new AiSettingsView(new AiHost(new LunetAiSettingsStore(Path.Combine(_root, "s.json"), vault), _root));
                var window = new Window { Width = 412, Height = 915, Content = view };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var text = string.Join("\n", view.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
                window.Close();
                return text;
            }
            Assert.Contains("só nesta sessão", Text(new SessionSecretVault()));
            var persistent = Text(new FakeVault());
            Assert.Contains("cofre do aparelho", persistent);
            Assert.DoesNotContain("nesta sessão", persistent);
        });
    }

    [Fact]
    public void CaptureDataRoot_NeverUsesTheOsVault()
    {
        UiSession.Run(() =>
        {
            var window = new MainWindow(Path.Combine(_root, "jogos"), Path.Combine(_root, "dados"));
            Assert.IsType<MemorySecretVault>(window.Shell.SecretVault);
            window.Close();
        });
    }

    [Fact]
    public void LinuxNativeImports_ResolveInTheirLibraries()
    {
        Assert.SkipUnless(OperatingSystem.IsLinux(), "Importações nativas do Linux.");
        Assert.SkipUnless(NativeLibrary.TryLoad("libsecret-1.so.0", out _), "libsecret não instalada neste runner.");
#pragma warning disable CA1416
        var imports = typeof(LinuxLibsecretSecretVault)
            .GetMethods(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)
            .Select(m => (m.Name, Import: (DllImportAttribute?)Attribute.GetCustomAttribute(m, typeof(DllImportAttribute))))
            .Where(i => i.Import is not null)
            .ToList();
#pragma warning restore CA1416
        Assert.NotEmpty(imports);
        foreach (var (name, import) in imports)
        {
            var library = NativeLibrary.Load(import!.Value);
            Assert.True(NativeLibrary.TryGetExport(library, name, out _), $"{name} ausente em {import.Value}");
        }
    }

    /// <summary>Set to 1 on a runner that must have a working OS vault: an unavailable vault then fails instead of skipping.</summary>
    private const string RequireOsVaultVariable = "LUNET_REQUIRE_OS_VAULT";

    [Fact]
    public void RealOsVault_RoundTrips_WhenAvailable()
    {
        var opened = DesktopSecretVault.Open(Path.Combine(_root, "secure"), Path.Combine(_root, "secrets.json"));
        if (opened.Backend != DesktopSecretBackend.OperatingSystem)
        {
            Assert.False(Environment.GetEnvironmentVariable(RequireOsVaultVariable) == "1", "Cofre do sistema exigido, mas indisponível.");
            Assert.Skip("Cofre do sistema indisponível neste runner.");
        }
        var vault = opened.Vault;
        var name = "lunet.test." + Guid.NewGuid().ToString("N");
        try
        {
            Assert.Null(vault.Get(name));
            vault.Set(name, "valor-ficticio-ç");
            Assert.Equal("valor-ficticio-ç", vault.Get(name));
            vault.Set(name, "outro-valor");
            Assert.Equal("outro-valor", vault.Get(name));
            vault.Delete(name);
            Assert.Null(vault.Get(name));
            vault.Delete(name);
        }
        finally { vault.Delete(name); }
    }

    private static string Source(string relative)
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relative);
            if (File.Exists(candidate)) return File.ReadAllText(candidate);
        }
        throw new FileNotFoundException(relative);
    }

    [Fact]
    public void AndroidWiring_ReportsKeystorePersistence_InBothAiScreens()
    {
        var activity = Source("src/Lunet.Android/ShellActivity.cs");
        Assert.Contains("SecretsPersistInOsVault = true", activity);
        Assert.Contains("new AndroidKeystoreVault(", activity);
        Assert.DoesNotContain("SecretVault =", activity);

        UiSession.Run(() =>
        {
            // Same shape as ShellActivity: Keystore only behind the AI store, no Git vault.
            var host = new AiHost(new LunetAiSettingsStore(Path.Combine(_root, "ai.json"), new FakeVault()), _root);
            var shell = new LunetShell(Path.Combine(_root, "jogos")) { SecretsPersistInOsVault = true, AiHost = host };
            Assert.True(shell.AiKeyPersistsSecurely);
            Assert.False(shell.SecretsAreSessionOnly);

            var global = new GlobalAiView(shell, host, () => { });
            global.OpenSettings();
            var panel = new AiPanelView(shell);
            panel.Refresh();
            foreach (Control view in new Control[] { global, panel, new SettingsView(shell) })
            {
                var window = new Window { Width = 412, Height = 915, Content = view };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var text = string.Join("\n", view.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text));
                window.Close();
                Assert.True(text.Contains("cofre do aparelho", StringComparison.Ordinal), view.GetType().Name + ": " + text);
                Assert.DoesNotContain("nesta sessão", text);
                Assert.DoesNotContain("indisponível", text);
            }
        });
    }

    [Fact]
    public void GitAccountStore_Session_SavingIdentityOnly_KeepsLegacyToken()
    {
        var path = LegacyAccount("token-legado");
        var store = new GitAccountStore(path, new SessionSecretVault(), persistSecrets: false);
        var account = store.Load();
        account.Name = "Bia";
        store.Save(account);

        Assert.Contains("token-legado", File.ReadAllText(path));
        var reopened = new GitAccountStore(path, new SessionSecretVault(), persistSecrets: false).Load();
        Assert.Equal("Bia", reopened.Name);
        Assert.Equal("token-legado", reopened.Token);
    }

    [Fact]
    public void GitAccountStore_MigrationIoError_PreservesFile_AndReportsPending()
    {
        var path = LegacyAccount("token-legado");
        var before = File.ReadAllText(path);
        Directory.CreateDirectory(path + ".lunet-tmp"); // makes the atomic rewrite fail with an I/O error
        var vault = new FakeVault();
        var store = new GitAccountStore(path, vault);
        Assert.Equal("token-legado", store.Load().Token);
        Assert.True(store.MigrationPending);
        Assert.Equal(before, File.ReadAllText(path));
        Assert.Equal("token-legado", vault.Get(GitAccountStore.TokenSecretName));
    }

    [Fact]
    public void AiMigration_IoError_PreservesFile_AndWarns()
    {
        var legacy = Legacy(("a", "1"));
        var result = DesktopSecretVault.Open(legacy, () => new FakeVault { FailSetAfterProbe = true });
        Assert.Equal(DesktopSecretBackend.OperatingSystem, result.Backend);
        Assert.Equal(SecretMigrationStatus.FailedPreserved, result.Migration.Status);
        Assert.NotNull(result.UserWarning);
        Assert.True(File.Exists(legacy));
    }

    [Fact]
    public void ScreensAndMeasure_UseAnIsolatedDataRoot()
    {
        foreach (var file in new[] { "src/Lunet.Desktop/ShellScreens.cs", "src/Lunet.Desktop/SpikeMeasurement.cs" })
            Assert.Contains("new MainWindow(root, Path.Combine(root, \".data\"))", Source(file));
        Assert.Contains("MemorySecretVault", Source("src/Lunet.Desktop/MainWindow.cs"));
    }

    [Fact]
    [System.Runtime.Versioning.SupportedOSPlatform("linux")]
    public void DesktopOpen_ReportsLockedKeyring_WhenLinuxSaysSo()
    {
        if (!OperatingSystem.IsLinux()) Assert.Skip("LastFailureWasLocked is set by the Linux backend.");
        LinuxLibsecretSecretVault.LastFailureWasLocked = true;
        try
        {
            var result = DesktopSecretVault.Open(Path.Combine(_root, "secrets.json"), () => null);
            Assert.Equal(DesktopSecretBackend.Session, result.Backend);
            Assert.Equal(DesktopSecretVault.LockedDetail, result.UserWarning);
        }
        finally { LinuxLibsecretSecretVault.LastFailureWasLocked = false; }
    }

    [Fact]
    public void GitAccountStore_ReplaceUnavailableToken_WritesNewValue_WhileGetStillFails()
    {
        var path = Path.Combine(_root, "git-account.json");
        var vault = new FakeVault();
        vault.Set(GitAccountStore.TokenSecretName, "token-ilegivel");
        vault.FailGet = true;
        vault.AllowVerifyAfterSet = true; // Get fails until Set; verify-after-write still works
        var store = new GitAccountStore(path, vault);
        var shown = store.LoadForDisplay();
        Assert.True(shown.TokenUnavailable);

        store.Save(new GitAccount
        {
            Name = "Ana", Email = "a@b.c", Token = "token-novo",
            TokenUnavailable = true, ReplaceUnavailableToken = true,
        });
        Assert.Equal("token-novo", vault.Values[GitAccountStore.TokenSecretName]);
        vault.FailGet = false;
        Assert.Equal("token-novo", store.Load().Token);
    }

    [Fact]
    public void GitAccountStore_ReplaceUnavailableToken_RefusesEmpty_AndLeavesVault()
    {
        var path = Path.Combine(_root, "git-account.json");
        var vault = new FakeVault();
        vault.Set(GitAccountStore.TokenSecretName, "token-guardado");
        vault.FailGet = true;
        var store = new GitAccountStore(path, vault);
        _ = store.LoadForDisplay();

        vault.FailGet = false; // vault readable again — empty reconfigure must still refuse and not delete
        var ex = Assert.Throws<InvalidOperationException>(() => store.Save(new GitAccount
        {
            Name = "Ana", Email = "a@b.c", Token = "   ",
            TokenUnavailable = true, ReplaceUnavailableToken = true,
        }));
        Assert.Contains("Informe um token novo", ex.Message, StringComparison.Ordinal);
        Assert.Equal("token-guardado", vault.Get(GitAccountStore.TokenSecretName));
    }

    [Fact]
    public void GitView_OffersReconfigure_WhenTokenUnavailable()
    {
        UiSession.Run(() =>
        {
            var vault = new FakeVault();
            vault.Set(GitAccountStore.TokenSecretName, "token-guardado");
            vault.FailGet = true;
            var shell = new LunetShell(Path.Combine(_root, "jogos")) { SecretVault = vault, SecretsPersistInOsVault = true };
            var window = new Window { Width = 412, Height = 915, Content = shell };
            window.Show();
            shell.CreateProject();
            var git = shell.WorkspaceView.OpenGit();
            git.Start();
            git.OpenAccount();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var reconfigure = git.GetVisualDescendants().OfType<Button>().First(b => b.Name == "ReconfigureToken");
            reconfigure.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var secret = git.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "AccountToken");
            var save = git.GetVisualDescendants().OfType<Button>().First(b => b.Name == "SaveAccount");
            Assert.True(secret.IsEnabled);
            Assert.True(save.IsEnabled);

            // Empty field must refuse and leave the vault alone (even if Get recovers).
            vault.FailGet = false;
            secret.Text = "";
            save.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Contains("Informe um token novo", git.RemoteStatus ?? "", StringComparison.Ordinal);
            Assert.Equal("token-guardado", vault.Get(GitAccountStore.TokenSecretName));
            Assert.DoesNotContain("Conta salva", git.RemoteStatus ?? "", StringComparison.Ordinal);

            // Reading still fails until Set; a real new token is accepted (still in reconfigure mode).
            vault.FailGet = true;
            vault.AllowVerifyAfterSet = true;
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            secret = git.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "AccountToken");
            save = git.GetVisualDescendants().OfType<Button>().First(b => b.Name == "SaveAccount");
            secret.Text = "token-reconfigurado";
            save.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.Equal("token-reconfigurado", vault.Values[GitAccountStore.TokenSecretName]);
            Assert.Equal("Conta salva.", git.RemoteStatus);
            window.Close();
        });
    }

    [Fact]
    public void GitAccountStore_ClearLegacyIoError_PreservesFile_AndSurfaces()
    {
        var path = LegacyAccount("token-legado");
        var before = File.ReadAllText(path);
        Directory.CreateDirectory(path + ".lunet-tmp");
        var store = new GitAccountStore(path, new SessionSecretVault(), persistSecrets: false);
        _ = store.Load();
        var ex = Assert.Throws<InvalidOperationException>(() => store.Save(Account("")));
        Assert.Contains("limpar", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Fact]
    public void LoadForDisplay_MigrationIoError_DoesNotBlockOpen()
    {
        var path = LegacyAccount("token-legado");
        Directory.CreateDirectory(path + ".lunet-tmp");
        var vault = new FakeVault();
        vault.Set(GitAccountStore.TokenSecretName, "token-legado"); // already in vault; stripping the file fails
        var store = new GitAccountStore(path, vault);
        var shown = store.LoadForDisplay();
        Assert.Equal("token-legado", shown.Token);
        Assert.False(shown.TokenUnavailable);
        Assert.True(store.MigrationPending);
        Assert.Contains("token-legado", File.ReadAllText(path));
    }
}
