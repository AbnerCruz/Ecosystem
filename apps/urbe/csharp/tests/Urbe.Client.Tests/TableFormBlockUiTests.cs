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
                TextBox Draft() => table.GetVisualDescendants().OfType<TextBox>().Single(b => b.Tag as string == "new:Item");
                Draft().Text = "Outro item ainda não salvo";
                form.SetField("Qtd", "40");
                Assert.True(form.Save());
                var row = Assert.Single(store.List("Estoque"));
                Assert.Equal("Parafuso", row.Values["Item"]!.GetValue<string>());
                await UiWait.UntilAsync(() => ReadingText(view).Contains("Parafuso") && ReadingText(view).Contains("40"), "o bloco de dados da mesma nota mostra a linha nova", 5000, () => Dispatcher.UIThread.RunJobs());
                Assert.Equal("Outro item ainda não salvo", Draft().Text);
                Assert.Same(form, Assert.Single(view.Editor.Surface.GetVisualDescendants().OfType<TableFormBlockView>()));
                Assert.Equal(note, File.ReadAllText(Path.Combine(vault, "Estoque.md")));   // the note keeps only the destination
                window.Close();

                // reopened: the row is there, once
                var (again, window2) = await OpenSemanticVaultAsync(dir, vault);
                again.ShowTypedData();
                var reopened = (ITypedDataStore)typeof(MainView).GetField("_typedStore", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(again)!;
                Assert.Equal(row.Id, Assert.Single(reopened.List("Estoque")).Id);
                ITypedDataStore active = reopened;
                var stale = new TableFormBlockView("destino: tabela:Estoque", 16, () => active);
                stale.SetField("Item", "Rascunho");
                using var other = FileTypedDataStore.Open(Path.Combine(dir, "other"));
                other.Commit([DataOp.CreateType(new TypeDef("Estoque", 1, [new("Item", FieldKind.Text)]))]);
                active = other;
                Assert.False(stale.Save());
                Assert.Empty(other.List("Estoque"));
                Assert.Single(reopened.List("Estoque"));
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

    /// <summary>QA único (#1113, 7657210690): the Salvar BUTTON, tapped twice with one filling, makes one row, not an empty second one.</summary>
    [Fact]
    public async Task TableForm_TheSalvarButtonTappedTwice_MakesOneRow_AndANewFillingMakesTheSecond() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-p23c-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            File.WriteAllText(Path.Combine(vault, "Livre.md"), "# Livre\n\n```formulario\ndestino: tabela:Livre\n```\n");
            var previousState = UrbeApp.LocalStatePath;
            var previousRoot = MainView.TypedDataFolder;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            MainView.TypedDataFolder = Path.Combine(dir, "app", "typed");
            try
            {
                var (view, window) = await OpenSemanticVaultAsync(dir, vault);
                view.ShowTypedData();
                var table = view.TypedDataPanel!.Table;
                Assert.True(table.CreateTable("Livre", "Anotacao:texto, Qtd:número"), table.Error);   // nothing required
                var store = (ITypedDataStore)typeof(MainView).GetField("_typedStore", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(view)!;
                view.OpenNoteByPath("Livre.md");
                view.Editor.ReadOnly = true;
                Dispatcher.UIThread.RunJobs();
                TableFormBlockView? form = null;
                await UiWait.UntilAsync(() => (form = view.Editor.Surface.GetVisualDescendants().OfType<TableFormBlockView>().FirstOrDefault()) is { Available: true }, "o formulario aparece", 5000, () => Dispatcher.UIThread.RunJobs());
                var save = form!.GetVisualDescendants().OfType<Button>().Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == "Salvar uma linha");
                void Tap() { save.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Dispatcher.UIThread.RunJobs(); }

                Tap();                                   // nothing filled: no row, and it says why
                Assert.Empty(store.List("Livre"));
                Assert.Contains("Preencha", form!.Message);

                form.SetField("Anotacao", "primeira");
                Tap();                                   // one filling, one row
                Assert.Single(store.List("Livre"));
                Tap();                                   // again with no new filling: nothing
                Tap();
                Assert.Single(store.List("Livre"));

                form.SetField("Anotacao", "segunda");    // a new filling: a second valid row
                Tap();
                Assert.Equal(["primeira", "segunda"], store.List("Livre").Select(r => r.Values["Anotacao"]!.GetValue<string>()).OrderBy(x => x, StringComparer.Ordinal));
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

    /// <summary>Entry ergonomics: Enter walks the fields and saves from the last one; a mistake puts the cursor on the first wrong field. Headless key events; not DEVICE.</summary>
    [Fact]
    public async Task TableForm_EnterWalksTheFieldsAndSavesFromTheLast_AndAMistakeFocusesTheWrongField() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-p23d-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            File.WriteAllText(Path.Combine(vault, "Livre.md"), "# Livre\n\n```formulario\ndestino: tabela:Livre\n```\n");
            var previousState = UrbeApp.LocalStatePath;
            var previousRoot = MainView.TypedDataFolder;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            MainView.TypedDataFolder = Path.Combine(dir, "app", "typed");
            try
            {
                var (view, window) = await OpenSemanticVaultAsync(dir, vault);
                view.ShowTypedData();
                var table = view.TypedDataPanel!.Table;
                Assert.True(table.CreateTable("Livre", "Anotacao:texto, Qtd:número"), table.Error);
                var store = (ITypedDataStore)typeof(MainView).GetField("_typedStore", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(view)!;
                view.OpenNoteByPath("Livre.md");
                view.Editor.ReadOnly = true;
                Dispatcher.UIThread.RunJobs();
                TableFormBlockView? form = null;
                await UiWait.UntilAsync(() => (form = view.Editor.Surface.GetVisualDescendants().OfType<TableFormBlockView>().FirstOrDefault()) is { Available: true }, "o formulario aparece", 5000, () => Dispatcher.UIThread.RunJobs());
                var boxes = form!.GetVisualDescendants().OfType<TextBox>().ToList();
                Assert.Equal(2, boxes.Count);
                void Enter(TextBox box) { box.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter }); Dispatcher.UIThread.RunJobs(); }

                boxes[0].Text = "primeira"; boxes[1].Text = "muitos";
                Enter(boxes[0]);                          // not the last: goes on, saves nothing
                Assert.Empty(store.List("Livre"));
                Enter(boxes[1]);                          // the last: saves — and "muitos" is not a number
                Assert.Empty(store.List("Livre"));
                Assert.NotNull(form!.ErrorOf("Qtd"));

                boxes[1].Text = "3";
                Enter(boxes[1]);
                Assert.Single(store.List("Livre"));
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

    /// <summary>P23-b (#1113): a reference field is CHOSEN from the rows (readable label, stable id stored); two with the same name are told apart; nothing is written by opening or choosing.</summary>
    [Fact]
    public async Task TableForm_AReferenceIsChosenFromTheRows_TwoWithTheSameNameAreToldApart_AndOnlySalvarWrites() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-p23e-" + Guid.NewGuid().ToString("N"));
            var vault = Path.Combine(dir, "vault");
            Directory.CreateDirectory(vault);
            File.WriteAllText(Path.Combine(vault, "Pedido.md"), "# Pedido\n\n```formulario\ndestino: tabela:Pedidos\n```\n");
            var previousState = UrbeApp.LocalStatePath;
            var previousRoot = MainView.TypedDataFolder;
            UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
            MainView.TypedDataFolder = Path.Combine(dir, "app", "typed");
            try
            {
                var (view, window) = await OpenSemanticVaultAsync(dir, vault);
                view.ShowTypedData();
                var store = (ITypedDataStore)typeof(MainView).GetField("_typedStore", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(view)!;
                store.Commit([DataOp.CreateType(new TypeDef("Clientes", 1, [new("Nome", FieldKind.Text)]))]);
                store.Commit([DataOp.CreateType(new TypeDef("Pedidos", 1, [new("Cliente", FieldKind.Reference, Required: true, RefType: "Clientes"), new("Obs", FieldKind.Text)]))]);
                store.Commit([DataOp.Insert("Clientes", new Dictionary<string, object?> { ["Nome"] = "Bia" }, id: "c1"), DataOp.Insert("Clientes", new Dictionary<string, object?> { ["Nome"] = "Bia" }, id: "c2"), DataOp.Insert("Clientes", new Dictionary<string, object?> { ["Nome"] = "Ana" }, id: "c3")]);
                view.OpenNoteByPath("Pedido.md");
                view.Editor.ReadOnly = true;
                Dispatcher.UIThread.RunJobs();
                TableFormBlockView? form = null;
                await UiWait.UntilAsync(() => (form = view.Editor.Surface.GetVisualDescendants().OfType<TableFormBlockView>().FirstOrDefault()) is { Available: true }, "o formulario aparece", 5000, () => Dispatcher.UIThread.RunJobs());

                var labels = form!.ChoicesOf("Cliente");
                Assert.Equal(4, labels.Count);                                   // nothing chosen + 3 rows
                Assert.Contains("Ana", labels);
                Assert.Equal(2, labels.Count(l => l.StartsWith("Bia · código ", StringComparison.Ordinal)));   // the two Bias can be told apart
                Assert.Equal(2, labels.Distinct().Count(l => l.StartsWith("Bia", StringComparison.Ordinal)));
                Assert.Empty(store.List("Pedidos"));                             // opening wrote nothing

                Assert.False(form.Save());                                       // required and nothing chosen: said, nothing written
                Assert.NotNull(form.ErrorOf("Cliente"));
                Assert.Empty(store.List("Pedidos"));

                form.Choose("Cliente", labels.ToList().FindIndex(l => l.EndsWith("c2", StringComparison.Ordinal)));   // deliberately the second Bia
                Assert.Empty(store.List("Pedidos"));                             // choosing alone writes nothing
                Assert.True(form.Save());
                Assert.Equal("c2", Assert.Single(store.List("Pedidos")).Values["Cliente"]!.GetValue<string>());
                Assert.False(form.Save());                                       // choice was cleared: a second tap makes nothing
                Assert.Single(store.List("Pedidos"));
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
