using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Lunet.Client;
using Lunet.Client.Views;
using Lunet.Core;
using Lunet.Studio.Interface;

namespace Lunet.Tests;

/// <summary>The Interface Studio as a canvas: select by touch, add from tools, reorder by dragging, edit in the inspector, test the touch.</summary>
public sealed class InterfaceStudioJourneyTests
{
    private static void Press(Control view, string label)
    {
        view.GetLogicalDescendants().OfType<Button>().First(b => AutomationProperties.GetName(b) == label)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    private static void Tap(Window window, Point at)
    {
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public void SelectAddReorderEditTestAndSave()
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-ui-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var storage = new StudioAssetWorkspace(root);
                const string path = "Content/Interface/menu.interface.json";
                storage.WriteText(path, InterfacePreviewSession.Initial);
                var view = new InterfaceStudioView(storage, path, () => { });
                var window = new Window { Width = 412, Height = 915, Content = view };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                // Tap selects the element under the finger, and the inspector opens on it.
                Tap(window, view.PointOf("play")!.Value);
                Assert.Equal("play", view.Selected);
                var sheet = view.GetLogicalDescendants().OfType<Lunet.Client.Ui.StudioSheet>().Single();
                Assert.Equal("Propriedades", sheet.Page);

                // A button from the tools joins the selected element's stack, with its own event.
                Press(view, "Botão");
                Assert.Equal("botao", view.Selected);
                Assert.Equal("botao", InterfacePreviewSession.Properties(view.Source, "botao")["event"]!.ToString());

                // Dragging it above the title reorders the stack.
                var from = view.PointOf("botao")!.Value;
                var to = view.PointOf("title")!.Value - new Point(0, 10);
                window.MouseDown(from, MouseButton.Left);
                window.MouseMove(new Point(from.X, (from.Y + to.Y) / 2));
                window.MouseMove(to);
                window.MouseUp(to, MouseButton.Left);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal(0, InterfacePreviewSession.IndexOf(view.Source, "botao"));

                // The inspector edits the text: applied on Enter, one undo step.
                var text = view.GetLogicalDescendants().OfType<TextBox>().First(t => t.PlaceholderText == "Texto");
                text.Text = "Sair";
                text.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal("Sair", InterfacePreviewSession.Properties(view.Source, "botao")["text"]!.ToString());
                Press(view, "Desfazer");
                Assert.Equal("Botão", InterfacePreviewSession.Properties(view.Source, "botao")["text"]!.ToString());
                Press(view, "Refazer");

                // Test mode hands the touch to the layout: the game's event fires, nothing is selected or moved.
                Press(view, "Testar toques");
                string before = view.Source;
                Tap(window, view.PointOf("play")!.Value);
                Assert.Equal("start", view.LastEvent);
                Assert.Equal(before, view.Source);
                Press(view, "Voltar a editar");

                Assert.True(view.Close());
                window.Close();
                string saved = storage.ReadText(path);
                Assert.Contains("Sair", saved);
                using var reopened = new InterfacePreviewSession(saved, 360, 640, true, storage.Exists, storage.ReadBytes);
                Assert.Equal(["hud", "botao", "title", "play", "volume"], reopened.Ids);
            });
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Model_RemoveReorderOffsetAndRenameKeepIdsUnique()
    {
        string json = InterfacePreviewSession.Initial;
        Assert.Throws<InvalidDataException>(() => InterfacePreviewSession.Set(json, "play", "id", System.Text.Json.Nodes.JsonValue.Create("title")));
        Assert.Throws<InvalidDataException>(() => InterfacePreviewSession.Remove(json, "hud"));
        Assert.Equal("play-2", InterfacePreviewSession.FreeId(json, "play"));
        string moved = InterfacePreviewSession.Reorder(json, "volume", 0);
        Assert.Equal(0, InterfacePreviewSession.IndexOf(moved, "volume"));
        string removed = InterfacePreviewSession.Remove(moved, "play");
        Assert.Throws<InvalidDataException>(() => InterfacePreviewSession.Properties(removed, "play"));
        string offset = InterfacePreviewSession.Offset(json, "hud", 4, -2);
        Assert.Equal("[16,10]", InterfacePreviewSession.Properties(offset, "hud")["offsetMin"]!.ToJsonString());
    }
}

/// <summary>Particles: the aim is dragged on the preview, the knobs are grouped in the sheet, and the file saves.</summary>
public sealed class ParticleStudioJourneyTests
{
    [Fact]
    public void DraggingTheAimChangesTheDirection_AndTheEffectSaves()
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-fx-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                var storage = new StudioAssetWorkspace(Path.Combine(root, "fx"));
                const string path = "Content/Effects/fogo.particles.json";
                var view = new ParticleStudioView(shell, path, () => { }, storage);
                window.Content = view;
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                view.Draft.Spread = 60;
                view.Draft.Direction = 0;
                view.GetLogicalDescendants().OfType<Button>().First(b => AutomationProperties.GetName(b) == "Reiniciar")
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                // Drag the aim handle from "right" to straight down (90° on screen).
                var tip = view.AimHandle;
                var below = new Point(tip.X - 100, tip.Y + 100);
                window.MouseDown(tip, MouseButton.Left);
                window.MouseMove(new Point(tip.X - 50, tip.Y + 50));
                window.MouseMove(below);
                window.MouseUp(below, MouseButton.Left);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.InRange(view.Draft.Direction, 60, 120);

                var sheet = view.GetLogicalDescendants().OfType<Lunet.Client.Ui.StudioSheet>().Single();
                sheet.Open("Movimento");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var direction = view.GetLogicalDescendants().OfType<Slider>().Single(s => s.Name == "Direction");
                Assert.Equal(view.Draft.Direction, direction.Value, 0);

                Assert.True(view.Close());
                var saved = Lunet.Graphics.ParticleSettings.FromJson(storage.ReadText(path));
                Assert.Equal(view.Draft.Direction, saved.Direction, 0);
                window.Close();
            });
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}
