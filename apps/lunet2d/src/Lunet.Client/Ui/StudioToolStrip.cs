using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.LogicalTree;

namespace Lunet.Client.Ui;

/// <summary>
/// Wraps a Studio's horizontal row of actions. Above <see cref="CompactMaxWidth"/> the original host and row are left
/// exactly as the Studio built them. At or below it every action gets a <see cref="LunetTokens.MinTouch"/> target,
/// the actions that do not fit move to a «⋮» menu, and destructive actions always live there, apart from the others.
/// The same controls are moved, so their <c>Name</c> and accessible names stay.
/// </summary>
public sealed class StudioToolStrip : Border
{
    /// <summary>Widest screen that uses the compact strip (the phone breakpoint of the Home).</summary>
    public const double CompactMaxWidth = 600;
    internal const string ToolClass = "studio-tool";
    private const string DestructiveClass = "studio-destructive";
    private const string PinnedClass = "studio-pinned";

    private readonly Control _host;
    private readonly StackPanel _row;
    private readonly WrapPanel _overflow = new();
    private readonly Border _menu;
    private readonly Button _more;
    private readonly List<Item> _items = [];
    private double _width = -1;
    private bool _dirty = true;
    private bool _open;

    public StudioToolStrip(Control host, StackPanel row)
    {
        _host = host;
        _row = row;
        _more = LunetUi.IconButton(LunetIcons.More, "Mais ferramentas", ToggleMenu, LunetTokens.Color.TextSecondary);
        _more.Name = "StudioToolOverflow";
        _more.VerticalAlignment = VerticalAlignment.Center;
        _menu = new Border
        {
            Name = "StudioToolOverflowMenu", IsVisible = false, Child = _overflow,
            Background = LunetTokens.Brush(LunetTokens.Color.SurfaceRaised),
            Padding = new Thickness(LunetTokens.Space.Xs),
        };
        AutomationProperties.SetName(_menu, "Mais ferramentas");
        Child = new StackPanel { Children = { _menu, _host } };
    }

    /// <summary>Class for an action that keeps the menu open after a tap (the first tap of a confirmation).</summary>
    public const string KeepOpenClass = "studio-keep-open";

    /// <summary>Marks an action that deletes: on a narrow screen it lives in the «⋮» menu, apart from the others.</summary>
    public static T Destructive<T>(T control) where T : Control { control.Classes.Add(DestructiveClass); return control; }

    /// <summary>Keeps an action directly on the bar, never in the «⋮» menu.</summary>
    public static T Pin<T>(T control) where T : Control { control.Classes.Add(PinnedClass); return control; }

    /// <summary>On a narrow screen, trims the side padding of a fixed grid of actions so their labels fit.</summary>
    public static void FitGrid(Control studio, Panel grid)
    {
        var buttons = grid.Children.OfType<Button>().Select(b => (Button: b, b.Padding)).ToList();
        bool compact = false;
        studio.SizeChanged += (_, e) =>
        {
            compact = e.NewSize.Width <= CompactMaxWidth;
            foreach (var (b, padding) in buttons)
                b.Padding = compact ? new Thickness(LunetTokens.Space.Xxs, padding.Top, LunetTokens.Space.Xxs, padding.Bottom) : padding;
            foreach (var (b, _) in buttons) Wrap(b);
        };
        foreach (var (b, _) in buttons) b.SizeChanged += (_, _) => Wrap(b);

        void Wrap(Button b)
        {
            if (b.Content is not StackPanel content || content.Children.OfType<TextBlock>().FirstOrDefault() is not { } label) return;
            if (!compact)
            {
                if (double.IsInfinity(label.MaxWidth)) return;
                label.MaxWidth = double.PositiveInfinity;
                label.TextWrapping = Avalonia.Media.TextWrapping.NoWrap;
                label.TextAlignment = Avalonia.Media.TextAlignment.Start;
                return;
            }
            double icon = content.Children.Where(c => c != label).Sum(c => c.DesiredSize.Width + content.Spacing);
            label.MaxWidth = Math.Max(LunetTokens.MinTouch, b.Bounds.Width - b.Padding.Left - b.Padding.Right - icon);
            label.TextWrapping = Avalonia.Media.TextWrapping.Wrap;
            label.TextAlignment = Avalonia.Media.TextAlignment.Center;
        }
    }

    /// <summary>On a narrow screen, gives the actions of a wrapping row a full touch target.</summary>
    public static void FitWrap(Control studio, Panel row)
    {
        var items = row.Children.Select(c => new Item(c)).ToList();
        bool compact = false;
        void Apply()
        {
            if (IsCompact(studio) == compact) return;
            compact = !compact;
            foreach (var item in items) { if (compact) item.Shrink(); else item.Restore(); }
        }
        Apply();
        row.LayoutUpdated += (_, _) => Apply();
    }

