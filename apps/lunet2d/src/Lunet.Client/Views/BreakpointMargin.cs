using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using Lunet.Client.Ui;

namespace Lunet.Client.Views;

/// <summary>
/// Margem esquerda do editor (L3c-2 parte B): toque/clique alterna breakpoint na linha.
/// Junto com os números de linha forma um alvo de pelo menos <see cref="LunetTokens.MinTouch"/> (48 dp) de largura.
/// </summary>
public sealed class BreakpointMargin : AbstractMargin
{
    private const double MarkerColumn = 20;
    private readonly HashSet<int> _lines = [];
    private readonly Action<int> _toggle;
    private LineNumberMargin? _numbers;
    private int? _pressedLine;
    private Point _pressedAt;
    private int? _paused;

    public BreakpointMargin(Action<int> toggle)
    {
        _toggle = toggle;
        Name = "BreakpointMargin";
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);
        AutomationProperties.SetAccessibilityView(this, AccessibilityView.Control);
        ToolTip.SetTip(this, "Toque para ligar ou desligar o breakpoint na linha (F9)");
        UpdateName();
    }

    /// <summary>Linhas (1-based) com breakpoint neste arquivo.</summary>
    public IReadOnlyCollection<int> Lines => _lines;

    /// <summary>Largura total do alvo de toque (marcadores + números de linha).</summary>
    public double TouchWidth => Bounds.Width + (_numbers?.Bounds.Width ?? 0);

    /// <summary>Os números de linha também alternam o breakpoint e completam o alvo de toque.</summary>
    public void Join(LineNumberMargin? numbers)
    {
        if (ReferenceEquals(numbers, _numbers)) return;
        if (_numbers is not null) _numbers.PropertyChanged -= OnNumbersChanged;
        _numbers = numbers;
        if (numbers is not null) numbers.PropertyChanged += OnNumbersChanged;
        InvalidateMeasure();
    }

    /// <summary>Escuta o toque em toda a faixa à esquerda do código (marcadores e números de linha).</summary>
    public void Listen(TextArea area)
    {
        area.AddHandler(PointerPressedEvent, (object? _, PointerPressedEventArgs e) => { if (Contains(e)) Press(e); },
            RoutingStrategies.Tunnel, handledEventsToo: true);
        area.AddHandler(PointerReleasedEvent, (object? _, PointerReleasedEventArgs e) => Release(e),
            RoutingStrategies.Tunnel, handledEventsToo: true);
        area.AddHandler(PointerCaptureLostEvent, (object? _, PointerCaptureLostEventArgs e) => _pressedLine = null,
            RoutingStrategies.Bubble | RoutingStrategies.Direct, handledEventsToo: true);
    }

    /// <summary>True quando o ponteiro está no alvo de breakpoints.</summary>
    public bool Contains(PointerEventArgs e)
    {
        if (!IsEffectivelyVisible || Bounds.Width <= 0) return false;
        var at = e.GetPosition(this);
        return at.X >= 0 && at.X < TouchWidth && at.Y >= 0 && at.Y <= Bounds.Height;
    }

    private void OnNumbersChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == BoundsProperty && e.OldValue is Rect old && e.NewValue is Rect now && old.Width != now.Width)
            InvalidateMeasure();
    }

    public void SetLines(IEnumerable<int> lines)
    {
        _lines.Clear();
        foreach (var line in lines) if (line > 0) _lines.Add(line);
        UpdateName();
        InvalidateVisual();
    }

    public void SetPaused(int? line)
    {
        _paused = line;
        InvalidateVisual();
    }

    private void UpdateName() => AutomationProperties.SetName(this, _lines.Count == 0
        ? "Margem de breakpoints: nenhum breakpoint"
        : "Margem de breakpoints: linhas " + string.Join(", ", _lines.Order()));

    protected override Size MeasureOverride(Size availableSize)
    {
        if (_numbers is null) return new Size(LunetTokens.MinTouch, 0);
        _numbers.Measure(availableSize);
        return new Size(Math.Max(MarkerColumn, Math.Ceiling(LunetTokens.MinTouch - _numbers.DesiredSize.Width)), 0);
    }

    public override void Render(DrawingContext drawingContext)
    {
        var width = Bounds.Width;
        // O fundo inteiro recebe o toque, inclusive nas linhas sem marcador.
        drawingContext.FillRectangle(Brushes.Transparent, new Rect(Bounds.Size));
        var textView = TextView;
        if (textView is not { VisualLinesValid: true } || (_lines.Count == 0 && _paused is null)) return;

        var fill = LunetTokens.Brush(LunetTokens.Color.Danger);
        var pause = LunetTokens.Brush(LunetTokens.Color.Warning);
        foreach (var visual in textView.VisualLines)
        {
            var lineNumber = visual.FirstDocumentLine.LineNumber;
            var marked = _lines.Contains(lineNumber);
            var paused = _paused == lineNumber;
            if (!marked && !paused) continue;
            var y = visual.VisualTop - textView.VerticalOffset;
            var center = new Point(width / 2, y + visual.Height / 2);
            var radius = Math.Clamp(visual.Height * 0.36, 4, 8);
            if (marked) drawingContext.DrawEllipse(fill, null, center, radius, radius);
            if (paused)
            {
                var arrow = new StreamGeometry();
                using (var g = arrow.Open())
                {
                    g.BeginFigure(new Point(center.X - radius, center.Y - radius), true);
                    g.LineTo(new Point(center.X + radius * 1.2, center.Y));
                    g.LineTo(new Point(center.X - radius, center.Y + radius));
                    g.EndFigure(true);
                }
                drawingContext.DrawGeometry(pause, null, arrow);
            }
        }
    }

    protected override void OnTextViewChanged(TextView? oldTextView, TextView? newTextView)
    {
        if (oldTextView is not null) oldTextView.VisualLinesChanged -= OnVisualLinesChanged;
        base.OnTextViewChanged(oldTextView, newTextView);
        if (newTextView is not null) newTextView.VisualLinesChanged += OnVisualLinesChanged;
        InvalidateVisual();
    }

    private void OnVisualLinesChanged(object? sender, EventArgs e) => InvalidateVisual();

    private void Press(PointerPressedEventArgs e)
    {
        if (TextView is null || Document is null) return;
        if (e.Pointer.Type == PointerType.Mouse && !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        _pressedLine = LineAt(e.GetPosition(this).Y);
        _pressedAt = e.GetPosition(null);
        // A faixa não seleciona código nem move o cursor.
        e.Handled = true;
    }

    private void Release(PointerReleasedEventArgs e)
    {
        var line = _pressedLine;
        _pressedLine = null;
        if (line is null) return;
        var delta = e.GetPosition(null) - _pressedAt;
        if (Math.Abs(delta.X) > TouchTap.Slop || Math.Abs(delta.Y) > TouchTap.Slop) return;
        if (LineAt(e.GetPosition(this).Y) != line) return;
        e.Handled = true;
        _toggle(line.Value);
    }

    /// <summary>Linha (1-based) sob a coordenada vertical local da margem, ou null.</summary>
    public int? LineAt(double y)
    {
        var textView = TextView;
        if (textView is not { VisualLinesValid: true } || y < 0 || y > Bounds.Height) return null;
        return textView.GetVisualLineFromVisualTop(y + textView.VerticalOffset)?.FirstDocumentLine.LineNumber;
    }
}
