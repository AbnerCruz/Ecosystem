#if NUMA_IDENTITY_PILOT
using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ecosystem.Identity.Client;
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Data.Typed;
using Urbe.Core.Sync;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task AccountFirstRun_ActivatedPhysicalVaultEnqueuesTemplateWhileOffline() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "numa-physical-template-" + Guid.NewGuid().ToString("N"));
            var legacy = Directory.CreateDirectory(Path.Combine(root, "legacy")).FullName;
            File.WriteAllText(Path.Combine(legacy, "Local.md"), "# somente local");
            var issuer = new Uri("https://identity.invalid/realms/abi");
            var callback = new Uri("https://identity.invalid/numa/callback");
            var origin = new Uri("https://sync.invalid/");
            var binding = new NumaTableBinding(
                new TypedSyncAccountScope(issuer.AbsoluteUri, "subject-a", "test-instance", "space-a"),
                origin, "sync-numa-test", "numa-test", "vault-a", "generation-1");
            using var identity = new HttpClient(new FirstRunIssuer(issuer));
            var accepted = new FirstRunAcceptedThenOffline(binding);
            using var sync = new HttpClient(accepted);
            var discovery = new NumaSyncDiscovery(origin, "test-instance", Path.Combine(root, "private"), sync);
            var workspace = discovery.Workspace(binding);
            int browser = 0;
            var device = new NumaDeviceLogin(identity, issuer, "numa-test", "sync-numa-test", callback,
                new MemoryRefreshTokenStore(), (url, ct) =>
                {
                    browser++;
                    var query = System.Web.HttpUtility.ParseQueryString(url.Query);
                    return Task.FromResult(new Uri(callback + "?code=test&state=" + query["state"]));
                }, () => true, () => {}, discovery: discovery);

            const string templatePath = "Modelos/Ficha.md";
            const string template = "# {{titulo}}\n\nNome: {{nome}}\n";
            string? physicalRoot = null;
            // A fake native provider creates one distinct, account-scoped physical folder.
            // Only this synthetic fixture seeds a template before the initial native read.
            var accountHost = new ManagedAccountWorkspaceTests.FakeHost(root)
            {
                SeedNewContent = folder =>
                {
                    physicalRoot = folder;
                    Directory.CreateDirectory(Path.Combine(folder, "Modelos"));
                    File.WriteAllText(Path.Combine(folder, templatePath), template);
                }
            };
            var managed = new FirstRunManagedFolder(root, legacy, accountHost);
            var previous = MainView.DeviceLogin;
            var priorActive = UrbeApp.ActiveView;
            var active = typeof(UrbeApp).GetProperty(nameof(UrbeApp.ActiveView))!;
            MainView.DeviceLogin = device;
            var view = new MainView(managed) { OffersFirstRun = true };
            view.Customization.Device = new MemoryDeviceStore();
            active.SetValue(null, view);
            // Simulate connectivity disappearing right after POST returns a verified grant.
            // All actual Sync data transport must remain offline in this proof.
            accepted.AfterActivation = view.NotifyTableNetworkLost;
            var window = new Window { Width = 412, Height = 860, Content = view };
            window.Show();
            try
            {
                await view.InitializeAsync();
                await Settle(window, view);
                Click(Named(view.FirstRun, "Escolher pasta"));
                await UiWait.UntilAsync(() => view.FirstRun.Step == 1, "pasta", 5000, () => Dispatcher.UIThread.RunJobs());
                Click(Named(view.FirstRun, "Conectar"));
                await UiWait.UntilAsync(() => !view.FirstRun.IsVisible && view.AccountStartup.IsCompleted,
                    "cofre físico ativado", 8000, () => Dispatcher.UIThread.RunJobs());

                Assert.Equal(1, browser);
                Assert.Equal(1, accountHost.Created);
                Assert.True(workspace.HasPhysicalContent);
                Assert.False(Directory.Exists(workspace.Notes));
                Assert.NotNull(physicalRoot);
                Assert.NotNull(view.AccountNoteCreated); // real BindAccountNotes, not a test callback
                Assert.NotNull(view.Documents!.Get(templatePath));
                Assert.Equal(new[] { "POST /eco-sync/v1/me/vault/activate" }, accepted.Requests);

                var create = view.CreateNoteFromTemplateAsync(templatePath, "Projeto", "");
                await Settle(window, view);
                view.Dialogs.GetVisualDescendants().OfType<TextBox>().Single().Text = "literal {{data}}";
                ClickButtonWithText(view.Dialogs, "Criar nota");
                await create;
                var note = "# Projeto\n\nNome: literal {{data}}\n";
                Assert.Equal(note, File.ReadAllText(Path.Combine(physicalRoot!, "Projeto.md")));
                Assert.Equal(template, File.ReadAllText(Path.Combine(physicalRoot!, templatePath)));
                Assert.False(File.Exists(Path.Combine(root, "Numa", "Local", "Projeto.md")));
                Assert.False(File.Exists(Path.Combine(physicalRoot!, "account.scope")));
                Assert.False(Directory.Exists(Path.Combine(physicalRoot!, "queue")));

                // Real adapter journal + intent and exact persisted note content, all under app-private queue.
                var journal = new AccountNoteJournal(Path.Combine(workspace.Queue, "notes"),
                    workspace.Owner + "/" + binding.HistoryGeneration);
                Assert.Equal(AccountNoteJournalStatus.Pending, journal.Inspect("Projeto.md", note));
                Assert.Empty(new AccountNoteSaveIntent(workspace.Queue, workspace.Owner).Pending());
                Assert.Equal("# somente local", File.ReadAllText(Path.Combine(legacy, "Local.md")));
                Assert.Single(accepted.Requests);
                return true;
            }
            finally
            {
                await view.CloseAccountTablesAsync();
                window.Close();
                active.SetValue(null, priorActive);
                MainView.DeviceLogin = previous;
                try { Directory.Delete(root, true); } catch (IOException) { }
            }
        }, CancellationToken.None));

    private sealed class FirstRunAcceptedThenOffline(NumaTableBinding binding) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public Action? AfterActivation;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("sync.invalid", request.RequestUri!.Host);
            Assert.Equal("synthetic", request.Headers.Authorization?.Parameter);
            var path = request.Method + " " + request.RequestUri.AbsolutePath;
            Requests.Add(path);
            Assert.Equal("POST /eco-sync/v1/me/vault/activate", path);
            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(NumaSyncDiscovery.Encode(binding), Encoding.UTF8, "application/json")
            };
            response.Headers.CacheControl = new CacheControlHeaderValue { NoStore = true };
            AfterActivation?.Invoke(); // no data transport after the granted binding
            return Task.FromResult(response);
        }
    }
}
#endif
