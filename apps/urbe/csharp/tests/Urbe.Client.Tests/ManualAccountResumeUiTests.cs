#if NUMA_IDENTITY_PILOT
using System.Net;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Urbe.Client;
using Urbe.Core;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    // A declined read on cold start leaves the saved selection intact. Tapping
    // Resume must still use a read, even when the local folder didn't reopen.
    [Theory]
    [InlineData(true, HttpStatusCode.OK, null)]
    [InlineData(false, HttpStatusCode.OK, null)]
    [InlineData(true, HttpStatusCode.Forbidden, null)]
    [InlineData(true, HttpStatusCode.NotFound, null)]
    [InlineData(true, HttpStatusCode.Unauthorized, null)]
    [InlineData(true, HttpStatusCode.OK, "logout")]
    [InlineData(true, HttpStatusCode.OK, "changed")]
    public async Task RestoredWorkspace_ManualResumeOnlyRechecksStoredBinding(bool local, HttpStatusCode result, string? change) =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            using var temp = new TempWorkspace();
            var issuer = new Uri("https://identity.invalid/realms/abi");
            var origin = new Uri("https://sync.invalid/");
            var binding = new NumaTableBinding(new(issuer.AbsoluteUri, "subject-a", "test-instance", "space-a"),
                origin, "sync-numa-test", "numa-test", "vault-a", "generation-1");
            using var identity = new HttpClient(new FirstRunIssuer(issuer));
            var credentials = new StoredWorkspace(binding);
            var returned = change == "changed" ? binding with { Scope = binding.Scope with { Subject = "subject-b" } } : binding;
            var server = new RestoredHistory(returned);
            var wire = new ManualResumeWire(server, result);
            using var sync = new HttpClient(wire);
            var discovery = new NumaSyncDiscovery(origin, "test-instance", Path.Combine(temp.Root, "private"), sync, server);
            var workspace = discovery.Workspace(binding);
            await workspace.OpenAsync(null, false, default);
            var folder = Directory.CreateDirectory(Path.Combine(temp.Root, "local")).FullName;
            var pointer = Path.Combine(temp.Root, "chosen.json");
            if (local) await new FolderVaultStorage(_ => Task.FromResult<string?>(folder), pointer).PickAsync();
            var previous = MainView.DeviceLogin;
            int browser = 0;
            MainView.DeviceLogin = new NumaDeviceLogin(identity, issuer, binding.Client, binding.Audience,
                new Uri("https://identity.invalid/numa/callback"), credentials,
                (_, _) => { browser++; throw new InvalidOperationException(); }, () => true, () => {}, discovery: discovery);
            var view = new MainView(new FolderVaultStorage(_ => throw new InvalidOperationException(), pointer))
                { OffersFirstRun = false };
            view.Customization.Device = new MemoryDeviceStore();
            var window = new Window { Width = 412, Height = 860, Content = view };
            window.Show();
            try
            {
                await view.InitializeAsync();
                await view.AccountStartup;
                Assert.Equal(2, wire.Requests.Count);
                Assert.Null(view.AccountNoteCreated);
                Assert.NotNull(credentials.LoadSelection());
                const string resume = "Retomar Conta Abi";
                var menu = view.ShowWorkspaceAccountAsync();
                await UiWait.UntilAsync(() => view.Dialogs.GetLogicalDescendants().OfType<TextBlock>().Any(t => t.Text == resume),
                    resume, 5000, () => Dispatcher.UIThread.RunJobs());
                IEnumerable<string?> MenuText() => view.Dialogs.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text);
                Assert.DoesNotContain(MenuText(), t => t?.Contains("Remember me") == true);
                if (change == "logout")
                {
                    await MainView.DeviceLogin.SignOutAsync();
                    credentials.SaveSelection(null);
                }
                ClickButtonWithText(view.Dialogs, resume);
                await menu;
                await view.AccountStartup;
                Assert.Equal(0, browser);
                Assert.All(wire.Requests, r => Assert.Equal("GET /eco-sync/v1/me/vault", r));
                if (change == "logout")
                {
                    Assert.Equal(2, wire.Requests.Count);
                    Assert.Null(view.AccountNoteCreated);
                    Assert.Null(credentials.Load());
                    var login = view.ShowWorkspaceAccountAsync();
                    await UiWait.UntilAsync(() => MenuText().Contains("Conectar à Conta Abi"),
                        "Conectar à Conta Abi", 5000, () => Dispatcher.UIThread.RunJobs());
                    Assert.Contains(MenuText(), t => t?.Contains("Remember me") == true);
                    view.Dialogs.Cancel();
                    await login;
                    Assert.Equal(0, browser);
                    return true;
                }
                Assert.True(wire.Requests.Count >= 4);
                Assert.Equal(0, server.Writes);
                var confirmed = result == HttpStatusCode.OK && change == null;
                Assert.Equal(confirmed, view.AccountNoteCreated != null);
                Assert.Equal(confirmed || result == HttpStatusCode.Unauthorized, credentials.LoadSelection() != null);
                Assert.NotNull(credentials.Load());
                if (!confirmed)
                {
                    Assert.Equal(4, wire.Requests.Count);
                    Assert.Equal(0, server.Reads);
                }
                return true;
            }
            finally
            {
                await view.CloseAccountTablesAsync();
                window.Close();
                MainView.DeviceLogin = previous;
            }
        }, CancellationToken.None));

    private sealed class ManualResumeWire(HttpMessageHandler server, HttpStatusCode result) : DelegatingHandler(server)
    {
        public readonly List<string> Requests = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request.Method + " " + request.RequestUri!.AbsolutePath);
            var status = Requests.Count <= 3 ? HttpStatusCode.Unauthorized : result;
            return status == HttpStatusCode.OK ? base.SendAsync(request, ct) : Task.FromResult(new HttpResponseMessage(status));
        }
    }
}
#endif
