using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Urbe.Client;
using Urbe.Client.Ui;

namespace Urbe.Client.Tests;

/// <summary>
/// CST-043 (FeaturesCheck: "substituir as abas por um menu radial no canto inferior direito"): on a phone one round
/// button in the bottom right corner takes the place of the tab bar and of the separate Assistente button; it opens
/// Assistente, Notas and Grafos on a quarter arc, each with its name, and Voltar or a touch outside closes it. A
/// press-drag-release picks an item without the menu stopping open. Wide windows keep their rail.
/// </summary>
public sealed partial class HeadlessUiTests
{
    private static string Name(Control c) => Avalonia.Automation.AutomationProperties.GetName(c) ?? "";

    [Fact]
    public async Task RadialNav_ContextualEditorOnlyWithoutDuplicateLauncher() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var view = new MainView();
        var window = new Window { Width = 360, Height = 760, Content = view };
        window.Show();
        try
        {
            await view.LoadAsync(TutorialNotes.Load());
            await Settle(window, view);
            view.OpenNoteByPath("Tutorial/Comece aqui.md");
            await Settle(window, view);
            view.Editor.ToggleContextMode();
            view.Editor.SetMode(EditorMode.Visual);
            view.Editor.Focus();
            await Settle(window, view);
            var nav = view.Navigation;
            // no tab bar: Notas/Grafos are not on the screen until the menu opens
            Assert.DoesNotContain(view.GetVisualDescendants().OfType<TextBlock>(),
                t => t.Text is "Notas" or "Grafos" && t.IsEffectivelyVisible && t.FindAncestorOfType<WorkspaceView>() is null && t.FindAncestorOfType<NotesExplorer>() is null);
            Assert.False(view.AssistantLauncher.IsEffectivelyVisible);   // one round button, not two
            var trigger = nav.Trigger;
            Assert.True(trigger.IsEffectivelyVisible);
            Assert.Equal(56, trigger.Bounds.Width);
            Assert.Equal(56, trigger.Bounds.Height);
            var center = trigger.TranslatePoint(new Point(28, 28), view)!.Value;
            Assert.InRange(center.X, 300, 330);   // the bottom right corner, a 16 dp gutter
            Assert.True(center.Y + 28 <= window.Bounds.Height - view.Editor.BottomChrome + 1);
            Assert.Equal("Menu: Assistente, Notas, Estudo e Grafos", Name(trigger));
            Snapshot(window, "native-radial-closed.png");

            trigger.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Settle(window, view);
            Assert.True(nav.IsOpen);
            Assert.Equal("Fechar menu", Name(trigger));
            var items = nav.Items;
            Assert.Equal(["Assistente", "Notas", "Estudo", "Grafos"], items.Select(Name));
            var rects = new List<Rect>();
            foreach (var item in items)
            {
                Assert.True(item.IsEffectivelyVisible);
                var circle = nav.CircleOf(item);
                Assert.True(circle.Bounds.Width >= UrbeTokens.MinTouch && circle.Bounds.Height >= UrbeTokens.MinTouch);
                var r = new Rect(item.TranslatePoint(new Point(0, 0), view)!.Value, item.Bounds.Size);
                Assert.True(r.X >= 0 && r.Right <= 360 && r.Y >= 0 && r.Bottom <= 760, Name(item) + " fora da tela: " + r);
                Assert.DoesNotContain(rects, o => o.Intersects(r));   // labels never cover another item
                rects.Add(r);
                Assert.Contains(item.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == Name(item) && t.IsEffectivelyVisible);
            }
            Assert.True(nav.IsActive("Notas"));
            Assert.Same(items[0], TopLevel.GetTopLevel(view)!.FocusManager!.GetFocusedElement());   // keyboard and TalkBack start on the menu
            Snapshot(window, "native-radial-open.png");

            // Voltar closes the menu first, and nothing else
            Assert.True(view.HandleSystemBack());
            Assert.False(nav.IsOpen);
            Assert.False(items[0].IsVisible);

            // a touch outside closes it too
            nav.Open();
            nav.Scrim.RaiseEvent(new PointerPressedEventArgs(nav.Scrim, new Pointer(1, PointerType.Touch, true), window,
                new Point(10, 10), 0, new PointerPointProperties(RawInputModifiers.None, PointerUpdateKind.LeftButtonPressed), KeyModifiers.None));
            Assert.False(nav.IsOpen);

            // Grafos: the graphs' chooser; Notas: back to the Área de trabalho
            nav.Open();
            items.Single(x => Name(x) == "Grafos").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Settle(window, view);
            Assert.False(nav.IsOpen);
            Assert.True(view.Dialogs.IsOpen);
            view.Dialogs.Cancel();
            await Settle(window, view);

            // Assistente: the panel opens and the round button gives it the corner
            nav.Open();
            items[0].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Settle(window, view);
            Assert.True(view.Assistant.CompactActive);
            Assert.False(trigger.IsEffectivelyVisible);
            view.Assistant.DismissCompact();
            await Settle(window, view);
            Assert.True(trigger.IsEffectivelyVisible);
            Assert.False(view.AssistantLauncher.IsEffectivelyVisible);
            return true;
        }
        finally { window.Close(); }
    }, CancellationToken.None));

    [Fact]
    public async Task RadialNav_PressDragReleasePicksWithoutStoppingOpen() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var view = new MainView();
        var window = new Window { Width = 360, Height = 760, Content = view };
        window.Show();
        try
        {
            await view.LoadAsync(TutorialNotes.Load());
            await Settle(window, view);
            view.OpenNoteByPath("Tutorial/Comece aqui.md");
            await Settle(window, view);
            view.Editor.ToggleContextMode();
            view.Editor.SetMode(EditorMode.Visual);
            view.Editor.Focus();
            await Settle(window, view);
            var nav = view.Navigation;
            var start = nav.Trigger.TranslatePoint(new Point(28, 28), window)!.Value;
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + new Point(-8, -6));          // a wobble is still a tap
            Assert.False(nav.IsOpen);
            window.MouseMove(start + new Point(-40, -10));        // a drag opens the menu under the finger
            await Settle(window, view);
            Assert.True(nav.IsOpen);
            Assert.Equal("Grafos", nav.Highlighted);
            window.MouseMove(start + new Point(-6, -90));         // up: the Assistente
            Assert.Equal("Assistente", nav.Highlighted);
            window.MouseUp(start + new Point(-6, -90), MouseButton.Left);
            await Settle(window, view);
            Assert.False(nav.IsOpen);
            Assert.True(view.Assistant.CompactActive);
            view.Assistant.DismissCompact();
            await Settle(window, view);

            // released back on the button: nothing chosen, the menu closes
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + new Point(-60, -60));
            Assert.Equal("Notas", nav.Highlighted);
            window.MouseMove(start + new Point(4, 4));
            Assert.Null(nav.Highlighted);
            window.MouseUp(start + new Point(4, 4), MouseButton.Left);
            await Settle(window, view);
            Assert.False(nav.IsOpen);
            Assert.False(view.Assistant.IsVisible);
            Assert.False(view.Dialogs.IsOpen);

            // dragged far past the arc: a way out, nothing chosen
            window.MouseDown(start, MouseButton.Left);
            window.MouseMove(start + new Point(-60, -60));
            window.MouseMove(new Point(2, 300));
            Assert.Null(nav.Highlighted);
            window.MouseUp(new Point(2, 300), MouseButton.Left);
            await Settle(window, view);
            Assert.False(nav.IsOpen);
            Assert.True(view.Editor.IsVisible);
            Assert.False(view.Explorer.Overlaid);
            Assert.False(view.Dialogs.IsOpen);

            // a plain tap opens and keeps it open (for those who look before choosing)
            window.MouseDown(start, MouseButton.Left);
            window.MouseUp(start, MouseButton.Left);
            await Settle(window, view);
            Assert.True(nav.IsOpen);
            return true;
        }
        finally { window.Close(); }
    }, CancellationToken.None));

    [Fact]
    public async Task RadialNav_DoesNotCoverReadingEditingControlOnCompactEditor() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var view = new MainView();
        var window = new Window { Width = 360, Height = 760, Content = view };
        window.Show();
        try
        {
            await view.LoadAsync(TutorialNotes.Load());
            view.OpenNoteByPath("Tutorial/Comece aqui.md");
            // writing in Fonte (focus, keyboard up): the menu leaves the text alone
            view.Editor.ToggleContextMode();
            Assert.Equal(EditorMode.Fonte, view.Editor.Mode);
            view.Editor.Editor.Focus();
            await Settle(window, view);
            Assert.False(view.Navigation.IsVisible);
            // reading: the menu and the Leitura/Edição switch both on the screen, apart
            view.Editor.SetMode(EditorMode.Visual);
            view.Editor.Focus();
            await Settle(window, view);
            var chip = view.Editor.GetLogicalDescendants().OfType<Button>()
                .Single(b => Name(b).StartsWith("Modo edição:", StringComparison.Ordinal));
            foreach (var width in new[] { 320.0, 360.0, 412.0 })
            {
                window.Width = width;
                await Settle(window, view);
                Assert.False(view.AssistantLauncher.IsEffectivelyVisible);
                Assert.True(view.Navigation.Trigger.IsEffectivelyVisible);
                Assert.True(chip.IsEffectivelyVisible);
                Assert.Equal(Dock.Right, DockPanel.GetDock(chip));
                // the menu floats above the editor's bottom controls: the toolbar's last button stays uncovered too
                var navTop = view.Navigation.Trigger.TranslatePoint(new Point(0, 0), window)!.Value.Y + view.Navigation.Trigger.Bounds.Height;
                Assert.True(navTop <= window.Bounds.Height - view.Editor.BottomChrome + 1, $"{navTop} / {view.Editor.BottomChrome}");
                var readOrigin = chip.TranslatePoint(new Point(0, 0), window)!.Value;
                var navOrigin = view.Navigation.Trigger.TranslatePoint(new Point(0, 0), window)!.Value;
                var readRect = new Rect(readOrigin, chip.Bounds.Size);
                var navRect = new Rect(navOrigin, view.Navigation.Trigger.Bounds.Size);
                Assert.False(readRect.Intersects(navRect),
                    $"CST-143: menu radial cobre leitura/edição em {width} dp: {readRect} / {navRect}");
                Assert.True(readRect.X >= 0 && readRect.Right <= width);
                chip.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.True(view.Editor.ReadOnly);
                chip.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.False(view.Editor.ReadOnly);
            }

            window.Width = 1100;
            await Settle(window, view);
            Assert.Equal(Dock.Right, DockPanel.GetDock(chip));
            Assert.False(view.Navigation.IsEffectivelyVisible);
            return true;
        }
        finally { window.Close(); }
    }, CancellationToken.None));

    [Fact]
    public async Task FloatingButtons_NeverCoverTheEditorsBottomControlsAtAnySizeOrOrientation() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
    {
        // CST-143: the radial menu (phone) and the Assistente launcher (wide window, a phone on its side) share the
        // bottom right corner with the Leitura/Edição switch and the editor's bar
        var view = new MainView();
        var window = new Window { Width = 360, Height = 760, Content = view };
        window.Show();
        try
        {
            await view.LoadAsync(TutorialNotes.Load());
            view.OpenNoteByPath("Tutorial/Comece aqui.md");
            await Settle(window, view);
            var chip = view.Editor.GetLogicalDescendants().OfType<Button>().Single(b => Name(b).StartsWith("Modo edição:", StringComparison.Ordinal));
            Rect At(Control c) => new(c.TranslatePoint(default, window)!.Value, c.Bounds.Size);
            view.Editor.ToggleContextMode();   // select the editing controls before checking their geometry
            var sizes = new (double W, double H)[] { (320, 640), (360, 760), (412, 900), (640, 360), (760, 412), (900, 412), (1100, 800), (1280, 720), (1920, 1080) };
            foreach (var mode in new[] { EditorMode.Visual, EditorMode.Fonte })
                foreach (var (w, h) in sizes)
                {
                    window.Width = w;
                    window.Height = h;
                    view.Editor.SetMode(mode);
                    view.Editor.Focus();   // reading, not writing: the floating menu is on the screen
                    await Settle(window, view);
                    var floating = view.GetVisualDescendants().OfType<Button>()
                        .Where(b => b.IsEffectivelyVisible && !view.Editor.IsVisualAncestorOf(b)
                            && (ReferenceEquals(b, view.Navigation.Trigger) || Name(b) is "Abrir Assistente" or "Assistente: aguardando sua resposta"))
                        .ToList();
                    // only a phone where someone is writing hides the menu (it comes back when the writing ends)
                    if (floating.Count == 0) { Assert.True(view.Editor.Writing && w < 760, $"{mode} {w}x{h}: sem botão flutuante"); continue; }
                    // every control of the editor's bottom edge: the switch, the footer and the bar along the bottom
                    var bottom = view.Editor.GetVisualDescendants().OfType<Button>()
                        .Where(b => b.IsEffectivelyVisible && b.Bounds.Width > 0 && At(b).Bottom > h - view.Editor.BottomChrome - 8)
                        .ToList();
                    Assert.Contains(chip, bottom);
                    foreach (var f in floating)
                    {
                        var fr = At(f);
                        Assert.True(fr.Right <= w + .5 && fr.Bottom <= h + .5, $"{w}x{h}: {Name(f)} fora da janela {fr}");
                        foreach (var b in bottom)
                            Assert.False(fr.Intersects(At(b)), $"CST-143 {mode} {w}x{h}: {Name(f)} {fr} cobre {Name(b)} {At(b)}");
                    }
                }
            Snapshot(window, "native-floating-buttons-1920.png");
            return true;
        }
        finally { window.Close(); }
    }, CancellationToken.None));

    [Fact]
    public async Task RadialNav_WorksOverTheEditorAndStaysOffWideWindows() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var view = new MainView();
        var window = new Window { Width = 360, Height = 760, Content = view };
        window.Show();
        try
        {
            await view.LoadAsync(TutorialNotes.Load());
            await Settle(window, view);
            view.Editor.Open(new CityNote("Tutorial/Comece aqui.md", TutorialNotes.Load().First(n => n.Path == "Tutorial/Comece aqui.md").Content));
            await Settle(window, view);
            var nav = view.Navigation;
            Assert.False(nav.Trigger.IsEffectivelyVisible);
            var more = view.Editor.GetLogicalDescendants().OfType<Button>().Single(b => ToolTip.GetTip(b) as string == "Mais ações");
            more.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); await Settle(window, view);
            ClickButtonWithText(view.Dialogs, "Arquivos");
            await Settle(window, view);
            Assert.True(view.NotesOverEditor);          // the notes come over the note, which stays open behind
            Assert.True(view.Editor.IsVisible);
            Assert.True(view.HandleSystemBack());
            Assert.False(view.NotesOverEditor);
            await Settle(window, view);
            Assert.False(nav.Trigger.IsEffectivelyVisible);
            Click(more);
            await Settle(window, view);
            ClickButtonWithText(view.Dialogs, "Editar Markdown");
            await Settle(window, view);
            Assert.Equal(EditorMode.Fonte, view.Editor.Mode);
            view.Editor.SetMode(EditorMode.Visual);
            view.Editor.Focus();
            await Settle(window, view);
            Assert.True(nav.Trigger.IsEffectivelyVisible);

            window.Width = 1100;
            await Settle(window, view);
            Assert.False(nav.IsEffectivelyVisible);
            Assert.True(view.AssistantLauncher.IsEffectivelyVisible);
            Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Grafos" && t.IsEffectivelyVisible);   // the rail
            return true;
        }
        finally { window.Close(); }
    }, CancellationToken.None));
}
