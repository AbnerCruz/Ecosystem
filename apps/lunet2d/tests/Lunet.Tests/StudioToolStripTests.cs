using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Input;
using Avalonia.VisualTree;
using Lunet.Client;
using Lunet.Client.Shell;
using Lunet.Client.Ui;
using Lunet.Client.Views;
using Lunet.Core;

namespace Lunet.Tests;

/// <summary>
/// The Studios' tool bars at 320, 360 and 600 dp (UX11, studio-mobile-first): no clipped or overlapping action, touch
/// targets of at least 48 dp, the excess and Apagar in «⋮», and «Plano» directly reachable. Above 600 dp nothing changes.
/// </summary>
public sealed class StudioToolStripTests
{
    [Theory]
    [InlineData(TextScaleHost.MinLogicalWidth)]
    [InlineData(360)]
    [InlineData(StudioToolStrip.CompactMaxWidth)]
    public void Geometry_PlanoStaysDirectlyReachable_AndTheModesFit(double width) => WithStorage(storage =>
    {
        var view = new GeometryStudioView(storage, GeometryStudioView.NewPath(storage), () => { });
        var window = Show(view, width);
        var strip = view.GetLogicalDescendants().OfType<StudioToolStrip>().Single();
        AssertFits(strip, window, width);
        Assert.Contains(view.FaceTab, strip.BarItems);
        var front = view.GetLogicalDescendants().OfType<Button>().First(b => AutomationProperties.GetName(b) == "Vista Frente");
        var floating = front.GetLogicalAncestors().OfType<Border>().First();
        AssertNoClipOrOverlap(floating.GetLogicalDescendants().OfType<Button>(), window, width);

        var plano = Find(view, "GeometryPlane");
        Assert.Equal("Plano", AutomationProperties.GetName(plano));
        Assert.True(plano.IsEffectivelyVisible);
        var r = Rect(plano, window);
        Assert.True(r.Left >= 0 && r.Right <= width + 0.5 && r.Top >= 0 && r.Bottom <= window.Height, $"Plano em {r}");
        Assert.True(r.Width >= LunetTokens.MinTouch && r.Height >= LunetTokens.MinTouch, $"Plano {r.Size}");

        // Hit testing reads the rendered scene: draw a frame first, or a busy headless session finds nothing.
        Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Settle(window);
        var hit = window.InputHitTest(r.Center) as Visual;
        Assert.True(hit is not null && (hit == plano || hit.GetVisualAncestors().Contains(plano)), "Plano coberto");

        Click(plano);
        Assert.Equal("Plano", Assert.Single(view.Document.Objects).Name);
        var remove = view.GetLogicalDescendants().OfType<Button>().First(b => AutomationProperties.GetName(b) == "Remover");
        window.UpdateLayout();
        Assert.True(remove.Margin.Left >= LunetTokens.Space.L);
        window.Close();
    });

    [Theory]
    [InlineData(TextScaleHost.MinLogicalWidth)]
    [InlineData(360)]
    [InlineData(StudioToolStrip.CompactMaxWidth)]
    public void AuthoringStudios_FitTheirBars_AndKeepApagarInOverflow(double width) => WithStorage(storage =>
    {
        (Control View, string Remove)[] studios =
        [
            (new AnimationStudioView(storage, AnimationStudioView.NewPath(storage), () => { }), "AnimationDeleteKey"),
            (new CompositionStudioView(storage, CompositionStudioView.NewPath(storage), () => { }), "CompositionRemove"),
            (new InterfaceStudioView(storage, InterfaceStudioView.NewPath(storage), () => { }), "InterfaceRemove"),
            (new PhysicsStudioView(storage, PhysicsStudioView.NewPath(storage), () => { }), "PhysicsRemove"),
        ];
        foreach (var (view, name) in studios)
        {
            var window = Show(view, width);
            var strip = view.GetLogicalDescendants().OfType<StudioToolStrip>().Single();
            AssertFits(strip, window, width);
            AssertInOverflow(strip, name, "Apagar", window, width);
            var header = Find(view, "StudioBack").GetLogicalAncestors().OfType<DockPanel>().First();
            AssertNoClipOrOverlap(header.GetLogicalDescendants().OfType<Button>(), window, width);
            if (view is InterfaceStudioView)
            {
                var floating = Find(view, "InterfaceTest").GetLogicalAncestors().OfType<Border>().First();
                AssertNoClipOrOverlap(floating.GetLogicalDescendants().OfType<Button>(), window, width);
            }
            window.Close();
        }
    });

