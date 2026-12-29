using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Lunet.Client.Ui;

/// <summary>
/// A drag handle laid over the edge between two panels, so the panels keep their own geometry. Reports the pointer
/// position in the parent's coordinates while dragging and once more when the gesture ends.
/// </summary>
public sealed class LayoutSplitter : Border
{
    public const double Grip = 12;

    private readonly bool _vertical;
    private readonly Action<double, bool> _moved;
    private bool _dragging;
    private double _edge;
    private double _grab;

    /// <param name="vertical">True for a vertical edge that moves left and right.</param>
    public LayoutSplitter(string name, string label, bool vertical, Action<double, bool> moved)
    {
        _vertical = vertical;
        _moved = moved;
        Name = name;
        Background = Brushes.Transparent;
        HorizontalAlignment = HorizontalAlignment.Left;
        VerticalAlignment = VerticalAlignment.Top;
        Cursor = new Cursor(vertical ? StandardCursorType.SizeWestEast : StandardCursorType.SizeNorthSouth);
        AutomationProperties.SetName(this, label);
        ToolTip.SetTip(this, label);
    }

    /// <summary>
    /// Lays the handle along an edge of <paramref name="length"/> at <paramref name="start"/>.
    /// <paramref name="before"/> is how much of the grip sits before the edge (0 = all after it, <see cref="Grip"/> = all before).
    /// </summary>
    public void PlaceAt(Point start, double length, double before = Grip / 2)
    {
        _edge = _vertical ? start.X : start.Y;
        var margin = _vertical ? new Thickness(start.X - before, start.Y, 0, 0) : new Thickness(start.X, start.Y - before, 0, 0);
        if (Margin != margin) Margin = margin;
        var width = _vertical ? Grip : Math.Max(0, length);
        var height = _vertical ? Math.Max(0, length) : Grip;
        if (Width != width) Width = width;
        if (Height != height) Height = height;
    }

    private double Coordinate(PointerEventArgs e)
    {
        var p = e.GetPosition(Parent as Visual ?? this);
        return (_vertical ? p.X : p.Y) - _grab;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Pointer.Type == PointerType.Mouse) return;
        _dragging = true;
        _grab = 0;
        _grab = Coordinate(e) - _edge;
        e.Pointer.Capture(this);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging) return;
        _moved(Coordinate(e), false);
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!_dragging) return;
        _dragging = false;
        _moved(Coordinate(e), true);
        e.Pointer.Capture(null);
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        if (!_dragging) return;
        _dragging = false;
        _moved(double.NaN, true);
    }
}
