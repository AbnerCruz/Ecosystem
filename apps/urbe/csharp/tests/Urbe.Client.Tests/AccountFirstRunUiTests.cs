#if NUMA_IDENTITY_PILOT
using System.Net;
using System.Net.Http.Json;
using Avalonia.Controls;
using Avalonia.Threading;
using Ecosystem.Identity.Client;
using Urbe.Client;
using Urbe.Core;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task AccountFirstRun_ExplicitConnectPostsActivationWithoutImplicitLoginOrActivationMenu()
        => Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "numa-onboard-" + Guid.NewGuid().ToString("N"));
            var legacy = Directory.CreateDirectory(Path.Combine(root, "legacy")).FullName;
            File.WriteAllText(Path.Combine(legacy, "Local.md"), "# Fica somente local");
            var issuer = new Uri("https://identity.invalid/realms/abi");
            var callback = new Uri("https://identity.invalid/numa/callback");
            using var identity = new HttpClient(new FirstRunIssuer(issuer));
            var syncHandler = new FirstRunDeniedSync();
            using var sync = new HttpClient(syncHandler);
            int browser = 0;
            var device = new NumaDeviceLogin(identity, issuer, "numa-test", "sync-numa-test", callback,
                new MemoryRefreshTokenStore(), (url, ct) =>
                {
                    browser++; var query = System.Web.HttpUtility.ParseQueryString(url.Query);
                    Assert.Equal("openid", query["scope"]);
                    return Task.FromResult(new Uri(callback + "?code=test&state=" + query["state"]));
                }, () => true, () => {}, discovery: new NumaSyncDiscovery(
                    new Uri("https://sync.invalid/"), "test-instance", Path.Combine(root, "private"), sync));
            var savedDevice = MainView.DeviceLogin;
            MainView.DeviceLogin = device;
            var managed = new FirstRunManagedFolder(root, legacy);
            var view = new MainView(managed) { OffersFirstRun = true };
            view.Customization.Device = new MemoryDeviceStore();
            var window = new Window { Width = 412, Height = 860, Content = view };
            window.Show();
            try
            {
                await view.InitializeAsync(); await Settle(window, view);
                Assert.True(view.FirstRun.IsVisible); Assert.Equal(0, browser);
                Snapshot(window, "abi-final-412-onboarding-pasta.png");
                Click(Named(view.FirstRun, "Escolher pasta"));
                await UiWait.UntilAsync(() => view.FirstRun.Step == 1, "pasta", 5000, () => Dispatcher.UIThread.RunJobs());
                Assert.Equal(0, browser); Assert.Empty(syncHandler.Requests);
                Assert.Equal(1, managed.ManagedPicks); Assert.Equal(0, managed.LegacyPicks);
                Assert.True(Directory.Exists(Path.Combine(root, "Numa", "Local")));
                await Settle(window,view);
                Snapshot(window, "abi-final-412-onboarding-conectar.png");
                Click(Named(view.FirstRun, "Conectar"));
                await UiWait.UntilAsync(() => syncHandler.Requests.Count == 1 && !view.FirstRun.IsConnectingAccount,
                    "ativação", 5000, () => Dispatcher.UIThread.RunJobs());
                Assert.Equal(1, browser); Assert.Equal(new[] { "POST /eco-sync/v1/me/vault/activate" }, syncHandler.Requests);
                Assert.True(view.FirstRun.IsVisible);
                view.ResumeDeviceLogin(); await view.AccountStartup;
                Assert.Equal(1, browser); Assert.Single(syncHandler.Requests);
                Click(Named(view.FirstRun, "Continuar offline")); Assert.False(view.FirstRun.IsVisible);
                var saved = await view.CreateNoteInNotesAsync("Offline", contentFor: _ => Task.FromResult<string?>("# salvo sem rede"), open: false);
                Assert.NotNull(saved); Assert.Equal("# salvo sem rede", File.ReadAllText(Path.Combine(root, "Numa", "Local", saved!)));
                Assert.Equal("# Fica somente local", File.ReadAllText(Path.Combine(legacy, "Local.md")));
                return true;
            }
            finally
            {
                window.Close(); MainView.DeviceLogin = savedDevice; try { Directory.Delete(root, true); } catch (IOException) { }
            }
        }, CancellationToken.None));

    [Fact]
    public async Task AccountFirstRun_OldPhysicalFolderCanBeOpenedLocalOnlyWithoutAdoptingCloudAccount()
        => Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "numa-reinstall-" + Guid.NewGuid().ToString("N"));
            var old = Directory.CreateDirectory(Path.Combine(root, "Numa", "Conta-antiga")).FullName;
            File.WriteAllText(Path.Combine(old, "Nota.md"), "# não sincronizada");
            var issuer = new Uri("https://identity.invalid/realms/abi");
            using var identity = new HttpClient(new FirstRunIssuer(issuer));
            var wire = new FirstRunDeniedSync();
            using var sync = new HttpClient(wire);
            var device = new NumaDeviceLogin(identity, issuer, "numa-test", "sync-numa-test",
                new Uri("https://identity.invalid/numa/callback"), new MemoryRefreshTokenStore(),
                (_, _) => throw new InvalidOperationException("Não abrir login durante recuperação local."),
                () => true, () => {}, discovery: new NumaSyncDiscovery(new Uri("https://sync.invalid/"),
                    "test-instance", Path.Combine(root,"private"),sync));
            var savedDevice = MainView.DeviceLogin; MainView.DeviceLogin = device;
            var managed = new FirstRunManagedFolder(root, old);
            var view = new MainView(managed) { OffersFirstRun = true };
            view.Customization.Device = new MemoryDeviceStore();
            var window = new Window { Width = 412, Height = 860, Content = view }; window.Show();
            try
            {
                await view.InitializeAsync(); await Settle(window, view);
                Click(Named(view.FirstRun, "Abrir pasta existente (somente local)"));
                await UiWait.UntilAsync(() => !view.FirstRun.IsVisible, "pasta anterior aberta", 5000, () => Dispatcher.UIThread.RunJobs());
                Assert.Equal(1, managed.LegacyPicks); Assert.Equal(0, managed.ManagedPicks);
                Assert.Empty(wire.Requests); Assert.False(device.HasSession);
                Assert.Equal("# não sincronizada", view.Documents!.Get("Nota.md")!.Content);
                var copied = await view.CreateNoteInNotesAsync("Mais local", contentFor: _ => Task.FromResult<string?>("# continua local"), open: false);
                Assert.NotNull(copied); Assert.Equal("# continua local", File.ReadAllText(Path.Combine(old, copied!)));
                Assert.Empty(wire.Requests);
                return true;
            }
            finally { window.Close(); MainView.DeviceLogin = savedDevice; try { Directory.Delete(root, true); } catch (IOException) { } }
        }, CancellationToken.None));

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task AccountFirstRun_NetworkReturnRetriesOnlyOriginalAuthenticatedSelection(bool changeFolder, bool stableNetwork)
        => Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "numa-activate-reconnect-" + Guid.NewGuid().ToString("N"));
            var legacy = Directory.CreateDirectory(Path.Combine(root, "legacy")).FullName;
            var issuer = new Uri("https://identity.invalid/realms/abi");
            var callback = new Uri("https://identity.invalid/numa/callback");
            using var identity = new HttpClient(new FirstRunIssuer(issuer));
            var syncHandler = new FirstRunDeniedSync(failTransientFirst: true);
            using var sync = new HttpClient(syncHandler);
            int browser = 0;
            var device = new NumaDeviceLogin(identity, issuer, "numa-test", "sync-numa-test", callback,
                new MemoryRefreshTokenStore(), (url, ct) =>
                {
                    browser++;
                    var query = System.Web.HttpUtility.ParseQueryString(url.Query);
                    return Task.FromResult(new Uri(callback + "?code=test&state=" + query["state"]));
                }, () => true, () => {}, discovery: new NumaSyncDiscovery(
                    new Uri("https://sync.invalid/"), "test-instance", Path.Combine(root, "private"), sync));
            var savedDevice = MainView.DeviceLogin;
            var oldActive = UrbeApp.ActiveView;
            var active = typeof(UrbeApp).GetProperty(nameof(UrbeApp.ActiveView))!;
            MainView.DeviceLogin = device;
            var managed = new FirstRunManagedFolder(root, legacy);
            var view = new MainView(managed) { OffersFirstRun = true };
            view.Customization.Device = new MemoryDeviceStore();
            active.SetValue(null, view);
            var window = new Window { Width = 412, Height = 860, Content = view };
            window.Show();
            try
            {
                await view.InitializeAsync(); await Settle(window, view);
                Click(Named(view.FirstRun, "Escolher pasta"));
                await UiWait.UntilAsync(() => view.FirstRun.Step == 1, "pasta", 5000, () => Dispatcher.UIThread.RunJobs());
                if (stableNetwork) view.NotifyTableNetworkAvailable();
                Click(Named(view.FirstRun, "Conectar"));
                await UiWait.UntilAsync(() => syncHandler.Requests.Count == 1 && !view.FirstRun.IsConnectingAccount,
                    "falha temporária", 5000, () => Dispatcher.UIThread.RunJobs());
                Assert.True(view.FirstRun.ConnectionPending?.Invoke() == true);
                Assert.Equal(1, browser);
                if (!stableNetwork) view.NotifyTableNetworkLost();
                if (changeFolder)
                {
                    await view.OpenVaultAsync();
                    Assert.False(view.FirstRun.ConnectionPending?.Invoke() == true);
                }
                if (!stableNetwork)
                {
                    view.NotifyTableNetworkAvailable(); view.NotifyTableNetworkAvailable(); view.NotifyTableNetworkAvailable();
                }
                if (!changeFolder)
                    await UiWait.UntilAsync(() => syncHandler.Requests.Count == 2 && view.AccountStartup.IsCompleted,
                        "retomada", 5000, () => Dispatcher.UIThread.RunJobs());
                await Task.Delay(stableNetwork && changeFolder ? 2400 : 150); Dispatcher.UIThread.RunJobs();
                Assert.Equal(changeFolder ? 1 : 2, syncHandler.Requests.Count);
                Assert.All(syncHandler.Requests, request => Assert.Equal("POST /eco-sync/v1/me/vault/activate", request));
                Assert.Equal(1, browser);
                Assert.False(view.FirstRun.ConnectionPending?.Invoke() == true);
                view.NotifyTableNetworkAvailable(); await Task.Delay(150); Dispatcher.UIThread.RunJobs();
                Assert.Equal(changeFolder ? 1 : 2, syncHandler.Requests.Count);
                return true;
            }
            finally
            {
                window.Close(); active.SetValue(null, oldActive); MainView.DeviceLogin = savedDevice;
                try { Directory.Delete(root, true); } catch (IOException) { }
            }
        }, CancellationToken.None));

    private sealed class FirstRunManagedFolder(string root, string legacy, IManagedNumaFolderHost? accountHost = null, string displayParent = "Documentos de teste") : IManagedNumaFolderHost, ISessionNoteStorage
    {
        private FolderVaultStorage? _inner;
        public int ManagedPicks, LegacyPicks;
        public bool IsConnected => _inner?.IsConnected == true;
        public string? VaultDisplayPath => _inner?.Folder is { } p ? displayParent + " / " + Path.GetRelativePath(root,p).Replace(Path.DirectorySeparatorChar.ToString(), " / ") : null;
        public string? AtlasVaultSessionKey => _inner?.AtlasVaultSessionKey;
        public bool HasManagedNumaFolder => ManagedPicks > 0 && IsConnected;
        public Task<VaultSnapshot?> PickNewNumaFolderAsync(CancellationToken token, bool replaceRemembered = false)
        {
            ManagedPicks++; var folder = Path.Combine(root, "Numa", "Local"); Directory.CreateDirectory(folder);
            _inner = new FolderVaultStorage(_ => Task.FromResult<string?>(folder), Path.Combine(root, "chosen.json"));
            return _inner.PickAsync(token);
        }
        public Task<VaultSnapshot?> PickAsync(CancellationToken cancellationToken = default)
        {
            LegacyPicks++; _inner = new FolderVaultStorage(_ => Task.FromResult<string?>(legacy), Path.Combine(root, "chosen.json"));
            return _inner.PickAsync(cancellationToken);
        }
        public Task<VaultSnapshot?> RestoreAsync(CancellationToken cancellationToken = default) => Task.FromResult<VaultSnapshot?>(null);
        public Task<VaultSnapshot?> ReloadAsync(CancellationToken cancellationToken = default) => _inner!.ReloadAsync(cancellationToken);
        public Task<IReadOnlyList<string>> ListFilePathsAsync(CancellationToken cancellationToken = default) => _inner!.ListFilePathsAsync(cancellationToken);
        public Task<IReadOnlyList<string>?> ListFolderPathsAsync(CancellationToken cancellationToken = default) => _inner!.ListFolderPathsAsync(cancellationToken);
        public Task SaveExistingNoteAsync(string path, string content, CancellationToken cancellationToken = default) => _inner!.SaveExistingNoteAsync(path, content, cancellationToken);
        public Task CreateTextFileAsync(string path, string content, CancellationToken cancellationToken = default) => _inner!.CreateTextFileAsync(path, content, cancellationToken);
        public Task SaveExistingTextFileAsync(string path, string content, CancellationToken cancellationToken = default) => _inner!.SaveExistingTextFileAsync(path, content, cancellationToken);
        public Task CreateInSessionAsync(string vaultKey, string path, string content, CancellationToken cancellationToken) => _inner!.CreateInSessionAsync(vaultKey, path, content, cancellationToken);
        public Task CreateDirectoryAsync(string path, CancellationToken cancellationToken = default) => _inner!.CreateDirectoryAsync(path, cancellationToken);
        public Task SaveNotesRecordAsync(string json, CancellationToken cancellationToken = default) => _inner!.SaveNotesRecordAsync(json, cancellationToken);
        public Task<ManagedNumaContent> OpenAccountContentAsync(string? recordedSelection, string newFolderName, CancellationToken token) =>
            accountHost?.OpenAccountContentAsync(recordedSelection, newFolderName, token) ?? throw new NotSupportedException("Conta recusada");
    }
    private sealed class FirstRunIssuer(Uri issuer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("identity.invalid", request.RequestUri!.Host);
            object payload = request.RequestUri.AbsolutePath.EndsWith("openid-configuration", StringComparison.Ordinal)
                ? new { issuer = issuer.AbsoluteUri, authorization_endpoint = "https://identity.invalid/auth",
                    token_endpoint = "https://identity.invalid/token", revocation_endpoint = "https://identity.invalid/revoke",
                    jwks_uri = "https://identity.invalid/jwks", code_challenge_methods_supported = new[] { "S256" } }
                : new { access_token = "synthetic", token_type = "Bearer", expires_in = 300, refresh_token = "rotated" };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(payload) });
        }
    }
    private sealed class FirstRunDeniedSync(bool failTransientFirst = false) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("sync.invalid", request.RequestUri!.Host);
            Assert.Equal("synthetic", request.Headers.Authorization?.Parameter);
            Requests.Add(request.Method + " " + request.RequestUri.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(failTransientFirst && Requests.Count == 1 ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.Forbidden));
        }
    }
}
#endif
