using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit.Editing;
using AvaloniaEdit.Rendering;
using Lunet.Client.Ui;

namespace Lunet.Client.Views;

/// <summary>
/// Margem esquerda do editor (L3c-2 parte B): toque/clique alterna breakpoint na linha;
/// alvo ≥ <see cref="LunetTokens.MinTouch"/> (48 dp) de largura.
/// </summary>
public sealed class BreakpointMargin : AbstractMargin
{
    private readonly HashSet<int> _lines = [];
    private readonly Action<int> _toggle;

    public BreakpointMargin(Action<int> toggle)
    {
        _toggle = toggle;
        Width = LunetTokens.MinTouch;
        MinWidth = LunetTokens.MinTouch;
        Cursor = new Cursor(StandardCursorType.Hand);
        AutomationProperties.SetName(this, "Margem de breakpoints");
        ToolTip.SetTip(this, "Toque para ligar ou desligar o breakpoint na linha");
    }

    /// <summary>Linhas (1-based) com breakpoint neste arquivo.</summary>
    public IReadOnlyCollection<int> Lines => _lines;

    public void SetLines(IEnumerable<int> lines)
    {
        _lines.Clear();
        foreach (var line in lines) if (line > 0) _lines.Add(line);
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(LunetTokens.MinTouch, 0);

    public override void Render(DrawingContext drawingContext)
    {
        var textView = TextView;
        if (textView is not { VisualLinesValid: true } || _lines.Count == 0) return;

        var fill = LunetTokens.Brush(LunetTokens.Color.Danger);
        var soft = new SolidColorBrush(Color.Parse(LunetTokens.Color.Danger), 0.22);
        var width = Bounds.Width;
        foreach (var visual in textView.VisualLines)
        {
            var lineNumber = visual.FirstDocumentLine.LineNumber;
            if (!_lines.Contains(lineNumber)) continue;
            var y = visual.GetTextLineVisualYPosition(visual.TextLines[0], VisualYPosition.TextTop) - textView.VerticalOffset;
            var height = visual.Height;
            var size = Math.Min(width, height) * 0.55;
            var center = new Point(width / 2, y + height / 2);
            drawingContext.DrawEllipse(soft, null, center, size * 1.15, size * 1.15);
            drawingContext.DrawEllipse(fill, null, center, size * 0.72, size * 0.72);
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

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (e.Handled || TextView is null || Document is null) return;
        var line = LineAt(e);
        if (line is null) return;
        e.Handled = true;
        _toggle(line.Value);
    }

    private int? LineAt(PointerEventArgs e)
    {
        var textView = TextView;
        if (textView is null) return null;
        var pos = e.GetPosition(textView);
        var y = Math.Clamp(pos.Y, 0, Math.Max(0, textView.Bounds.Height)) + textView.VerticalOffset;
        var visual = textView.GetVisualLineFromVisualTop(y);
        return visual?.FirstDocumentLine.LineNumber;
    }
}
