using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Lunet.Client;

namespace Lunet.Client.Ui;

/// <summary>
/// Building blocks for the Studios' work surfaces (owner, 02/12: "ferramentas de criação, não formulários"). Not a
/// layout: each Studio composes them around its own content (viewport, canvas, timeline). The content takes the
/// screen; tools are icons; properties live in a collapsible sheet; the text source is a mode, not a half of the screen.
/// </summary>
public static class StudioKit
{
    /// <summary>
    /// Below this width the tool strip uses an overflow «⋮» instead of horizontal scroll (research: design-produto
    /// P5 ≤7 actions; studio-mobile-first / conclusao-integral UX11 at 320–360 dp). At and above, the strip keeps the
    /// previous scrolling row. Same compact breakpoint as <see cref="Views.HomeView"/>'s phone layout.
    /// </summary>
    public const double CompactMaxWidth = 600;

    /// <summary>The thin top bar: back (saves), the Studio and file, the save state, and icon actions on the right.</summary>
    public static DockPanel TopBar(string title, string file, Action back, TextBlock state, params Control[] actions)
    {
        var bar = new DockPanel { Height = 52, Background = LunetTokens.Brush(LunetTokens.Color.Surface) };
        var backButton = LunetUi.IconButton(LunetIcons.Back, "Salvar e voltar", back);
        backButton.Name = "StudioBack";
        DockPanel.SetDock(backButton, Dock.Left);
        bar.Children.Add(backButton);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var action in actions) right.Children.Add(action);
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(right);
        var name = LunetUi.Text(title, LunetTokens.Type.Label, LunetTokens.Color.TextPrimary, FontWeight.SemiBold);
        var sub = new StackPanel { Orientation = Orientation.Horizontal, Spacing = LunetTokens.Space.Xs };
        var fileName = LunetUi.Text(System.IO.Path.GetFileName(file), LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary);
        fileName.TextTrimming = TextTrimming.CharacterEllipsis;
        state.FontSize = LunetTokens.Type.Caption;
        sub.Children.Add(fileName);
        sub.Children.Add(state);
        bar.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { name, sub } });
        return bar;
    }

    /// <summary>A tool: an icon with a short label under it; <see cref="Select"/> marks the active one.</summary>
    public static Button Tool(string icon, string label, Action run, string? name = null)
    {
        var glyph = LunetIcons.Create(icon, LunetTokens.Color.TextSecondary, 22);
        var text = LunetUi.Text(label, 11, LunetTokens.Color.TextSecondary);
        text.HorizontalAlignment = HorizontalAlignment.Center;
        var button = new Button
        {
            Content = new StackPanel { Spacing = 2, HorizontalAlignment = HorizontalAlignment.Center, Children = { glyph, text } },
            // MinTouch (48): fits five Geometry modes in 320 dp; never below UX12.
            MinWidth = LunetTokens.MinTouch, MinHeight = LunetTokens.MinTouch + 8, Padding = new Thickness(4, 4),
            Background = LunetTokens.Brush("#00000000"), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(LunetTokens.Radius.M),
            HorizontalContentAlignment = HorizontalAlignment.Center, Name = name,
        };
        button.Classes.Add("lunet-ghost");
        if (icon == LunetIcons.Trash) button.Classes.Add("lunet-destructive");
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
        button.Click += (_, _) => run();
        return button;
    }

    /// <summary>
    /// Destructive tool (Apagar/lixeira): same look as <see cref="Tool"/>, tagged so the strip keeps it away from
    /// frequent actions on narrow widths (overflow «⋮») and after a gap when expanded.
    /// </summary>
    public static Button DestructiveTool(string label, Action run, string? name = null) =>
        Tool(LunetIcons.Trash, label, run, name);

    /// <summary>Marks a tool as active (tone and accent, never colour alone: the label turns bold too).</summary>
    public static void Select(Button tool, bool selected)
    {
        tool.Background = LunetTokens.Brush(selected ? LunetTokens.Color.PrimarySoft : "#00000000");
        if (tool.Content is StackPanel { Children: [var glyph, TextBlock text] })
        {
            text.Foreground = LunetTokens.Brush(selected ? LunetTokens.Color.TextPrimary : LunetTokens.Color.TextSecondary);
            text.FontWeight = selected ? FontWeight.SemiBold : FontWeight.Normal;
            if (glyph is Avalonia.Controls.Shapes.Path path)
                path.Stroke = LunetTokens.Brush(selected ? LunetTokens.Color.Primary : LunetTokens.Color.TextSecondary);
        }
        tool.Classes.Set("selected", selected);
    }

    /// <summary>
    /// The frequent tools. Below <see cref="CompactMaxWidth"/> excess actions (and Apagar) go into a «⋮» menu so
    /// nothing is clipped or stacked; at and above, the row scrolls horizontally as before.
    /// </summary>
    public static Border Strip(params Control[] tools) => new StudioToolStrip(tools);

    /// <summary>A thin vertical divider between groups of tools.</summary>
    public static Border Gap() => new()
    {
        Width = 1, Margin = new Thickness(6, 12), Background = LunetTokens.Brush(LunetTokens.Color.Hairline),
        Classes = { "lunet-gap" },
    };

    /// <summary>An icon-only action on a floating group over the content (transport, framing).</summary>
    public static Border Floating(params Control[] actions)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var action in actions) row.Children.Add(action);
        return new Border
        {
            Child = row, Background = LunetTokens.Brush(LunetTokens.Color.SurfaceRaised), CornerRadius = new CornerRadius(LunetTokens.Radius.L),
            BoxShadow = LunetTokens.Low, Margin = new Thickness(LunetTokens.Space.S), Padding = new Thickness(2),
        };
    }

    /// <summary>A key/value line of an inspector: the name on the left, the control on the right.</summary>
    public static DockPanel Property(string label, Control value)
    {
        var name = LunetUi.Text(label, LunetTokens.Type.Label, LunetTokens.Color.TextSecondary);
        name.VerticalAlignment = VerticalAlignment.Center;
        name.Width = 116;
        if (string.IsNullOrEmpty(AutomationProperties.GetName(value))) AutomationProperties.SetName(value, label);
        var row = new DockPanel { MinHeight = LunetTokens.MinTouch, Margin = new Thickness(0, 0, 0, 2) };
        DockPanel.SetDock(name, Dock.Left);
        row.Children.Add(name);
        value.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(value);
        return row;
    }

    /// <summary>True when the control is the strip's Apagar/lixeira (kept off frequent actions on narrow widths).</summary>
    public static bool IsDestructive(Control control) =>
        control is Button b && (b.Classes.Contains("lunet-destructive")
            || string.Equals(AutomationProperties.GetName(b), "Apagar", StringComparison.Ordinal)
            || (b.Name is { } n && (n.Contains("Remove", StringComparison.Ordinal) || n.Contains("Delete", StringComparison.Ordinal))));

    /// <summary>True when the control is a group divider from <see cref="Gap"/>.</summary>
    public static bool IsGap(Control control) => control.Classes.Contains("lunet-gap");
}

