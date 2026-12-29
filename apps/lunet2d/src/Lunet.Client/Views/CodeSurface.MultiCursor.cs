using Avalonia;
using Avalonia.Input;
using Avalonia.Media;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Lunet.Client.Shell;
using Lunet.Client.Ui;
using Lunet.Editor;
using Selection = Lunet.Editor.Selection;

namespace Lunet.Client.Views;

/// <summary>
/// Multi-cursor on the Avalonia code surface (LUNET-559): Alt+click and Ctrl+D / «Selecionar próxima ocorrência»
/// accumulate carets; typing, delete, paste and arrows apply to all; Esc clears extras; one undo step for the
/// replicated edit. Completions and hover stay on the primary caret only.
/// </summary>
public sealed partial class CodeSurface
{
    private readonly List<Selection> _extras = [];
    private readonly MultiCursorRenderer _multiCursors = new();
    private bool _applyingMulti;
    private bool _settingSelections;
    private string? _textBeforeMulti;
    private Selection _primaryBeforeMulti;

    /// <summary>How many extra carets (besides the primary AvaloniaEdit selection) are active.</summary>
    public int ExtraCursorCount => _extras.Count;

    /// <summary>Every caret/selection, primary included, normalized.</summary>
    public List<Selection> AllSelections()
    {
        var all = new List<Selection>(_extras) { new(SelectionStart, SelectionEnd) };
        return MultiCursor.Normalize(all);
    }

    /// <summary>Clears extra carets and keeps the primary. True when there was something to clear.</summary>
    public bool ClearExtraCursors()
    {
        if (_extras.Count == 0) return false;
        _extras.Clear();
        _multiCursors.Extras = [];
        _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
        return true;
    }

    /// <summary>Adds an empty caret at <paramref name="offset"/> (Alt+click).</summary>
    public void AddCursorAt(int offset)
    {
        offset = Math.Clamp(offset, 0, _editor.Document.TextLength);
        var next = AllSelections();
        next.Add(new Selection(offset, offset));
        ApplySelections(MultiCursor.Normalize(next));
    }

    /// <summary>Moves every caret with a CodeBar / physical arrow (Left/Right/Up/Down).</summary>
    public void MoveCarets(string arrow)
    {
        if (_extras.Count == 0)
        {
            Caret = CodeKeys.Move(Text, Caret, arrow);
            return;
        }
        var moved = AllSelections()
            .Select(s =>
            {
                var from = s.IsEmpty ? s.Start : arrow is CodeKeys.Left or CodeKeys.Up ? s.Start : s.End;
                var caret = CodeKeys.Move(Text, from, arrow);
                return new Selection(caret, caret);
            })
            .ToList();
        ApplySelections(moved);
    }

    private void ApplySelections(IReadOnlyList<Selection> selections)
    {
        if (selections.Count == 0) return;
        var previous = AllSelections();
        // Newest selection becomes primary so the caret follows Ctrl+D / Alt+click.
        var primary = selections.LastOrDefault(s => !previous.Contains(s));
        if (primary == default && selections.Count > 0) primary = selections[^1];
        _settingSelections = true;
        try
        {
            _extras.Clear();
            _extras.AddRange(selections.Where(s => s != primary));
            _multiCursors.Extras = _extras.ToArray();
            Select(primary.Start, primary.End);
            _editor.TextArea.Caret.BringCaretToView();
            _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
        }
        finally { _settingSelections = false; }
    }

    private void ApplyMultiEdit(MultiEditResult result)
    {
        _applyingMulti = true;
        try
        {
            var before = Text;
            var (prefix, removed, inserted) = Diff(before, result.Text);
            if (removed.Length > 0 || inserted.Length > 0)
                _editor.Document.Replace(prefix, removed.Length, inserted);
            var primary = result.Selections[Math.Clamp(result.PrimaryIndex, 0, result.Selections.Count - 1)];
            _extras.Clear();
            for (var i = 0; i < result.Selections.Count; i++)
                if (i != result.PrimaryIndex) _extras.Add(result.Selections[i]);
            _multiCursors.Extras = _extras.ToArray();
            _settingSelections = true;
            try
            {
                Select(primary.Start, primary.End);
                _editor.TextArea.Caret.BringCaretToView();
                _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
            }
            finally { _settingSelections = false; }
        }
        finally { _applyingMulti = false; }
    }

    private void OnPointerPressedForMulti(object? sender, PointerPressedEventArgs e)
    {
        if (_editor.IsReadOnly || !e.KeyModifiers.HasFlag(KeyModifiers.Alt) || _breakpoints.Contains(e)) return;
        var point = e.GetPosition(_editor.TextArea.TextView);
        point += _editor.TextArea.TextView.ScrollOffset;
        var pos = _editor.TextArea.TextView.GetPosition(point);
        if (pos is null) return;
        var offset = _editor.Document.GetOffset(pos.Value.Location);
        AddCursorAt(offset);
        e.Handled = true;
    }

