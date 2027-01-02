using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Lunet.Client.Shell;
using Lunet.Client.Ui;

namespace Lunet.Client.Views;

/// <summary>The panel layout of the open game: restored on open, saved with everything else, resized by dragging.</summary>
public sealed partial class WorkspaceView
{
    private IdeLayoutStore? _layoutStore;
    private double? _explorerWidth, _supportWidth, _supportFraction, _codeFraction;
    private SupportPanel _supportTab = SupportPanel.Console;
    private SupportPanel _durablePanel = SupportPanel.None;
    private LayoutSplitter? _explorerSplitter, _supportSplitter, _bottomSplitter, _codeSplitter;
    private bool _splittersHooked;
    private bool _builtWithoutSize;

    /// <summary>Where this game's layout is saved (tests).</summary>
    public string? LayoutFile => _layoutStore?.FilePath;

    private void LoadLayout()
    {
        var project = _shell.Workspace.Project!;
        // A Testes/Versões page left open in the previous game belongs to that game.
        if (_studio is TestsView or GitView) _studio = null;
        _layoutStore = new IdeLayoutStore(_shell.IdeLayoutFolder, project.Manifest.GameId);
        var layout = _layoutStore.Load(out var warning);
        if (warning is not null) _shell.Report(warning);
        ApplyLayout(layout, restoreTab: warning is null && File.Exists(_layoutStore.FilePath));
    }

    private void ApplyLayout(IdeLayout layout, bool restoreTab)
    {
        _explorerHidden = !layout.ExplorerOpen;
        _explorerWidth = layout.ExplorerWidth;
        _supportWidth = layout.SupportWidth;
        _supportFraction = layout.SupportFraction;
        _codeFraction = layout.CodeFraction;
        _supportTab = layout.Support;
        _durablePanel = layout.SupportOpen ? layout.Support : SupportPanel.None;
        if (layout.ExplorerSearch || _explorer is not null) Explorer.RestoreSearch(layout.ExplorerSearch);

        var state = _shell.State;
        var panel = _durablePanel;
        if (layout.ExplorerDrawerOpen)
        {
            if (state.Layout == ShellLayout.Compact) panel = SupportPanel.Explorer;
            else _explorerHidden = false;
        }
        state.Restore(restoreTab ? layout.WorkspaceTab : state.Tab, panel);
        Rebuild();

        if (layout.Page == IdeLayout.TestsPage) OpenTests();
        else if (layout.Page == IdeLayout.VersionsPage && _shell.Workspace.Project?.Files.LocalDirectory is not null) OpenGit();
    }

    /// <summary>Drops a restored Testes/Versões page when the game was opened to do something else.</summary>
    internal void LeaveRestoredPage(string project)
    {
        if (_studio is not (TestsView or GitView) || _shell.State.Level != ShellLevel.Workspace || _shell.State.Project != project) return;
        _studio = null;
        Rebuild();
    }

    /// <summary>Back to the default panels and sizes. Open files stay open.</summary>
    public void RestoreDefaultLayout()
    {
        if (_layoutStore is null || _shell.State.Level != ShellLevel.Workspace) return;
        if (_studio is TestsView or GitView) _studio = null;
        _panelFull = false;
        ApplyLayout(new IdeLayout(), restoreTab: true);
        SaveLayout();
    }

    private void RememberPanel(SupportPanel panel)
    {
        if (panel is SupportPanel.Commands or SupportPanel.More) return;
        _durablePanel = panel;
        if (IdeLayout.IsDurable(panel)) _supportTab = panel;
    }

    /// <summary>The layout as it is now.</summary>
    public IdeLayout CaptureLayout()
    {
        var state = _shell.State;
        var panel = state.Panel is SupportPanel.Commands or SupportPanel.More ? _durablePanel : state.Panel;
        var drawer = panel == SupportPanel.Explorer && state.Layout == ShellLayout.Compact;
        var support = IdeLayout.IsDurable(panel);
        return new IdeLayout
        {
            Workspace = IdeLayout.Durable(state.Tab).ToString(),
            ExplorerOpen = !_explorerHidden,
            ExplorerDrawerOpen = drawer,
            ExplorerSearch = _explorer?.Searching ?? false,
            SupportOpen = support,
            SupportTab = (support ? panel : _supportTab).ToString(),
            Page = _studio switch { TestsView => IdeLayout.TestsPage, GitView => IdeLayout.VersionsPage, _ => null },
            ExplorerWidth = _explorerWidth,
            SupportWidth = _supportWidth,
            SupportFraction = _supportFraction,
            CodeFraction = _codeFraction,
        };
    }