/// <summary>
/// Tool strip that fits every button at ≥ <see cref="LunetTokens.MinTouch"/>: below
/// <see cref="StudioKit.CompactMaxWidth"/> it parks excess (and Apagar) in «⋮»; wider it scrolls like before.
/// </summary>
public sealed class StudioToolStrip : Border
{
    private readonly Control[] _items;
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(LunetTokens.Space.Xs, 0) };
    private readonly StackPanel _overflow = new() { Orientation = Orientation.Vertical, Spacing = LunetTokens.Space.Xxs };
    private readonly ScrollViewer _scroll;
    private readonly Border _menu;
    private readonly Button _more;
    private readonly StackPanel _column;
    private bool _open;
    private bool _compact = true;
    private double _lastWidth = -1;

    public StudioToolStrip(IReadOnlyList<Control> tools)
    {
        _items = tools.ToArray();
        Name = "StudioToolStrip";
        Background = LunetTokens.Brush(LunetTokens.Color.Surface);
        _more = LunetUi.IconButton(LunetIcons.More, "Mais ferramentas", ToggleMenu, LunetTokens.Color.TextSecondary);
        _more.Name = "StudioToolOverflow";
        _menu = new Border
        {
            IsVisible = false,
            Background = LunetTokens.Brush(LunetTokens.Color.SurfaceRaised),
            CornerRadius = new CornerRadius(LunetTokens.Radius.M),
            Padding = new Thickness(LunetTokens.Space.Xs),
            Margin = new Thickness(LunetTokens.Space.Xs, 0, LunetTokens.Space.Xs, LunetTokens.Space.Xs),
            Child = _overflow,
            Name = "StudioToolOverflowMenu",
        };
        AutomationProperties.SetName(_menu, "Ferramentas em excesso");
        _scroll = new ScrollViewer
        {
            Content = _row,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };
        _column = new StackPanel { Children = { _scroll, _menu } };
        Child = _column;
        SizeChanged += (_, e) => Relayout(e.NewSize.Width);
        AttachedToVisualTree += (_, _) => Relayout(Bounds.Width > 0 ? Bounds.Width : TextScaleHost.MinLogicalWidth);
        Relayout(TextScaleHost.MinLogicalWidth);
    }

    /// <summary>Whether the «⋮» menu is open (tests).</summary>
    public bool OverflowOpen => _open;

    /// <summary>Opens or closes the overflow menu.</summary>
    public void ToggleMenu()
    {
        _open = !_open;
        _menu.IsVisible = _open && _overflow.Children.Count > 0;
        AutomationProperties.SetName(_more, _open ? "Fechar mais ferramentas" : "Mais ferramentas");
    }

    private void Relayout(double width)
    {
        if (width <= 0) return;
        bool compact = width < StudioKit.CompactMaxWidth;
        if (Math.Abs(width - _lastWidth) < 0.5 && _row.Children.Count > 0 && compact == _compact) return;
        _lastWidth = width;
        _compact = compact;

        ClearHosts();

        if (!compact)
        {
            // Previous behaviour: full horizontal row, scroll when needed.
            foreach (var item in _items)
            {
                ResetMenuStretch(item);
                _row.Children.Add(item);
            }
            _more.IsVisible = false;
            _open = false;
            _menu.IsVisible = false;
            _scroll.HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden;
            return;
        }

        // Compact: no clipped tools — fit what we can, rest (+ Apagar) in «⋮».
        var primary = new List<Control>();
        var destructive = new List<Control>();
        foreach (var item in _items)
        {
            if (StudioKit.IsGap(item)) continue;
            if (StudioKit.IsDestructive(item)) destructive.Add(item);
            else primary.Add(item);
        }

        double budget = Math.Max(0, width - LunetTokens.Space.Xs * 2);
        bool expectOverflow = destructive.Count > 0 || Estimate(primary) + Estimate(destructive) > budget;
        if (expectOverflow) budget -= LunetTokens.MinTouch + 2;

        double used = 0;
        var visible = new List<Control>();
        var overflow = new List<Control>();
        foreach (var tool in primary)
        {
            double need = ToolWidth(tool);
            if (used + need <= budget || visible.Count == 0)
            {
                visible.Add(tool);
                used += need + 2;
            }
            else overflow.Add(tool);
        }
        // Apagar never sits next to frequent tools on a phone: always in overflow when compact.
        overflow.AddRange(destructive);

        foreach (var tool in visible)
        {
            ResetMenuStretch(tool);
            _row.Children.Add(tool);
        }
        if (overflow.Count > 0)
        {
            _row.Children.Add(_more);
            _more.IsVisible = true;
            foreach (var tool in overflow)
            {
                StretchForMenu(tool);
                _overflow.Children.Add(tool);
            }
        }
        else
        {
            _more.IsVisible = false;
            _open = false;
        }
        _menu.IsVisible = _open && _overflow.Children.Count > 0;
        _scroll.HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled;
    }

    private void ClearHosts()
    {
        _row.Children.Clear();
        _overflow.Children.Clear();
        foreach (var item in _items)
            if (item.Parent is Panel p) p.Children.Remove(item);
        if (_more.Parent is Panel moreParent) moreParent.Children.Remove(_more);
    }

    private static double Estimate(IEnumerable<Control> tools) =>
        tools.Sum(ToolWidth) + Math.Max(0, tools.Count() - 1) * 2;

    private static double ToolWidth(Control tool)
    {
        var w = tool.MinWidth > 0 ? tool.MinWidth : LunetTokens.MinTouch;
        if (tool.Width > 0) w = Math.Max(w, tool.Width);
        return Math.Max(LunetTokens.MinTouch, w);
    }

    private static void StretchForMenu(Control tool)
    {
        tool.HorizontalAlignment = HorizontalAlignment.Stretch;
        if (tool is Button b)
        {
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            b.MinHeight = LunetTokens.MinTouch;
        }
    }

    private static void ResetMenuStretch(Control tool)
    {
        tool.HorizontalAlignment = HorizontalAlignment.Left;
        if (tool is Button b) b.HorizontalContentAlignment = HorizontalAlignment.Center;
    }
}

