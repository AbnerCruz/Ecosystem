using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Urbe.Client;
using Urbe.Client.Ui;

namespace Urbe.Client.Tests;

/// <summary>
/// Keyboard, focus and accessible names of the two panels with the most controls that are not plain buttons: the semantic Inspetor
/// and the typed-data table (MAPA-REQUISITOS-E-UX B.2/B.3/B.5). Headless: the real MainView on a real vault, keys sent to the
/// window. It proves the Tab path, Enter/Space, Escape and where the focus is; it is NOT a screen-reader (TalkBack/Narrador) check
/// and NOT a device check.
/// </summary>
public sealed partial class HeadlessUiTests
{
    private static IInputElement? FocusedIn(Window w) => w.FocusManager?.GetFocusedElement();

    private static void Press(Window w, Key key, PhysicalKey physical, RawInputModifiers mods = RawInputModifiers.None)
    {
        w.KeyPress(key, mods, physical, null);
        w.KeyRelease(key, mods, physical, null);   // Space activates a button on release
        Dispatcher.UIThread.RunJobs();
    }

    private static void PressTab(Window w, bool back = false) => Press(w, Key.Tab, PhysicalKey.Tab, back ? RawInputModifiers.Shift : RawInputModifiers.None);

    private static bool Inside(Visual panel, object? e) => e is Visual v && (ReferenceEquals(v, panel) || panel.IsVisualAncestorOf(v));

    /// <summary>What a person can reach with Tab: the visible, enabled, focusable buttons and text fields, in tree order.</summary>
    private static List<Control> Actionable(Control panel) => panel.GetVisualDescendants().OfType<Control>()
        .Where(c => c is Button or TextBox or ComboBox or ListBox && c.Focusable && c.IsEffectivelyVisible && c.IsEffectivelyEnabled
            && c.FindAncestorOfType<Avalonia.Controls.Primitives.ScrollBar>() is null).ToList();

    private static string Describe(IInputElement? e) => e is Control c ? (AutomationProperties.GetName(c) ?? c.GetType().Name) : "nada";

    /// <summary>Every button, text field, combo box and list inside the panel has an explicit accessible name (not just a button's text).</summary>
    private static List<string> UnnamedControls(Control panel) => panel.GetVisualDescendants().OfType<Control>()
        .Where(c => c is Button or TextBox or ComboBox or ListBox && c.IsEffectivelyVisible
            && c.FindAncestorOfType<Avalonia.Controls.Primitives.ScrollBar>() is null && c.FindAncestorOfType<Slider>() is null)
        .Where(c => string.IsNullOrWhiteSpace(AutomationProperties.GetName(c)))
        .Select(c => c.GetType().Name + " em " + string.Join(">", c.GetVisualAncestors().OfType<Control>().Take(3).Select(a => a.GetType().Name))).ToList();

