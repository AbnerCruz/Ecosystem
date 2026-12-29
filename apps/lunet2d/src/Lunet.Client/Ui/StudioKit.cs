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
        button.Classes.Add(StudioToolStrip.ToolClass);
        if (icon == LunetIcons.Trash) StudioToolStrip.Destructive(button);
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

    /// <summary>
    /// The frequent tools. Above <see cref="StudioToolStrip.CompactMaxWidth"/> the row scrolls sideways; at or below it
    /// the tools that do not fit, and Apagar, move to a «⋮» menu.
    /// </summary>
    public static StudioToolStrip Strip(params Control[] tools)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(LunetTokens.Space.Xs, 0) };
        foreach (var tool in tools) row.Children.Add(tool);
        var scroll = new ScrollViewer
        {
            Content = row, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };
        return new StudioToolStrip(scroll, row) { Background = LunetTokens.Brush(LunetTokens.Color.Surface) };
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