    public static bool IsCompact(Control studio) => studio.Bounds.Width is > 0 and <= CompactMaxWidth;

    /// <summary>On a narrow screen, keeps a gap around a destructive action that sits among others.</summary>
    public static T Apart<T>(Control studio, T control, bool last = false) where T : Control
    {
        var margin = control.Margin;
        bool apart = false;
        void Apply()
        {
            bool compact = IsCompact(studio);
            if (compact == apart) return;
            apart = compact;
            control.Margin = compact
                ? new Thickness(margin.Left + LunetTokens.Space.L, margin.Top, last ? margin.Right : margin.Right + LunetTokens.Space.L, margin.Bottom)
                : margin;
        }
        Apply();
        control.LayoutUpdated += (_, _) => Apply();
        return control;
    }

    /// <summary>
    /// A destructive button with no undo behind it: on a narrow screen the first tap only asks for confirmation,
    /// as the Tile Studio's layers do. Above <see cref="CompactMaxWidth"/> it acts at once, as before.
    /// </summary>
    public static Button Confirming(Func<bool> compact, string label, string confirm, ButtonKind kind, string? icon, Action act)
    {
        bool asked = false;
        Button button = null!;
        button = LunetUi.Button(label, kind, icon, () =>
        {
            if (!asked && compact())
            {
                asked = true;
                button.Classes.Add(KeepOpenClass);
                button.GetLogicalDescendants().OfType<TextBlock>().First().Text = confirm;
                return;
            }
            button.Classes.Remove(KeepOpenClass);
            act();
        });
        return Destructive(button);
    }

    public bool Compact { get; private set; }
    public bool OverflowOpen => _open;
    public bool HasOverflow => _overflow.Children.Count > 0;
    public Button MoreButton => _more;
    public Control Menu => _menu;
    public IEnumerable<Control> BarItems => _row.Children;

    public void ToggleMenu() => SetOpen(!_open);

    /// <summary>Puts every action back on the row before the Studio rebuilds it.</summary>
    public void Reset()
    {
        Restore();
        _items.Clear();
        _dirty = true;
        InvalidateMeasure();
    }

    private void SetOpen(bool open)
    {
        _open = open && HasOverflow;
        _menu.IsVisible = _open;
        AutomationProperties.SetName(_more, _open ? "Fechar mais ferramentas" : "Mais ferramentas");
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        double width = availableSize.Width;
        if (!double.IsInfinity(width) && width > 0 && (_dirty || Math.Abs(width - _width) > 0.5))
        {
            _width = width;
            _dirty = false;
            Layout(width);
        }
        return base.MeasureOverride(availableSize);
    }

    private void Layout(double width)
    {
        Restore();
        if (_items.Count == 0) foreach (var c in _row.Children) _items.Add(new Item(c));

        Compact = width + OuterInset() <= CompactMaxWidth;
        if (!Compact) { SetOpen(false); return; }

        foreach (var item in _items) item.Shrink();
        double room = width - Inset(_host) - _row.Margin.Left - _row.Margin.Right;
        double gap = _row.Spacing;
        var widths = _items.ToDictionary(i => i, i => Measure(i.Control));

        var actions = _items.Where(i => !i.IsGap).ToList();
        bool destructive = actions.Any(i => i.IsDestructive);
        double total = _items.Sum(i => widths[i]) + gap * Math.Max(0, _items.Count - 1);
        if (!destructive && total <= room) { SetOpen(false); return; }

        double budget = room - LunetTokens.MinTouch - gap;
        var visible = new HashSet<Item>();
        foreach (var item in actions.Where(i => i.IsPinned))
        {
            visible.Add(item);
            budget -= widths[item] + gap;
        }
        foreach (var item in actions)
        {
            if (visible.Contains(item) || item.IsDestructive) continue;
            double need = widths[item] + gap;
            if (need > budget) break;
            visible.Add(item);
            budget -= need;
        }

        _row.Children.Clear();
        foreach (var item in actions.Where(visible.Contains)) _row.Children.Add(item.Control);
        _row.Children.Add(_more);

        var rest = actions.Where(i => !visible.Contains(i) && !i.IsDestructive).ToList();
        foreach (var item in rest) _overflow.Children.Add(MenuEntry(item.Control));
        if (destructive)
        {
            var danger = new StackPanel { Orientation = Orientation.Horizontal, Name = "StudioToolDanger" };
            if (rest.Count > 0)
                danger.Children.Add(new Border
                {
                    Name = "StudioToolDangerGap", Width = 1, Height = LunetTokens.MinTouch - 16,
                    Margin = new Thickness(LunetTokens.Space.M, 8), Background = LunetTokens.Brush(LunetTokens.Color.BorderStrong),
                });
            foreach (var item in actions.Where(i => i.IsDestructive)) danger.Children.Add(MenuEntry(item.Control));
            _overflow.Children.Add(danger);
        }
        SetOpen(_open);
    }

