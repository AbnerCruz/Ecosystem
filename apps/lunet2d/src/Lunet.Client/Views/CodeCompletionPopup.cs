using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Lunet.Client.Ui;
using Lunet.Editor;

namespace Lunet.Client.Views;

/// <summary>
/// Lista de sugestões do editor (Ctrl+Space / «Sugerir código»): nomes em pt-BR, alvo de toque ≥ 48 dp,
/// setas para navegar, Enter/Tab para aceitar, Esc para fechar. Sem rede — só o provedor local (Roslyn/API).
/// </summary>
public sealed class CodeCompletionPopup : Border
{
    private readonly StackPanel _list = new() { Spacing = 0 };
    private readonly ScrollViewer _scroll;
    private IReadOnlyList<CompletionItem> _items = [];
    private int _selected = -1;
    private Action<CompletionItem>? _accept;
    private Action? _close;

    public CodeCompletionPopup()
    {
        IsVisible = false;
        Focusable = false;
        Name = "CodeCompletionPopup";
        AutomationProperties.SetName(this, "Lista de sugestões de código");
        Background = LunetTokens.Brush(LunetTokens.Color.SurfaceOverlay);
        BorderBrush = LunetTokens.Brush(LunetTokens.Color.BorderStrong);
        BorderThickness = new Thickness(1);
        CornerRadius = new CornerRadius(LunetTokens.Radius.M);
        MaxHeight = 280;
        MinWidth = 220;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Bottom;
        Margin = new Thickness(LunetTokens.Space.S, 0, LunetTokens.Space.S, LunetTokens.Space.S);
        _scroll = new ScrollViewer
        {
            Content = _list, Focusable = false,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled,
        };
        Child = _scroll;
    }

    public IReadOnlyList<CompletionItem> Items => _items;
    public int SelectedIndex => _selected;
    public bool IsOpen => IsVisible;
    /// <summary>Label of the highlighted row, or null when closed / empty.</summary>
    public string? SelectedLabel => _selected >= 0 && _selected < _items.Count ? _items[_selected].Label : null;

    /// <summary>Rótulo acessível do tipo da sugestão (pt-BR).</summary>
    public static string KindName(CompletionKind kind) => kind switch
    {
        CompletionKind.Keyword => "palavra-chave",
        CompletionKind.Namespace => "namespace",
        CompletionKind.Class => "classe",
        CompletionKind.Struct => "struct",
        CompletionKind.Interface => "interface",
        CompletionKind.Enum => "enum",
        CompletionKind.Method => "método",
        CompletionKind.Property => "propriedade",
        CompletionKind.Field => "campo",
        CompletionKind.Event => "evento",
        CompletionKind.Local => "local",
        CompletionKind.Parameter => "parâmetro",
        _ => "símbolo",
    };

    /// <param name="keepLabel">When refreshing, keep the highlight on this label if it is still present.</param>
    public void Open(IReadOnlyList<CompletionItem> items, Action<CompletionItem> accept, Action close, string? keepLabel = null)
    {
        _accept = accept;
        _close = close;
        _items = items;
        _selected = -1;
        if (keepLabel is { } keep)
        {
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i].Label == keep) { _selected = i; break; }
            }
        }
        if (_selected < 0) _selected = items.Count > 0 ? 0 : -1;
        Rebuild();
        IsVisible = items.Count > 0;
    }

    public bool Close()
    {
        if (!IsVisible) return false;
        IsVisible = false;
        _items = [];
        _selected = -1;
        _list.Children.Clear();
        _accept = null;
        var close = _close;
        _close = null;
        close?.Invoke();
        return true;
    }

    public bool Move(int delta)
    {
        if (!IsVisible || _items.Count == 0) return false;
        _selected = (_selected + delta + _items.Count) % _items.Count;
        Rebuild();
        return true;
    }

    public bool Accept()
    {
        if (!IsVisible || _selected < 0 || _selected >= _items.Count) return false;
        var item = _items[_selected];
        var accept = _accept;
        Close();
        accept?.Invoke(item);
        return true;
    }

    /// <summary>Atalhos da lista: setas, Enter/Tab, Esc. True quando consumiu a tecla.</summary>
    public bool HandleKey(Key key)
    {
        if (!IsVisible) return false;
        switch (key)
        {
            case Key.Escape:
                Close();
                return true;
            case Key.Up:
                return Move(-1);
            case Key.Down:
                return Move(+1);
            case Key.Enter:
            case Key.Tab:
                return Accept();
            default:
                return false;
        }
    }

    private void Rebuild()
    {
        _list.Children.Clear();
        for (var i = 0; i < _items.Count; i++)
        {
            var item = _items[i];
            var index = i;
            var selected = i == _selected;
            var label = item.Label + (item.Kind == CompletionKind.Method ? "()" : "");
            var kind = KindName(item.Kind);
            var stack = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(new TextBlock
            {
                Text = label, FontFamily = LunetTokens.MonoFont, FontSize = LunetTokens.Type.Callout,
                Foreground = LunetTokens.Brush(LunetTokens.Color.Code), TextTrimming = TextTrimming.CharacterEllipsis,
            });
            stack.Children.Add(new TextBlock
            {
                Text = kind + (string.IsNullOrWhiteSpace(item.Detail) ? "" : " · " + item.Detail),
                FontSize = 12, Foreground = LunetTokens.Brush(LunetTokens.Color.TextSecondary),
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            var row = new Border
            {
                MinHeight = LunetTokens.MinTouch,
                Padding = new Thickness(LunetTokens.Space.S, LunetTokens.Space.Xs),
                Background = LunetTokens.Brush(selected ? LunetTokens.Color.PrimarySoft : "#00000000"),
                Child = stack,
            };
            AutomationProperties.SetName(row, "Sugestão " + label);
            AutomationProperties.SetHelpText(row, kind + ". " + item.Detail);
            Point? down = null;
            row.PointerPressed += (_, e) => down = e.GetPosition(row);
            row.PointerReleased += (_, e) =>
            {
                if (down is not { } d) return;
                down = null;
                var p = e.GetPosition(row);
                if (Math.Abs(p.X - d.X) > 10 || Math.Abs(p.Y - d.Y) > 10) return;
                e.Handled = true;
                _selected = index;
                Accept();
            };
            _list.Children.Add(row);
        }
    }
}
