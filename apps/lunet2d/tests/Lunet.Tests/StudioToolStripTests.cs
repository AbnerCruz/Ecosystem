using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
using Lunet.Client;
using Lunet.Client.Shell;
using Lunet.Client.Ui;
using Lunet.Client.Views;
using Lunet.Core;

namespace Lunet.Tests;

/// <summary>
/// Studios tool strip at 320 / 360 / 600 dp (UX11 + studio-mobile-first): no clipped or overlapping tools,
/// touch targets ≥ 48 dp, excess in «⋮», Apagar kept off frequent actions; «Plano» stays on the Geometry sheet.
/// </summary>
public sealed class StudioToolStripTests
{
    [Theory]
    [InlineData(TextScaleHost.MinLogicalWidth)] // 320
    [InlineData(360)]
    [InlineData(599)] // last pixel below CompactMaxWidth=600
    public void CompactStrip_FitsWithoutClipping_AndParksApagarInOverflow(double width)
    {
        UiSession.Run(() =>
        {
            var strip = StudioKit.Strip(
                StudioKit.Tool(LunetIcons.ElementLabel, "Rótulo", () => { }, "T1"),
                StudioKit.Tool(LunetIcons.ElementButton, "Botão", () => { }, "T2"),
                StudioKit.Tool(LunetIcons.ElementSlider, "Controle", () => { }, "T3"),
                StudioKit.Tool(LunetIcons.ElementImage, "Imagem", () => { }, "T4"),
                StudioKit.Gap(),
                StudioKit.Tool(LunetIcons.ElementStack, "Pilha", () => { }, "T5"),
                StudioKit.Tool(LunetIcons.ElementPanel, "Painel", () => { }, "T6"),
                StudioKit.Gap(),
                StudioKit.Tool(LunetIcons.ArrowUp, "Subir", () => { }, "T7"),
                StudioKit.Tool(LunetIcons.ArrowDown, "Descer", () => { }, "T8"),
                StudioKit.Gap(),
                StudioKit.DestructiveTool("Apagar", () => { }, "StripRemove"));
            var window = new Window { Width = width, Height = 720, Content = strip };
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            Assert.IsType<StudioToolStrip>(strip);
            var bar = (StudioToolStrip)strip;
            AssertNoClipOrOverlap(bar, width);
            AssertTouchTargets(bar);

            var more = bar.GetLogicalDescendants().OfType<Button>().First(b => b.Name == "StudioToolOverflow");
            Assert.True(more.IsEffectivelyVisible);
            var apagar = bar.GetLogicalDescendants().OfType<Button>()
                .First(b => b.Name == "StripRemove" && AutomationProperties.GetName(b) == "Apagar");
            // Apagar lives in the overflow host until «⋮» opens — not next to Subir/Descer on the row.
            Assert.False(IsOnPrimaryRow(bar, apagar), "Apagar must not sit on the compact primary row");
            more.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            Assert.True(bar.OverflowOpen);
            Assert.True(apagar.IsEffectivelyVisible);
            Assert.Equal("Apagar", AutomationProperties.GetName(apagar));
            window.Close();
        });
    }

    [Theory]
    [InlineData(StudioKit.CompactMaxWidth)]      // 600: boundary — current scrolling strip
    [InlineData(ShellState.ExpandedMinWidth)]    // 840
    public void ExpandedStrip_KeepsAllToolsOnTheRow(double width)
    {
        UiSession.Run(() =>
        {
            var strip = StudioKit.Strip(
                StudioKit.Tool(LunetIcons.BodyDynamic, "Dinâmico", () => { }, "PhysicsAddDynamic"),
                StudioKit.Tool(LunetIcons.BodyStatic, "Estático", () => { }, "PhysicsAddStatic"),
                StudioKit.Gap(),
                StudioKit.DestructiveTool("Apagar", () => { }, "PhysicsRemove"));
            var window = new Window { Width = width, Height = 800, Content = strip };
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();

            var bar = (StudioToolStrip)strip;
            var more = bar.GetLogicalDescendants().OfType<Button>().FirstOrDefault(b => b.Name == "StudioToolOverflow");
            Assert.True(more is null || !more.IsEffectivelyVisible);
            var apagar = bar.GetLogicalDescendants().OfType<Button>().First(b => b.Name == "PhysicsRemove");
            Assert.True(apagar.IsEffectivelyVisible);
            Assert.True(IsOnPrimaryRow(bar, apagar));
            AssertNoClipOrOverlap(bar, width);
            window.Close();
        });
    }

    [Theory]
    [InlineData(TextScaleHost.MinLogicalWidth)]
    [InlineData(360)]
    [InlineData(StudioKit.CompactMaxWidth)] // ≥600: strip scrolls as before; Plano stays on the sheet
    public void Geometry_PlanoStaysDirectlyReachable_WithoutOverflow(double width)
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-strip-geo-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var storage = new StudioAssetWorkspace(root);
                var view = new GeometryStudioView(storage, GeometryStudioView.NewPath(storage), () => { });
                var window = new Window { Width = width, Height = 720, Content = view };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var strip = view.GetLogicalDescendants().OfType<StudioToolStrip>().Single();
                AssertNoClipOrOverlap(strip, width);
                AssertTouchTargets(strip);