    private async Task<(MainView View, Window Window, string Dir)> OpenInspectorRigAsync(double width = 1100, double height = 760)
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-inspkb-" + Guid.NewGuid().ToString("N"));
        var vault = Path.Combine(dir, "vault");
        Directory.CreateDirectory(vault);
        File.WriteAllText(Path.Combine(vault, "Personagens.md"), "# Personagens\n\n@PersonagemA = Claudio ^sym-aaaa1111\n@Cidade = Valdória ^sym-bbbb2222\n");
        File.WriteAllText(Path.Combine(vault, "Capitulo.md"), "# Capítulo I\n\n@PersonagemA chegou às muralhas de @Cidade.\n\n@Fantasma não foi declarado.\n");
        File.WriteAllText(Path.Combine(vault, "Capitulo2.md"), "# Capítulo II\n\n@PersonagemA partiu.\n");
        var (view, window) = await OpenSemanticVaultAsync(dir, vault, width, height);
        view.OpenNoteByPath("Capitulo.md");
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        view.Editor.SetMode(EditorMode.Fonte);   // the plain text box is the control a person types in
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        return (view, window, dir);
    }

    [Fact]
    public async Task SemanticInspector_KeyboardFocusAndNames() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var previous = UrbeApp.LocalStatePath;
        string? dir = null;
        try
        {
            foreach (var (w, h) in new[] { (1100.0, 760.0), (412.0, 860.0) })
            {
                var rig = await OpenInspectorRigAsync(w, h);
                dir = rig.Dir;
                UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
                var (view, window) = (rig.View, rig.Window);
                var panel = view.Editor.SemanticInspector;
                var editorBox = view.Editor.Editor;

                // the person is typing in the note when the Inspetor is asked for
                Assert.True(editorBox.Focus());
                Assert.Same(editorBox, FocusedIn(window));
                view.ShowSemanticInspector("PersonagemA");
                window.UpdateLayout();
                Assert.True(panel.IsVisible);

                // 1. names: the panel, every button, every text field / combo / list inside it
                Assert.Equal("Inspetor semântico", AutomationProperties.GetName(panel));
                Assert.Empty(UnnamedControls(panel));
                Assert.Contains(Actionable(panel), c => AutomationProperties.GetName(c) == "Fechar o Inspetor semântico");

                // 2. opening moved the keyboard focus into the panel (onto the chip of the inspected name), not nowhere
                await UiWait.UntilAsync(() => Inside(panel, FocusedIn(window)), "o foco entrou no Inspetor ao abrir");
                Assert.Equal("Inspecionar @PersonagemA", Describe(FocusedIn(window)));

                // 3. Tab reaches every actionable control, once each, in reading order, starting at Fechar
                var expected = Actionable(panel).Select(c => AutomationProperties.GetName(c) ?? "").ToList();
                Assert.True(expected.Count >= 5, string.Join("|", expected));   // Fechar, 3 chips, declaring note, 2 consumers
                Assert.Equal("Fechar o Inspetor semântico", expected[0]);
                Assert.True(Actionable(panel)[0].Focus());
                var reached = new List<string> { Describe(FocusedIn(window)) };
                for (int i = 0; i < expected.Count - 1; i++) { PressTab(window); Assert.True(Inside(panel, FocusedIn(window)), "Tab saiu do painel em " + reached.Count); reached.Add(Describe(FocusedIn(window))); }
                Assert.Equal(expected, reached);
                PressTab(window, back: true);
                Assert.Equal(expected[^2], Describe(FocusedIn(window)));   // Shift+Tab walks back

                // 4. Enter activates a chip: the Inspetor shows the other name and the focus is on that name's chip (the old one was rebuilt)
                var cidade = Actionable(panel).First(c => AutomationProperties.GetName(c) == "Inspecionar @Cidade");
                Assert.True(cidade.Focus());
                Press(window, Key.Enter, PhysicalKey.Enter);
                Assert.Equal("Cidade", panel.Inspection!.Name);
                await UiWait.UntilAsync(() => Describe(FocusedIn(window)) == "Inspecionar @Cidade" && Inside(panel, FocusedIn(window)), "foco no chip de @Cidade depois de Enter");

                // 5. Space activates too
                var pa = Actionable(panel).First(c => AutomationProperties.GetName(c) == "Inspecionar @PersonagemA");
                Assert.True(pa.Focus());
                Press(window, Key.Space, PhysicalKey.Space);
                Assert.Equal("PersonagemA", panel.Inspection!.Name);
                await UiWait.UntilAsync(() => Describe(FocusedIn(window)) == "Inspecionar @PersonagemA", "foco no chip de @PersonagemA depois de Espaço");

                // 6. choosing a consumer with the keyboard opens that note and the focus stays in the panel, on a live control
                var consumer = Actionable(panel).First(c => AutomationProperties.GetName(c)!.StartsWith("Consumidor: Capitulo2.md"));
                Assert.True(consumer.Focus());
                Press(window, Key.Enter, PhysicalKey.Enter);
                await UiWait.UntilAsync(() => view.Editor.Current?.Path == "Capitulo2.md", "a nota do consumidor abriu");
                await UiWait.UntilAsync(() => FocusedIn(window) is Visual { IsEffectivelyVisible: true } f && Inside(panel, f), "foco ainda dentro do Inspetor depois de escolher o consumidor");
                Assert.Equal("PersonagemA", panel.Inspection!.Name);

                // 7. a refresh while typing in the note does not steal the focus from the note
                view.Editor.SetMode(EditorMode.Fonte);
                Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Assert.True(view.Editor.Editor.Focus());
                view.ShowSemanticInspector("PersonagemA");
                Dispatcher.UIThread.RunJobs();
                await Pump(10);
                Assert.Same(view.Editor.Editor, FocusedIn(window));

                // 8. Escape closes and the focus goes back to the note's text box
                Assert.True(Actionable(panel)[0].Focus());
                Press(window, Key.Escape, PhysicalKey.Escape);
                Assert.False(panel.IsVisible);
                await UiWait.UntilAsync(() => ReferenceEquals(FocusedIn(window), view.Editor.Editor), "Esc devolveu o foco ao editor");

                // 9. Fechar (Enter on the button) does the same; so does another side panel hiding the Inspetor while the focus was inside it
                view.ShowSemanticInspector("Cidade");
                await UiWait.UntilAsync(() => Inside(panel, FocusedIn(window)), "foco dentro ao reabrir");
                Assert.True(Actionable(panel)[0].Focus());
                Press(window, Key.Enter, PhysicalKey.Enter);
                Assert.False(panel.IsVisible);
                await UiWait.UntilAsync(() => ReferenceEquals(FocusedIn(window), view.Editor.Editor), "Fechar devolveu o foco ao editor");
                view.ShowSemanticInspector("Cidade");
                await UiWait.UntilAsync(() => Inside(panel, FocusedIn(window)), "foco dentro ao reabrir de novo");
                view.ShowEditorConnections();
                Assert.False(panel.IsVisible);
                await UiWait.UntilAsync(() => FocusedIn(window) is Visual { IsEffectivelyVisible: true } f && !Inside(panel, f), "foco não ficou num painel escondido");

                window.Close();
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
            return true;
        }
        finally { UrbeApp.LocalStatePath = previous; }
    }, CancellationToken.None));

    private async Task<(MainView View, Window Window, string Dir)> OpenTypedRigAsync(double width = 1100, double height = 760)
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-tablekb-" + Guid.NewGuid().ToString("N"));
        var vault = Path.Combine(dir, "vault");
        Directory.CreateDirectory(vault);
        File.WriteAllText(Path.Combine(vault, "Comece.md"), "# Comece\n");
        UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
        MainView.TypedDataFolder = Path.Combine(dir, "app", "typed");
        var (view, window) = await OpenSemanticVaultAsync(dir, vault, width, height);
        view.OpenNoteByPath("Comece.md");
        Dispatcher.UIThread.RunJobs();
        view.Editor.SetMode(EditorMode.Fonte);
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        return (view, window, dir);
    }

    [Fact]
    public async Task TypedDataTable_KeyboardFocusAndNames() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var previousState = UrbeApp.LocalStatePath;
        var previousRoot = MainView.TypedDataFolder;
        string? dir = null;
        try
        {
            foreach (var (w, h) in new[] { (1100.0, 760.0), (412.0, 860.0) })
            {
                var rig = await OpenTypedRigAsync(w, h);
                dir = rig.Dir;
                var (view, window) = (rig.View, rig.Window);
                var editorBox = view.Editor.Editor;
                Assert.True(editorBox.Focus());

                view.ShowTypedData();
                var panel = view.TypedDataPanel!;
                window.UpdateLayout();
                Assert.True(panel.IsVisible);
                var table = panel.Table;
                Assert.Equal("Tabela de dados", AutomationProperties.GetName(panel));

                // opening moved the focus into the screen (onto the name of the first table to create: there is none yet)
                await UiWait.UntilAsync(() => Inside(panel, FocusedIn(window)), "o foco entrou na tabela ao abrir (está em " + Describe(FocusedIn(window)) + ")", 3000);
                Assert.Equal("Nome da tabela", Describe(FocusedIn(window)));

                // create a table with the keyboard: type, Tab to the next field, then Space on "Criar tabela"
                FieldNamed(panel, "Nome da tabela").Text = "Compras";
                FieldNamed(panel, "Colunas").Text = "Item:texto, Preço:número, Total=Preço*2";
                var make = Actionable(panel).First(c => AutomationProperties.GetName(c) == "Criar tabela");
                Assert.True(make.Focus());
                Press(window, Key.Space, PhysicalKey.Space);
                Assert.Null(table.Error);
                Assert.Equal("Compras", table.Selected);
                await UiWait.UntilAsync(() => Describe(FocusedIn(window)) == "Novo Item", "foco na primeira coluna da próxima linha depois de criar a tabela");

                // add rows: Enter on "Adicionar linha" and Space on it; the focus returns to the first new field each time
                for (int n = 1; n <= 3; n++)
                {
                    FieldNamed(panel, "Novo Item").Text = "Item " + n;
                    FieldNamed(panel, "Novo Preço").Text = (n * 10).ToString();
                    var add = Actionable(panel).First(c => AutomationProperties.GetName(c) == "Adicionar linha");
                    Assert.True(add.Focus());
                    Press(window, n == 2 ? Key.Space : Key.Enter, n == 2 ? PhysicalKey.Space : PhysicalKey.Enter);
                    Assert.Null(table.Error);
                    var rows = n;
                    await UiWait.UntilAsync(() => Describe(FocusedIn(window)) == "Novo Item" && Inside(panel, FocusedIn(window)), "foco em Novo Item depois de adicionar a linha " + rows);
                    Assert.Contains(Enumerable.Range(1, n).Select(k => FieldNamed(panel, "Item, linha " + k).Text), t => t == "Item " + n);   // the store decides the row order
                }

                // 1. names: every button, text field (grid cells included), combo and list in the screen
                window.UpdateLayout();
                Assert.Empty(UnnamedControls(panel));
                Assert.Contains(Actionable(panel), c => AutomationProperties.GetName(c) == "Voltar");
                Assert.Contains(Actionable(panel), c => AutomationProperties.GetName(c) == "Excluir linha 3");
                Assert.Contains(Actionable(panel), c => AutomationProperties.GetName(c) == "Total, linha 2");

                // 2. Tab reaches every actionable control once each, in tree order (Voltar, chips, cells row by row, delete, new row, add, create)
                var expected = Actionable(panel).Select(c => AutomationProperties.GetName(c) ?? "").ToList();
                Assert.Equal("Voltar", expected[0]);
                Assert.True(expected.Count >= 16, string.Join("|", expected));
                Assert.True(Actionable(panel)[0].Focus());
                var reached = new List<string> { Describe(FocusedIn(window)) };
                for (int i = 0; i < expected.Count - 1; i++) { PressTab(window); Assert.True(Inside(panel, FocusedIn(window)), "Tab saiu da tabela em " + string.Join("|", reached)); reached.Add(Describe(FocusedIn(window))); }
                Assert.Equal(expected, reached);

                // 3. editing a cell and leaving it with Tab commits and the focus lands on the next cell (rebuilt), not on nothing
                var cell = FieldNamed(panel, "Item, linha 1");
                Assert.True(cell.Focus());
                cell.Text = "Caneta";
                PressTab(window);
                await UiWait.UntilAsync(() => Describe(FocusedIn(window)) == "Preço, linha 1", "foco na célula seguinte depois de editar e Tab");
                Assert.Equal("Caneta", FieldNamed(panel, "Item, linha 1").Text);
                Assert.Null(table.Error);

                // Enter commits and keeps the focus on the same cell
                var price = FieldNamed(panel, "Preço, linha 1");
                price.Text = "12,5";
                Press(window, Key.Enter, PhysicalKey.Enter);
                await UiWait.UntilAsync(() => Describe(FocusedIn(window)) == "Preço, linha 1", "foco na mesma célula depois de Enter");
                Assert.Equal("25", FieldNamed(panel, "Total, linha 1").Text);

                // a refused value is said in words and the focus stays on the cell
                FieldNamed(panel, "Preço, linha 1").Text = "abc";
                Press(window, Key.Enter, PhysicalKey.Enter);
                Assert.NotNull(table.Error);
                await UiWait.UntilAsync(() => Describe(FocusedIn(window)) == "Preço, linha 1", "foco na célula depois da recusa");
                Assert.Equal("12,5", FieldNamed(panel, "Preço, linha 1").Text);

                // 4. Escape in a cell with an unsaved edit undoes it and does not close the screen; the next Escape closes
                var again = FieldNamed(panel, "Item, linha 2");
                Assert.True(again.Focus());
                var row2 = again.Text;
                again.Text = "Mudou";
                Press(window, Key.Escape, PhysicalKey.Escape);
                Assert.True(panel.IsVisible);
                Assert.Equal(row2, FieldNamed(panel, "Item, linha 2").Text);

                // 5. delete rows with the keyboard: the focus goes to the next row's delete button, then the one above, then the new row
                var row3 = FieldNamed(panel, "Item, linha 3").Text;
                var del2 = Actionable(panel).First(c => AutomationProperties.GetName(c) == "Excluir linha 2");
                Assert.True(del2.Focus());
                Press(window, Key.Enter, PhysicalKey.Enter);
                await UiWait.UntilAsync(() => Describe(FocusedIn(window)) == "Excluir linha 2" && FieldNamed(panel, "Item, linha 2").Text == row3, "foco no botão da linha que subiu depois de excluir");
                Assert.True(Actionable(panel).First(c => AutomationProperties.GetName(c) == "Excluir linha 2").IsEffectivelyVisible);
                Press(window, Key.Space, PhysicalKey.Space);
                await UiWait.UntilAsync(() => Describe(FocusedIn(window)) == "Excluir linha 1", "foco na linha de cima depois de excluir a última");
                Press(window, Key.Enter, PhysicalKey.Enter);
                await UiWait.UntilAsync(() => Describe(FocusedIn(window)) == "Novo Item", "foco na linha nova depois de excluir tudo");

                // 6. choosing another table with Enter/Space keeps the focus on its chip
                Assert.True(table.CreateTable("Clientes", "Nome:texto"));
                await UiWait.UntilAsync(() => Describe(FocusedIn(window)) is "Novo Nome" or "Criar tabela", "foco depois de criar outra tabela");
                var chip = Actionable(panel).First(c => AutomationProperties.GetName(c) == "Compras");
                Assert.True(chip.Focus());
                Press(window, Key.Enter, PhysicalKey.Enter);
                Assert.Equal("Compras", table.Selected);
                await UiWait.UntilAsync(() => Describe(FocusedIn(window)) == "Compras" && FocusedIn(window) is Visual { IsEffectivelyVisible: true }, "foco no botão da tabela escolhida");

                // 7. Escape closes and returns the focus to the note's text box; Voltar does the same
                Assert.True(Actionable(panel)[0].Focus());
                Press(window, Key.Escape, PhysicalKey.Escape);
                Assert.False(panel.IsVisible);
                await UiWait.UntilAsync(() => ReferenceEquals(FocusedIn(window), view.Editor.Editor), "Esc devolveu o foco ao editor");
                Assert.True(editorBox.Focus());
                view.ShowTypedData();
                await UiWait.UntilAsync(() => Inside(panel, FocusedIn(window)), "foco dentro ao reabrir");
                Assert.True(Actionable(panel)[0].Focus());
                Press(window, Key.Enter, PhysicalKey.Enter);   // Voltar
                Assert.False(panel.IsVisible);
                await UiWait.UntilAsync(() => ReferenceEquals(FocusedIn(window), view.Editor.Editor), "Voltar devolveu o foco ao editor");

                // system Back (Android) closes it from anywhere and leaves the focus on something real
                view.ShowTypedData();
                await UiWait.UntilAsync(() => Inside(panel, FocusedIn(window)), "foco dentro ao reabrir de novo");
                Assert.True(view.HandleSystemBack());
                Assert.False(panel.IsVisible);
                await UiWait.UntilAsync(() => FocusedIn(window) is Visual { IsEffectivelyVisible: true } f && !Inside(panel, f), "Voltar do sistema não deixou o foco no painel escondido");

                window.Close();
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
            return true;
        }
        finally { UrbeApp.LocalStatePath = previousState; MainView.TypedDataFolder = previousRoot; }
    }, CancellationToken.None));
}
