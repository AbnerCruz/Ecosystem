using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Media;
using AvaloniaEdit;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using Lunet.Client.Shell;
using Lunet.Client.Ui;
using Lunet.Editor;
using Selection = Lunet.Editor.Selection;

namespace Lunet.Client.Views;

/// <summary>A caret with its direction: <see cref="Head"/> is where the caret is drawn.</summary>
internal readonly record struct CursorRange(int Anchor, int Head)
{
    public int Start => Math.Min(Anchor, Head);
    public int End => Math.Max(Anchor, Head);
    public bool IsEmpty => Anchor == Head;
    public Selection Selection => new(Start, End);
    public static CursorRange At(int offset) => new(offset, offset);
}

/// <summary>
/// Multi-cursor on the Avalonia code surface (LUNET-559): Alt+click and Ctrl+D / «Selecionar próxima ocorrência»
/// add carets; typing, deleting, pasting and the arrows apply to all of them; Esc goes back to one; each edit is one
/// undo step that also brings the carets back. The AvaloniaEdit caret is the primary one, the only one completions
/// and hover read. With a single caret nothing here runs on typing: the document listeners exist only while extras do.
/// </summary>
public sealed partial class CodeSurface
{
    private readonly List<CursorRange> _extras = [];
    private MultiCursorRenderer? _selectionLayer, _caretLayer;
    private bool _multiBusy;
    private bool _listening;
    private CursorRange? _imeBase;
    private CursorRange? _touchPrimary;
    private bool _altClick;
    private Snapshot? _updateBefore;
    private readonly List<(int Offset, int Removed, string Inserted)> _updateChanges = [];
    private bool _playback;
    private Snapshot? _restore;

    private sealed record Snapshot(CursorRange Primary, CursorRange[] Extras);

    /// <summary>Lets an open completion list take a key before the carets do.</summary>
    internal Func<Key, bool>? MultiCursorKeyFilter { get; set; }

    /// <summary>An extra caret edited the text at this offset by this many characters.</summary>
    internal event Action<int, int>? ExtraCursorEdited;

    /// <summary>How many extra carets (besides the primary AvaloniaEdit selection) are active.</summary>
    public int ExtraCursorCount => _extras.Count;

    /// <summary>Every caret/selection, primary included, in document order.</summary>
    public List<Selection> AllSelections() => MultiCursor.Normalize(_extras.Append(Primary).Select(c => c.Selection));

    private CursorRange Primary
    {
        get
        {
            int a = SelectionStart, b = SelectionEnd, head = _editor.CaretOffset;
            if (a == b) return CursorRange.At(head);
            return head == a ? new CursorRange(b, a) : new CursorRange(a, b);
        }
    }