    [Theory]
    [InlineData(TextScaleHost.MinLogicalWidth)]
    [InlineData(360)]
    [InlineData(StudioToolStrip.CompactMaxWidth)]
    public void SpriteTilesAndAudio_FitTheirBars(double width) => WithShell(width, (shell, window) =>
    {
        var studios = shell.Home.ShowStudios();
        Settle(window);

        var sprite = studios.NewSprite();
        Settle(window);
        AssertAllFit(sprite, window, width);
        var frame = sprite.GetLogicalDescendants().OfType<Button>().First(b => AutomationProperties.GetName(b)?.StartsWith("Apagar este quadro") == true);
        Assert.True(frame.Margin.Left >= LunetTokens.Space.L);
        sprite.SelectTool(SpriteTool.Select);
        Settle(window);
        AssertAllFit(sprite, window, width);
        sprite.SelectAll();
        Settle(window);
        AssertAllFit(sprite, window, width);
        AssertInOverflow(StripOf(sprite, "DeleteSelection"), "DeleteSelection", "Apagar", window, width);
        studios.Back();

        var map = studios.NewMap();
        Settle(window);
        AssertAllFit(map, window, width);
        map.ToggleLayerMenu();
        Settle(window);
        AssertAllFit(map, window, width);
        var layers = StripOf(map, "LayerRemove");
        AssertInOverflow(layers, "LayerRemove", "Apagar camada", window, width);
        Click(Find(layers, "LayerRemove"));
        Settle(window);
        Assert.True(layers.OverflowOpen, "a confirmação continua à vista");
        Assert.Equal("Apagar mesmo?", AutomationProperties.GetName(Find(layers, "LayerRemove")));
        studios.Back();

        var sound = studios.NewSound();
        Settle(window);
        AssertLabelsFit(sound, window, width, "Regenerate", "Vary", "PlaySound");
        studios.Back();

        var wave = studios.NewTone();
        Settle(window);
        AssertLabelsFit(wave, window, width, "WavePlay", "WaveSave");
        studios.Back();

        var music = studios.NewMusic();
        Settle(window);
        AssertAllFit(music, window, width);
        AssertLabelsFit(music, window, width, "PlayPattern", "PlaySong", "StopMusic");
        music.ShowPanel(MusicPanel.Arrangement);
        music.AppendToOrder(music.Pattern);
        Settle(window);
        Click(Find(music, "Order-0"));
        Settle(window);
        AssertAllFit(music, window, width);
        var order = StripOf(music, "OrderRemove");
        AssertInOverflow(order, "OrderRemove", "Tirar", window, width);
        int before = music.Song.Order.Count;
        Click(Find(order, "OrderRemove"));
        Assert.Equal(before, music.Song.Order.Count);
        Assert.True(order.OverflowOpen);
        Click(Find(order, "OrderRemove"));
        Assert.Equal(before - 1, music.Song.Order.Count);
        music.ShowPanel(MusicPanel.Track);
        Settle(window);
        AssertAllFit(music, window, width);
        studios.Back();

        var palette = studios.NewPalette();
        palette.AddColors([0xFF336699u]);
        Settle(window);
        Click(Find(palette, "Swatch-0"));
        Settle(window);
        var colors = (Panel)Find(palette, "RemoveColor").Parent!;
        AssertNoClipOrOverlap(colors.Children, window, width);
        int count = palette.Palette.Colors.Count;
        Click(Find(palette, "RemoveColor"));
        Assert.Equal(count, palette.Palette.Colors.Count);
        Click(Find(palette, "RemoveColor"));
        Assert.Equal(count - 1, palette.Palette.Colors.Count);
        studios.Back();

        var data = studios.NewData();
        data.AddRecord();
        Settle(window);
        var record = StripOf(data, "RemoveRecord");
        AssertFits(record, window, width);
        AssertInOverflow(record, "RemoveRecord", "Apagar registro", window, width);
        int rows = data.Table.Rows.Count;
        Click(Find(record, "RemoveRecord"));
        Assert.Equal(rows, data.Table.Rows.Count);
        Click(Find(record, "RemoveRecord"));
        Assert.Equal(rows - 1, data.Table.Rows.Count);
        studios.Back();

        var particles = studios.NewParticles();
        Settle(window);
        var transport = Find(particles, "ParticlePause").GetLogicalAncestors().OfType<Border>().First();
        AssertNoClipOrOverlap(transport.GetLogicalDescendants().OfType<Button>(), window, width);
    });