    private void OnMultiKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || _editor.IsReadOnly) return;
        if (e.Key == Key.Escape && _extras.Count > 0)
        {
            ClearExtraCursors();
            e.Handled = true;
            return;
        }
        if (_extras.Count == 0) return;
        if (e.KeyModifiers is not (KeyModifiers.None or KeyModifiers.Shift)) return;
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down)
        {
            var arrow = e.Key switch
            {
                Key.Left => CodeKeys.Left,
                Key.Right => CodeKeys.Right,
                Key.Up => CodeKeys.Up,
                _ => CodeKeys.Down,
            };
            MoveCarets(arrow);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Back && e.KeyModifiers == KeyModifiers.None)
        {
            ApplyMultiEdit(MultiCursor.Backspace(Text, AllSelections()));
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Delete && e.KeyModifiers == KeyModifiers.None)
        {
            ApplyMultiEdit(MultiCursor.DeleteForward(Text, AllSelections()));
            e.Handled = true;
        }
    }

    private void OnMultiTextEntering(object? sender, TextInputEventArgs e)
    {
        if (_applyingMulti || _extras.Count == 0 || string.IsNullOrEmpty(e.Text) || _editor.IsReadOnly) return;
        ApplyMultiEdit(MultiCursor.Replace(Text, AllSelections(), e.Text));
        e.Handled = true;
    }

    private void OnMultiSelectionChanged(object? sender, EventArgs e)
    {
        if (_applyingMulti || _settingSelections || _extras.Count == 0) return;
        // A plain click / drag without Alt leaves multi-cursor mode (primary moves alone).
        ClearExtraCursors();
    }

    private void OnMultiDocumentChanging(object? sender, DocumentChangeEventArgs e)
    {
        if (_applyingMulti || _suppressDocumentEdit || _extras.Count == 0)
        {
            _textBeforeMulti = null;
            return;
        }
        _textBeforeMulti = _editor.Document.Text;
        _primaryBeforeMulti = new Selection(SelectionStart, SelectionEnd);
    }

    private void OnMultiDocumentChanged(object? sender, DocumentChangeEventArgs e)
    {
        if (_applyingMulti || _textBeforeMulti is null || _extras.Count == 0) return;
        var before = _textBeforeMulti;
        _textBeforeMulti = null;
        var after = _editor.Document.Text;
        var result = MultiCursor.Replicate(before, after, _primaryBeforeMulti, _extras.ToArray());
        if (result is null)
        {
            ClearExtraCursors();
            return;
        }
        // Never Undo/Replace while AvaloniaEdit is still inside Document.Changed — defer and merge into one undo group.
        Avalonia.Threading.Dispatcher.UIThread.Post(() => ContinueMultiEdit(result), Avalonia.Threading.DispatcherPriority.Input);
    }

    private void ContinueMultiEdit(MultiEditResult result)
    {
        if (_applyingMulti) return;
        _applyingMulti = true;
        try
        {
            var current = _editor.Document.Text;
            if (current != result.Text)
            {
                var (prefix, removed, inserted) = Diff(current, result.Text);
                if (removed.Length > 0 || inserted.Length > 0)
                {
                    // Merge with the primary caret's edit so one Undo reverts every caret.
                    try { _editor.Document.UndoStack.StartContinuedUndoGroup(null); }
                    catch (InvalidOperationException) { _editor.Document.UndoStack.StartUndoGroup(); }
                    try { _editor.Document.Replace(prefix, removed.Length, inserted); }
                    finally
                    {
                        try { _editor.Document.UndoStack.EndUndoGroup(); }
                        catch (InvalidOperationException) { /* group already closed by Replace */ }
                    }
                }
            }
            var primary = result.Selections[Math.Clamp(result.PrimaryIndex, 0, result.Selections.Count - 1)];
            _extras.Clear();
            for (var i = 0; i < result.Selections.Count; i++)
                if (i != result.PrimaryIndex) _extras.Add(result.Selections[i]);
            _multiCursors.Extras = _extras.ToArray();
            _settingSelections = true;
            try
            {
                Select(primary.Start, primary.End);
                _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
            }
            finally { _settingSelections = false; }
        }
        finally { _applyingMulti = false; }
    }

    private static (int Prefix, string Removed, string Inserted) Diff(string before, string after)
    {
        var prefix = 0;
        var max = Math.Min(before.Length, after.Length);
        while (prefix < max && before[prefix] == after[prefix]) prefix++;
        var suffix = 0;
        while (suffix < max - prefix && before[before.Length - 1 - suffix] == after[after.Length - 1 - suffix]) suffix++;
        return (prefix, before.Substring(prefix, before.Length - prefix - suffix), after.Substring(prefix, after.Length - prefix - suffix));
    }
}

/// <summary>Draws extra carets and selections under the primary AvaloniaEdit selection.</summary>
internal sealed class MultiCursorRenderer : IBackgroundRenderer
{
    public IReadOnlyList<Selection> Extras { get; set; } = [];
    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (Extras.Count == 0 || textView.Document is null || !textView.VisualLinesValid) return;
        var caret = LunetTokens.Brush(LunetTokens.Color.Warning);
        var fill = new SolidColorBrush(Color.Parse(LunetTokens.Color.Selection), 0.55);
        foreach (var extra in Extras)
        {
            if (extra.End > textView.Document.TextLength) continue;
            if (extra.IsEmpty)
            {
                foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView,
                             new TextSegment { StartOffset = Math.Max(0, extra.Start), EndOffset = Math.Min(textView.Document.TextLength, extra.Start + 1) }))
                {
                    drawingContext.FillRectangle(caret, new Rect(rect.X, rect.Y, 2, rect.Height));
                    break;
                }
            }
            else
            {
                var segment = new TextSegment { StartOffset = extra.Start, EndOffset = extra.End };
                foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
                    drawingContext.FillRectangle(fill, rect);
            }
        }
    }
}