    private void SaveLayout()
    {
        // Leaving for Home saves once more after the panel was already cleared: the layout saved before stays.
        if (_layoutStore is null || _shell.State.Level != ShellLevel.Workspace) return;
        try { _layoutStore.Save(CaptureLayout()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _shell.Report("Não foi possível salvar o layout dos painéis: " + ex.Message);
        }
    }

    /// <summary>Custom column widths fitted to this window, keeping the editor's floor whenever the window allows.</summary>
    private (double Explorer, double Support) FitColumns(double width, double explorer, double support)
    {
        if (_explorerWidth is { } e) explorer = Math.Clamp(Math.Round(e), IdeLayout.MinExplorerWidth, IdeLayout.MaxExplorerWidth);
        if (_supportWidth is { } s) support = Math.Clamp(Math.Round(s), IdeLayout.MinSupportWidth, IdeLayout.MaxSupportWidth);
        var state = _shell.State;
        var explorerShown = !_explorerHidden;
        var supportShown = state.Panel is not (SupportPanel.None or SupportPanel.Explorer) && state.SupportBeside(width, Bounds.Height);
        var floor = TextScaleHost.MinLogicalWidth;
        var room = width - floor;
        if (explorerShown && supportShown)
        {
            var excess = explorer + support - room;
            if (excess > 0)
            {
                var cut = Math.Min(excess, support - IdeLayout.MinSupportWidth);
                support -= cut;
                excess -= cut;
                explorer = Math.Max(IdeLayout.MinExplorerWidth, explorer - excess);
            }
        }
        else if (explorerShown) explorer = Math.Max(IdeLayout.MinExplorerWidth, Math.Min(explorer, room));
        else if (supportShown) support = Math.Max(IdeLayout.MinSupportWidth, Math.Min(support, room));
        return (explorer, support);
    }

    private static double CompactPanelHeight(double height, double fraction)
    {
        var remaining = Math.Max(0, height - Chrome);
        return Math.Min(Math.Max(160, Math.Round(remaining * fraction)), Math.Max(0, remaining - 120));
    }

    private void SizeSideBySide()
    {
        var code = _codeFraction ?? 0.5;
        _sideBySide.ColumnDefinitions[0].Width = new GridLength(code, GridUnitType.Star);
        _sideBySide.ColumnDefinitions[2].Width = new GridLength(1 - code, GridUnitType.Star);
    }

    private Control[] Splitters()
    {
        if (!_splittersHooked)
        {
            _splittersHooked = true;
            _explorerSplitter = new LayoutSplitter("ExplorerSplitter", "Redimensionar Explorador", true, (x, done) =>
                Drag(x, done, v => _explorerWidth = Math.Clamp(v, IdeLayout.MinExplorerWidth, IdeLayout.MaxExplorerWidth)));
            _supportSplitter = new LayoutSplitter("SupportSplitter", "Redimensionar painel", true, (x, done) =>
                Drag(x, done, v => _supportWidth = Math.Clamp(Bounds.Width - v, IdeLayout.MinSupportWidth, IdeLayout.MaxSupportWidth)));
            _bottomSplitter = new LayoutSplitter("SupportBottomSplitter", "Redimensionar painel", false, (y, done) =>
                Drag(y, done, v =>
                {
                    var bottom = _expandedBottom.TranslatePoint(new Point(0, _expandedBottom.Bounds.Height), _frame)?.Y ?? 0;
                    var remaining = Math.Max(1, Bounds.Height - Chrome);
                    _supportFraction = Math.Clamp((bottom - v) / remaining, IdeLayout.MinSupportFraction, IdeLayout.MaxSupportFraction);
                }));
            _codeSplitter = new LayoutSplitter("CodeGameSplitter", "Redimensionar código e jogo", true, (x, done) =>
                Drag(x, done, v =>
                {
                    var left = _sideBySide.TranslatePoint(default, _frame)?.X ?? 0;
                    _codeFraction = Math.Clamp((v - left) / Math.Max(1, _sideBySide.Bounds.Width), IdeLayout.MinCodeFraction, IdeLayout.MaxCodeFraction);
                }));
            _frame.LayoutUpdated += (_, _) => PlaceSplitters();
        }
        var list = new List<Control>();
        if (ReferenceEquals(_leftColumn.Parent, _root)) list.Add(_explorerSplitter!);
        if (ReferenceEquals(_rightColumn.Parent, _root)) list.Add(_supportSplitter!);
        if (ReferenceEquals(_expandedBottom.Parent, _root)) list.Add(_bottomSplitter!);
        if (ReferenceEquals(_sideBySide.Parent, _root)) list.Add(_codeSplitter!);
        return [.. list];
    }

    private void Drag(double at, bool done, Action<double> set)
    {
        if (!double.IsNaN(at))
        {
            set(at);
            SizeExpandedColumns(Bounds.Width);
            if (_bottomSupport is { } bottom) bottom.Height = ExpandedSupportHeight(Bounds.Height);
            SizeSideBySide();
        }
        if (!done) return;
        // Keep what the window actually allowed, so a later drag starts from the visible edge.
        if (_explorerWidth is not null && ReferenceEquals(_leftColumn.Parent, _root)) _explorerWidth = _leftColumn.Width;
        if (_supportWidth is not null && ReferenceEquals(_rightColumn.Parent, _root)) _supportWidth = _rightColumn.Width;
        SaveLayout();
    }

    private void PlaceSplitters()
    {
        Place(_explorerSplitter, _leftColumn, r => (r.TopRight, r.Height, LayoutSplitter.Grip));
        Place(_supportSplitter, _rightColumn, r => (r.TopLeft, r.Height, 0));
        Place(_bottomSplitter, _expandedBottom, r => (r.TopLeft, r.Width, 0));
        Place(_codeSplitter, _sideDivider, r => (r.TopLeft, r.Height, LayoutSplitter.Grip / 2));

        void Place(LayoutSplitter? splitter, Control target, Func<Rect, (Point, double, double)> edge)
        {
            if (splitter is null || !ReferenceEquals(splitter.Parent, _frame)) return;
            var visible = target.IsEffectivelyVisible && target.Bounds.Width > 0 && target.Bounds.Height > 0;
            if (splitter.IsVisible != visible) splitter.IsVisible = visible;
            if (!visible || target.TranslatePoint(default, _frame) is not { } origin) return;
            var (start, length, before) = edge(new Rect(origin, target.Bounds.Size));
            splitter.PlaceAt(start, length, before);
        }
    }
}
