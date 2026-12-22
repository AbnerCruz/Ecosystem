using System.Reflection;
using System.Text.Json.Nodes;
using Avalonia.Threading;
using Urbe.Core.Sync;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    private sealed class ConnectionSignal : ITableConnectivity
    {
        public event Action? Restored;
        public Action? Listener => Restored;
        public void Signal() => Restored?.Invoke();
    }

    // Keep the real account session and HTTP codec. Delay the reply, not the UI dispatcher.
    private sealed class ReconnectWire() : DelegatingHandler(new TableWire())
    {
        public bool Offline, MissingReceipt, HoldReply;
        public int Requests;
        public readonly List<(string Record, string Operation)> Attempts = [];
        public readonly TaskCompletionSource Sending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource ReleaseReply = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Requests);
            if (Offline) throw new HttpRequestException("offline");
            if (request.Method == HttpMethod.Post)
            {
                var body = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!;
                Attempts.Add((body["recordId"]!.GetValue<string>(), body["opId"]!.GetValue<string>()));
                if (MissingReceipt)
                    return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                        { Content = new StringContent("""{"outcome":"accepted"}""") };
                if (HoldReply)
                {
                    Sending.TrySetResult();
                    await ReleaseReply.Task.WaitAsync(ct);
                }
            }
            return await base.SendAsync(request, ct);
        }
    }

    [Fact]
    public async Task AccountTables_ReconnectResumesTheOpenQueueOnlyOnTheOriginalLease() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Directory.CreateTempSubdirectory("p25-reconnect-").FullName;
            var vault = Directory.CreateDirectory(Path.Combine(dir, "cofre")).FullName;
            File.WriteAllText(Path.Combine(vault, "Nota.md"), "# Nota");
            var previous = (MainView.TypedDataFolder, UrbeApp.LocalStatePath, UrbeApp.ActiveView);
            MainView.TypedDataFolder = Path.Combine(dir, "tables");
            UrbeApp.LocalStatePath = Path.Combine(dir, "state.json");
            var active = typeof(UrbeApp).GetProperty(nameof(UrbeApp.ActiveView))!;
            using var lease = new CancellationTokenSource();
            using var next = new CancellationTokenSource();
            var source = new ConnectionSignal();
            bool authorized = true;
            var scope = new TypedSyncAccountScope("https://issuer.invalid", "alice", "instance", "work");
            var grant = new ProvisionedTypedSyncSession(scope, new Uri("https://sync.invalid"),
                _ => authorized ? "synthetic" : null);
            var wire = new ReconnectWire();
            using var http = new HttpClient(wire) { BaseAddress = grant.Origin };
            var (view, window) = await OpenTypedDataVaultAsync(dir, vault, 412, 860);
            async Task Open(CancellationToken lifetime)
            {
                Assert.True(await view.BindAccountTablesAsync(vault, grant, lifetime, source));
                const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
                var session = typeof(MainView).GetField("_accountTables", flags)!.GetValue(view);
                var authority = typeof(TypedSyncAccountSession).GetField("_authority", flags)!.GetValue(session);
                typeof(HttpSyncAuthority).GetField("_http", flags)!.SetValue(authority, http);
                await view.AccountTableActions()[0].Run!();
            }
            try
            {
                active.SetValue(null, view);
                Assert.Null(source.Listener);
                await Open(lease.Token);
                var panel = view.AccountTables!;
                Assert.True(panel.Table.CreateTable("Compras", "Item:texto"));
                await view.AccountTableActions()[1].Run!();
                var journal = Assert.Single(Directory.GetFiles(MainView.TypedDataFolder, "sync.json", SearchOption.AllDirectories));
                JsonArray Pending() => JsonNode.Parse(File.ReadAllBytes(journal))!["pending"]!.AsArray();
                Assert.Empty(Pending());
                wire.Attempts.Clear();
                wire.Offline = true;
                FieldNamed(panel, "Novo Item").Text = "Caneta";
                ClickButtonWithText(panel, "Adicionar linha");
                var tx = Assert.Single(Pending())!["txId"]!.GetValue<string>();
                var original = File.ReadAllBytes(journal);
                await view.AccountTableActions()[1].Run!();
                Assert.Equal(original, File.ReadAllBytes(journal));

                async Task IncompleteOnSignal()
                {
                    int count = view.Notices.Count;
                    await Task.Run(source.Signal);
                    await UiWait.UntilAsync(() => view.Notices.Count > count && panel.Table.IsEnabled,
                        "tentativa após reconexão");
                    Assert.StartsWith("Sincronização incompleta.", view.Notices[^1]);
                    Assert.Equal(original, File.ReadAllBytes(journal));
                }
                // The existing pause hook suppresses even a notification that was already posted.
                int before = wire.Requests;
                UrbeApp.FlushPendingOnBackground();
                source.Signal();
                Dispatcher.UIThread.RunJobs();
                Assert.True(panel.Table.IsEnabled);
                Assert.Equal(before, wire.Requests);
                var pauses = view.Notices.Count;
                UrbeApp.RefreshOnForeground();
                await UiWait.UntilAsync(() => view.Notices.Count > pauses && panel.Table.IsEnabled,
                    "retorno ao aplicativo ainda sem rede");
                Assert.Equal(original, File.ReadAllBytes(journal));

                // A network transition is not a grant. No HTTP while the bound token is unavailable.
                wire.Offline = false;
                authorized = false;
                before = wire.Requests;
                await IncompleteOnSignal();
                Assert.Equal(before, wire.Requests);
                authorized = true;
                wire.MissingReceipt = true;
                await IncompleteOnSignal();
                var attempt = Assert.Single(wire.Attempts);
                Assert.Equal(tx, attempt.Record);
                Assert.False(Assert.Single(Pending())!["pushed"]!.GetValue<bool>());

                // Only the signal starts this send. Foreground and duplicate events arrive mid-flight.
                wire.MissingReceipt = false;
                wire.HoldReply = true;
                await Task.Run(source.Signal);
                await UiWait.UntilAsync(() => wire.Sending.Task.IsCompleted, "envio sem toque nem troca de tela");
                Assert.False(panel.Table.IsEnabled);
                Assert.Equal(original, File.ReadAllBytes(journal));
                Assert.Equal(attempt, wire.Attempts[1]);
                source.Signal();
                UrbeApp.RefreshOnForeground();
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(2, wire.Attempts.Count);
                wire.ReleaseReply.SetResult();
                await UiWait.UntilAsync(() => panel.Table.IsEnabled, "recibo e leitura da própria edição");
                Assert.Empty(Pending());
                Assert.Same(panel, view.AccountTables);
                Assert.Equal("Caneta", FieldNamed(panel, "Item, linha 1").Text);
                Assert.Equal(2, wire.Attempts.Count); // missing receipt, then accepted
                before = wire.Requests;
                source.Signal();
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(before, wire.Requests);

                // A reconnect while a cell is unfinished must survive until Enter, even if the network stays up.
                wire.Attempts.Clear();
                var cell = FieldNamed(panel, "Item, linha 1");
                cell.Text = "Caneta preta";
                Commit(cell);
                var queued = Assert.Single(Pending())!["txId"]!.GetValue<string>();
                cell = FieldNamed(panel, "Item, linha 1");
                cell.Text = "Caneta azul";
                source.Signal();
                source.Signal();
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(before, wire.Requests);
                Assert.Equal("Caneta azul", cell.Text);
                Assert.Same(cell, FieldNamed(panel, "Item, linha 1"));
                Commit(cell);
                Assert.Null(panel.Table.Error);
                await UiWait.UntilAsync(() => panel.Table.IsEnabled, "confirmação da célula após reconexão");
                Assert.Empty(Pending());
                Assert.Equal(2, wire.Attempts.Count);
                Assert.Equal(queued, wire.Attempts[0].Record);
                Assert.NotEqual(queued, wire.Attempts[1].Record);
                Assert.Equal("Caneta azul", FieldNamed(panel, "Item, linha 1").Text);
                before = wire.Requests;

                // A queued notification from an old subscription cannot target a new lease.
                FieldNamed(panel, "Novo Item").Text = "Papel";
                ClickButtonWithText(panel, "Adicionar linha");
                var pending = File.ReadAllBytes(journal);
                var stale = source.Listener!;
                await Open(next.Token);
                Assert.Single(source.Listener!.GetInvocationList());
                stale();
                Dispatcher.UIThread.RunJobs();
                Assert.True(view.AccountTables!.Table.IsEnabled);
                Assert.Equal(before, wire.Requests);
                next.Cancel();
                await UiWait.UntilAsync(() => source.Listener is null, "cancelamento remove a inscrição de rede");
                source.Signal();
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(before, wire.Requests);
                Assert.Equal(pending, File.ReadAllBytes(journal));
                Assert.Single(Pending());
                return true;
            }
            finally
            {
                wire.ReleaseReply.TrySetResult();
                window.Close();
                await view.CloseAccountTablesAsync();
                active.SetValue(null, previous.ActiveView);
                MainView.TypedDataFolder = previous.TypedDataFolder;
                UrbeApp.LocalStatePath = previous.LocalStatePath;
                Directory.Delete(dir, true);
            }
        }, CancellationToken.None));
}