                var plano = view.GetLogicalDescendants().OfType<Button>()
                    .First(b => b.Name == "GeometryPlane" && AutomationProperties.GetName(b) == "Plano");
                Assert.True(plano.IsEffectivelyVisible);
                Assert.True(plano.Bounds.Width >= 1 && plano.Bounds.Height >= LunetTokens.MinTouch - 0.5);
                // Not parked in the mode-strip overflow (Plano is a sheet action, always on the Ferramentas page).
                Assert.DoesNotContain(plano.GetVisualAncestors().OfType<Border>(), b => b.Name == "StudioToolOverflowMenu");

                Press(view, "Plano");
                Assert.Single(view.Document.Objects);
                Assert.Equal("Plano", view.Document.Objects[0].Name);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void InterfaceStudio_At320_OverflowSeparatesApagar_AndNamesStay()
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-strip-ui-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var storage = new StudioAssetWorkspace(root);
                var view = new InterfaceStudioView(storage, InterfaceStudioView.NewPath(storage), () => { });
                var window = new Window { Width = TextScaleHost.MinLogicalWidth, Height = 720, Content = view };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var strip = view.GetLogicalDescendants().OfType<StudioToolStrip>().Single();
                AssertNoClipOrOverlap(strip, TextScaleHost.MinLogicalWidth);
                var label = strip.GetLogicalDescendants().OfType<Button>().First(b => b.Name == "InterfaceAddLabel");
                Assert.True(label.IsEffectivelyVisible);
                var remove = strip.GetLogicalDescendants().OfType<Button>().First(b => b.Name == "InterfaceRemove");
                Assert.Equal("Apagar", AutomationProperties.GetName(remove));
                Assert.False(IsOnPrimaryRow(strip, remove));
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void ExplorerCreateNames_RemainUnchanged()
    {
        var root = Directory.CreateTempSubdirectory("lunet-strip-explorer-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = TextScaleHost.MinLogicalWidth, Height = 720, Content = shell };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                shell.CreateProject();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var explorer = shell.WorkspaceView.Explorer;
                Assert.Equal("ExplorerNewFile", explorer.GetLogicalDescendants().OfType<Button>().First(b => b.Name == "ExplorerNewFile").Name);
                Assert.Equal("ExplorerNewMenu", explorer.GetLogicalDescendants().OfType<Button>().First(b => b.Name == "ExplorerNewMenu").Name);
                explorer.GetLogicalDescendants().OfType<Button>().First(b => b.Name == "ExplorerNewFile")
                    .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal("ExplorerCancelCreate", explorer.GetLogicalDescendants().OfType<Button>().First(b => b.Name == "ExplorerCancelCreate").Name);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    private static bool IsOnPrimaryRow(StudioToolStrip strip, Control tool)
    {
        // Primary row is the horizontal StackPanel under the ScrollViewer; overflow menu is StudioToolOverflowMenu.
        return tool.GetVisualAncestors().OfType<Border>().All(b => b.Name != "StudioToolOverflowMenu")
            && tool.GetVisualAncestors().OfType<StackPanel>().Any(p => p.Orientation == Avalonia.Layout.Orientation.Horizontal
                && p.GetVisualAncestors().OfType<ScrollViewer>().Any());
    }

    private static void AssertTouchTargets(Control root)
    {
        foreach (var b in root.GetLogicalDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Bounds.Width > 0))
        {
            Assert.True(Math.Max(b.Bounds.Width, b.Bounds.Height) + 0.5 >= LunetTokens.MinTouch,
                $"{b.Name ?? AutomationProperties.GetName(b)} alvo {b.Bounds.Width:0}×{b.Bounds.Height:0}");
        }
    }

    private static void AssertNoClipOrOverlap(Control root, double width)
    {
        var buttons = root.GetLogicalDescendants().OfType<Button>()
            .Where(b => b.IsEffectivelyVisible && b.Bounds.Width > 0 && b.Bounds.Height > 0)
            .Select(b =>
            {
                var tl = b.TranslatePoint(new Point(0, 0), root) ?? new Point(b.Bounds.X, b.Bounds.Y);
                var br = b.TranslatePoint(new Point(b.Bounds.Width, b.Bounds.Height), root)
                    ?? new Point(tl.X + b.Bounds.Width, tl.Y + b.Bounds.Height);
                return (b, r: new Rect(tl, br));
            })
            .ToList();
        foreach (var (b, r) in buttons)
        {
            Assert.True(r.Right <= width + 1.5,
                $"{b.Name} clipped: right={r.Right:0} in {width}");
            Assert.True(r.Left >= -1.5, $"{b.Name} starts before strip: x={r.Left:0}");
        }
        for (int i = 0; i < buttons.Count; i++)
        for (int j = i + 1; j < buttons.Count; j++)
        {
            var a = buttons[i].r;
            var c = buttons[j].r;
            // Same-row horizontal overlap only (overflow menu stacks vertically under the row).
            if (Math.Abs(a.Center.Y - c.Center.Y) > Math.Min(a.Height, c.Height) * 0.4) continue;
            bool overlap = a.Left < c.Right - 1 && c.Left < a.Right - 1 && a.Top < c.Bottom - 1 && c.Top < a.Bottom - 1;
            Assert.False(overlap, $"{buttons[i].b.Name} overlaps {buttons[j].b.Name}");
        }
    }

    private static void Press(Control root, string name)
    {
        var button = root.GetLogicalDescendants().OfType<Button>()
            .First(b => AutomationProperties.GetName(b) == name || b.Name == name);
        button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }
}