/// <summary>
/// A collapsible sheet with tabs (Propriedades · Elementos · …): collapsed it is one line under the tools, so the
/// content keeps the screen; expanded it takes a share of the height, never the whole view.
/// </summary>
public sealed class StudioSheet : UserControl
{
    private readonly StackPanel _tabs = new() { Orientation = Orientation.Horizontal, Spacing = 2 };
    // Fields stay a readable width on a wide screen instead of stretching across it.
    private readonly ContentControl _body = new() { MaxWidth = 640 };
    private readonly Button _toggle;
    private readonly List<(string Title, Func<Control> Build, Button Tab)> _pages = [];
    private int _page;

    public StudioSheet()
    {
        _toggle = LunetUi.IconButton(LunetIcons.ChevronDown, "Recolher painel", () => Expanded = !Expanded, LunetTokens.Color.TextSecondary);
        _toggle.Name = "SheetToggle";
        var header = new DockPanel { Height = LunetTokens.MinTouch };
        DockPanel.SetDock(_toggle, Dock.Right);
        header.Children.Add(_toggle);
        header.Children.Add(new ScrollViewer
        {
            Content = _tabs, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        });
        var bodyScroll = new ScrollViewer { Content = _body, Padding = new Thickness(LunetTokens.Space.M, 0, LunetTokens.Space.M, LunetTokens.Space.S) };
        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(bodyScroll);
        Content = new Border { Child = root, Background = LunetTokens.Brush(LunetTokens.Color.SurfaceRaised) };
        Expanded = false;
    }

