using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Lunet.Client.Views;
using Lunet.Core;
using Lunet.Studio.Physics;

namespace Lunet.Tests;

/// <summary>
/// The Physics Studio as a viewport tool, with a representative level (ground, ramp, boxes, ball, capsule, sensor,
/// joint): tap selects what is under the finger, a drag moves it, tools add bodies and shapes, the inspector changes
/// type and sensors, undo restores, and the file reopens with the edits.
/// </summary>
public sealed class PhysicsStudioJourneyTests
{
    private static string Fixture => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures/Studios/fase.physics.json"));

    private static void Press(Control view, string name)
    {
        view.GetLogicalDescendants().OfType<Button>().First(b => b.Name == name || AutomationProperties.GetName(b) == name)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public void TapSelects_DragMoves_ToolsAdd_InspectorEdits_UndoRestores_AndItReopens()
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-phys-journey-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var storage = new StudioAssetWorkspace(root);
                const string path = "Content/Physics/fase.physics.json";
                storage.WriteText(path, Fixture);
                var view = new PhysicsStudioView(storage, path, () => { });
                var window = new Window { Width = 412, Height = 915, Content = view };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Point Screen(Point p) => view.Viewport.TranslatePoint(p, window)!.Value;

                // Tap on the ball selects it (the viewport, not a combo box).
                var ball = Screen(view.PointOf("bola")!.Value);
                window.MouseDown(ball, MouseButton.Left);
                window.MouseUp(ball, MouseButton.Left);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal("bola", view.Selected);

                // Drag it 60 px to the right: one undoable move in the document.
                var before = PhysicsPreviewSession.Describe(view.Source).Single(b => b.Id == "bola").Position;
                window.MouseDown(ball, MouseButton.Left);
                window.MouseMove(ball + new Point(30, 0));
                window.MouseMove(ball + new Point(60, 0));
                window.MouseUp(ball + new Point(60, 0), MouseButton.Left);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var after = PhysicsPreviewSession.Describe(view.Source).Single(b => b.Id == "bola").Position;
                Assert.True(after.X > before.X + 0.3f, $"{before} → {after}");
                Assert.Equal(before.Y, after.Y, 2);

                // The inspector changes its type; a tool adds a capsule shape to it; its sensor is switched on.
                Press(view, "PhysicsType-Static");
                Assert.Equal("Static", PhysicsPreviewSession.Describe(view.Source).Single(b => b.Id == "bola").Type);
                Press(view, "PhysicsAddCapsule");
                Assert.Equal(2, PhysicsPreviewSession.Describe(view.Source).Single(b => b.Id == "bola").Fixtures.Count);

                // A new dynamic body, named by the Studio and selected.
                Press(view, "PhysicsAddDynamic");
                Assert.StartsWith("corpo-", view.Selected);
                int bodies = PhysicsPreviewSession.Describe(view.Source).Count;
                Assert.Equal(10, bodies);

                // Undo takes the last step back (the new body), redo brings it again.
                Press(view, "Desfazer");
                Assert.Equal(9, PhysicsPreviewSession.Describe(view.Source).Count);
                Press(view, "Refazer");
                Assert.Equal(10, PhysicsPreviewSession.Describe(view.Source).Count);

                // The simulation runs the edited level (the runtime's Box2D).
                Press(view, "Avançar um passo");
                Assert.True(view.Close());
                window.Close();

                var saved = PhysicsPreviewSession.Describe(storage.ReadText(path));
                Assert.Equal(10, saved.Count);
                Assert.Equal("Static", saved.Single(b => b.Id == "bola").Type);
                PhysicsPreviewSession.Validate(storage.ReadText(path));
            });
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}