    private void HookMultiCursor()
    {
        // On the editor, so Ctrl+D is seen before AvaloniaEdit's own DeleteLine binding on the text area.
        _editor.AddHandler(InputElement.KeyDownEvent, OnMultiKeyDown, RoutingStrategies.Tunnel);
        _editor.TextArea.AddHandler(InputElement.PointerPressedEvent, OnMultiPointerPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        _editor.TextArea.AddHandler(InputElement.PointerReleasedEvent, OnMultiPointerReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        _ime.SelectionOverride = OnImeSelection;
        _ime.ContextOverride = OnImeContext;
    }

    /// <summary>
    /// Adds the next occurrence of the selection as another caret, like Ctrl+D in VS Code. With nothing selected the
    /// first press selects the word at the caret. The search wraps around and skips occurrences already taken.
    /// </summary>
    public bool SelectNextOccurrence()
    {
        var text = Text;
        var primary = Primary;
        if (primary.IsEmpty)
        {
            int a = primary.Start, b = primary.Start;
            while (a > 0 && IsWord(text[a - 1])) a--;
            while (b < text.Length && IsWord(text[b])) b++;
            if (a == b) return false;
            SetCursors(new CursorRange(a, b), _extras.ToArray());
            return true;
        }
        var needle = text[primary.Start..primary.End];
        var taken = AllSelections();
        var from = primary.End;
        var wrapped = false;
        while (true)
        {
            var next = from <= text.Length ? text.IndexOf(needle, from, StringComparison.Ordinal) : -1;
            if (next < 0)
            {
                if (wrapped) return false;
                wrapped = true;
                from = 0;
                continue;
            }
            if (wrapped && next >= primary.Start) return false;
            var end = next + needle.Length;
            if (taken.All(s => end <= s.Start || next >= s.End))
            {
                SetCursors(new CursorRange(next, end), [.. _extras, primary]);
                _editor.TextArea.Caret.BringCaretToView();
                return true;
            }
            from = next + 1;
        }
    }

    /// <summary>Adds a caret at <paramref name="offset"/> (Alt+click); the primary stays where it is.</summary>
    public void AddCursorAt(int offset)
    {
        offset = Math.Clamp(offset, 0, _editor.Document.TextLength);
        var primary = Primary;
        if (_extras.Append(primary).Any(c => c.Start <= offset && offset <= c.End)) return;
        SetCursors(primary, [.. _extras, CursorRange.At(offset)]);
    }

    /// <summary>Goes back to the primary caret alone. True when there were extras.</summary>
    public bool ClearExtraCursors()
    {
        if (_extras.Count == 0) return false;
        _extras.Clear();
        _imeBase = null;
        _touchPrimary = null;
        _updateBefore = null;
        _updateChanges.Clear();
        Redraw();
        return true;
    }

    private Snapshot Take() => new(Primary, _extras.ToArray());

    private void SetCursors(CursorRange primary, IEnumerable<CursorRange> extras)
    {
        var length = _editor.Document.TextLength;
        CursorRange Clamp(CursorRange c) => new(Math.Clamp(c.Anchor, 0, length), Math.Clamp(c.Head, 0, length));
        primary = Clamp(primary);
        var kept = new List<CursorRange>();
        foreach (var c in extras.Select(Clamp).OrderBy(c => c.Start).ThenBy(c => c.End))
        {
            if (Overlaps(c, primary)) continue;
            if (kept.Count > 0 && Overlaps(c, kept[^1])) continue;
            kept.Add(c);
        }
        _multiBusy = true;
        try
        {
            _extras.Clear();
            _extras.AddRange(kept);
            _imeBase = null;
            if (_extras.Count > 0) Listen();
            SetPrimary(primary);
            Redraw();
        }
        finally { _multiBusy = false; }
    }

    private static bool Overlaps(CursorRange a, CursorRange b) =>
        a.Start == b.Start || (a.Start < b.End && b.Start < a.End) || (a.IsEmpty && a.Start > b.Start && a.Start < b.End)
        || (b.IsEmpty && b.Start > a.Start && b.Start < a.End);

    private void SetPrimary(CursorRange c)
    {
        var area = _editor.TextArea;
        var was = _multiBusy;
        _multiBusy = true;
        try
        {
            if (c.IsEmpty) area.ClearSelection();
            else area.Selection = AvaloniaEdit.Editing.Selection.Create(area, c.Anchor, c.Head);
            area.Caret.Offset = c.Head;
        }
        finally { _multiBusy = was; }
    }

    private void Listen()
    {
        if (_listening) return;
        _listening = true;
        var doc = _editor.Document;
        doc.UpdateStarted += OnMultiUpdateStarted;
        doc.Changing += OnMultiChanging;
        doc.UpdateFinished += OnMultiUpdateFinished;
        _editor.TextArea.TextEntering += OnMultiTextEntering;
        // Registered late, so a popup already listening on the text area closes first.
        _editor.TextArea.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (!e.Handled && e.Key == Key.Escape && e.KeyModifiers == KeyModifiers.None && ClearExtraCursors()) e.Handled = true;
        }, RoutingStrategies.Tunnel);
        _editor.TextArea.Caret.PositionChanged += OnMultiCaretMoved;
        _selectionLayer = new MultiCursorRenderer(this, KnownLayer.Selection);
        _caretLayer = new MultiCursorRenderer(this, KnownLayer.Caret);
        _editor.TextArea.TextView.BackgroundRenderers.Add(_selectionLayer);
        _editor.TextArea.TextView.BackgroundRenderers.Add(_caretLayer);
    }