    private void Restore()
    {
        if (_items.Count == 0) return;
        _overflow.Children.Clear();
        _row.Children.Clear();
        foreach (var item in _items)
        {
            if (item.Control.Parent is Panel p) p.Children.Remove(item.Control);
            if (item.Control is Button b) b.Click -= MenuClicked;
            item.Restore();
            _row.Children.Add(item.Control);
        }
    }

    // On the button itself: an action that rebuilds its row detaches the button before the event would bubble up.
    private void MenuClicked(object? sender, RoutedEventArgs e)
    {
        if (sender is Button b && !b.Classes.Contains(KeepOpenClass)) SetOpen(false);
    }

    private Control MenuEntry(Control control)
    {
        var entry = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, LunetTokens.Space.Xxs, LunetTokens.Space.Xxs) };
        entry.Children.Add(control);
        if (control is Button action) action.Click += MenuClicked;
        if (control is Button b && IconOnly(b) && AutomationProperties.GetName(b) is { Length: > 0 } label)
        {
            var caption = LunetUi.Text(label, LunetTokens.Type.Label, LunetTokens.Color.TextSecondary);
            caption.VerticalAlignment = VerticalAlignment.Center;
            caption.Margin = new Thickness(LunetTokens.Space.Xxs, 0, LunetTokens.Space.Xs, 0);
            caption.PointerReleased += (_, _) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            entry.Children.Add(caption);
        }
        return entry;
    }

    private static bool IconOnly(Button b)
    {
        var texts = b.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").Where(t => t.Length > 0).ToList();
        return texts.Count == 0 || texts.All(t => t.Length == 1 && !char.IsLetterOrDigit(t[0]));
    }

    private static double Measure(Control c)
    {
        c.ApplyTemplate();
        c.Measure(Size.Infinity);
        c.InvalidateMeasure();
        c.Measure(Size.Infinity);
        return Math.Ceiling(c.DesiredSize.Width);
    }

    private static double Inset(Control c)
    {
        double inset = c.Margin.Left + c.Margin.Right;
        if (c is Border b) inset += b.Padding.Left + b.Padding.Right + b.BorderThickness.Left + b.BorderThickness.Right;
        else if (c is TemplatedControl t) inset += t.Padding.Left + t.Padding.Right;
        return inset;
    }

    /// <summary>Horizontal margins between this strip and the Studio that holds it.</summary>
    private double OuterInset()
    {
        double inset = Margin.Left + Margin.Right;
        for (var p = Parent as Control; p is not null && p is not UserControl && p is not TopLevel; p = p.Parent as Control)
            inset += Inset(p);
        return inset;
    }

    private sealed class Item(Control control)
    {
        private readonly double _minWidth = control.MinWidth, _minHeight = control.MinHeight;
        private readonly bool _ownWidth = control.IsSet(MinWidthProperty), _ownHeight = control.IsSet(MinHeightProperty);
        private readonly bool _ownPadding = control.IsSet(TemplatedControl.PaddingProperty);
        private readonly Thickness _padding = (control as TemplatedControl)?.Padding ?? default;
        private bool _shrunk;
        public Control Control { get; } = control;
        public bool IsGap => Control is Border { Width: <= 1, Child: null };
        public bool IsDestructive => Control.Classes.Contains(DestructiveClass);
        public bool IsPinned => Control.Classes.Contains(PinnedClass);

        public void Shrink()
        {
            if (Control is not TemplatedControl t) return;
            _shrunk = true;
            if (Control is Button b)
            {
                if (b.Classes.Contains(ToolClass)) { b.MinWidth = LunetTokens.MinTouch; b.Padding = new Thickness(4); }
                else if (b.Padding.Left > LunetTokens.Space.Xs)
                    b.Padding = new Thickness(LunetTokens.Space.Xs, b.Padding.Top, LunetTokens.Space.Xs, b.Padding.Bottom);
                b.MinWidth = Math.Max(b.MinWidth, LunetTokens.MinTouch);
            }
            t.MinHeight = Math.Max(t.MinHeight, LunetTokens.MinTouch);
        }

        public void Restore()
        {
            if (!_shrunk || Control is not TemplatedControl t) return;
            _shrunk = false;
            if (_ownWidth) t.MinWidth = _minWidth; else t.ClearValue(MinWidthProperty);
            if (_ownHeight) t.MinHeight = _minHeight; else t.ClearValue(MinHeightProperty);
            if (_ownPadding) t.Padding = _padding; else t.ClearValue(TemplatedControl.PaddingProperty);
        }
    }
}