    [Theory]
    [InlineData(TextScaleHost.MinLogicalWidth)]
    [InlineData(360)]
    [InlineData(StudioToolStrip.CompactMaxWidth)]
    public void WrappingStudios_KeepTheirActionsOnScreen(double width) => WithStorage(storage =>
    {
        Control[] studios =
        [
            new AtlasStudioView(storage, AtlasStudioView.NewPath(storage), () => { }),
            new ModuleStudioView(storage, ModuleStudioView.NewPath(storage), () => { }, null),
            new ShaderStudioView(storage, ShaderStudioView.NewPath(storage), () => { }),
            new VectorStudioView(storage, VectorStudioView.NewPath(storage), () => { }),
        ];
        foreach (var view in studios)
        {
            var window = Show(view, width);
            var rows = view.GetLogicalDescendants().OfType<WrapPanel>()
                .Select(p => p.Children.OfType<Button>().Where(b => b.IsEffectivelyVisible).ToList())
                .Where(r => r.Count > 0).ToList();
            Assert.NotEmpty(rows);
            foreach (var row in rows) AssertNoClipOrOverlap(row, window, width);
            window.Close();
        }
    });

    [Theory]
    [InlineData(StudioToolStrip.CompactMaxWidth + 1)]
    [InlineData(ShellState.ExpandedMinWidth)]
    public void AboveCompact_TheOriginalRowIsUnchanged(double width) => WithStorage(storage =>
    {
        var view = new AnimationStudioView(storage, AnimationStudioView.NewPath(storage), () => { });
        var window = Show(view, width);
        var strip = view.GetLogicalDescendants().OfType<StudioToolStrip>().Single();
        Assert.False(strip.Compact);
        Assert.False(strip.HasOverflow);
        Assert.DoesNotContain(strip.MoreButton, strip.BarItems);
        Assert.Equal(["AnimationAddKey", "AnimationDeleteKey", "AnimationTracks", "AnimationEvents", "AnimationClipSettings"],
            strip.BarItems.OfType<Button>().Select(b => b.Name));
        Assert.All(strip.BarItems.OfType<Button>(), b => Assert.Equal(60, b.MinWidth));

        // Narrowing and widening again restores the original row.
        window.Width = TextScaleHost.MinLogicalWidth;
        Settle(window);
        Assert.True(strip.Compact);
        window.Width = width;
        Settle(window);
        Assert.False(strip.Compact);
        Assert.Equal(60, Find(strip, "AnimationDeleteKey").MinWidth);
        Assert.Contains(Find(strip, "AnimationDeleteKey"), strip.BarItems);
        window.Close();
    });

    [Fact]
    public void ExplorerCreateNames_RemainUnchanged() => WithShell(TextScaleHost.MinLogicalWidth, (shell, window) =>
    {
        shell.CreateProject();
        Settle(window);
        var explorer = shell.WorkspaceView.Explorer;
        Assert.NotNull(Find(explorer, "ExplorerNewMenu"));
        Click(Find(explorer, "ExplorerNewFile"));
        Assert.NotNull(Find(explorer, "ExplorerCancelCreate"));
    });

