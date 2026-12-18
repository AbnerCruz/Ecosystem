using Urbe.Core.Sync;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task AccountTables_OnlyVerifiedVaultAndGrantOwnOfflineEdits() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var dir = Directory.CreateTempSubdirectory("p25-account-").FullName;
        var vault = Directory.CreateDirectory(Path.Combine(dir, "vault")).FullName;
        var previous = MainView.TypedDataFolder;
        var state = UrbeApp.LocalStatePath;
        MainView.TypedDataFolder = Path.Combine(dir, "tables");
        UrbeApp.LocalStatePath = Path.Combine(dir, "state.json");
        File.WriteAllText(Path.Combine(vault, "Nota.md"), "# Nota");
        var reads = 0;
        var scope = new TypedSyncAccountScope("https://issuer.invalid", "alice", "instance", "work");
        var grant = new ProvisionedTypedSyncSession(scope, new Uri("https://sync.invalid"), _ => { reads++; return null; });
        using var login = new CancellationTokenSource();
        using var other = new CancellationTokenSource();
        try
        {
            var (view, window) = await OpenTypedDataVaultAsync(dir, vault, 412, 860);
            try
            {
                Assert.Empty(view.AccountTableActions());
                Assert.False(await view.BindAccountTablesAsync("wrong", grant, login.Token));
                Assert.False(await view.BindAccountTablesAsync(vault, grant, default));
                Assert.True(await view.BindAccountTablesAsync(vault, grant, login.Token));
                var old = view.AccountTableActions().Single(a => a.Label == "Tabelas da conta");
                var menu = view.ShowNotesMenuAsync();
                await Settle(window, view);
                ClickButtonWithText(view.Dialogs, "Tabelas da conta");
                await menu;
                window.UpdateLayout();
                var panel = view.AccountTables!;
                FieldNamed(panel, "Nome da tabela").Text = "Compras";
                FieldNamed(panel, "Colunas").Text = "Item:texto";
                ClickButtonWithText(panel, "Criar tabela");
                FieldNamed(panel, "Novo Item").Text = "Caneta";
                ClickButtonWithText(panel, "Adicionar linha");
                Assert.Null(panel.Table.Error);
                Assert.Equal(0, reads);
                Assert.True(view.HandleSystemBack());
                var sync = view.ShowNotesMenuAsync();
                await Settle(window, view);
                ClickButtonWithText(view.Dialogs, "Sincronizar tabelas da conta");
                await sync;
                Assert.True(reads > 0);
                login.Cancel();
                Assert.Empty(view.AccountTableActions());
                await view.CloseAccountTablesAsync();
                var path = Assert.Single(Directory.GetDirectories(Path.Combine(MainView.TypedDataFolder, "account-v1")));
                using (var saved = SyncedTypedDataStore.OpenForAccount(path, scope))
                    Assert.Equal(2, saved.PendingCount);
                Assert.Throws<IOException>(() => SyncedTypedDataStore.OpenForAccount(path, scope with { Space = "elsewhere" }));
                Assert.True(await view.BindAccountTablesAsync(vault, grant with { Scope = scope with { Subject = "bob" } }, other.Token));
                await old.Run!();
                Assert.Null(view.AccountTables);
                Assert.False(panel.Table.CreateTable("Obsoleta", "Item:texto"));
                await view.AccountTableActions()[0].Run!();
                Assert.Null(view.AccountTables!.Table.Selected);
                await view.CloseAccountTablesAsync();
                view.ShowTypedData();
                Assert.Null(view.TypedDataPanel!.Table.Selected);
                view.TypedDataPanel.Close();
                Assert.True(await view.BindAccountTablesAsync(vault, grant, other.Token));
                await view.AccountTableActions()[0].Run!();
                Assert.Equal("Caneta", FieldNamed(view.AccountTables!, "Item, linha 1").Text);
                await view.OpenVaultAsync();
                Assert.Null(view.AccountTables);
                Assert.Empty(view.AccountTableActions());
            }
            finally { window.Close(); await view.CloseAccountTablesAsync(); }
        }
        finally
        {
            MainView.TypedDataFolder = previous;
            UrbeApp.LocalStatePath = state;
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
        return true;
    }, CancellationToken.None));
}
