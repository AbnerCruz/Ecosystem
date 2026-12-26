#if NUMA_IDENTITY_PILOT
using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text;
using System.Text.Json.Nodes;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Ecosystem.Identity.Client;
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Sync;
using Urbe.Core.Data.Typed;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    // Synthetic identity, grant and HTTP wire. The real first-run, managed
    // physical storage, bound session, journals, codec and network callbacks run.
    // The provider barrier prevents any real data request before the test replaces HTTP.
    [Fact]
    public async Task AccountFirstRunFinal_SingleConnectAutoPullOfflineEditAndReconnectReceipt() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var root = Path.Combine(Path.GetTempPath(), "numa-final-first-run-" + Guid.NewGuid().ToString("N"));
            var legacy = Directory.CreateDirectory(Path.Combine(root, "legacy")).FullName;
            File.WriteAllText(Path.Combine(legacy, "Local.md"), "# Nunca enviar automaticamente");
            var issuer = new Uri("https://identity.invalid/realms/abi");
            var callback = new Uri("https://identity.invalid/numa/callback");
            var origin = new Uri("https://sync.invalid/");
            var binding = new NumaTableBinding(new(issuer.AbsoluteUri, "alice", "test-instance", "work"),
                origin, "sync-numa-test", "numa-test", "vault1", "generation1");
            using var identity = new HttpClient(new FirstRunIssuer(issuer));
            var authority = new FirstRunGrantWire(binding);
            using var discoveryHttp = new HttpClient(authority);
            var discovery = new NumaSyncDiscovery(origin, "test-instance", Path.Combine(root, "private"), discoveryHttp);
            var account = discovery.Workspace(binding);
            int browser = 0;
            var device = new NumaDeviceLogin(identity, issuer, "numa-test", "sync-numa-test", callback,
                new MemoryRefreshTokenStore(), (url, ct) =>
                {
                    browser++;
                    var query = System.Web.HttpUtility.ParseQueryString(url.Query);
                    Assert.Equal("openid", query["scope"]);
                    return Task.FromResult(new Uri(callback + "?code=test&state=" + query["state"]));
                }, () => true, () => {}, discovery: discovery);

            var wire = new AttachmentWire();
            const string target = "Pesquisa/Referências/Leituras.md";
            const string initial = "# Leituras\n\nReferências da revisão.\n";
            const string edited = "# Leituras\n\nReferências da revisão.\n\nSalvo sem internet.\n";
            void Seed(string key, string body) => wire.Log.Add(new JsonObject
            {
                ["seq"] = wire.Log.Count + 1,
                ["recordType"] = "numa.note", ["recordId"] = Guid.NewGuid().ToString("D"),
                ["revision"] = SyncRevision.Of(key, body), ["key"] = key, ["body"] = body,
                ["deleted"] = false, ["author"] = "alice"
            });
            Seed("Pesquisa/Objetivos.md", "# Objetivos\n\nUma nota comum do projeto.\n");
            Seed(target, initial);
            Seed("Matemática/curso de calculo/Módulo 1/Aula 01.md", "# Aula 01\n\nVariáveis, unidades e perguntas que podem ser modeladas.\n");
            using var dataHttp = new HttpClient(wire) { BaseAddress = origin };
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            int verify = 0; string? physical = null;
            var host = new ManagedAccountWorkspaceTests.FakeHost(root)
            {
                SeedNewContent = path => physical = path,
                BeforeVerify = ct =>
                {
                    if (Interlocked.Increment(ref verify) != 1) return Task.CompletedTask;
                    started.TrySetResult(); return release.Task.WaitAsync(ct);
                }
            };
            var firstParent = Path.Combine(root, "previous-parent");
            Directory.CreateDirectory(firstParent);
            var managed = new FirstRunManagedFolder(firstParent, legacy, host, "Documentos de teste / Pasta anterior");
            var correct = new FirstRunManagedFolder(root, legacy, host);
            var oldFactory = UrbeApp.VaultStorageFactory;
            UrbeApp.VaultStorageFactory = () => correct;
            var oldDevice = MainView.DeviceLogin; MainView.DeviceLogin = device;
            var oldActive = UrbeApp.ActiveView;
            var active = typeof(UrbeApp).GetProperty(nameof(UrbeApp.ActiveView))!;
            var view = new MainView(managed) { OffersFirstRun = true };
            view.Customization.Device = new MemoryDeviceStore();
            view.Customization.Device.Set("urbe.tip.link", "1");
            active.SetValue(null, view);
            var window = new Window { Width = 412, Height = 860, Content = view };
            window.Show();
            Button VisibleNamed(Control rootControl, string name) => rootControl.GetLogicalDescendants().OfType<Button>()
                .First(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == name);
            bool Status(string text) => view.Editor.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text == text);
            try
            {
                // Initialize with no account or folder; never call a real authentication endpoint.
                await view.InitializeAsync(); await Settle(window, view);
                Assert.True(view.FirstRun.IsVisible); Assert.Equal(0, browser);
                Snapshot(window, "numa-final-01-primeira-abertura.png");
                Click(VisibleNamed(view.FirstRun, "Escolher pasta"));
                await UiWait.UntilAsync(() => view.FirstRun.Step == 1, "pasta criada", 5000, () => Dispatcher.UIThread.RunJobs());
                Assert.True(Directory.Exists(Path.Combine(firstParent,"Numa","Local")));
                Assert.NotNull(await view.CreateNoteInNotesAsync("Preservar",contentFor:_=>Task.FromResult<string?>("# Pasta anterior preservada"),open:false));
                await Settle(window,view);
                Click(VisibleNamed(view.FirstRun,"Escolher outra pasta")); await Settle(window,view);
                ClickButtonWithText(view.Dialogs,"Escolher outra pasta");
                await UiWait.UntilAsync(() => correct.ManagedPicks == 1 && view.FirstRun.GetLogicalDescendants().OfType<TextBlock>()
                    .Any(t=>t.Text=="Documentos de teste / Numa / Local"),"corrigir pasta",8000,()=>Dispatcher.UIThread.RunJobs());
                Assert.True(Directory.Exists(Path.Combine(root,"Numa","Local")));
                Assert.Equal("# Pasta anterior preservada",File.ReadAllText(Path.Combine(firstParent,"Numa","Local","Preservar.md")));
                Assert.Equal("Armazenamento interno / Documentos / Teste / Numa / Local", ManagedNumaFolder.DescribeExternalFolder("primary:Documentos/Teste","Numa","Local"));
                Assert.Contains(view.FirstRun.GetLogicalDescendants().OfType<TextBlock>(),
                    t => t.Text == "Documentos de teste / Numa/Local" || t.Text == "Documentos de teste / Numa / Local");
                Assert.Equal(1,managed.ManagedPicks); Assert.Equal(1,correct.ManagedPicks); Assert.Equal(0,browser); Assert.Empty(authority.Requests);
                await Settle(window,view); Snapshot(window,"numa-final-02-pasta-conectar.png");
                view.NotifyTableNetworkAvailable();
                Click(VisibleNamed(view.FirstRun,"Conectar"));
                await UiWait.UntilAsync(() => started.Task.IsCompleted, "cofre montado e sincronização automática iniciada",8000,()=>Dispatcher.UIThread.RunJobs());
                Assert.Equal(1,browser); Assert.Equal(1,host.Created); Assert.True(account.HasPhysicalContent); Assert.NotNull(view.AccountNoteCreated);
                Assert.NotNull(physical);
                // Same authorized fixture pattern used elsewhere: swap only the transport
                // before the first data request, not the identity grant or the queue.
                const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
                var session = (TypedSyncAccountSession)typeof(MainView).GetField("_accountTables",flags)!.GetValue(view)!;
                var codec = typeof(TypedSyncAccountSession).GetField("_authority",flags)!.GetValue(session);
                var field = typeof(HttpSyncAuthority).GetField("_http",flags)!;
                foreach(var h in ((HttpClient)field.GetValue(codec)!).DefaultRequestHeaders) dataHttp.DefaultRequestHeaders.Add(h.Key,h.Value);
                field.SetValue(codec,dataHttp);
                await Settle(window,view); Snapshot(window,"numa-final-03-conectando.png");
                release.TrySetResult();
                await UiWait.UntilAsync(() => view.AccountStartup.IsCompleted && !view.FirstRun.IsVisible &&
                    view.Workspace.AccountStatus=="Sincronizado" && File.Exists(Path.Combine(physical!,target)),
                    "pull e recibo automáticos após Conectar",8000,()=>Dispatcher.UIThread.RunJobs());
                Assert.True(wire.Requests>0);
                Assert.Equal(initial,File.ReadAllText(Path.Combine(physical!,target)));
                Assert.Empty(Directory.EnumerateFiles(Path.Combine(root,"Numa","Local"),"*.md",SearchOption.AllDirectories));
                Assert.Single(authority.Requests,r=>r.StartsWith("POST "));
                await Settle(window,view); Snapshot(window,"numa-final-04-sincronizado.png");

                // Use actual project/branch/note navigation; no second connect or activate action.
                Click(VisibleNamed(view.Workspace,"Pesquisa")); await Settle(window,view);
                Click(VisibleNamed(view.Workspace,"Referências")); await Settle(window,view);
                Click(VisibleNamed(view.Workspace,"Leituras")); await Settle(window,view);
                Assert.Equal(target,view.Editor.Current?.Path);
                view.NotifyTableNetworkLost(); await Settle(window,view);
                int offlineRequests=wire.Requests;
                view.Editor.SetMode(EditorMode.Fonte);
                view.Editor.Editor.Text=edited; Dispatcher.UIThread.RunJobs();
                await view.Editor.FlushAsync(); await Settle(window,view);
                Assert.Equal(edited,File.ReadAllText(Path.Combine(physical!,target)));
                Assert.True(session.HasPending);
                Assert.True(Status("Salvo aqui · aguardando conexão"));
                Assert.Equal(offlineRequests,wire.Requests);
                view.Editor.SetMode(EditorMode.Visual);
                await Settle(window,view); Assert.True(Status("Salvo aqui · aguardando conexão"));
                Snapshot(window,"numa-final-05-offline.png");

                view.NotifyTableNetworkAvailable();
                await UiWait.UntilAsync(()=>!session.HasPending && view.Workspace.AccountStatus=="Sincronizado" &&
                    Status("Sincronizado"),"recibo automático no retorno da rede",8000,()=>Dispatcher.UIThread.RunJobs());
                Assert.Contains(wire.Log,row=>(string?)row["key"]==target && (string?)row["body"]==edited);
                Assert.Equal(edited,File.ReadAllText(Path.Combine(physical!,target)));
                Assert.Equal("# Nunca enviar automaticamente",File.ReadAllText(Path.Combine(legacy,"Local.md")));
                Assert.Equal("# Pasta anterior preservada",File.ReadAllText(Path.Combine(firstParent,"Numa","Local","Preservar.md")));
                Assert.Equal(1,browser); Assert.Single(authority.Requests,r=>r.StartsWith("POST "));
                await view.Editor.BackAsync(); await Settle(window,view);
                Assert.True(view.Workspace.TreeFolderExpanded("Pesquisa/Referências"));
                Assert.Equal(target,view.Workspace.TreeSelectedPath);
                Snapshot(window,"numa-final-06-arvore-reconectado.png");
                Assert.Empty(new AccountNoteSaveIntent(account.Queue, account.Owner).Pending());
                return true;
            }
            finally
            {
                release.TrySetResult();
                await view.CloseAccountTablesAsync(); window.Close();
                active.SetValue(null,oldActive); MainView.DeviceLogin=oldDevice; UrbeApp.VaultStorageFactory=oldFactory;
                try {Directory.Delete(root,true);} catch(IOException){}
            }
        }, CancellationToken.None));

    private sealed class FirstRunGrantWire(NumaTableBinding binding) : HttpMessageHandler
    {
        public readonly List<string> Requests = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Assert.Equal("sync.invalid",request.RequestUri!.Host);
            Assert.Equal("synthetic",request.Headers.Authorization?.Parameter);
            var call=request.Method+" "+request.RequestUri.AbsolutePath;
            Assert.Contains(call,new[]{"POST /eco-sync/v1/me/vault/activate","GET /eco-sync/v1/me/vault"});
            lock(Requests) Requests.Add(call);
            var reply=new HttpResponseMessage(HttpStatusCode.OK)
            {Content=new StringContent(NumaSyncDiscovery.Encode(binding),Encoding.UTF8,"application/json")};
            reply.Headers.CacheControl=new CacheControlHeaderValue{NoStore=true};
            return Task.FromResult(reply);
        }
    }
}
#endif