    private static void AssertAllFit(Control view, Window window, double width)
    {
        var strips = view.GetLogicalDescendants().OfType<StudioToolStrip>().Where(s => s.IsEffectivelyVisible).ToList();
        Assert.NotEmpty(strips);
        foreach (var strip in strips) AssertFits(strip, window, width);
    }

    private static void AssertFits(StudioToolStrip strip, Window window, double width)
    {
        Assert.True(strip.Compact);
        AssertNoClipOrOverlap(strip.BarItems.Where(c => c is Button or TextBox or NumericUpDown), window, width);
    }

    private static void AssertInOverflow(StudioToolStrip strip, string name, string spoken, Window window, double width)
    {
        var action = Find(strip, name);
        Assert.Equal(spoken, AutomationProperties.GetName(action));
        Assert.DoesNotContain(action, strip.BarItems);
        Assert.True(strip.MoreButton.IsEffectivelyVisible);
        Click(strip.MoreButton);
        Settle(window);
        Assert.True(action.IsEffectivelyVisible);
        AssertNoClipOrOverlap(strip.Menu.GetLogicalDescendants().OfType<Button>(), window, width);
    }

    private static void AssertNoClipOrOverlap(IEnumerable<Control> controls, Window window, double width)
    {
        var rects = controls.Select(c => (c, r: Rect(c, window))).ToList();
        Assert.NotEmpty(rects);
        foreach (var (c, r) in rects)
        {
            var label = c.Name ?? AutomationProperties.GetName(c);
            Assert.True(r.Left >= -0.5 && r.Right <= width + 0.5, $"{label} cortado: {r} em {width}");
            Assert.True(r.Width >= LunetTokens.MinTouch - 0.5 && r.Height >= LunetTokens.MinTouch - 0.5, $"{label} alvo {r.Size}");
        }
        for (int i = 0; i < rects.Count; i++)
        for (int j = i + 1; j < rects.Count; j++)
        {
            var overlap = rects[i].r.Intersect(rects[j].r);
            Assert.False(overlap.Width > 0.5 && overlap.Height > 0.5, $"{rects[i].c.Name} sobrepõe {rects[j].c.Name}");
        }
    }

    private static void AssertLabelsFit(Control view, Window window, double width, params string[] names)
    {
        var buttons = names.Select(n => Find(view, n)).ToList();
        AssertNoClipOrOverlap(buttons, window, width);
        foreach (var b in buttons)
        {
            var text = b.GetVisualDescendants().OfType<TextBlock>().Single();
            var r = Rect(text, b);
            Assert.True(r.Left >= -0.5 && r.Right <= b.Bounds.Width + 0.5, $"{text.Text} fora do botão: {r} em {b.Bounds.Width}");
        }
    }

    private static StudioToolStrip StripOf(Control view, string name) =>
        view.GetLogicalDescendants().OfType<StudioToolStrip>().Single(s => s.GetLogicalDescendants().OfType<Button>().Any(b => b.Name == name));

    private static Button Find(Control root, string name) => root.GetLogicalDescendants().OfType<Button>().First(b => b.Name == name);

    private static Rect Rect(Visual c, Visual to) => new(c.TranslatePoint(default, to)!.Value, c.Bounds.Size);

    private static void Click(Button b)
    {
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    private static Window Show(Control view, double width)
    {
        var window = new Window { Width = width, Height = 720, Content = view };
        window.Show();
        Settle(window);
        return window;
    }

    private static void Settle(Window window)
    {
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    private static void WithStorage(Action<StudioAssetWorkspace> run)
    {
        var root = Directory.CreateTempSubdirectory("lunet-strip-").FullName;
        try { UiSession.Run(() => run(new StudioAssetWorkspace(root))); }
        finally { TempDirectory.Delete(root); }
    }

    private static void WithShell(double width, Action<LunetShell, Window> run)
    {
        var root = Directory.CreateTempSubdirectory("lunet-strip-shell-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = Show(shell, width);
                run(shell, window);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }
}
