using System.Reflection;
using System.Text.Json.Nodes;
using Urbe.Core.Sync;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    private sealed class TableWire : HttpMessageHandler
    {
        private readonly JsonArray _log = [];
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Assert.Equal("synthetic", request.Headers.Authorization?.Parameter);
            var uri = request.RequestUri!;
            object answer;
            if (uri.AbsolutePath.EndsWith("/info", StringComparison.Ordinal)) answer = new { maxBodyBytes = 1048576 };
            else if (request.Method == HttpMethod.Post)
            {
                var delta = JsonNode.Parse(await request.Content!.ReadAsStringAsync(ct))!;
                delta["seq"] = _log.Count + 1;
                delta["deleted"] = false;
                _log.Add(delta);
                answer = new { outcome = "accepted", receipt = delta };
            }
            else
            {
                var after = System.Web.HttpUtility.ParseQueryString(uri.Query)["cursor"];
                answer = new { deltas = _log.Skip(int.Parse(after ?? "0")), nextCursor = _log.Count.ToString(), hasMore = false };
            }
            return new HttpResponseMessage(System.Net.HttpStatusCode.OK)
                { Content = new StringContent(System.Text.Json.JsonSerializer.Serialize(answer)) };
        }
    }

    [Fact]
    public async Task AccountTables_OpenPanelsPullWithoutReplacingDraft() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var dir = Directory.CreateTempSubdirectory("p25-open-").FullName;
        var previous = MainView.TypedDataFolder;
        var state = UrbeApp.LocalStatePath;
        MainView.TypedDataFolder = Path.Combine(dir, "tables");
        UrbeApp.LocalStatePath = Path.Combine(dir, "state.json");
        using var login = new CancellationTokenSource();
        var scope = new TypedSyncAccountScope("https://issuer.invalid", "alice", "instance", "work");
        var grant = new ProvisionedTypedSyncSession(scope, new Uri("https://sync.invalid"), _ => "synthetic");
        using var http = new HttpClient(new TableWire()) { BaseAddress = grant.Origin };
        var windows = new List<(MainView View, Avalonia.Controls.Window Window)>();
        async Task<MainView> Open(string id)
        {
            var vault = Directory.CreateDirectory(Path.Combine(dir, id)).FullName;
            File.WriteAllText(Path.Combine(vault, "Nota.md"), "# Nota");
            var pair = await OpenTypedDataVaultAsync(vault, vault, 412, 860);
            windows.Add(pair);
            var view = pair.View;
            Assert.True(await view.BindAccountTablesAsync(vault, grant, login.Token));
            // Substitute only HTTP in this test, keeping the session, token callback and wire codec.
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            var session = typeof(MainView).GetField("_accountTables", flags)!.GetValue(view);
            var authority = typeof(TypedSyncAccountSession).GetField("_authority", flags)!.GetValue(session);
            typeof(HttpSyncAuthority).GetField("_http", flags)!.SetValue(authority, http);
            await view.AccountTableActions()[0].Run!();
            pair.Window.UpdateLayout();
            return view;
        }
        try
        {
            var a = await Open("A");
            var b = await Open("B");
            var first = a.AccountTables!;
            var second = b.AccountTables!;
            Assert.True(first.Table.CreateTable("Compras", "Item:texto"));
            FieldNamed(first, "Novo Item").Text = "Caneta";
            ClickButtonWithText(first, "Adicionar linha");
            ClickButtonWithText(first, "Sincronizar");
            for (int i = 0; i < 200 && !first.Table.IsEnabled; i++) await Task.Delay(10);
            Assert.True(first.Table.IsEnabled);
            await b.AccountTableActions()[1].Run!();
            Assert.Equal("Caneta", FieldNamed(second, "Item, linha 1").Text);
            FieldNamed(second, "Novo Item").Text = "Rascunho";
            FieldNamed(first, "Novo Item").Text = "Papel";
            ClickButtonWithText(first, "Adicionar linha");
            await a.AccountTableActions()[1].Run!();
            var cell = FieldNamed(second, "Item, linha 1");
            cell.Text = "Em edição";
            await b.AccountTableActions()[1].Run!();
            Assert.Same(cell, FieldNamed(second, "Item, linha 1"));
            Assert.Equal("Em edição", cell.Text);
            Commit(cell);
            Assert.Null(second.Table.Error);
            await b.AccountTableActions()[1].Run!();
            Assert.Same(second, b.AccountTables);
            Assert.True(first.IsVisible && second.IsVisible);
            Assert.Contains("Papel", new[] { FieldNamed(second, "Item, linha 1").Text, FieldNamed(second, "Item, linha 2").Text });
            Assert.Contains("Em edição", new[] { FieldNamed(second, "Item, linha 1").Text, FieldNamed(second, "Item, linha 2").Text });
            Assert.Equal("Rascunho", FieldNamed(second, "Novo Item").Text);
        }
        finally
        {
            foreach (var (view, window) in windows) { window.Close(); await view.CloseAccountTablesAsync(); }
            MainView.TypedDataFolder = previous;
            UrbeApp.LocalStatePath = state;
            Directory.Delete(dir, true);
        }
        return true;
    }, CancellationToken.None));
}