    internal IReadOnlyList<CursorRange> Extras => _extras;

    private void Redraw()
    {
        if (!_listening) return;
        _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Selection);
        _editor.TextArea.TextView.InvalidateLayer(KnownLayer.Caret);
    }

    // ---------- Editing ----------

    /// <summary>Applies one edit per caret, computed on the current text, as a single undo step.</summary>
    private void EditEvery(Func<string, CursorRange, CodeEdit> edit, CursorRange? primaryOverride = null)
    {
        if (_editor.IsReadOnly) return;
        var doc = _editor.Document;
        var text = Text;
        var primary = primaryOverride ?? Primary;
        var before = new Snapshot(primary, _extras.ToArray());
        var cursors = _extras.Select(c => (Cursor: c, Primary: false)).Append((Cursor: primary, Primary: true))
            .OrderBy(x => x.Cursor.Start).ThenBy(x => x.Cursor.End).ToList();
        var edits = new List<(CodeEdit Edit, bool Primary)>(cursors.Count);
        var floor = 0;
        foreach (var (cursor, isPrimary) in cursors)
        {
            var e = edit(text, cursor);
            var start = Math.Clamp(e.Start, floor, text.Length);
            var end = Math.Clamp(e.End, start, text.Length);
            var offset = Math.Clamp(e.Caret - e.Start, 0, e.Insert.Length);
            edits.Add((new CodeEdit(start, end, e.Insert, start + offset), isPrimary));
            floor = end;
        }
        if (edits.All(x => x.Edit.Start == x.Edit.End && x.Edit.Insert.Length == 0)) return;

        var shift = 0;
        var next = new List<CursorRange>(edits.Count);
        var nextPrimary = primary;
        foreach (var (e, isPrimary) in edits)
        {
            var caret = CursorRange.At(e.Caret + shift);
            if (isPrimary) nextPrimary = caret; else next.Add(caret);
            shift += e.Insert.Length - (e.End - e.Start);
        }
        var after = new Snapshot(nextPrimary, next.ToArray());
        _multiBusy = true;
        try
        {
            using (doc.RunUpdate())
            {
                for (var i = edits.Count - 1; i >= 0; i--)
                {
                    var (e, isPrimary) = edits[i];
                    if (e.Start == e.End && e.Insert.Length == 0) continue;
                    if (!isPrimary) ExtraCursorEdited?.Invoke(e.Start, e.Insert.Length - (e.End - e.Start));
                    doc.Replace(e.Start, e.End - e.Start, e.Insert);
                }
                doc.UndoStack.PushOptional(new CursorHistory(this, before, after));
            }
        }
        finally { _multiBusy = false; }
        SetCursors(after.Primary, after.Extras);
        _editor.TextArea.Caret.BringCaretToView();
    }

    private static CodeEdit Insert(CursorRange c, string insert) => new(c.Start, c.End, insert, c.Start + insert.Length);

    /// <summary>A code bar key at every caret, each with its own pair or block.</summary>
    public void TypeEvery(string symbol) =>
        EditEvery((text, c) => CodeKeys.Apply(text, c.Start, c.End, symbol) ?? Insert(c, ""));

    /// <summary>
    /// A programmatic edit at the primary caret (code bar, completion) repeated at the others when they hold the same
    /// text around them. Otherwise the extras are dropped and the caller edits the primary alone.
    /// </summary>
    private bool ReplaceAtEveryCursor(CodeEdit edit)
    {
        var primary = Primary;
        var text = Text;
        int left = primary.Start - edit.Start, right = edit.End - primary.End;
        if (left < 0 || right < 0 || _editor.IsReadOnly)
        {
            ClearExtraCursors();
            return false;
        }
        var before = text.AsSpan(edit.Start, left);
        var after = text.AsSpan(primary.End, right);
        foreach (var c in _extras)
        {
            if (c.Start - left < 0 || c.End + right > text.Length
                || !text.AsSpan(c.Start - left, left).SequenceEqual(before)
                || !text.AsSpan(c.End, right).SequenceEqual(after))
            {
                ClearExtraCursors();
                return false;
            }
        }
        var offset = edit.Caret - edit.Start;
        EditEvery((_, c) => new CodeEdit(c.Start - left, c.End + right, edit.Insert, c.Start - left + offset));
        return true;
    }

    private void OnMultiTextEntering(object? sender, TextInputEventArgs e)
    {
        if (_extras.Count == 0 || e.Handled || string.IsNullOrEmpty(e.Text) || _editor.IsReadOnly) return;
        var typed = e.Text;
        e.Handled = true;
        if (typed is "\n" or "\r" or "\r\n") { NewLineEvery(); return; }
        if (_imeBase is { } imeBase)
        {
            var range = Primary;
            int left = imeBase.Start - range.Start, right = range.End - imeBase.End;
            EditEvery((text, c) =>
            {
                var start = Math.Max(0, c.Start - Math.Max(0, left));
                return new CodeEdit(start, Math.Min(text.Length, c.End + Math.Max(0, right)), typed, start + typed.Length);
            }, imeBase);
            return;
        }
        EditEvery((_, c) => Insert(c, typed));
    }

    private void NewLineEvery()
    {
        var newline = TextUtilities.GetNewLineFromDocument(_editor.Document, _editor.TextArea.Caret.Line);
        EditEvery((text, c) =>
        {
            var lineStart = LineStart(text, c.Start);
            var i = lineStart;
            while (i < c.Start && text[i] is ' ' or '\t') i++;
            return Insert(c, newline + text[lineStart..i]);
        });
    }

    private void DeleteEvery(bool forward, bool word)
    {
        if (_imeBase is { } imeBase)
        {
            var range = Primary;
            int left = Math.Max(0, imeBase.Start - range.Start), right = Math.Max(0, range.End - imeBase.End);
            EditEvery((text, c) =>
            {
                var start = Math.Max(0, c.Start - left);
                return new CodeEdit(start, Math.Min(text.Length, c.End + right), "", start);
            }, imeBase);
            return;
        }
        EditEvery((text, c) =>
        {
            if (!c.IsEmpty) return Insert(c, "");
            var other = forward
                ? (word ? WordForward(text, c.Start) : Next(text, c.Start))
                : (word ? WordBack(text, c.Start) : Previous(text, c.Start));
            int a = Math.Min(c.Start, other), b = Math.Max(c.Start, other);
            return new CodeEdit(a, b, "", a);
        });
    }

    // ---------- AvaloniaEdit's own edits (paste) and undo/redo ----------

    private void OnMultiUpdateStarted(object? sender, EventArgs e)
    {
        _updateChanges.Clear();
        _playback = !_editor.Document.UndoStack.AcceptChanges;
        _updateBefore = !_multiBusy && !_playback && _extras.Count > 0 && !_suppressDocumentEdit ? Take() : null;
    }

    private void OnMultiChanging(object? sender, DocumentChangeEventArgs e)
    {
        if (!_editor.Document.UndoStack.AcceptChanges) { _playback = true; return; }
        if (_updateBefore is null) return;
        _updateChanges.Add((e.Offset, e.RemovalLength, e.InsertedText.Text));
    }

    private void OnMultiUpdateFinished(object? sender, EventArgs e)
    {
        if (_playback)
        {
            _playback = false;
            var restore = _restore;
            _restore = null;
            if (restore is not null) SetCursors(restore.Primary, restore.Extras);
            else ClearExtraCursors();
            return;
        }
        var before = _updateBefore;
        _updateBefore = null;
        if (before is null || _updateChanges.Count == 0) return;
        var changes = _updateChanges.ToArray();
        _updateChanges.Clear();
        var (offset, removed, inserted) = changes[0];
        var primary = before.Primary;
        if (changes.Length > 1 || offset > primary.Start || offset + removed < primary.End)
        {
            ClearExtraCursors();
            return;
        }
        int left = primary.Start - offset, right = offset + removed - primary.End;
        var delta = inserted.Length - removed;
        var doc = _editor.Document;
        // Extras in the coordinates after the primary's edit.
        var extras = before.Extras.Select(c =>
        {
            var s = c.Start >= offset + removed ? delta : 0;
            return (Start: Math.Max(0, c.Start - left) + s, End: c.End + right + s);
        }).OrderBy(x => x.Start).ToList();
        var floor = 0;
        var shift = 0;
        var next = new List<CursorRange>();
        var primaryCaret = offset + inserted.Length;
        var applied = new List<(int Start, int End)>();
        foreach (var (s0, e0) in extras)
        {
            var s = Math.Clamp(s0, floor, doc.TextLength);
            var en = Math.Clamp(e0, s, doc.TextLength);
            applied.Add((s, en));
            next.Add(CursorRange.At(s + shift + inserted.Length));
            var d = inserted.Length - (en - s);
            if (s < offset) primaryCaret += d;
            shift += d;
            floor = en;
        }
        var after = new Snapshot(CursorRange.At(primaryCaret), next.ToArray());
        _multiBusy = true;
        doc.UndoStack.StartContinuedUndoGroup();
        try
        {
            for (var i = applied.Count - 1; i >= 0; i--)
                doc.Replace(applied[i].Start, applied[i].End - applied[i].Start, inserted);
            doc.UndoStack.PushOptional(new CursorHistory(this, before, after));
        }
        finally
        {
            doc.UndoStack.EndUndoGroup();
            _multiBusy = false;
        }
        SetCursors(after.Primary, after.Extras);
    }

    private sealed class CursorHistory(CodeSurface owner, Snapshot before, Snapshot after) : IUndoableOperation
    {
        public void Undo() => owner._restore = before;
        public void Redo() => owner._restore = after;
    }

    private void OnMultiCaretMoved(object? sender, EventArgs e)
    {
        if (_extras.Count == 0 || _multiBusy || _touchPrimary is not null || _editor.Document.IsInUpdate || _updateBefore is not null) return;
        if (!_editor.Document.UndoStack.AcceptChanges) return;
        ClearExtraCursors();
    }

    // ---------- System keyboard (IME) ----------

    /// <summary>
    /// The Android keyboard edits by selecting a range next to the caret and pressing Delete. That range is kept as
    /// the primary's pending edit, so the same deletion reaches every caret.
    /// </summary>
    private bool OnImeSelection(int a, int b)
    {
        if (_extras.Count == 0) return false;
        var current = Primary;
        if (a == current.Start && b == current.End) return true;
        var origin = _imeBase ?? current;
        if (a < b && a <= origin.Start && b >= origin.End)
        {
            SetPrimary(new CursorRange(a, b));
            _imeBase = origin;
            return true;
        }
        if (a == origin.Start && b == origin.End)
        {
            SetPrimary(origin);
            _imeBase = null;
            return true;
        }
        ClearExtraCursors();
        return false;
    }

    private bool OnImeContext(Avalonia.Input.TextInput.ContextMenuAction action)
    {
        if (_extras.Count == 0) return false;
        switch (action)
        {
            case Avalonia.Input.TextInput.ContextMenuAction.Copy: CopyEvery(cut: false); return true;
            case Avalonia.Input.TextInput.ContextMenuAction.Cut: CopyEvery(cut: true); return true;
            case Avalonia.Input.TextInput.ContextMenuAction.SelectAll: ClearExtraCursors(); return false;
            default: return false;
        }
    }

    private void CopyEvery(bool cut)
    {
        var text = Text;
        var parts = AllSelections().Where(s => !s.IsEmpty).Select(s => text[s.Start..s.End]).ToArray();
        if (parts.Length == 0) return;
        if (TopLevel.GetTopLevel(_editor)?.Clipboard is { } clipboard) _ = clipboard.SetTextAsync(string.Join("\n", parts));
        if (cut) EditEvery((_, c) => Insert(c, ""));
    }

    // ---------- Keys and pointer ----------

    private void OnMultiKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        var mods = e.KeyModifiers;
        if (e.Key == Key.D && mods == KeyModifiers.Control)
        {
            SelectNextOccurrence();
            e.Handled = true;
            return;
        }
        if (_extras.Count == 0) return;
        if (MultiCursorKeyFilter?.Invoke(e.Key) == true) { e.Handled = true; return; }
        if (e.Key == Key.C && mods == KeyModifiers.Control || e.Key == Key.Insert && mods == KeyModifiers.Control) { CopyEvery(false); e.Handled = true; return; }
        if (e.Key == Key.X && mods == KeyModifiers.Control) { CopyEvery(true); e.Handled = true; return; }
        if (e.Key == Key.A && mods == KeyModifiers.Control) { ClearExtraCursors(); return; }

        var extend = mods.HasFlag(KeyModifiers.Shift);
        var plain = mods & ~KeyModifiers.Shift;
        if (plain is KeyModifiers.None or KeyModifiers.Control && e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End)
        {
            var word = plain == KeyModifiers.Control;
            if (word && e.Key is Key.Up or Key.Down) return;
            MoveEvery(e.Key, extend, word);
            e.Handled = true;
            return;
        }
        if (_editor.IsReadOnly) return;
        if (e.Key is Key.Back or Key.Delete && mods is KeyModifiers.None or KeyModifiers.Control)
        {
            DeleteEvery(e.Key == Key.Delete, mods == KeyModifiers.Control);
            e.Handled = true;
            return;
        }
        if (e.Key == Key.Enter && mods is KeyModifiers.None or KeyModifiers.Shift) { NewLineEvery(); e.Handled = true; return; }
        if (e.Key == Key.Tab && mods == KeyModifiers.None) { TypeEvery(CodeKeys.Tab); e.Handled = true; }
    }

    /// <summary>Moves every caret with a code bar arrow.</summary>
    public void MoveCarets(string arrow) => MoveEvery(arrow switch
    {
        CodeKeys.Left => Key.Left,
        CodeKeys.Right => Key.Right,
        CodeKeys.Up => Key.Up,
        _ => Key.Down,
    }, extend: false, word: false);

    /// <summary>Moves every caret to the start or end of its line.</summary>
    public void MoveCaretsToLineEdge(bool start) => MoveEvery(start ? Key.Home : Key.End, extend: false, word: false);

    private void MoveEvery(Key key, bool extend, bool word)
    {
        var text = Text;
        CursorRange Move(CursorRange c)
        {
            if (!extend && !c.IsEmpty && !word && key is Key.Left or Key.Right)
                return CursorRange.At(key == Key.Left ? c.Start : c.End);
            var from = c.Head;
            var to = key switch
            {
                Key.Left => word ? WordBack(text, from) : Previous(text, from),
                Key.Right => word ? WordForward(text, from) : Next(text, from),
                Key.Up => CodeKeys.Move(text, from, CodeKeys.Up),
                Key.Down => CodeKeys.Move(text, from, CodeKeys.Down),
                Key.Home => word ? 0 : LineStart(text, from),
                _ => word ? text.Length : LineEnd(text, from),
            };
            return extend ? new CursorRange(c.Anchor, to) : CursorRange.At(to);
        }
        SetCursors(Move(Primary), _extras.Select(Move).ToArray());
        _editor.TextArea.Caret.BringCaretToView();
    }

    private void OnMultiPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        _altClick = false;
        if (_breakpoints.Contains(e)) return;
        var view = _editor.TextArea.TextView;
        var point = e.GetPosition(view);
        if (point.X < 0) return; // margins
        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt) && e.GetCurrentPoint(view).Properties.IsLeftButtonPressed)
        {
            var y = Math.Min(point.Y + view.ScrollOffset.Y, Math.Max(0, view.DocumentHeight - 0.01));
            if (view.GetPosition(new Point(point.X + view.ScrollOffset.X, y)) is { } pos)
            {
                AddCursorAt(_editor.Document.GetOffset(pos.Location));
                _altClick = true;
                e.Handled = true;
                _editor.TextArea.Focus();
            }
            return;
        }
        if (_extras.Count == 0) return;
        if (e.Pointer.Type == PointerType.Mouse) ClearExtraCursors();
        else _touchPrimary = Primary;
    }

    private void OnMultiPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_altClick) { _altClick = false; e.Handled = true; return; }
        if (_touchPrimary is not { } kept) return;
        _touchPrimary = null;
        if (TouchTap.Moved(e)) SetPrimary(kept); // a scroll keeps the carets
        else ClearExtraCursors();
    }

    // ---------- Text steps ----------

    private static bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static int LineStart(string text, int at) => at == 0 ? 0 : text.LastIndexOf('\n', at - 1) + 1;

    private static int LineEnd(string text, int at)
    {
        var n = text.IndexOf('\n', at);
        if (n < 0) return text.Length;
        return n > at && text[n - 1] == '\r' ? n - 1 : n;
    }

    private static int Previous(string text, int at)
    {
        if (at <= 0) return 0;
        if (at >= 2 && (text[at - 1] == '\n' && text[at - 2] == '\r' || char.IsLowSurrogate(text[at - 1]) && char.IsHighSurrogate(text[at - 2]))) return at - 2;
        return at - 1;
    }

    private static int Next(string text, int at)
    {
        if (at >= text.Length) return text.Length;
        if (at + 1 < text.Length && (text[at] == '\r' && text[at + 1] == '\n' || char.IsHighSurrogate(text[at]) && char.IsLowSurrogate(text[at + 1]))) return at + 2;
        return at + 1;
    }

    private static int WordBack(string text, int at)
    {
        var i = at;
        while (i > 0 && char.IsWhiteSpace(text[i - 1])) i--;
        if (i > 0 && IsWord(text[i - 1])) while (i > 0 && IsWord(text[i - 1])) i--;
        else if (i > 0) i--;
        return i;
    }

    private static int WordForward(string text, int at)
    {
        var i = at;
        while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
        if (i < text.Length && IsWord(text[i])) while (i < text.Length && IsWord(text[i])) i++;
        else if (i < text.Length) i++;
        return i;
    }
}

