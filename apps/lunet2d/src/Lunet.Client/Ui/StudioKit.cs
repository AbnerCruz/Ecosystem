using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;

namespace Lunet.Client.Ui;

/// <summary>
/// Building blocks for the Studios' work surfaces (owner, 02/12: "ferramentas de criação, não formulários"). Not a
/// layout: each Studio composes them around its own content (viewport, canvas, timeline). The content takes the
/// screen; tools are icons; properties live in a collapsible sheet; the text source is a mode, not a half of the screen.
/// </summary>
public static class StudioKit
{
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
        // A crowded bar on a 320 px phone trims the name; it never breaks a word over two lines ("Sprit / e").
        name.TextWrapping = TextWrapping.NoWrap;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.Name = "StudioTitle";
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
            MinWidth = 60, MinHeight = LunetTokens.MinTouch + 8, Padding = new Thickness(6, 4),
            Background = LunetTokens.Brush("#00000000"), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(LunetTokens.Radius.M),
            HorizontalContentAlignment = HorizontalAlignment.Center, Name = name,
        };
        button.Classes.Add("lunet-ghost");
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, label);
        button.Click += (_, _) => run();
        return button;
    }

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

    /// <summary>The frequent tools, scrolling sideways when the phone is narrow.</summary>
    public static Border Strip(params Control[] tools)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(LunetTokens.Space.Xs, 0) };
        foreach (var tool in tools) row.Children.Add(tool);
        return new Border
        {
            Background = LunetTokens.Brush(LunetTokens.Color.Surface),
            Child = new ScrollViewer
            {
                Content = row, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
            },
        };
    }

    /// <summary>A thin vertical divider between groups of tools.</summary>
    public static Border Gap() => new()
    {
        Width = 1, Margin = new Thickness(6, 12), Background = LunetTokens.Brush(LunetTokens.Color.Hairline),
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
        _large = LunetUi.IconButton(LunetIcons.ChevronDown, "Expandir painel", () => Detent = Detent == SheetDetent.Large ? SheetDetent.Medium : SheetDetent.Large, LunetTokens.Color.TextSecondary);
        _large.Name = "SheetLarge";
        var header = new DockPanel { Height = LunetTokens.MinTouch, Background = LunetTokens.Brush("#00000000") };
        DockPanel.SetDock(_toggle, Dock.Right);
        header.Children.Add(_toggle);
        DockPanel.SetDock(_large, Dock.Right);
        header.Children.Add(_large);
        // The header is the grabber (Apple HIG sheets, Material bottom sheet): a vertical drag settles on the nearest height.
        header.AddHandler(PointerPressedEvent, (_, e) => { _drag = e.GetPosition(this).Y; _dragFrom = Height; _dragged = false; }, Avalonia.Interactivity.RoutingStrategies.Bubble, true);
        header.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (_drag is not { } start) return;
            double dy = e.GetPosition(this).Y - start;
            if (!_dragged && Math.Abs(dy) < 12) return;
            _dragged = true;
            Height = Math.Clamp(_dragFrom - dy, LunetTokens.MinTouch, LargeHeight);
            _body.IsVisible = Height > LunetTokens.MinTouch + 8;
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, true);
        header.AddHandler(PointerReleasedEvent, (_, _) =>
        {
            if (_drag is null) return;
            _drag = null;
            if (!_dragged) return;
            Detent = Nearest(Height);
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, true);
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
    public double OpenHeight
    {
        get => _openHeight;
        set { _openHeight = value; if (_expanded && _detent == SheetDetent.Medium) Height = value; }
    }
    private double _openHeight = 280;

    /// <summary>Sizes the sheet for the Studio's height: the medium share it chose, and a large one that leaves a strip of content.</summary>
    public void Fit(double studioHeight, double open)
    {
        OpenHeight = open;
        LargeHeight = Math.Max(open, studioHeight * 0.78);
    }

    /// <summary>Height of the large detent (most of the Studio, leaving a strip of content above).</summary>
    public double LargeHeight
    {
        get => Math.Max(_largeHeight, OpenHeight);
        set { _largeHeight = value; if (_detent == SheetDetent.Large) Height = LargeHeight; }
    }
    private double _largeHeight = 520;
    private readonly Button _large;
    private double? _drag;
    private double _dragFrom;
    private bool _dragged; // a drag on a tab resizes; it does not also switch or close the page

    /// <summary>The sheet's resting height: a peek line, the medium share or the large one.</summary>
    public SheetDetent Detent
    {
        get => _expanded ? _detent : SheetDetent.Peek;
        set
        {
            if (value == SheetDetent.Peek) { Expanded = false; return; }
            _detent = value;
            Expanded = true;
        }
    }
    private SheetDetent _detent = SheetDetent.Medium;

    public SheetDetent Nearest(double height)
    {
        double peek = LunetTokens.MinTouch, mid = OpenHeight, large = LargeHeight;
        double dp = Math.Abs(height - peek), dm = Math.Abs(height - mid), dl = Math.Abs(height - large);
        return dp <= dm && dp <= dl ? SheetDetent.Peek : dm <= dl ? SheetDetent.Medium : SheetDetent.Large;
    }

    public bool Expanded
    {
        get => _expanded;
        set
        {
            _expanded = value;
            if (!value) _detent = SheetDetent.Medium;
            _body.IsVisible = value;
            _large.IsVisible = value;
            AutomationProperties.SetName(_large, _detent == SheetDetent.Large ? "Reduzir painel" : "Expandir painel");
            if (_large.Content is Control up) up.RenderTransform = _detent == SheetDetent.Large ? null : new RotateTransform(180);
            Height = !value ? LunetTokens.MinTouch : _detent == SheetDetent.Large ? LargeHeight : OpenHeight;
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
        tab.Click += (_, _) => { if (_dragged) return; if (_expanded && _page == index) Expanded = false; else { _page = index; Expanded = true; } };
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

/// <summary>Resting heights of a <see cref="StudioSheet"/>: one line, a share of the Studio, or most of it.</summary>
public enum SheetDetent { Peek, Medium, Large }
