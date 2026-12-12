using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Urbe.Client.Ui;

/// <summary>
/// A labelled on/off row in the product's toggle style (the track and knob of the Personalização panel): at least 48 dp, the whole
/// row is the target, and the label wraps instead of being cut. Not Fluent's check box.
/// </summary>
public sealed class UrbeToggleRow : Border
{
    private readonly Border _host = new() { Width = 46, Height = 28 };
    private bool _on;

    public event Action<bool>? Changed;

    public UrbeToggleRow(string title, bool on)
    {
        MinHeight = UrbeTokens.MinTouch;
        Background = Brushes.Transparent;
        Cursor = new Cursor(StandardCursorType.Hand);
        Focusable = true;
        var label = new TextBlock { Text = title, FontFamily = UrbeTheme.UiFont, FontSize = UrbeTokens.Type.Body.Size, FontWeight = FontWeight.SemiBold, Foreground = UrbeTheme.Brush(UrbeTheme.Text), TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };
        _host.HorizontalAlignment = HorizontalAlignment.Right;
        _host.VerticalAlignment = VerticalAlignment.Center;
        _host.Margin = new Thickness(14, 0, 0, 0);
        var dock = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_host, Dock.Right);
        dock.Children.Add(_host);
        dock.Children.Add(label);
        Child = dock;
        AutomationProperties.SetName(this, title);
        PointerReleased += (_, e) => { e.Handled = true; IsChecked = !_on; };
        KeyDown += (_, e) => { if (e.Key is Key.Space or Key.Enter) { e.Handled = true; IsChecked = !_on; } };
        _on = on;
        Paint();
    }

    public bool IsChecked
    {
        get => _on;
        set
        {
            if (_on == value) return;
            _on = value;
            Paint();
            Changed?.Invoke(value);
        }
    }

    private void Paint()
    {
        var knob = new Border
        {
            Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = UrbeTheme.Brush(_on ? UrbeTheme.AccentInk : UrbeTheme.Text2),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(_on ? 21 : 3, 0, 0, 0)
        };
        _host.Child = knob;
        _host.CornerRadius = new CornerRadius(14);
        _host.Background = UrbeTheme.Brush(_on ? UrbeTheme.Accent : UrbeTheme.Surface3);
        _host.BorderBrush = UrbeTheme.Brush(UrbeTheme.Line2);
        _host.BorderThickness = new Thickness(_on ? 0 : 1);
        AutomationProperties.SetItemStatus(this, _on ? "ligado" : "desligado");
    }
}