/// <summary>Draws the extra selections under the text and the extra carets over it.</summary>
internal sealed class MultiCursorRenderer(CodeSurface owner, KnownLayer layer) : IBackgroundRenderer
{
    public KnownLayer Layer => layer;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        var extras = owner.Extras;
        if (extras.Count == 0 || textView.Document is not { } doc || !textView.VisualLinesValid || textView.VisualLines.Count == 0) return;
        var first = textView.VisualLines[0].FirstDocumentLine.Offset;
        var last = textView.VisualLines[^1].LastDocumentLine.EndOffset;
        if (layer == KnownLayer.Selection)
        {
            var fill = LunetTokens.Brush(LunetTokens.Color.Selection);
            foreach (var c in extras)
            {
                if (c.IsEmpty || c.End < first || c.Start > last || c.End > doc.TextLength) continue;
                var segment = new TextSegment { StartOffset = c.Start, EndOffset = c.End };
                foreach (var rect in BackgroundGeometryBuilder.GetRectsForSegment(textView, segment))
                    drawingContext.FillRectangle(fill, rect, 3);
            }
            return;
        }
        var caret = LunetTokens.Brush(LunetTokens.Color.Primary);
        foreach (var c in extras)
        {
            if (c.Head < first || c.Head > last || c.Head > doc.TextLength) continue;
            var position = new TextViewPosition(doc.GetLocation(c.Head));
            var top = textView.GetVisualPosition(position, VisualYPosition.LineTop) - textView.ScrollOffset;
            var bottom = textView.GetVisualPosition(position, VisualYPosition.LineBottom) - textView.ScrollOffset;
            drawingContext.FillRectangle(caret, new Rect(top.X, top.Y, 2, bottom.Y - top.Y));
        }
    }
}
