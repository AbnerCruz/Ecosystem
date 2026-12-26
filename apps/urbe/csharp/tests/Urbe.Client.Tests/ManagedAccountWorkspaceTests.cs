#if NUMA_IDENTITY_PILOT
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Sync;
using Urbe.Core.Data.Typed;
using System.Security.Cryptography;
using Xunit;
namespace Urbe.Client.Tests;

public sealed class ManagedAccountWorkspaceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "numa-physical-" + Guid.NewGuid().ToString("N"));
    private CancellationToken Token => TestContext.Current.CancellationToken;
    private NumaWorkspace Workspace(string subject = "a", string generation = "g1")
    {
        var discovery = new NumaSyncDiscovery(new Uri("https://sync.invalid/"), "instance", Path.Combine(_root, "private"));
        return discovery.Workspace(new(new TypedSyncAccountScope("https://identity.invalid/", subject, "instance", "space"),
            new Uri("https://sync.invalid/"), "numa", "numa", "vault", generation));
    }
    [Fact]
    public async Task FreshPhysicalWorkspaceCreatesSeparateContentAndKeepsPrivateAuthority()
    {
        var host = new FakeHost(_root);
        var first = Workspace(); var second = Workspace("b");
        var a = await first.OpenAsync(host, false, Token); var b = await second.OpenAsync(host, false, Token);
        await a.PickAsync(Token); await b.PickAsync(Token); await a.CreateTextFileAsync("nota.md", "# A", Token);
        Assert.NotEqual(a.AtlasVaultSessionKey, b.AtlasVaultSessionKey);
        Assert.False(File.Exists(Path.Combine(b.AtlasVaultSessionKey!, "nota.md")));
        Assert.False(Directory.Exists(first.Notes));
        Assert.True(File.Exists(Path.Combine(first.Root, "account.scope")));
        Assert.False(File.Exists(Path.Combine(a.AtlasVaultSessionKey!, "account.scope")));
        Directory.CreateDirectory(first.Queue); File.WriteAllText(Path.Combine(first.Queue, "pending"), "unsent");
        var resumed = await first.OpenAsync(host, true, Token); await resumed.PickAsync(Token);
        Assert.Equal(a.AtlasVaultSessionKey, resumed.AtlasVaultSessionKey);
        Assert.Equal("# A", File.ReadAllText(Path.Combine(resumed.AtlasVaultSessionKey!, "nota.md")));
        Assert.Equal("unsent", File.ReadAllText(Path.Combine(first.Queue, "pending")));
        Assert.Equal(2, host.Created);
    }
    [Fact]
    public async Task LegacyNeverMovesOnLoginAndGenerationChangeStopsBeforeStorage()
    {
        var (first, host) = await Legacy();
        var reopened = await first.OpenAsync(host, true, Token); await reopened.PickAsync(Token);
        Assert.Equal(first.Notes, reopened.AtlasVaultSessionKey);
        await Assert.ThrowsAsync<NumaScopeChangedException>(() => Workspace(generation: "g2").OpenAsync(host, false, Token));
        Assert.Equal("unsent", File.ReadAllText(Path.Combine(first.Queue, "pending")));
        Assert.Equal(0, host.Created);
    }
    [Fact]
    public async Task RevokedPhysicalSelectionNeverFallsBackToPrivate()
    {
        var first = Workspace(); var host = new FakeHost(_root);
        await first.OpenAsync(host, false, Token); host.Refuse = true;
        await Assert.ThrowsAsync<IOException>(() => first.OpenAsync(host, false, Token));
        await Assert.ThrowsAsync<IOException>(() => first.OpenAsync(null, false, Token));
        Assert.False(Directory.Exists(first.Notes)); Assert.Equal(1, host.Created);
    }
    [Fact]
    public async Task MigrationCopiesEverythingAndSwitchesOnlyAfterTableVerification()
    {
        var (workspace, host) = await Legacy();
        var before = await workspace.OpenAsync(host, true, Token); await before.PickAsync(Token);
        Assert.True(workspace.MatchesMountedStorage(before));
        await workspace.MigrateLegacyContentAsync(host, Token);
        Assert.False(workspace.MatchesMountedStorage(before)); // obsolete mount fails closed even after pointer commit
        Assert.True(workspace.HasPhysicalContent); Assert.False(workspace.HasPendingPhysicalMigration);
        var physical = await workspace.OpenAsync(host, true, Token); await physical.PickAsync(Token);
        Assert.NotEqual(workspace.Notes, physical.AtlasVaultSessionKey);
        Assert.True(workspace.MatchesMountedStorage(physical));
        Assert.Equal("# original", File.ReadAllText(Path.Combine(physical.AtlasVaultSessionKey!, "old.md")));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, File.ReadAllBytes(Path.Combine(physical.AtlasVaultSessionKey!, "anexo.png")));
        Assert.Equal("{}", File.ReadAllText(Path.Combine(physical.AtlasVaultSessionKey!, ".urbe", "history.json")));
        Assert.True(Directory.Exists(Path.Combine(physical.AtlasVaultSessionKey!, "Pasta vazia")));
        Assert.Single(Directory.GetFiles(Path.Combine(physical.AtlasVaultSessionKey!, ".numa-dados"), "*.numa"));
        Assert.Equal("# original", File.ReadAllText(Path.Combine(workspace.Notes, "old.md")));
        Assert.Equal("unsent", File.ReadAllText(Path.Combine(workspace.Queue, "pending")));
        using var tables = SyncedTypedDataStore.OpenForAccount(Path.Combine(workspace.Queue, "tables"), workspace.Binding.Scope);
        Assert.Equal(1, tables.PendingCount);
        Assert.Equal("Caneta", (string?)tables.Get("Estoque", "r1")!.Values["Item"]);
    }
    [Fact]
    public async Task InterruptedMigrationResumesWithoutSwitchingOrChangingSource()
    {
        var (workspace, host) = await Legacy(); host.FailOn = "old.md";
        await Assert.ThrowsAsync<IOException>(() => workspace.MigrateLegacyContentAsync(host, Token));
        Assert.False(workspace.HasPhysicalContent); Assert.True(workspace.HasPendingPhysicalMigration);
        var privateStorage = await workspace.OpenAsync(host, true, Token); await privateStorage.PickAsync(Token);
        Assert.Equal(workspace.Notes, privateStorage.AtlasVaultSessionKey);
        host.FailOn = null; await workspace.MigrateLegacyContentAsync(host, Token);
        Assert.True(workspace.HasPhysicalContent); Assert.Equal(1, host.Created);
        Assert.Equal("unsent", File.ReadAllText(Path.Combine(workspace.Queue, "pending")));
    }
    [Fact]
    public async Task TornDestinationPreservedExplicitRestartUsesNewIdentity()
    {
        var (workspace, host) = await Legacy(); host.FailOn = "old.md"; host.Tear = true;
        await Assert.ThrowsAsync<IOException>(() => workspace.MigrateLegacyContentAsync(host, Token));
        var partial = Assert.Single(Directory.GetDirectories(Path.Combine(_root, "Numa")));
        host.FailOn = null;
        await Assert.ThrowsAsync<IOException>(() => workspace.MigrateLegacyContentAsync(host, Token));
        Assert.False(workspace.HasPhysicalContent);
        workspace.ArchivePendingMigration(); await workspace.MigrateLegacyContentAsync(host, Token);
        Assert.True(workspace.HasPhysicalContent); Assert.Equal(2, host.Created);
        Assert.Equal(new byte[] { (byte)'#' }, File.ReadAllBytes(Path.Combine(partial, "old.md")));
        Assert.Equal("unsent", File.ReadAllText(Path.Combine(workspace.Queue, "pending")));
    }
    [Fact]
    public async Task TableFailureCannotCommitMigrationPointer()
    {
        var (workspace, host) = await Legacy(); host.FailTables = true;
        await Assert.ThrowsAsync<IOException>(() => workspace.MigrateLegacyContentAsync(host, Token));
        Assert.False(workspace.HasPhysicalContent); Assert.True(workspace.HasPendingPhysicalMigration);
        Assert.Equal("# original", File.ReadAllText(Path.Combine(workspace.Notes, "old.md")));
        host.FailTables = false; await workspace.MigrateLegacyContentAsync(host, Token);
        Assert.True(workspace.HasPhysicalContent); Assert.Equal(1, host.Created);
    }
    [Fact]
    public async Task SameSizeAndTimestampReplacementFailsFinalCopyVerification()
    {
        var (workspace, host) = await Legacy();
        var source = await workspace.OpenAsync(null, true, Token); await source.PickAsync(Token);
        var target = await host.OpenAccountContentAsync(null, "verification-only", Token);
        await target.Storage.PickAsync(Token);
        var revision = await ManagedVaultMigration.CopyAndVerifyAsync(source, target.Storage, Token);
        var destination = Path.Combine(target.Storage.AtlasVaultSessionKey!, "anexo.png");
        var modified = File.GetLastWriteTimeUtc(destination);
        File.WriteAllBytes(destination, [4, 3, 2, 1]); // same length and original reported mtime
        File.SetLastWriteTimeUtc(destination, modified);
        await Assert.ThrowsAsync<IOException>(() => ManagedVaultMigration.VerifyStillCurrentAsync(source, target.Storage, revision, Token));
        Assert.False(workspace.HasPhysicalContent);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, File.ReadAllBytes(Path.Combine(workspace.Notes, "anexo.png")));
    }

    [Fact]
    public async Task PostPointerVisualFailureRetiresPrivateMountBeforeRecovery()
        => Assert.True(await HeadlessUiTests.Session.Dispatch<bool>(async () =>
        {
            var (workspace, host) = await Legacy();
            var prior = await workspace.OpenAsync(host, true, Token);
            var oldDevice = MainView.DeviceLogin;
            MainView.DeviceLogin = null;
            var view = new MainView(prior) { OffersFirstRun = false };
            view.Customization.Device = new MemoryDeviceStore();
            var window = new Avalonia.Controls.Window { Width = 412, Height = 860, Content = view };
            window.Show();
            try
            {
                await view.InitializeAsync();
                if (!prior.IsConnected) await view.OpenVaultAsync();
                var mounted = typeof(MainView).GetField("_workspace", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                mounted.SetValue(view, workspace);
                Assert.True(workspace.MatchesMountedStorage(prior));
                await workspace.MigrateLegacyContentAsync(host, Token);
                Assert.False(workspace.MatchesMountedStorage(prior));
                // Simulate a visual transition throwing after the durable pointer
                // switch. Storage/queue authority must already be invalidated.
                await Assert.ThrowsAsync<IOException>(() => view.CompletePhysicalSwitchAsync(workspace, host,
                    () => Task.FromException(new IOException("injected UI refresh failure"))));
                Assert.Null(mounted.GetValue(view));
                Assert.Null(view.Documents);
                var activeStorage = typeof(MainView).GetField("_vault", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
                Assert.Same(host, activeStorage.GetValue(view));
                var recovered = await workspace.OpenAsync(host, true, Token);
                await recovered.PickAsync(Token);
                Assert.True(workspace.MatchesMountedStorage(recovered));
                Assert.False(workspace.MatchesMountedStorage(prior));
                Assert.Equal("# original", File.ReadAllText(Path.Combine(recovered.AtlasVaultSessionKey!, "old.md")));
                Assert.Equal("unsent", File.ReadAllText(Path.Combine(workspace.Queue, "pending")));
                return true;
            }
            finally { window.Close(); MainView.DeviceLogin = oldDevice; }
        }, CancellationToken.None));

    private async Task<(NumaWorkspace, FakeHost)> Legacy()
    {
        var workspace = Workspace(); var legacy = await workspace.OpenAsync(null, false, Token); await legacy.PickAsync(Token);
        await legacy.CreateTextFileAsync("old.md", "# original", Token);
        await legacy.CreateBinaryFileAsync("anexo.png", [1,2,3,4], Token);
        await legacy.CreateDirectoryAsync("Pasta vazia", Token);
        Directory.CreateDirectory(Path.Combine(workspace.Notes, ".urbe")); File.WriteAllText(Path.Combine(workspace.Notes, ".urbe", "history.json"), "{}");
        Directory.CreateDirectory(workspace.Queue); File.WriteAllText(Path.Combine(workspace.Queue, "pending"), "unsent");
        using (var tables = SyncedTypedDataStore.OpenForAccount(Path.Combine(workspace.Queue, "tables"), workspace.Binding.Scope))
            tables.Commit([DataOp.CreateType(new TypeDef("Estoque", 1, [new("Item", FieldKind.Text)])),
                DataOp.Insert("Estoque", new Dictionary<string, object?> { ["Item"] = "Caneta" }, id: "r1")]);
        return (workspace, new FakeHost(_root));
    }
    internal sealed class FakeHost(string root) : IManagedNumaFolderHost
    {
        public int Created; public bool Refuse, Tear, FailTables; public string? FailOn;
        public Action<string>? SeedNewContent;
        public Func<CancellationToken,Task>? BeforeVerify;
        public bool HasManagedNumaFolder => true; public bool IsConnected => true;
        public Task<ManagedNumaContent> OpenAccountContentAsync(string? recordedSelection, string newFolderName, CancellationToken token)
        {
            if (Refuse) throw new IOException("grant revoked");
            var path = Path.Combine(root, "Numa", newFolderName);
            if (recordedSelection == null)
            {
                if (Directory.Exists(path)) throw new IOException("collision");
                Directory.CreateDirectory(path); Created++; SeedNewContent?.Invoke(path);
            }
            else if (recordedSelection != path || !Directory.Exists(path)) throw new IOException("invalid selection");
            return Task.FromResult(new ManagedNumaContent(path, new FakeContent(this, path,
                new FolderVaultStorage(_ => Task.FromResult<string?>(path), Path.Combine(root, newFolderName + "-selection.json")))));
        }
        public Task<VaultSnapshot?> PickNewNumaFolderAsync(CancellationToken token, bool replaceRemembered = false) => throw new NotSupportedException();
        public Task<VaultSnapshot?> PickAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<VaultSnapshot?> RestoreAsync(CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SaveExistingNoteAsync(string path, string content, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task CreateTextFileAsync(string path, string content, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task SaveExistingTextFileAsync(string path, string content, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
    private sealed class FakeContent(FakeHost owner, string path, FolderVaultStorage inner) : IAccountFileStorage, IPhysicalTypedSnapshotStorage
    {
        public bool IsConnected => inner.IsConnected;
        public string? AtlasVaultSessionKey => inner.AtlasVaultSessionKey;
        public string? VaultName => inner.VaultName;
        public string? VaultDisplayPath => "Documentos de teste / Numa / " + Path.GetFileName(path);
        public Task VerifyContentAsync(CancellationToken t) => owner.BeforeVerify?.Invoke(t) ?? Task.CompletedTask;
        public string? PhysicalSnapshotIdentity => path;
        public string? ManagedContentSelection => path;
        public Task<VaultSnapshot?> PickAsync(CancellationToken t = default) => inner.PickAsync(t);
        public Task<VaultSnapshot?> RestoreAsync(CancellationToken t = default) => inner.RestoreAsync(t);
        public Task<VaultSnapshot?> ReloadAsync(CancellationToken t = default) => inner.ReloadAsync(t);
        public Task<VaultSnapshot?> ReloadQuietlyAsync(CancellationToken t = default) => inner.ReloadQuietlyAsync(t);
        public Task<VaultFileRead?> ReadFileAsync(string p, long max, CancellationToken t = default) => inner.ReadFileAsync(p,max,t);
        public Task<IReadOnlyList<string>> ListFilePathsAsync(CancellationToken t = default) => inner.ListFilePathsAsync(t);
        public Task SaveNotesRecordAsync(string json, CancellationToken t = default) => inner.SaveNotesRecordAsync(json,t);
        public Task SaveExistingNoteAsync(string p, string c, CancellationToken t = default) => inner.SaveExistingNoteAsync(p,c,t);
        public Task CreateTextFileAsync(string p, string c, CancellationToken t = default) => inner.CreateTextFileAsync(p,c,t);
        public Task SaveExistingTextFileAsync(string p,string c,CancellationToken t=default) => inner.SaveExistingTextFileAsync(p,c,t);
        public Task CreateInSessionAsync(string k,string p,string c,CancellationToken t) => inner.CreateInSessionAsync(k,p,c,t);
        public Task<IReadOnlyList<VaultFile>> ReadAllFilesAsync(CancellationToken t=default) => inner.ReadAllFilesAsync(t);
        public Task<IReadOnlyList<string>?> ListFolderPathsAsync(CancellationToken t=default) => inner.ListFolderPathsAsync(t);
        public Task CreateDirectoryAsync(string n,CancellationToken t=default) => inner.CreateDirectoryAsync(n,t);
        public async Task CreateMigrationFileAsync(string n, byte[] bytes, CancellationToken t)
        {
            if (owner.FailOn == n) { if (owner.Tear) await inner.CreateMigrationFileAsync(n, bytes[..1], t); throw new IOException("interrupted"); }
            await inner.CreateMigrationFileAsync(n, bytes, t);
        }
        private string FilePath(string id,string n) { if (id!=path) throw new IOException("identity"); PhysicalTableSnapshotPath.Validate(n); return Path.Combine(path,n); }
        public Task<string?> HashPhysicalSnapshotAsync(string id,string n,CancellationToken t)
        { var f=FilePath(id,n); return Task.FromResult(File.Exists(f)?Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(f))):null); }
        public Task CreatePhysicalSnapshotAsync(string id,string n,byte[] snapshot,CancellationToken t)
        { if(owner.FailTables) throw new IOException("table failure"); var f=FilePath(id,n); Directory.CreateDirectory(Path.GetDirectoryName(f)!); File.WriteAllBytes(f,snapshot); return Task.CompletedTask; }
        public Task DeletePhysicalSnapshotIfUnchangedAsync(string id,string n,string sha,CancellationToken t) => Task.CompletedTask;
    }
    public void Dispose() { if(Directory.Exists(_root)) Directory.Delete(_root,true); }
}
#endif
