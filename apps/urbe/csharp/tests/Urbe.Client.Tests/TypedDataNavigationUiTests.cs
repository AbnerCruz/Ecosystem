using Avalonia.Controls;
using Avalonia.Threading;
using Urbe.Client;
using Urbe.Client.Ui;

namespace Urbe.Client.Tests;

/// <summary>
/// ADR-0055 / NUM-R06: the typed table is reachable from the app ("Tabela de dados" in Comandos), opens on the vault's typed-data
/// store (private to the app, one per vault) and shows its tables and rows again after the app is reopened. Headless; not DEVICE.
/// </summary>
public sealed partial class HeadlessUiTests
{
    private async Task<(MainView View, Window Window)> OpenTypedDataVaultAsync(string dir, string vault, double width = 700, double height = 800)
    {
        var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "app", "sel.json")));
        var window = new Window { Width = width, Height = height, Content = view };
        window.Show();
        await view.OpenVaultAsync();
        await Settle(window, view);
        await UntilNotesSaved(view);
        return (view, window);
    }

    [Fact]
    public async Task TypedData_OpensFromTheCommandPaletteAndSurvivesReopeningTheApp() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-typednav-" + Guid.NewGuid().ToString("N"));
        var vault = Path.Combine(dir, "Vault Um");
        var other = Path.Combine(dir, "Vault Dois");
        Directory.CreateDirectory(vault);
        Directory.CreateDirectory(other);
        File.WriteAllText(Path.Combine(vault, "Comece.md"), "# Comece\n");
        File.WriteAllText(Path.Combine(other, "Comece.md"), "# Comece\n");
        var previousState = UrbeApp.LocalStatePath;
        var previousRoot = MainView.TypedDataFolder;
        UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
        MainView.TypedDataFolder = Path.Combine(dir, "app", "typed");
        try
        {
            foreach (var (w, h, tag) in new[] { (412.0, 860.0, "phone"), (1100.0, 760.0, "desktop") })
            {
                var (view, window) = await OpenTypedDataVaultAsync(dir, vault, w, h);
                Assert.True(view.Search.Has("data.table"));
                Assert.Equal("Tabela de dados", view.Search.TitleOf("data.table"));
                Assert.Null(view.TypedDataPanel);   // nothing is opened or created until asked

                Assert.True(view.Search.Execute("data.table"));
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                var panel = view.TypedDataPanel!;
                Assert.True(panel.IsVisible);
                if (tag == "phone")
                {
                    Assert.Null(panel.Table.Selected);
                    FieldNamed(panel, "Nome da tabela").Text = "Compras";
                    FieldNamed(panel, "Colunas").Text = "Item:texto, Preço:número, Qtd:número, Total=Preço*Qtd";
                    ClickButtonWithText(panel, "Criar tabela");
                    Assert.Null(panel.Table.Error);
                    FieldNamed(panel, "Novo Item").Text = "Caneta";
                    FieldNamed(panel, "Novo Preço").Text = "12,5";
                    FieldNamed(panel, "Novo Qtd").Text = "4";
                    ClickButtonWithText(panel, "Adicionar linha");
                    Assert.Null(panel.Table.Error);
                    Assert.Equal("50", FieldNamed(panel, "Total, linha 1").Text);
                }
                else
                {
                    // the app was reopened (phone window closed): the table and its row are there again
                    Assert.Equal("Compras", panel.Table.Selected);
                    Assert.Equal("Caneta", FieldNamed(panel, "Item, linha 1").Text);
                    Assert.Equal("12,5", FieldNamed(panel, "Preço, linha 1").Text);
                    Assert.Equal("50", FieldNamed(panel, "Total, linha 1").Text);
                }
                await Pump(30);
                Snapshot(window, $"native-typed-data-{tag}.png");

                // system Back closes the table and leaves the app where it was
                Assert.True(view.HandleSystemBack());
                Assert.False(panel.IsVisible);
                window.Close();
                await Pump(30);
            }

            // another vault has its own store: nothing of the first is there
            var (view2, window2) = await OpenTypedDataVaultAsync(dir, other, 412, 860);
            view2.Search.Execute("data.table");
            Dispatcher.UIThread.RunJobs();
            Assert.Null(view2.TypedDataPanel!.Table.Selected);
            window2.Close();
            return true;
        }
        finally
        {
            UrbeApp.LocalStatePath = previousState;
            MainView.TypedDataFolder = previousRoot;
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }, CancellationToken.None));
}
