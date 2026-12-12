using System.Reflection;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Urbe.Client;
using Urbe.Client.Ui;
using Urbe.Core.Data.Typed;

namespace Urbe.Client.Tests;

/// <summary>
/// P23-a (#1113) in the real client: a ```formulario block adds a row to a typed table only when Salvar is tapped, the ```dados block of the same
/// note shows it at once, a bad value is said per field with nothing written, and the note keeps only the destination. Headless; not DEVICE.
/// </summary>
public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task TableForm_AddsOneRowOnSalvar_TheDataBlockOfTheSameNoteShowsIt_AndNothingIsWrittenBefore() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-p23-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            const string note = "# Estoque\n\n```formulario\ndestino: tabela:Estoque\n```\n\n```dados\nfonte: tabela:Estoque\nordenar por Item\n```\n";
            File.WriteAllText(Path.Combine(vault, "Estoque.md"), note);
            var previousState = UrbeApp.LocalStatePath;
            var previousRoot = MainView.TypedDataFolder;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            MainView.TypedDataFolder = Path.Combine(dir, "app", "typed");
            try
            {
                var (view, window) = await OpenSemanticVaultAsync(dir, vault);
                view.ShowTypedData();
                var table = view.TypedDataPanel!.Table;
                Assert.True(table.CreateTable("Estoque", "Item:texto, Qtd:número"), table.Error);
                var store = (ITypedDataStore)typeof(MainView).GetField("_typedStore", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(view)!;

                view.OpenNoteByPath("Estoque.md");
                view.Editor.ReadOnly = true;
                Dispatcher.UIThread.RunJobs();
                TableFormBlockView? form = null;
                await UiWait.UntilAsync(() => (form = view.Editor.Surface.GetVisualDescendants().OfType<TableFormBlockView>().FirstOrDefault()) is { Available: true }, "o formulário aparece com os campos da tabela", 5000, () => Dispatcher.UIThread.RunJobs());
                Assert.Empty(store.List("Estoque"));   // nothing is written by showing it

                // a bad value: said per field, nothing written
                form!.SetField("Item", "Parafuso"); form.SetField("Qtd", "muitos");
                Assert.False(form.Save());
                Assert.NotNull(form.ErrorOf("Qtd"));
                Assert.Empty(store.List("Estoque"));

                // a good one: exactly one row, and the data block of the same note shows it without reopening
                form.SetField("Qtd", "40");
                Assert.True(form.Save());
                var row = Assert.Single(store.List("Estoque"));
                Assert.Equal("Parafuso", row.Values["Item"]!.GetValue<string>());
                await UiWait.UntilAsync(() => ReadingText(view).Contains("Parafuso") && ReadingText(view).Contains("40"), "o bloco de dados da mesma nota mostra a linha nova", 5000, () => Dispatcher.UIThread.RunJobs());
                Assert.Equal(note, File.ReadAllText(Path.Combine(vault, "Estoque.md")));   // the note keeps only the destination
                window.Close();

                // reopened: the row is there, once
                var (again, window2) = await OpenSemanticVaultAsync(dir, vault);
                again.ShowTypedData();
                var reopened = (ITypedDataStore)typeof(MainView).GetField("_typedStore", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(again)!;
                Assert.Equal(row.Id, Assert.Single(reopened.List("Estoque")).Id);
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

    [Fact]
    public async Task TableForm_WithoutTheTable_SaysSo_AndHasNoSalvar() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-p23b-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            File.WriteAllText(Path.Combine(vault, "Sem.md"), "# Sem\n\n```formulario\ndestino: tabela:Nada\n```\n");
            var previousState = UrbeApp.LocalStatePath;
            var previousRoot = MainView.TypedDataFolder;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            MainView.TypedDataFolder = Path.Combine(dir, "app", "typed");
            try
            {
                var (view, window) = await OpenSemanticVaultAsync(dir, vault);
                view.OpenNoteByPath("Sem.md");
                view.Editor.ReadOnly = true;
                Dispatcher.UIThread.RunJobs();
                TableFormBlockView? form = null;
                await UiWait.UntilAsync(() => (form = view.Editor.Surface.GetVisualDescendants().OfType<TableFormBlockView>().FirstOrDefault()) is not null, "o bloco aparece", 5000, () => Dispatcher.UIThread.RunJobs());
                Assert.False(form!.Available);
                Assert.Contains("Nada", form.Message);
                Assert.Empty(form.GetVisualDescendants().OfType<Button>());
                window.Close();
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