    /// <summary>Height of the open sheet (a share of the window is set by the Studio).</summary>
    public double OpenHeight { get; set; } = 280;

    public bool Expanded
    {
        get => _expanded;
        set
        {
            _expanded = value;
            _body.IsVisible = value;
            Height = value ? OpenHeight : LunetTokens.MinTouch;
            AutomationProperties.SetName(_toggle, value ? "Recolher painel" : "Abrir painel");
            if (_toggle.Content is Control icon) icon.RenderTransform = value ? null : new RotateTransform(180);
            if (value) Show(_page);
        }
    }
    private bool _expanded;

    public void Add(string title, Func<Control> build)
    {
        int index = _pages.Count;
        var tab = new Button
        {
            Content = LunetUi.Text(title, LunetTokens.Type.Label, LunetTokens.Color.TextSecondary), MinHeight = 40,
            Padding = new Thickness(LunetTokens.Space.M, 0), Background = LunetTokens.Brush("#00000000"), BorderThickness = new Thickness(0, 0, 0, 2),
            BorderBrush = LunetTokens.Brush("#00000000"), Name = "SheetTab-" + title,
        };
        AutomationProperties.SetName(tab, title);
        tab.Click += (_, _) => { if (_expanded && _page == index) Expanded = false; else { _page = index; Expanded = true; } };
        _pages.Add((title, build, tab));
        _tabs.Children.Add(tab);
        Mark();
    }

    /// <summary>Opens a page by title (a selection on the content opens Propriedades).</summary>
    public void Open(string title)
    {
        int index = _pages.FindIndex(p => p.Title == title);
        if (index < 0) return;
        _page = index;
        Expanded = true;
    }

    /// <summary>Rebuilds the open page (after the selection or the document changed).</summary>
    public void Refresh() { if (_expanded) Show(_page); }

    public string? Page => _expanded && _page < _pages.Count ? _pages[_page].Title : null;

    private void Show(int index)
    {
        if (index >= _pages.Count) return;
        _body.Content = _pages[index].Build();
        Mark();
    }

    private void Mark()
    {
        for (int i = 0; i < _pages.Count; i++)
        {
            bool on = _expanded && i == _page;
            var tab = _pages[i].Tab;
            tab.BorderBrush = LunetTokens.Brush(on ? LunetTokens.Color.Primary : "#00000000");
            if (tab.Content is TextBlock t)
            {
                t.Foreground = LunetTokens.Brush(on ? LunetTokens.Color.TextPrimary : LunetTokens.Color.TextSecondary);
                t.FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal;
            }
        }
    }
}
