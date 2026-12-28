using Avalonia.VisualTree;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Urbe.Core;

namespace Urbe.Client;

/// <summary>
/// The Visual mode of the 1.8.4 editor (#renderedPreview) natively: the note drawn as the rendered Markdown
/// (MarkdownReader) and edited one block at a time. Tapping a block puts its Markdown in a text box (so the soft keyboard
/// and IME are the platform's own); leaving it draws it again. The selection bubble, the "/" block menu and the
/// [[ suggestions are the ones of visual-tools.js / app.js, acting on the block (LegacyVisualEdit).
/// The browser original edits the formatted text in place (contenteditable): that caret-in-rendered-text editing is the
/// part not ported (PARITY: UC-18 inline WYSIWYG).
/// </summary>
public sealed class VisualSurface : StackPanel
{
    private string _text = "";
    private IReadOnlyList<MarkdownBlock> _blocks = [];
    private int _editStart = -1, _editEnd = -1;      // range of the block being edited, in _text
    private TextBox? _box;
    private bool _normalizingOrphanMark;
    // the edited block as it was when the box opened, seals included: the box shows it without them (UC-51)
    private string _editRaw = "";
    private string _editKind = "paragraph";
    private bool _prompting;
    private readonly WikiSuggestList _wiki = new();
    private readonly SlashMenu _slash = new();

    /// <summary>UC-61: the "/" menu's items in the person's order (null: all, as they are).</summary>
    public IReadOnlyList<string>? SlashOrder { get => _slash.Order; set => _slash.Order = value; }
    private readonly Border _bubble;
    // "Abrir": the link under the caret while writing (a tap on a link of the note places the caret, never leaves it)
    private readonly Button _openChip;
    private EditorLinks.Link? _caretLink;

    /// <summary>The "Abrir" chip for the link under the caret (tests).</summary>
    public Button OpenLinkChip => _openChip;
    private readonly Canvas _bubbleLayer = new() { Height = 0, VerticalAlignment = VerticalAlignment.Top };
    private readonly Border _backdrop = new() { IsHitTestVisible = false };
    private readonly Dictionary<int, Control> _holders = [];
    private string? _lastRebuiltText;

    // Reuse the unchanged Markdown visuals when switching the active edit box. They still carry
    // correct source offsets because reuse is allowed only for identical full-document text.
    // A changed document, theme, read-only state or suggestion invalidates the cache.

    public VisualSurface()
    {
        Spacing = 0;
        Ui.Deferred.Watch(this);
        _wiki.Chosen += CommitWiki;
        _slash.Chosen += ChooseSlash;
        _bubble = BuildBubble();
        _bubbleLayer.Children.Add(_bubble);
        _openChip = BuildOpenChip();
        _bubbleLayer.Children.Add(_openChip);
        Rebuild();
    }

    /// <summary>The body size of the notes (Personalização → Fonte das notas → Tamanho; --ui-editor-size).</summary>
    public double TextSize { get; private set; } = UrbeTheme.EditorSize;

    /// <summary>The line height factor (--ui-editor-line).</summary>
    public double LineFactor { get; private set; } = 1.7;

    /// <summary>Applies the text size and line height of Personalização (the note is drawn again when they change).</summary>
    public void ApplyText(double size, double lineFactor)
    {
        if (size == TextSize && lineFactor == LineFactor) return;
        TextSize = size;
        LineFactor = lineFactor;
        FinishEdit();
        InvalidateDrawings();
        Rebuild();
    }

    /// <summary>A block entered (true) or left (false) edit mode.</summary>
    public event Action<bool>? EditingChanged;

    /// <summary>The text box of the block being edited (tests, the host), or null.</summary>
    public TextBox? EditBox => _box;

    /// <summary>The drawn block that starts at <paramref name="start"/> in the text, or null (tests, the host).</summary>
    public Control? BlockView(int start) => Made(_holders.GetValueOrDefault(start));

    /// <summary>A block's holder with its controls made (a block far from the screen waits as an empty line).</summary>
    private static Control? Made(Control? holder)
    {
        if (holder is Ui.Deferred waiting) waiting.Make();
        return holder;
    }

    /// <summary>The blocks made at once when a note opens: about two phone screens; the rest as they come near.</summary>
    private const double EagerHeight = 2400;

    /// <summary>A block's height before it is made, from its text (lines wrapped at the column's width).</summary>
    private double EstimatedHeight(MarkdownBlock block)
    {
        double line = TextSize * LineFactor;
        if (block.Kind is "math") return line * 3;
        double width = Bounds.Width > 40 ? Bounds.Width : 380;
        int perLine = Math.Max(12, (int)(width / (TextSize * .52)));
        int lines = 0;
        foreach (var part in _text.AsSpan(block.Start, block.End - block.Start).ToString().Split('\n'))
            lines += Math.Max(1, (part.Length + perLine - 1) / perLine);
        if (block.Kind is "code") return lines * TextSize * 1.45 + 24;
        return lines * line + TextSize * .9;
    }

    /// <summary>The block that holds <paramref name="offset"/> of the text comes on screen, at the top.</summary>
    public void RevealOffset(int offset)
    {
        var block = _blocks.LastOrDefault(b => b.Start <= offset) ?? _blocks.FirstOrDefault();
        if (block is null || Made(_holders.GetValueOrDefault(block.Start)) is not { } holder) return;
        RevealedBlock = block.Start;
        if (holder.FindAncestorOfType<ScrollViewer>() is { } scroll && holder.TranslatePoint(new Point(0, 0), scroll) is { } at)
            scroll.Offset = new Vector(scroll.Offset.X, Math.Max(0, scroll.Offset.Y + at.Y - 12));
        else holder.BringIntoView();
    }

    /// <summary>The block <see cref="RevealOffset"/> last brought on screen (tests).</summary>
    public int? RevealedBlock { get; private set; }

    /// <summary>The blocks of the note as drawn (their start in the text, in order).</summary>
    public IReadOnlyList<int> BlockStarts => _blocks.Select(b => b.Start).ToList();

    /// <summary>The selection bubble (tests, screenshots).</summary>
    public Control Bubble => _bubble;

    private ScrollViewer? Scroll => this.FindAncestorOfType<ScrollViewer>();
    /// <summary>Owned by the host: reader touch/wheel navigation takes precedence over automatic caret movement.</summary>
    public Func<bool>? UserNavigating { get; set; }

    /// <summary>The whole note, Markdown (LF), after every edit.</summary>
    public string Text => _text;
    public bool IsEditing => _box is not null;

    /// <summary>The text being reported comes from typing in the box, its seals composed by <see cref="AiAuthorship"/>
    /// (no seal can be typed or edited there): the host must never undo it nor close the box over it.</summary>
    public bool Composing { get; private set; }

    private bool _readOnly;

    /// <summary>Only reading (24/10/2026): no block turns into an edit box, nothing is toggled or written; links, comments to read and cards still work.</summary>
    public bool ReadOnly
    {
        get => _readOnly;
        set
        {
            if (_readOnly == value) return;
            _readOnly = value;
            if (value) FinishEdit();
            InvalidateDrawings();
            Rebuild();
        }
    }

    /// <summary>
    /// ADR-0056: a declaration this note reads changed; draws the reading again with the new values (the text of the note is the
    /// same, so the drawings would be reused). Only while reading and not in Fonte: nothing is touched while a block is written.
    /// </summary>
    public bool RefreshSemanticReading()
    {
        if (!_readOnly || Raw) return false;
        InvalidateDrawings();
        Rebuild();
        return true;
    }

    private bool _hideFrontmatter;

    /// <summary>The frontmatter block is not drawn (the properties form shows it); the text keeps it.</summary>
    public bool HideFrontmatter
    {
        get => _hideFrontmatter;
        set { if (_hideFrontmatter == value) return; _hideFrontmatter = value; InvalidateDrawings(); Rebuild(); }
    }
    public event Action<string>? TextEdited;
    public event Action<string>? WikiLinkTapped;
    public event Action<string>? WebLinkTapped;

    /// <summary>A card for a <c>![[destino]]</c> line (a note, an image, a file shown in place), or null for the plain link.</summary>
    public Func<string, Control?>? EmbedFor { get; set; }

    /// <summary>CST-025: the times of the note's blocks (from its history), asked in document order; null shows none.</summary>
    public Func<BlockTimes.Index?>? BlockTimes { get; set; }

    private bool _showBlockTimes;

    /// <summary>Personalização → Editor → "Horário de cada bloco": a small time beside each block.</summary>
    public bool ShowBlockTimes
    {
        get => _showBlockTimes;
        set { if (_showBlockTimes == value) return; _showBlockTimes = value; InvalidateDrawings(); if (_box is null) Rebuild(); }
    }

    /// <summary>The bubble's "Fixar em painel": the selected text of the block (DEC-0045, UC-39).</summary>
    public event Action<string>? PinRequested;

    /// <summary>The text selected in the block being edited, or null.</summary>
    public string? SelectedText
    {
        get
        {
            if (_box is null) return null;
            var (text, a, b) = Selection();
            return b > a ? text[a..b] : null;
        }
    }

    /// <summary>The toolbar buttons that are on for the block being edited (empty when none is), read from its text (DEC-0045).</summary>
    public event Action<IReadOnlySet<string>>? ActiveToolsChanged;
    /// <summary>The note names matching what follows "[[" (knowledge.search, current note excluded).</summary>
    public Func<string, IReadOnlyList<string>>? WikiCandidates { get; set; }
    /// <summary>The "Link externo" URL prompt (UD.prompt).</summary>
    public Func<Task<string?>>? AskUrl { get; set; }

    public void SetText(string markdown)
    {
        var next = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        // the same text again is the host asking to draw it again (tag colours, a mode switch); a new text redraws only
        // the blocks that changed
        if (next == _text) InvalidateDrawings(); else _lastRebuiltText = null;
        _text = next;
        // the block being edited goes: its buttons must not stay lit (UC-55)
        var was = _box is not null;
        if (was) ActiveToolsChanged?.Invoke(new HashSet<string>());
        _box = null;
        _editStart = _editEnd = -1;
        Rebuild();
        if (was) EditingChanged?.Invoke(false);
    }

    /// <summary>Leaves the block being edited (its text is already in <see cref="Text"/>) and draws it again.</summary>
    public void Undo() => _box?.Undo();
    public void Redo() => _box?.Redo();

    /// <summary>Ctrl+Z / Ctrl+Y (Ctrl+Shift+Z) in the box: the note's undo, across blocks (the host's history).</summary>
    public event Action<bool>? UndoRequested;

    /// <summary>
    /// The note's text after an undo or redo: drawn again and, when a block was being written, the block of
    /// <paramref name="caret"/> is written with the caret there (the keyboard stays).
    /// </summary>
    public void Restore(string text, int caret)
    {
        var writing = _box is not null;
        var focused = _box?.IsFocused == true;
        if (!writing || _readOnly) { SetText(text); return; }
        // the box is handed over to the block of the change (the keyboard stays)
        if (focused) _retiring = _box;
        _box = null;
        _editStart = _editEnd = -1;
        _text = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n');
        _blocks = ComputeBlocks(_text);
        _lastRebuiltText = null;
        caret = Math.Clamp(caret, 0, _text.Length);
        var block = _blocks.LastOrDefault(b => b.Start <= caret && (!_hideFrontmatter || b.Kind != "frontmatter")) ?? _blocks.FirstOrDefault(b => !_hideFrontmatter || b.Kind != "frontmatter");
        if (block is null) { Rebuild(); Retire(); EditingChanged?.Invoke(false); return; }
        _tapCaret = AiAuthorship.Strip(_text[block.Start..Math.Clamp(caret, block.Start, block.End)]).Length;
        StartBox(AiAuthorship.Strip(_text[block.Start..block.End]), block.Start, block.End, block.Kind);
        if (focused) _box?.Focus();
    }

    public void FinishEdit() => FinishEditCore(handOver: false);

    /// <summary>
    /// Finishes the block being written because another one is opened right after (a tap on another block, an arrow,
    /// Backspace/Delete at an edge, a new block): the old box stays in the tree, focused, until the new one takes the
    /// focus straight from it. Taking it out first sent the focus to nothing, and Android hid the keyboard and showed it
    /// again (the keyboard closing and opening by itself at every block change, and sometimes not coming back).
    /// </summary>
    private void HandOver()
    {
        if (_box is { } old && old.IsFocused) _retiring = old;
        FinishEditCore(handOver: true);
        // nothing took the focus after all (no block opened): the old box goes now
        Dispatcher.UIThread.Post(() => { if (_box is null) Retire(); }, DispatcherPriority.Background);
    }

    // the box of the block just left, kept in the tree (and focused) until the next box takes the focus from it
    private TextBox? _retiring;

    /// <summary>The old box leaves the tree: the new one takes the focus first, so the keyboard stays.</summary>
    private void Retire()
    {
        if (_retiring is not { } old) return;
        _retiring = null;
        if (_box is { } box && old.IsFocused && box.IsAttachedToVisualTree()) box.Focus();
        if (old.Parent is Panel cell) cell.Children.Remove(old);
    }

    private void FinishEditCore(bool handOver)
    {
        if (_box is null) return;
        // the block keeps its place on the screen when it is drawn again (UC-57)
        var scroll = Scroll;
        double? before = scroll is null || _box.Parent is not Visual boxCell ? null : EditorScrolling.TopIn(boxCell, scroll);
        int at = _editStart;
        bool kept = _editEnd > _editStart;
        _box = null;
        ActiveToolsChanged?.Invoke(new HashSet<string>());
        _wiki.Hide();
        _slash.Hide();
        _bubble.IsVisible = false;
        _openChip.IsVisible = false;
        if (_editStart >= 0)
        {
            // an emptied block leaves no trace (the original drops empty paragraphs when serialising)
            if (!kept) Collapse(_editStart);
        }
        _editStart = _editEnd = -1;
        if (handOver)
        {
            // the next box is opened at once: the blocks are read again, the drawing waits for it (one build, no flash)
            _blocks = ComputeBlocks(_text);
            TextEdited?.Invoke(_text);
            return;
        }
        Rebuild();
        Retire();
        if (kept && Made(_holders.GetValueOrDefault(at)) is { } drawn)
        {
            if (scroll is not null && before is { } y) KeepAt(drawn, y, scroll);
            Settle(drawn);
        }
        TextEdited?.Invoke(_text);
        EditingChanged?.Invoke(false);
    }

    /// <summary>Scrolls so that <paramref name="c"/>'s top is again at <paramref name="y"/> on the screen.</summary>
    private static void KeepAt(Control c, double y, ScrollViewer scroll)
    {
        scroll.UpdateLayout();
        if (EditorScrolling.TopIn(c, scroll) is not { } now) return;
        var delta = now - y;
        if (Math.Abs(delta) < .5) return;
        EditorScrolling.SetOffsetY(scroll, scroll.Offset.Y + delta);
        scroll.UpdateLayout();
    }

    /// <summary>A block drawn again after editing settles in with a short fade (≤ 150 ms, UX.md P6).</summary>
    private static void Settle(Control c)
    {
        if (UrbeTokens.Motion.Reduced) return;
        c.Transitions = null;
        c.Opacity = .55;
        c.Transitions = [new DoubleTransition { Property = OpacityProperty, Duration = UrbeTokens.Motion.Fast, Easing = UrbeTokens.Motion.EaseOut }];
        c.Opacity = 1;
    }

    private void Collapse(int at)
    {
        var start = at;
        while (start > 0 && _text[start - 1] == '\n') start--;
        var end = at;
        while (end < _text.Length && _text[end] == '\n') end++;
        // keep one blank line between the neighbours
        // (the note keeps the line break it ends with)
        var keep = start > 0 && end < _text.Length ? "\n\n" : start > 0 && end == _text.Length && end > at ? "\n" : "";
        _text = _text[..start] + keep + _text[end..];
    }

    // ------------------------------------------------------------------ drawing

    /// <summary>A drawn block's place in the text, kept current when the drawing is reused after an edit elsewhere.</summary>
    private sealed class BlockRef(MarkdownBlock block) { public MarkdownBlock Block = block; }

    // the drawings of the last build, in order, with their source: a block whose source did not change keeps its
    // drawing (and its place in memory) when another block is edited, so leaving a block redraws that block only
    private List<(string Source, string Kind, Control Drawn, BlockRef Ref)> _drawn = [];
    private readonly System.Runtime.CompilerServices.ConditionalWeakTable<Control, BlockRef> _refs = new();
    private bool _drawingsValid;

    /// <summary>How many blocks were drawn anew by the last build (tests: leaving a block redraws only what changed).</summary>
    public int LastBuildDrawn { get; private set; }

    /// <summary>The drawings are out of date (theme, size, read-only, tags): the next build draws every block again.</summary>
    private void InvalidateDrawings() { _drawingsValid = false; _lastRebuiltText = null; }

    // a block that reads the rest of the note (a progress summary counts its tasks) is drawn again whenever the note changes
    private static bool ReadsTheNote(string source) =>
        source.Contains("```progress", StringComparison.Ordinal) || source.Contains("```progresso", StringComparison.Ordinal) ||
        source.Contains("~~~progress", StringComparison.Ordinal);

    private static IReadOnlyList<MarkdownBlock> ComputeBlocks(string text) =>
        AiAuthorship.WithSealLines(WithContainers(MarkdownEngine.SplitBlocks(text), NoteContainers.Parse(text)), text);

    private void Rebuild()
    {
        var unchanged = _lastRebuiltText == _text;
        // the drawings of the previous build, by their source, in order (copies of a block are taken in order)
        var reusable = new Dictionary<(string, string), Queue<(Control Drawn, BlockRef Ref)>>();
        if (_drawingsValid)
            foreach (var d in _drawn)
            {
                if (!unchanged && ReadsTheNote(d.Source)) continue;
                if (!reusable.TryGetValue((d.Source, d.Kind), out var q)) reusable[(d.Source, d.Kind)] = q = new();
                q.Enqueue((d.Drawn, d.Ref));
            }
        var list = new List<Control>();
        _holders.Clear();
        var drawn = new List<(string Source, string Kind, Control Drawn, BlockRef Ref)>();
        LastBuildDrawn = 0;
        if (!unchanged) _blocks = ComputeBlocks(_text);
        if (_blocks.Count == 0 && _box is null)
        {
            var empty = _empty ??= new Border
            {
                Background = Brushes.Transparent, MinHeight = 44,
                Child = new TextBlock { Text = "Comece a escrever…", Foreground = UrbeTheme.Brush(UrbeTheme.Text3), FontSize = TextSize, FontFamily = UrbeTheme.EditorFont }
            };
            if (_emptyWired is false) { _emptyWired = true; empty.Tapped += (_, e) => { e.Handled = true; if (TouchIntent.IsIntended(empty)) AppendBlock(fromTouch: true); }; }
            list.Add(empty);
        }
        var editorAdded = false;
        var suggested = _suggestion is null;
        // the index walks every block in order (copies of a text are told apart by their order)
        var times = _showBlockTimes && !unchanged ? BlockTimes?.Invoke() : null;
        // a long note opens with its first screens drawn; the blocks further down are made as they come near
        // (Ui.Deferred), and the one being written always at once
        double eager = 0;
        foreach (var block in _blocks)
        {
            var source = _text[block.Start..block.End];
            var time = times?.Next(source);
            if (_hideFrontmatter && block.Kind == "frontmatter") continue;
            if (_box is not null && !editorAdded && block.Start >= _editStart)
            {
                editorAdded = true;
                list.Add(EditorFor());
                if (block.Start == _editStart) continue;   // the block being edited
            }
            // a box can hold several blocks (two joined by Backspace): none of them is drawn under it
            if (_box is not null && block.Start > _editStart && block.Start < _editEnd) continue;
            // UC-80: the agent's suggestion takes the place of the lines it changes (or comes before the next block)
            if (_suggestion is { } sg && (block.End > sg.Change.Start && block.Start < sg.Change.End || block.Start >= sg.Change.End))
            {
                if (!suggested) { suggested = true; list.Add(SuggestionCard(sg)); }
                if (block.Start < sg.Change.End) continue;
            }
            Control made;
            BlockRef r;
            if (reusable.TryGetValue((source, block.Kind), out var q) && q.Count > 0)
            {
                (made, r) = q.Dequeue();
                r.Block = block;
            }
            else
            {
                r = new BlockRef(block);
                LastBuildDrawn++;
                if (eager > EagerHeight)
                {
                    var br = r;
                    made = new Ui.Deferred(() => WithTime(Rendered(br), time, br.Block.Kind), EstimatedHeight(block));
                }
                else made = WithTime(Rendered(r), time, block.Kind);
            }
            eager += EstimatedHeight(block);
            _holders[block.Start] = made;
            drawn.Add((source, block.Kind, made, r));
            list.Add(made);
        }
        if (!suggested) list.Add(SuggestionCard(_suggestion!));
        if ((_box is not null || _retiring is not null) && !editorAdded) list.Add(EditorFor());
        list.Add(_tail ??= Tail());
        Reconcile(list);
        _drawn = drawn;
        _drawingsValid = true;
        _lastRebuiltText = _text;
    }

    /// <summary>
    /// Typing in the box moves every block below it in the text: their places (and those the drawn blocks act on) follow
    /// at each keystroke. Without this a tap on a block below, after typing, opened the block above it, or the one being
    /// written again, and a task ticked below changed a line of another block.
    /// </summary>
    private void ShiftBlocksAfter(int editStart, int delta)
    {
        var moved = new List<MarkdownBlock>(_blocks.Count);
        foreach (var b in _blocks)
            moved.Add(b.Start > editStart ? b with { Start = b.Start + delta, End = b.End + delta } : b.Start == editStart ? b with { End = Math.Max(b.Start, b.End + delta) } : b);
        _blocks = moved;
        foreach (var d in _drawn)
            if (d.Ref.Block.Start > editStart) d.Ref.Block = d.Ref.Block with { Start = d.Ref.Block.Start + delta, End = d.Ref.Block.End + delta };
        if (_holders.Count > 0)
        {
            var keys = _holders.Where(h => h.Key > editStart).OrderBy(h => delta > 0 ? -h.Key : h.Key).ToList();
            foreach (var (k, _) in keys) _holders.Remove(k);
            foreach (var (k, v) in keys) _holders[k + delta] = v;
        }
    }

    /// <summary>What is being written now: the block's text and the caret in it (null when no block is written).</summary>
    public sealed record WritingSnapshot(string Block, int Selection, int Caret, bool Focused)
    {
        internal int Start { get; init; } = -1;
        internal int EndSelection { get; init; } = Caret;
    }

    public WritingSnapshot? Snapshot() =>
        _box is { } box && _editStart >= 0 ? new WritingSnapshot(_text[_editStart.._editEnd], box.SelectionStart, box.CaretIndex, box.IsFocused)
            { Start = _editStart, EndSelection = box.SelectionEnd } : null;

    /// <summary>After the note was shown again: the same block (found by its text) is written again, caret where it was.</summary>
    public bool Resume(WritingSnapshot snapshot)
    {
        if (_readOnly) return false;
        bool Matches(MarkdownBlock b) => b.End <= _text.Length && string.Equals(_text[b.Start..b.End], snapshot.Block, StringComparison.Ordinal);
        var block = _blocks.FirstOrDefault(b => b.Start == snapshot.Start && Matches(b)) ?? _blocks.FirstOrDefault(Matches);
        if (block is null) return false;
        _tapCaret = snapshot.Caret;
        StartBox(AiAuthorship.Strip(snapshot.Block), block.Start, block.End, block.Kind);
        if (_box is { } box)
        {
            var len = box.Text?.Length ?? 0;
            if (snapshot.Focused) box.Focus();
            box.CaretIndex = Math.Clamp(snapshot.Caret, 0, len);
            box.SelectionStart = Math.Clamp(snapshot.Selection, 0, len);
            box.SelectionEnd = Math.Clamp(snapshot.EndSelection, 0, len);
        }
        return _box is not null;
    }

    internal void ResumeSource(int start, int end, int caret)
    {
        var b = _blocks.LastOrDefault(x => x.Start <= Math.Min(start, end) && x.End >= Math.Max(start, end));
        if (b is null || b.Kind == "frontmatter" || b.End > _text.Length) return;
        var block = _text[b.Start..b.End];
        if (AiAuthorship.Strip(block) != block) return;
        Resume(new WritingSnapshot(block, start - b.Start, caret - b.Start, true)
            { Start = b.Start, EndSelection = end - b.Start });
    }

    private Border? _tail, _empty;
    private bool _emptyWired;

    private Border Tail()
    {
        var tail = new Border { Background = Brushes.Transparent, MinHeight = 160 };
        tail.Tapped += (_, e) => { e.Handled = true; if (TouchIntent.IsIntended(tail)) AppendBlock(fromTouch: true); };
        return tail;
    }

    /// <summary>
    /// The panel's children become <paramref name="next"/> by removing and inserting only what changed: a drawing that
    /// stays never leaves the visual tree, so its text is not laid out again (taking every child out and putting it back
    /// measured the whole note at each block switch). Kept drawings are in the same order in both lists (blocks keep
    /// the order of the text), so inserting in place is enough.
    /// </summary>
    private void Reconcile(List<Control> next) => Reconcile(Children, this, next);

    // a control that is already a child is moved in place (Move never takes it out of the tree, Remove+Insert did)
    private static void Reconcile(Avalonia.Controls.Controls children, Panel owner, IList<Control> next)
    {
        var keep = new HashSet<Control>(next);
        for (int i = children.Count - 1; i >= 0; i--)
            if (!keep.Contains(children[i])) children.RemoveAt(i);
        for (int i = 0; i < next.Count; i++)
        {
            if (i < children.Count && ReferenceEquals(children[i], next[i])) continue;
            if (ReferenceEquals(next[i].Parent, owner)) { children.Move(children.IndexOf(next[i]), i); continue; }
            if (next[i].Parent is Panel other) other.Children.Remove(next[i]);
            children.Insert(i, next[i]);
        }
        while (children.Count > next.Count) children.RemoveAt(children.Count - 1);
    }

    /// <summary>UC-80: an agent's suggestion in the note — the lines it changes, what takes their place, and the answers.</summary>
    public sealed record Suggestion(LineChange Change, string Who, Action Accept, Action Refuse);

    private Suggestion? _suggestion;

    /// <summary>The suggestion shown now, or null.</summary>
    public Suggestion? ShownSuggestion => _suggestion;

    /// <summary>Shows an agent's suggestion in place of the lines it changes (null takes it away).</summary>
    public void ShowSuggestion(Suggestion? suggestion)
    {
        if (_box is not null) FinishEdit();
        _suggestion = suggestion;
        _lastRebuiltText = null;
        Rebuild();
    }

    private Control SuggestionCard(Suggestion sg)
    {
        var reader = new MarkdownReader { Size = TextSize, LineFactor = LineFactor };
        var replacement = sg.Change.Replacement.TrimEnd('\n');
        var body = replacement.Length > 0 ? reader.Build(NoteMarks.Parse(replacement))
            : new TextBlock { Text = "Apagar estas linhas.", FontSize = TextSize * .9, Foreground = UrbeTheme.Brush(UrbeTheme.Text2) };
        Button Answer(string text, bool primary, Action run)
        {
            var b = new Button
            {
                Content = text, Padding = new Thickness(14, 6), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(0), FontSize = TextSize * .85,
                Background = primary ? UrbeTheme.Brush(UrbeTheme.Accent) : UrbeTheme.Brush(UrbeTheme.Text, .08),
                Foreground = primary ? UrbeTheme.Brush(UrbeTheme.Bg) : UrbeTheme.Brush(UrbeTheme.Text)
            };
            Avalonia.Automation.AutomationProperties.SetName(b, text);
            b.Click += (_, e) => { e.Handled = true; run(); };
            return b;
        }
        return new Border
        {
            Margin = new Thickness(0, .5 * TextSize), Padding = new Thickness(.75 * TextSize, .5 * TextSize), CornerRadius = new CornerRadius(10),
            Background = UrbeTheme.Brush(UrbeTheme.Accent, .1), BorderBrush = UrbeTheme.Brush(UrbeTheme.Accent, .6), BorderThickness = new Thickness(1),
            Child = new StackPanel
            {
                Spacing = 6,
                Children =
                {
                    new TextBlock { Text = "Sugestão de " + sg.Who, FontSize = TextSize * .75, FontWeight = FontWeight.SemiBold, Foreground = UrbeTheme.Brush(UrbeTheme.Accent) },
                    body,
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { Answer("Aceitar", true, sg.Accept), Answer("Recusar", false, sg.Refuse) } }
                }
            }
        };
    }

    /// <summary>A `:::tipo` … `:::` container (UC-44) is one block: the blocks it covers become a single "container"
    /// block, edited as its whole source.</summary>
    internal static IReadOnlyList<MarkdownBlock> WithContainers(IReadOnlyList<MarkdownBlock> blocks, IReadOnlyList<NoteContainer> boxes)
    {
        if (boxes.Count == 0) return blocks;
        var result = new List<MarkdownBlock>();
        int b = 0;
        foreach (var box in boxes)
        {
            while (b < blocks.Count && blocks[b].End <= box.Start) result.Add(blocks[b++]);
            int start = box.Start, end = box.End;
            // a block that reaches into the container goes with it (and so does the previous merged one it touches)
            while (b < blocks.Count && blocks[b].Start < end) { start = Math.Min(start, blocks[b].Start); end = Math.Max(end, blocks[b].End); b++; }
            while (result.Count > 0 && result[^1].End > start) { start = Math.Min(start, result[^1].Start); end = Math.Max(end, result[^1].End); result.RemoveAt(result.Count - 1); }
            result.Add(new MarkdownBlock(start, end, "container"));
        }
        while (b < blocks.Count) result.Add(blocks[b++]);
        return result;
    }

    /// <summary>CST-025: the block with the time of its last edit at its right, small and quiet.</summary>
    private Control WithTime(Control drawn, Urbe.Core.BlockTimes.Stamp? stamp, string kind)
    {
        if (!_showBlockTimes || stamp is not { } at || kind == "frontmatter") return drawn;
        // a day alone (the note's creation date) is a calendar date, not a moment: no time zone shift
        var when = at.DayOnly ? DateTimeOffset.FromUnixTimeMilliseconds(at.Ms).UtcDateTime : DateTimeOffset.FromUnixTimeMilliseconds(at.Ms).LocalDateTime;
        // the time takes no width from the text (observation of 15/11/2026: on the phone a column of times squeezed every
        // block into two thirds of the screen): it sits small at the block's top right, in the space above its first line
        double size = Math.Max(10, TextSize * .6);
        var label = new TextBlock
        {
            Text = Urbe.Core.BlockTimes.Label(when, DateTime.Now, at.DayOnly), FontSize = size, FontFamily = UrbeTheme.UiFont,
            Foreground = UrbeTheme.Brush(UrbeTheme.Text3), Opacity = .7, VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Right, IsHitTestVisible = false,
            RenderTransform = new TranslateTransform(0, -size * .9)
        };
        label.Classes.Add("urbe-block-time");
        ToolTip.SetTip(drawn, at.DayOnly ? "Desde a criação da nota, " + when.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)
            : "Editado " + when.ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture));
        var grid = new Grid { ClipToBounds = false };
        grid.Children.Add(drawn);
        grid.Children.Add(label);
        return grid;
    }

    private Control Rendered(BlockRef r)
    {
        var block = r.Block;
        var source = _text[block.Start..block.End];
        var container = block.Kind == "container";
        var reader = new MarkdownReader
        {
            Size = TextSize, LineFactor = LineFactor,
            // reading only: the text can be selected and copied (a finger held on a word, the handles, Copiar)
            Selectable = _readOnly,
            ProgressContextMarkdown = _text,
            ProgressNoteResolver = ProgressNoteResolver,
            DataReader = DataReader,
            DataCode = DataCode,
            FormStore = FormStore,
            FormSaved = FormSaved,
            ProgressEditRequested = _readOnly || AskProgress is null ? null : body => _ = EditProgressAsync(r.Block, body),
            ProgressStepRequested = _readOnly ? null : delta => StepProgress(r.Block, delta),
            ProgressPendingRequested = ProgressPending,
            WikiLinkTapped = name => WikiLinkTapped?.Invoke(name),
            WebLinkTapped = url => WebLinkTapped?.Invoke(url),
            // while a block is being written, a link of the note is a place for the caret like any other text
            LinksFollow = () => _box is null,
            EmbedFor = EmbedFor,
            // a task inside a container: the tap edits the block (its list lines are not the block's lines)
            TaskToggled = container ? null : (line, on) => ToggleTask(r.Block, line, on),
            PlotParameterChanged = container ? null : (name, value) => SetPlotParameter(r.Block, name, value),
            MathTapped = index => _ = EditFormulaAsync(r.Block.Start, index),
            CommentsTapped = index => _ = CommentsAsync(r.Block.Start, index),
            AgentAsked = AgentAsked is null ? null : index => AskAgent(r.Block.Start, index)
        };
        // seals drawn where they belong (one per block, after its text), whatever an older version left in the file (UC-51)
        var shown = AiAuthorship.Canonical(source);
        if (_readOnly && !Raw && SemanticReading is { } reading) shown = reading(shown);
        // Fonte by blocks: each block drawn as its own Markdown, plain, so a long note costs one block per key
        Control drawn;
        if (Raw)
        {
            TextBlock Line(string text)
            {
                var t = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, FontFamily = UrbeTheme.MonoFont,
                    FontSize = TextSize * .9, LineHeight = TextSize * .9 * LineFactor, Foreground = UrbeTheme.Brush(UrbeTheme.Text) };
                t.Classes.Add(MarkdownReader.TextClass);
                return t;
            }
            var raw = AiAuthorship.Strip(source).TrimEnd('\n');
            if (!RawLineNumbers) drawn = new Border { Margin = new Thickness(0, 2), Child = Line(raw) };
            else
            {
                // CST-147 in Fonte by blocks: each source line with its number (the lines joined are the block's text)
                var rows = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Margin = new Thickness(0, 2) };
                int first = LineOf(block.Start), row = 0;
                foreach (var text in raw.Split('\n'))
                {
                    rows.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                    var number = new TextBlock { Text = (first + row).ToString(System.Globalization.CultureInfo.InvariantCulture), FontFamily = UrbeTheme.MonoFont,
                        FontSize = TextSize * .75, LineHeight = TextSize * .9 * LineFactor, Foreground = UrbeTheme.Brush(UrbeTheme.Text3),
                        TextAlignment = TextAlignment.Right, MinWidth = TextSize * 2.2, Margin = new Thickness(0, 0, 10, 0), IsHitTestVisible = false };
                    var line = Line(text);
                    Grid.SetRow(number, row); Grid.SetRow(line, row); Grid.SetColumn(line, 1);
                    rows.Children.Add(number); rows.Children.Add(line);
                    row++;
                }
                drawn = rows;
            }
        }
        else drawn = container ? reader.BuildMarkdown(shown) : reader.Build(NoteMarks.Parse(shown));
        var holder = new Border { Background = Brushes.Transparent, Child = drawn };
        // a tap (press and release without moving), never the press: a finger that starts a scroll on a block
        // must scroll, not turn the block into an edit box under it (the 1.8.4's preview scrolls the same way)
        if (block.Kind != "frontmatter")
        {
            holder.Tapped += (_, e) =>
            {
                // a hold already opened this block (the release of the same touch), or a link/checkbox took the tap
                if (e.Handled || !holder.IsAttachedToVisualTree()) return;
                e.Handled = true;
                // a touch that scrolled the note, or only stopped it, does not open the block (22/10/2026)
                if (!TouchIntent.IsIntended(holder)) return;
                // Shift+click while writing: the selection goes from where it was to the letter clicked
                if (e.KeyModifiers.HasFlag(KeyModifiers.Shift) && _box is not null && ExtendTo(r.Block, holder, e.Source as Visual, e.GetPosition(holder))) return;
                TapBlock(r.Block.Start, holder, e.Source as Visual, e.GetPosition(holder), select: false);
            };
            // a long press selects the word under the finger, with the bubble and a haptic tick (UX.md P7, P8)
            holder.AddHandler(InputElement.HoldingEvent, (object? _, HoldingRoutedEventArgs e) =>
            {
                if (e.HoldingState != HoldingState.Started || !holder.IsAttachedToVisualTree()) return;
                // the hold timer does not see a scroll (the block moves with the finger): a finger that scrolled the
                // note, even slowly, never selects nor opens the keyboard (22/10/2026)
                if (!TouchIntent.IsIntended(holder)) return;
                e.Handled = true;
                TapBlock(r.Block.Start, holder, holder.InputHitTest(e.Position) as Visual, e.Position, select: true);
            });
        }
        _refs.Add(holder, r);
        return holder;
    }

    /// <summary>The blocks drawn as their plain Markdown (Fonte by blocks), not formatted.</summary>
    public bool Raw { get; set; }
    /// <summary>In <see cref="Raw"/>, each source line with its number on the left.</summary>
    public bool RawLineNumbers { get; set; }

    private string? _linesOf;
    private int[] _lineStarts = [];
    // the 1-based line of an offset of the note (line starts cached per text)
    private int LineOf(int offset)
    {
        if (!ReferenceEquals(_linesOf, _text))
        {
            var starts = new List<int> { 0 };
            for (int i = 0; i < _text.Length; i++) if (_text[i] == '\n') starts.Add(i + 1);
            _lineStarts = [.. starts];
            _linesOf = _text;
        }
        int at = Array.BinarySearch(_lineStarts, offset);
        return (at >= 0 ? at : ~at - 1) + 1;
    }

    public Func<string, string?>? ProgressNoteResolver { get; set; }

    /// <summary>Reading only (ADR-0056): a block's text as it reads, the references of the notes shown as their values (null: as written).</summary>
    public Func<string, string>? SemanticReading { get; set; }
    public Func<string, Task<string?>>? DataReader { get; set; }
    /// <summary>P21: variables replaced by their values inside a ```dados block (reading only).</summary>
    public Func<string, string>? DataCode { get; set; }
    public Func<Urbe.Core.Data.Typed.ITypedDataStore?>? FormStore { get; set; }
    public Action? FormSaved { get; set; }
    public Func<string, Task<string?>>? AskProgress { get; set; }

    /// <summary>CST-228: the pending tasks a checklist summary counted (their lines in the note).</summary>
    public Action<NoteProgressResult>? ProgressPending { get; set; }

    private void StepProgress(MarkdownBlock block, decimal delta)
    {
        if (_readOnly || NoteProgress.Step(_text, block.Start, block.End, delta) is not { } changed) return;
        _text = changed;
        TextEdited?.Invoke(_text);
        Rebuild();
    }

    private async Task EditProgressAsync(MarkdownBlock block, string body)
    {
        if (_readOnly || AskProgress is null) return;
        var baseline = _text;
        var replacement = await AskProgress(body);
        // A dialog never gets to write into a different note/revision opened while it was pending.
        if (replacement is null || _readOnly || _text != baseline) return;
        _text = baseline[..block.Start] + replacement + baseline[block.End..];
        TextEdited?.Invoke(_text);
        Rebuild();
    }

    /// <summary>CST-069: a graph's slider was let go — only that parameter's number changes in the block.</summary>
    private void SetPlotParameter(MarkdownBlock block, string name, double value)
    {
        if (_readOnly) return;
        var source = _text[block.Start..block.End];
        var changed = FunctionPlot.WithValue(source, name, value);
        if (changed == source) return;
        _text = _text[..block.Start] + changed + _text[block.End..];
        TextEdited?.Invoke(_text);
        Rebuild();
    }

    private void ToggleTask(MarkdownBlock block, int line, bool on)
    {
        if (_readOnly) { Rebuild(); return; }
        var lines = _text[block.Start..block.End].Split('\n');
        if (line < 0 || line >= lines.Length) return;
        var l = lines[line];
        var open = l.IndexOf('[');
        if (open < 0 || open + 2 >= l.Length) return;
        lines[line] = l[..(open + 1)] + (on ? "x" : " ") + l[(open + 2)..];
        _text = _text[..block.Start] + string.Join('\n', lines) + _text[block.End..];
        TextEdited?.Invoke(_text);
        Rebuild();
    }

    private void AppendBlock(bool fromTouch = false)
    {
        if (_readOnly) return;
        if (fromTouch) _tapAt = new Point(0, 0); // the empty note was tapped directly
        if (_suggestion is not null) return;
        HandOver();
        var sep = _text.Length == 0 || _text.EndsWith("\n\n", StringComparison.Ordinal) ? "" : _text.EndsWith('\n') ? "\n" : "\n\n";
        _text += sep;
        var at = _text.Length;
        _text += "\n"; // a pending empty block; removed again if nothing is typed
        _editStart = _editEnd = at;
        StartBox("", at, at);
    }

    /// <summary>
    /// A tap (or a long press: <paramref name="select"/>) on a drawn block: it becomes editable with the caret at the
    /// character under the finger (mapped from the drawn text back to the Markdown), the block staying where it was on
    /// the screen; a long press selects the word there.
    /// </summary>
    public void TapBlock(int blockStart, Control holder, Visual? hit, Point at, bool select)
    {
        if (_readOnly) return;
        if (_suggestion is not null) return;   // an agent's suggestion waits for its answer first (UC-80)
        var scroll = Scroll;
        _anchorY = scroll is null ? null : EditorScrolling.TopIn(holder, scroll);
        _tapAt = at;
        var end = _blocks.FirstOrDefault(b => b.Start == blockStart)?.End ?? blockStart;
        var source = AiAuthorship.Strip(_text[blockStart..Math.Clamp(end, blockStart, _text.Length)]);
        _tapCaret = RenderedIndex(holder, hit, at) is { } r ? SourceIndex(source, PlainText(holder), r) : null;
        _selectWord = select;
        Edit(blockStart);
    }

    private double? _anchorY;
    private int? _tapCaret;
    private bool _selectWord;

    /// <summary>The note's text drawn in a block (its text blocks in order, a line break between them).</summary>
    internal static string PlainText(Control holder) => string.Join('\n', TextBlocks(holder).Select(TextOf));

    private static IEnumerable<TextBlock> TextBlocks(Control holder) =>
        holder.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Classes.Contains(MarkdownReader.TextClass));

    private static string TextOf(TextBlock tb)
    {
        if (tb.Inlines is not { Count: > 0 } inlines) return tb.Text ?? "";
        var sb = new System.Text.StringBuilder();
        void Add(Inline i)
        {
            switch (i)
            {
                case Run r: sb.Append(r.Text); break;
                case LineBreak: sb.Append('\n'); break;
                case InlineUIContainer: sb.Append('￼'); break;
                case Span span: foreach (var c in span.Inlines) Add(c); break;
            }
        }
        foreach (var i in inlines) Add(i);
        return sb.ToString();
    }

    /// <summary>The index in <see cref="PlainText"/> of the character under <paramref name="at"/>, or null off the text.</summary>
    private static int? RenderedIndex(Control holder, Visual? hit, Point at)
    {
        var blocks = TextBlocks(holder).ToList();
        var tb = hit?.GetSelfAndVisualAncestors().OfType<TextBlock>().FirstOrDefault(t => t.Classes.Contains(MarkdownReader.TextClass));
        // off a text (a margin, a bullet): the text block nearest to that height
        tb ??= blocks.OrderBy(t => holder.TranslatePoint(at, t) is { } q ? (q.Y < 0 ? -q.Y : q.Y > t.Bounds.Height ? q.Y - t.Bounds.Height : 0) : double.MaxValue).FirstOrDefault();
        if (tb is null || holder.TranslatePoint(at, tb) is not { } p) return null;
        var h = tb.TextLayout.HitTestPoint(new Point(Math.Max(0, p.X), Math.Clamp(p.Y, 0, Math.Max(0, tb.Bounds.Height - 1))));
        var index = h.TextPosition + (h.IsTrailing ? 1 : 0);
        int offset = 0;
        foreach (var b in blocks)
        {
            if (ReferenceEquals(b, tb)) return offset + Math.Clamp(index, 0, TextOf(b).Length);
            offset += TextOf(b).Length + 1;
        }
        return null;
    }

    /// <summary>
    /// Maps an index in the drawn text to the Markdown source: the characters of the drawn text are found in order in the
    /// source, the marks between them skipped (`**`, `[[`, `# `, `- `…). A drawn character not on the same source line (a
    /// bullet, a placeholder) is passed over.
    /// </summary>
    public static int SourceIndex(string source, string plain, int at)
    {
        int i = 0;
        at = Math.Clamp(at, 0, plain.Length);
        for (int j = 0; j < at && i < source.Length; j++)
        {
            int k = i;
            while (k < source.Length && source[k] != plain[j] && !(plain[j] != '\n' && source[k] == '\n')) k++;
            if (k < source.Length && source[k] == plain[j]) i = k + 1;
        }
        // before the next drawn character: past the marks that open it (the caret lands inside **bold**, not before it)
        if (at < plain.Length)
        {
            int k = i;
            while (k < source.Length && source[k] != plain[at] && source[k] != '\n' && k - i < 8) k++;
            if (k < source.Length && source[k] == plain[at]) i = k;
        }
        return Math.Clamp(i, 0, source.Length);
    }

    private void Edit(int blockStart)
    {
        var before = _text.Length;
        var startedAt = _editStart;
        HandOver();
        // the previous block may have changed length: the tapped block moved with it
        var shift = _text.Length - before;
        var target = blockStart > startedAt && startedAt >= 0 ? blockStart + shift : blockStart;
        var block = _blocks.FirstOrDefault(b => b.Start == target) ?? _blocks.FirstOrDefault(b => b.Start <= target && target <= b.End);
        if (block is null) return;
        StartBox(AiAuthorship.Strip(_text[block.Start..block.End]), block.Start, block.End, block.Kind);
    }

    /// <summary>The box's padding: the text inside sits where the drawn text was.</summary>
    private const double PadX = 12, PadY = 6;

    private void StartBox(string source, int start, int end, string kind = "paragraph")
    {
        _editKind = kind;
        _editStart = start;
        _editEnd = end;
        _editRaw = start >= 0 && end >= start && end <= _text.Length ? _text[start..end] : "";
        // the box reads like the drawn block: same font, size, line height and place (no jump between the two, UC-57)
        var heading = System.Text.RegularExpressions.Regex.Match(source, @"^(#{1,6})\s");
        var (em, weight, top) = heading.Success
            ? heading.Groups[1].Length switch
            {
                1 => (1.9, (FontWeight)750, .2),
                2 => (1.4, FontWeight.Bold, 1.4),
                3 => (1.15, (FontWeight)650, 1.2),
                _ => (1.0, FontWeight.Bold, 1.33)
            }
            : (kind == "code" ? .88 : 1.0, FontWeight.Normal, kind is "paragraph" ? .6 : .25);
        var size = TextSize * em;
        var margin = Math.Max(0, top * TextSize - PadY);
        _box = new TextBox
        {
            Text = source, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, BorderThickness = new Thickness(0),
            Padding = new Thickness(PadX, PadY), Margin = new Thickness(-PadX, margin, -PadX, margin), CornerRadius = new CornerRadius(UrbeTokens.Radius.M),
            FontFamily = kind == "code" ? UrbeTheme.MonoFont : heading.Success ? UrbeTheme.UiFont : UrbeTheme.EditorFont, FontSize = size, FontWeight = weight,
            LineHeight = heading.Success ? size * 1.25 : size * LineFactor, MinHeight = 0,
            Foreground = weight == FontWeight.Normal ? UrbeTheme.Brush(UrbeTheme.Text, MarkdownReader.BodyInk) : UrbeTheme.Brush(UrbeTheme.Text),
            Background = Brushes.Transparent,
            CaretBrush = UrbeTheme.Brush(UrbeTheme.Accent), SelectionBrush = UrbeTheme.Brush(UrbeTheme.Accent, .35),
            SelectionForegroundBrush = UrbeTheme.Brush(UrbeTheme.Text)
        };
        Avalonia.Automation.AutomationProperties.SetName(_box, "Bloco em edição");
        // the block's Markdown drawn formatted while it is written (bold stays bold, links stay links, marks dimmed)
        var formatted = kind is not ("code" or "math" or "frontmatter");
        _box.Template = MarkdownTextPresenter.Template(() => formatted);
        EditorInput.ConfigureMultiline(_box);
        // the block being written is marked by a soft, warm backdrop that fades in (UX.md P6)
        _backdrop.Margin = _box.Margin;
        _backdrop.CornerRadius = new CornerRadius(UrbeTokens.Radius.M);
        _backdrop.Background = UrbeTheme.Brush(UrbeTheme.Accent, .07);
        _backdrop.BorderBrush = UrbeTheme.Brush(UrbeTheme.Accent, .22);
        _backdrop.BorderThickness = new Thickness(1);
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused" })
            _box.Resources[key] = Brushes.Transparent;
        foreach (var key in new[] { "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" })
            _box.Resources[key] = Brushes.Transparent;
        _box.TextChanged += OnBoxChanged;
        // the bubble is this box's menu: copy, cut, paste and select all live there with the formatting (phone and mouse)
        Ui.TextActions.UseOwnMenu(_box);
        _box.ContextRequested += (_, e) =>
        {
            // a long press (or a right click) on the box: the bubble, with Colar / Selecionar tudo when nothing is selected
            if (_box is null) return;
            e.Handled = true;
            var (a, b) = Range(_box);
            ShowBubble(a, clipboardOnly: b <= a);
        };
        // a double tap selects the word under the finger, to copy, cut or delete (UC-48; the mouse already does it)
        _box.DoubleTapped += (_, e) =>
        {
            if (_box is null || e.Pointer.Type == Avalonia.Input.PointerType.Mouse) return;
            var (from, to) = WordAt(_box.Text ?? "", _box.CaretIndex);
            if (to <= from) return;
            _box.SelectionStart = from;
            _box.SelectionEnd = to;
            TouchTextScroll.ShowSelectionHandles(_box);
            e.Handled = true;
            Ui.PlatformHaptics.Tick();
        };
        // a finger on the box being written (the keyboard closed with Back meanwhile): the keyboard is asked for again
        _box.AddHandler(TappedEvent, (object? _, TappedEventArgs e) =>
        {
            if (e.Pointer.Type == PointerType.Touch && !_readOnly) PlatformInput.ShowKeyboard?.Invoke();
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        _box.KeyDown += OnBoxKey;
        _box.AddHandler(KeyDownEvent, OnBoxKey, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _box.AddHandler(TextInputEvent, OnBoxTextInput, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _box.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.SelectionStartProperty || e.Property == TextBox.SelectionEndProperty || e.Property == TextBox.CaretIndexProperty) UpdateTools();
            // Moving the caret with a tap must not move the whole note. Only actual typing can follow it.
        };
        _box.LostFocus += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            // focus moved to something else (not one of our tools, which never take it)
            if (!_prompting && _box is not null && !_box.IsFocused && !IsKeyboardFocusWithin) FinishEdit();
        }, DispatcherPriority.Background);
        Rebuild();
        var tap = _tapAt;
        var caret = _tapCaret;
        var anchor = _anchorY;
        var select = _selectWord;
        _tapAt = null;
        _tapCaret = null;
        _anchorY = null;
        _selectWord = false;
        var box = _box;
        if (!UrbeTokens.Motion.Reduced) Ui.UrbeMotion.Enter(_backdrop, 0, 0, UrbeTokens.Motion.Fast);
        // laid out now, in the same pass: the caret, the block's place and the keyboard come with the first frame
        var scroll = Scroll;
        if (box.IsAttachedToVisualTree())
        {
            if (scroll is not null) scroll.UpdateLayout(); else UpdateLayout();
            if (scroll is not null && anchor is { } y && box.Parent is Control cell) KeepAt(cell, y, scroll);
            Place(box, tap, caret, select);
        }
        WatchHandles();
        // the new box has the focus straight from the old one (the keyboard never sees "no text field")
        if (_retiring is not null)
        {
            if (box.IsAttachedToVisualTree()) box.Focus();
            Retire();
        }
        EditingChanged?.Invoke(true);
        // a box not laid out yet (the surface was not on screen): the same once it is
        Dispatcher.UIThread.Post(() => { if (_box == box && !box.IsFocused && box.SelectionStart == box.SelectionEnd) Place(box, tap, caret, select); }, DispatcherPriority.Loaded);
    }

    private void Place(TextBox box, Point? tap, int? caret, bool select)
    {
        var directTouch = tap is not null;
        if (KeyboardFocusPolicy.FocusEditableOnTouch(OperatingSystem.IsAndroid(), directTouch)) box.Focus();
        var len = box.Text?.Length ?? 0;
        var at = caret is { } c ? Math.Clamp(c, 0, len) : _caretAt?.Invoke(box) ?? CaretFromTap(box, tap) ?? len;
        box.SelectionStart = box.SelectionEnd = box.CaretIndex = at;
        if (select)
        {
            var (from, to) = WordAt(box.Text ?? "", at);
            if (to > from) { box.SelectionStart = from; box.SelectionEnd = to; }
            Ui.PlatformHaptics.Hold();
            // a finger held on the text: the handles to widen or narrow the selection, and the bubble to copy it
            if (directTouch && to > from) TouchTextScroll.ShowSelectionHandles(box);
        }
        // a box focused by the app does not always bring up the phone's keyboard: ask for it (UC-48)
        if (directTouch) PlatformInput.ShowKeyboard?.Invoke();
    }

    private bool _keepPending, _keepTyping;

    /// <summary>Keeps the caret line in sight after the next layout (typing: in the upper two thirds of the visible area).</summary>
    public void KeepCaretSoon(bool typing)
    {
        _keepTyping |= typing;
        if (_keepPending || _box is null) return;
        _keepPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _keepPending = false;
            var t = _keepTyping;
            _keepTyping = false;
            if (_box is { } box && Scroll is { } scroll &&
                EditorScrolling.ShouldKeepCaret(box.IsFocused, UserNavigating?.Invoke() == true))
                EditorScrolling.KeepCaret(box, scroll, t);
        }, DispatcherPriority.Loaded);
    }

    /// <summary>The visible area changed height: keeps the caret in sight only if it was in sight before (see <see cref="EditorScrolling.InSight"/>).</summary>
    public void KeepCaretAfterResize(double previousHeight)
    {
        if (_box is { } box && Scroll is { } scroll && EditorScrolling.InSight(box, scroll, previousHeight)) KeepCaretSoon(typing: true);
    }

    private Point? _tapAt;

    /// <summary>The letters and digits around a position (the word a double tap selects).</summary>
    internal static (int From, int To) WordAt(string text, int at)
    {
        at = Math.Clamp(at, 0, text.Length);
        static bool Word(char c) => char.IsLetterOrDigit(c) || c is '_' or '-' or '\'';
        if (at == text.Length || !Word(text[at])) { if (at > 0 && Word(text[at - 1])) at--; else return (at, at); }
        int from = at, to = at;
        while (from > 0 && Word(text[from - 1])) from--;
        while (to < text.Length && Word(text[to])) to++;
        return (from, to);
    }

    /// <summary>The character under the point tapped on the rendered block, in the edit box laid out at the same place.</summary>
    private static int? CaretFromTap(TextBox box, Point? tap)
    {
        if (tap is not { } p) return null;
        var presenter = box.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.TextPresenter>().FirstOrDefault();
        if (presenter?.TextLayout is not { } layout) return null;
        // the box's text sits where the drawn block's text was: the point (in the drawn block) maps through the box's margin
        var q = box.TranslatePoint(new Point(p.X - box.Margin.Left, p.Y - box.Margin.Top), presenter) ?? p;
        var hit = layout.HitTestPoint(new Point(Math.Max(0, q.X), Math.Max(0, q.Y)));
        var at = hit.TextPosition + (hit.IsTrailing ? 1 : 0);
        return Math.Clamp(at, 0, box.Text?.Length ?? 0);
    }

    // the box's place in the panel is the same control from one build to the next: a box that stays never leaves the
    // visual tree (leaving it took the keyboard focus and the platform's text input away from it, so ticking a task
    // or any redraw while writing closed the block and the keyboard)
    private readonly Grid _editorCell = new();
    private StackPanel? _editorHost;

    private Control EditorFor()
    {
        _editorHost ??= new StackPanel { ZIndex = 1 };
        // the bubble floats over the text (a canvas of no height): showing it never pushes the block down (UC-57)
        // the box just left stays, invisible and out of the way, until the new one has the focus (see HandOver)
        if (_retiring is { } leaving) { leaving.IsHitTestVisible = false; leaving.Opacity = 0; leaving.Height = 0; leaving.Margin = default; }
        Control[] cell = _box is null ? (_retiring is null ? [] : [_retiring]) : _retiring is null ? [_backdrop, _box, _bubbleLayer] : [_retiring, _backdrop, _box, _bubbleLayer];
        Reconcile(_editorCell.Children, _editorCell, cell);
        Reconcile(_editorHost.Children, _editorHost, [_editorCell, _slash, _wiki]);
        return _editorHost;
    }

    // ------------------------------------------------------------------ editing

    private void OnBoxChanged(object? sender, TextChangedEventArgs e)
    {
        if (_box is null || _normalizingOrphanMark || !ReferenceEquals(sender, _box)) return;
        var block = _box.Text ?? "";
        // seals are the Urbe's (UC-51): one typed or pasted here is only text that pretends, so it goes
        var plain = AiAuthorship.Strip(block);
        if (!string.Equals(block, plain, StringComparison.Ordinal))
        {
            var caret = _box.CaretIndex;
            _normalizingOrphanMark = true;
            try
            {
                _box.Text = plain;
                _box.CaretIndex = Math.Clamp(caret - (block.Length - plain.Length), 0, plain.Length);
            }
            finally { _normalizingOrphanMark = false; }
            block = plain;
        }
        // the block keeps the seals of what is still the Assistente's text; what the person wrote has none
        var source = AiAuthorship.Attribute(_editRaw, block, null);
        _editStart = Math.Clamp(_editStart, 0, _text.Length);
        _editEnd = Math.Clamp(_editEnd, _editStart, _text.Length);
        var candidate = _text[.._editStart] + source + _text[_editEnd..];
        // The seals read from the block as it was opened must also be a change the note accepts from this keystroke
        // (EditorOverlay checks every change against the note as it is now). When the two readings disagree (a block of
        // several parts, a fence broken while typing), the seals are read again from the note as it is now: the letter
        // typed always stays and the block keeps being written (a refusal there undid the letter and closed the block).
        var suffix = _text.Length - _editEnd;
        if ((_editRaw.Contains("{ia:", StringComparison.Ordinal) || _text.AsSpan(_editStart, _editEnd - _editStart).Contains("{ia:", StringComparison.Ordinal)) &&
            !NoteMarks.AllowsUserAuthorshipEdit(_text, candidate))
        {
            var again = AiAuthorship.Attribute(_text, candidate, null);
            if (again.Length - suffix >= _editStart && again.EndsWith(_text[_editEnd..], StringComparison.Ordinal) &&
                again.StartsWith(_text[.._editStart], StringComparison.Ordinal))
            {
                candidate = again;
                source = again[_editStart..(again.Length - suffix)];
            }
        }
        _text = candidate;
        var delta = _editStart + source.Length - _editEnd;
        _editEnd = _editStart + source.Length;
        if (delta != 0) ShiftBlocksAfter(_editStart, delta);
        // the box shows no seals and its seals are only the ones AiAuthorship composes: the host takes this text as it is
        Composing = true;
        try { TextEdited?.Invoke(_text); }
        finally { Composing = false; }
        UpdateTools();
        KeepCaretSoon(typing: true);
    }

    private void UpdateTools()
    {
        if (_box is null) return;
        var text = _box.Text ?? "";
        // while a key or the keyboard (IME) changes the text, the selection can still point past its end
        var (a, b) = Range(_box);
        var bubbleOn = b > a && text[a..b].Trim().Length > 0;
        if (bubbleOn) ShowBubble(a); else if (!_clipboardBubble || a != _clipboardAt) _bubble.IsVisible = false;
        _caretLink = !bubbleOn && a == b ? EditorLinks.At(text, a) : null;
        if (_caretLink is { } link) ShowOpenChip(link); else _openChip.IsVisible = false;
        ActiveToolsChanged?.Invoke(LegacyEditorTools.ActiveTools(text, a, b));

        var slash = LegacyEditorTools.SlashQuery(text);
        if (slash is not null && _box.CaretIndex == text.Length) _slash.Show(slash); else _slash.Hide();

        var ctx = LegacyEditorTools.FindWikiContext(text, _box.CaretIndex);
        if (ctx is not null && WikiCandidates is { } find) _wiki.Show(find(ctx.Query)); else _wiki.Hide();
    }

    private void OnBoxKey(object? sender, KeyEventArgs e)
    {
        if (e.Handled || _box is null) return;
        if (_slash.IsOpen && _slash.HandleKey(e.Key)) { e.Handled = true; return; }
        if (_wiki.IsOpen && _wiki.HandleKey(e.Key)) { e.Handled = true; return; }
        if (e.Key == Key.Escape) { e.Handled = true; FinishEdit(); return; }
        var mod = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
        // Ctrl+A once selects the block, again the whole note (in one box, as in one text)
        if (mod && e.Key == Key.A && !e.KeyModifiers.HasFlag(KeyModifiers.Shift))
        {
            var (a, b) = Range(_box);
            if (a == 0 && b == (_box.Text ?? "").Length && SelectWholeNote()) { e.Handled = true; return; }
        }
        if (mod && UndoRequested is not null && (e.Key == Key.Z || e.Key == Key.Y))
        {
            e.Handled = true;
            UndoRequested(e.Key == Key.Z && !e.KeyModifiers.HasFlag(KeyModifiers.Shift));
            return;
        }
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && ContinueList()) { e.Handled = true; return; }
        if (e.KeyModifiers == KeyModifiers.None && CrossBlock(e.Key)) e.Handled = true;
        else if (e.KeyModifiers == KeyModifiers.Shift && ExtendSelection(e.Key)) e.Handled = true;
    }

    /// <summary>
    /// Shift with an arrow at the edge of the box: the selection goes on into the next block, as in one text. The box
    /// then holds both blocks (the selection keeps its anchor), so copying, deleting or formatting acts on all of it.
    /// </summary>
    private bool ExtendSelection(Key key)
    {
        if (_box is not { } box || _editStart < 0) return false;
        var text = box.Text ?? "";
        int anchor = Math.Clamp(box.SelectionStart, 0, text.Length), active = Math.Clamp(box.SelectionEnd, 0, text.Length);
        int line = 0, lines = 1;
        if (box.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.TextPresenter>().FirstOrDefault() is { } presenter)
        {
            line = presenter.TextLayout.GetLineIndexFromCharacterIndex(active, false);
            lines = presenter.TextLayout.TextLines.Count;
        }
        var list = _blocks.ToList();
        var first = list.FindIndex(x => x.Start == _editStart);
        var last = list.FindLastIndex(x => x.Start < Math.Max(_editEnd, _editStart + 1));
        if (first < 0 || last < first) return false;
        bool up = key == Key.Up && line == 0 || key == Key.Left && active == 0;
        bool down = key == Key.Down && line >= lines - 1 || key == Key.Right && active == text.Length;
        if (up && first > 0 && !(_hideFrontmatter && list[first - 1].Kind == "frontmatter"))
        {
            var prev = list[first - 1];
            var start = prev.Start;
            var end = Math.Max(_editEnd, list[last].End);
            var shift = AiAuthorship.Strip(_text[start.._editStart]).Length;
            return Widen(start, end, anchor + shift, AiAuthorship.Strip(_text[start..prev.End]).Length);
        }
        if (down && last < list.Count - 1)
        {
            var next = list[last + 1];
            var start = _editStart;
            var end = next.End;
            return Widen(start, end, anchor, AiAuthorship.Strip(_text[start..next.Start]).Length);
        }
        return false;
    }

    /// <summary>The whole note (its properties block aside, when hidden) in the box, all of it selected.</summary>
    public bool SelectWholeNote()
    {
        if (_readOnly || _blocks.Count == 0) return false;
        var visible = _blocks.Where(x => !_hideFrontmatter || x.Kind != "frontmatter").ToList();
        if (visible.Count == 0) return false;
        int start = visible[0].Start, end = visible[^1].End;
        if (_box is not null && _editStart == start && _editEnd >= end) { _box.SelectAll(); return true; }
        if (_box is null) { _caretAt = null; }
        var len = AiAuthorship.Strip(_text[start..end]).Length;
        return Widen(start, end, 0, len);
    }

    private bool ExtendTo(MarkdownBlock block, Control holder, Visual? hit, Point at, int? keep = null)
    {
        if (_box is not { } box || _editStart < 0 || _readOnly) return false;
        var source = AiAuthorship.Strip(_text[block.Start..block.End]);
        var inBlock = RenderedIndex(holder, hit, at) is { } r ? SourceIndex(source, PlainText(holder), r) : source.Length;
        var anchorOld = Math.Clamp(keep ?? box.SelectionStart, 0, (box.Text ?? "").Length);
        int start = Math.Min(block.Start, _editStart), end = Math.Max(block.End, _editEnd);
        var anchor = AiAuthorship.Strip(_text[start.._editStart]).Length + anchorOld;
        var active = AiAuthorship.Strip(_text[start..block.Start]).Length + inBlock;
        return Widen(start, end, anchor, active);
    }

    // ------------------------------------------------------------------ the selection handles past the box (touch)

    private TopLevel? _handlesTop;
    private bool _handleDrag;
    private Point? _handlePoint;

    /// <summary>
    /// On a phone the selection is widened by dragging its handles; the handles of a text box stop at the box's edge. A
    /// handle let go above or below the box being written carries the selection into the block under the finger (the
    /// box then holds those blocks, the other end of the selection stays).
    /// </summary>
    private void WatchHandles()
    {
        if (TopLevel.GetTopLevel(this) is not { } top || ReferenceEquals(top, _handlesTop)) return;
        _handlesTop = top;
        top.AddHandler(Avalonia.Controls.Primitives.Thumb.DragStartedEvent, (object? _, Avalonia.Input.VectorEventArgs e) =>
        {
            _handleDrag = e.Source is Avalonia.Controls.Primitives.TextSelectionHandle && _box is { IsFocused: true };
            _handlePoint = null;
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        top.AddHandler(PointerMovedEvent, (object? _, PointerEventArgs e) => { if (_handleDrag) _handlePoint = e.GetPosition(this); },
            Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        top.AddHandler(Avalonia.Controls.Primitives.Thumb.DragCompletedEvent, (object? _, Avalonia.Input.VectorEventArgs _) =>
        {
            if (!_handleDrag) return;
            _handleDrag = false;
            if (_handlePoint is { } p) HandleLetGo(p);
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
    }

    /// <summary>A selection handle let go at <paramref name="p"/> (in this surface): past the box, the selection goes on there.</summary>
    public bool HandleLetGo(Point p)
    {
        if (_box is not { } box || box.TranslatePoint(new Point(0, 0), this) is not { } top) return false;
        if (p.Y >= top.Y && p.Y <= top.Y + box.Bounds.Height) return false;
        // the drawn block under the finger (or the nearest one in that direction)
        Control? target = null;
        double best = double.MaxValue;
        foreach (var (_, holder) in _holders)
        {
            if (!holder.IsAttachedToVisualTree() || holder.TranslatePoint(new Point(0, 0), this) is not { } at) continue;
            var dist = p.Y < at.Y ? at.Y - p.Y : p.Y > at.Y + holder.Bounds.Height ? p.Y - at.Y - holder.Bounds.Height : 0;
            if (dist < best) { best = dist; target = holder; }
        }
        if (target is null || !_refs.TryGetValue(target, out var r) || r.Block.Kind == "frontmatter") return false;
        var local = this.TranslatePoint(p, target) ?? new Point(0, 0);
        int a = Math.Min(box.SelectionStart, box.SelectionEnd), b = Math.Max(box.SelectionStart, box.SelectionEnd);
        // the end that stays: the start when going down, the end when going up
        var below = p.Y > top.Y + box.Bounds.Height;
        var done = ExtendTo(r.Block, target, target.InputHitTest(local) as Visual, local, keep: below ? a : b);
        if (done && _box is { } wide) TouchTextScroll.ShowSelectionHandles(wide);
        return done;
    }

    private bool Widen(int start, int end, int anchor, int active)
    {
        var focused = _box?.IsFocused == true;
        if (focused) _retiring = _box;
        _box = null;
        _editStart = _editEnd = -1;
        _lastRebuiltText = null;
        StartBox(AiAuthorship.Strip(_text[start..end]), start, end, "paragraph");
        if (_box is not { } box) return false;
        var len = box.Text?.Length ?? 0;
        box.SelectionStart = Math.Clamp(anchor, 0, len);
        box.SelectionEnd = Math.Clamp(active, 0, len);
        if (focused) box.Focus();
        return true;
    }

    // ------------------------------------------------------------------ the note as one text (between blocks)

    /// <summary>
    /// The keys that reach past the block being written, as in one continuous text: ↑ on its first line and ← at its
    /// start go to the block above (↑ keeps the caret's column), ↓ on its last line and → at its end go to the block
    /// below; Backspace at its start takes away the line break before it and Delete at its end the one after it, so the
    /// two blocks are written together in one box (the Markdown changes by exactly that character, as in Fonte).
    /// </summary>
    private bool CrossBlock(Key key)
    {
        if (_box is not { } box || _editStart < 0) return false;
        var text = box.Text ?? "";
        var (a, b) = Range(box);
        if (a != b) return false;
        var index = _blocks.ToList().FindIndex(x => x.Start == _editStart);
        if (index < 0) return false;
        int line = 0, lines = 1;
        double x = 0;
        if (box.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.TextPresenter>().FirstOrDefault() is { } presenter)
        {
            var layout = presenter.TextLayout;
            line = layout.GetLineIndexFromCharacterIndex(a, false);
            lines = layout.TextLines.Count;
            x = layout.HitTestTextPosition(a).X;
        }
        switch (key)
        {
            case Key.Up when line == 0 && index > 0: return MoveTo(index - 1, column: x, last: true);
            case Key.Down when line >= lines - 1 && index < _blocks.Count - 1: return MoveTo(index + 1, column: x, last: false);
            case Key.Left when a == 0 && index > 0: return MoveTo(index - 1, column: null, last: true);
            case Key.Right when a == text.Length && index < _blocks.Count - 1: return MoveTo(index + 1, column: null, last: false);
            case Key.Back when a == 0 && index > 0 && !_box.IsReadOnly: return Join(index - 1, index, forward: false);
            case Key.Delete when a == text.Length && index < _blocks.Count - 1 && !_box.IsReadOnly: return Join(index, index + 1, forward: true);
        }
        return false;
    }

    // text blocks join; a code block, formula, table or box keeps its own lines (a fence must start its line)
    private static bool Joinable(MarkdownBlock b) => b.Kind is "paragraph" or "heading" or "list";

    /// <summary>Writes the block at <paramref name="index"/>; the caret at its end or start, or at the column given.</summary>
    private bool MoveTo(int index, double? column, bool last)
    {
        if (_hideFrontmatter && _blocks[index].Kind == "frontmatter") return false;
        var focused = _box?.IsFocused == true;
        var target = _blocks[index].Start;
        _caretAt = box =>
        {
            var len = box.Text?.Length ?? 0;
            if (column is { } cx && box.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.TextPresenter>().FirstOrDefault() is { } p)
            {
                var lines = p.TextLayout.TextLines;
                var y = last ? p.TextLayout.Height - lines[^1].Height / 2 : lines[0].Height / 2;
                var hit = p.TextLayout.HitTestPoint(new Point(cx, Math.Max(0, y)));
                return Math.Clamp(hit.TextPosition + (hit.IsTrailing ? 1 : 0), 0, len);
            }
            return last ? len : 0;
        };
        Edit(target);
        _caretAt = null;
        if (focused) _box?.Focus();
        return _box is not null;
    }

    /// <summary>The line break between two blocks goes: they become one box, the caret where they met.</summary>
    private bool Join(int upper, int lower, bool forward)
    {
        if (_hideFrontmatter && _blocks[upper].Kind == "frontmatter") return false;
        var focused = _box?.IsFocused == true;
        // an empty block (a new line, or all its text deleted) just goes, and the block above is written at its end
        if (_blocks[lower].Start == _editStart && (_box?.Text ?? "x").Length == 0)
        {
            var up = _blocks[upper].Start;
            HandOver();
            _caretAt = box => box.Text?.Length ?? 0;
            Edit(up);
            _caretAt = null;
            if (focused) _box?.Focus();
            return _box is not null;
        }
        // blocks that do not join: the key only takes the caret over to the other block
        if (!Joinable(_blocks[upper]) || !Joinable(_blocks[lower]))
            return forward ? MoveTo(lower, column: null, last: false) : MoveTo(upper, column: null, last: true);
        var upperStart = _blocks[upper].Start;
        var lowerStart = _blocks[lower].Start;
        // the box being written is folded into the text first (its length may have changed)
        var before = _text.Length;
        var editing = _editStart;
        HandOver();
        var shift = _text.Length - before;
        if (editing >= 0 && lowerStart > editing) lowerStart += shift;
        if (editing >= 0 && upperStart > editing) upperStart += shift;
        var lowerBlock = _blocks.FirstOrDefault(x => x.Start == lowerStart);
        var upperBlock = _blocks.FirstOrDefault(x => x.Start == upperStart);
        if (lowerBlock is null || upperBlock is null || lowerStart == 0 || _text[lowerStart - 1] != '\n') return false;
        _text = _text[..(lowerStart - 1)] + _text[lowerStart..];
        var end = lowerBlock.End - 1;
        var raw = _text[upperBlock.Start..end];
        // Backspace leaves the caret after the line break that stays, Delete before it
        var joint = forward && lowerStart - 2 >= upperBlock.Start && _text[lowerStart - 2] == '\n' ? lowerStart - 2 : lowerStart - 1;
        var caret = AiAuthorship.Strip(_text[upperBlock.Start..joint]).Length;
        _lastRebuiltText = null;
        TextEdited?.Invoke(_text);
        _tapCaret = caret;
        StartBox(AiAuthorship.Strip(raw), upperBlock.Start, end, upperBlock.Kind == "code" || lowerBlock.Kind == "code" ? "code" : "paragraph");
        if (focused) _box?.Focus();
        return true;
    }

    private Func<TextBox, int>? _caretAt;

    private void OnBoxTextInput(object? sender, TextInputEventArgs e)
    {
        if (e.Handled || _box is null || e.Text is not ("\n" or "\r" or "\r\n")) return;
        if (_slash.IsOpen && _slash.HandleKey(Key.Enter) || _wiki.IsOpen && _wiki.HandleKey(Key.Enter))
        { e.Handled = true; return; }
        if (ContinueList()) { e.Handled = true; return; }
        if (e.Text != "\n")
        {
            // Some keyboards commit CR/CRLF text instead of a key event. Keep one LF
            // without ending/recreating the focused block or moving focus elsewhere.
            _box.SelectedText = "\n";
            e.Handled = true;
        }
    }

    // Enter in a list/quote keeps the marker; Enter on an empty item leaves the list (the browser's behaviour in a contenteditable)
    private bool ContinueList()
    {
        if (_editKind == "code" || _box is null || _box.IsReadOnly) return false;
        var box = _box!;
        var selection = Range(box);
        if (selection.A != selection.B) return false;
        var text = box.Text ?? "";
        var caret = Math.Clamp(box.CaretIndex, 0, text.Length);
        var s = caret == 0 ? 0 : text.LastIndexOf('\n', caret - 1) + 1;
        var e = text.IndexOf('\n', caret);
        if (e < 0) e = text.Length;
        var line = text[s..e];
        var m = System.Text.RegularExpressions.Regex.Match(line, @"^([ \t]*)(?:(\d+)([.)])|([-*+])|(>))\s?(\[[ xX]\]\s)?(.*)$");
        if (!m.Success || caret != e) return false;
        string marker;
        if (m.Groups[2].Success) marker = m.Groups[1].Value + (System.Numerics.BigInteger.Parse(m.Groups[2].Value) + 1) + m.Groups[3].Value + " ";
        else if (m.Groups[4].Success) marker = m.Groups[1].Value + m.Groups[4].Value + " " + (m.Groups[6].Success ? "[ ] " : "");
        else marker = "> ";
        if (m.Groups[7].Value.Length == 0)
        {
            // empty item: remove the marker (leave the list)
            Apply(new LegacyEditorTools.TextEdit(text[..s] + text[e..], s, s));
            return true;
        }
        var at = e + 1 + marker.Length;
        Apply(new LegacyEditorTools.TextEdit(text[..e] + "\n" + marker + text[e..], at, at));
        return true;
    }

    /// <summary>The box's selection as an ordered range inside its text.</summary>
    internal static (int A, int B) Range(TextBox box)
    {
        var n = (box.Text ?? "").Length;
        int a = Math.Clamp(Math.Min(box.SelectionStart, box.SelectionEnd), 0, n), b = Math.Clamp(Math.Max(box.SelectionStart, box.SelectionEnd), 0, n);
        return (a, b);
    }

    private void Apply(LegacyEditorTools.TextEdit? edit)
    {
        if (edit is null || _box is null) return;
        EditorInput.Replace(_box, edit.Text);
        // the caret first: moving it after the selection collapsed a word just turned into `código` (CST-020)
        _box.CaretIndex = edit.SelectionEnd;
        _box.SelectionStart = edit.SelectionStart;
        _box.SelectionEnd = edit.SelectionEnd;
        UpdateTools();
    }

    private (string Text, int A, int B) Selection()
    {
        var text = _box?.Text ?? "";
        var (a, b) = _box is null ? (0, 0) : Range(_box);
        return (text, a, b);
    }

    private void CommitWiki(string name)
    {
        if (_box is null) return;
        Apply(LegacyEditorTools.CommitWiki(_box.Text ?? "", _box.CaretIndex, name));
        _wiki.Hide();
    }

    /// <summary>
    /// A button of the formatting bar in the Visual mode (app.js .mdBtn handler when editorViewMode is 'preview'): it acts
    /// on the block being edited; with none, v23GarantirBloco focuses the text, which puts the caret at the start of its
    /// first block, or adds an empty paragraph to an empty note.
    /// </summary>
    public void Toolbar(string id)
    {
        EnsureBox();
        if (_box is null) return;
        Run(id);
    }

    /// <summary>v23GarantirBloco: the block being edited, else the first one (caret at its start), else a new paragraph.</summary>
    private void EnsureBox()
    {
        if (_box is null)
        {
            if (_blocks.Count > 0)
            {
                Edit(_blocks[0].Start);
                // the caret at the start of the block's text: after its Markdown mark (# , > , - , - [ ] , 1. )
                if (_box is not null)
                {
                    var mark = System.Text.RegularExpressions.Regex.Match(_box.Text ?? "", @"^(#{1,6}\s+|>\s?|[-*+]\s+(\[[ xX]\]\s+)?|\d+[.)]\s+)");
                    _box.SelectionStart = _box.SelectionEnd = _box.CaretIndex = mark.Success ? mark.Length : 0;
                }
            }
            else AppendBlock();
        }
    }

    /// <summary>
    /// math/editor.js startFormula in the Visual mode, then insertAtom: the pane opens with the selected text; a formula in
    /// the text goes in place of the selection as $tex$ (with a space before it when it follows a letter, as the original
    /// does after a text node); a display formula ($$…$$) takes the block when it is empty, else goes after it, and the
    /// caret moves to a new paragraph below.
    /// </summary>
    /// <summary>The host's formula pane: the LaTeX, whether it is a display formula, and whether it edits one already there.</summary>
    public Func<string, bool, bool, Task<FormulaPane.Result?>>? AskFormula { get; set; }

    /// <summary>
    /// A tap on a formula of a drawn block (math/editor.js: click on .umath → openPane "Editar fórmula"): Salvar keeps its
    /// delimiters with the new LaTeX (updateAtom); switching No texto/Destaque turns a display formula into a paragraph with
    /// $tex$, or takes an inline one out of its paragraph and puts $$ … $$ after it; Remover (or an emptied formula) takes it
    /// out (removeAtom: a display formula leaves its block empty, which then goes).
    /// </summary>
    /// <summary>The comments on a word (UC-49): shown, and the one written added at the end of the run, in the .md.</summary>
    public Func<IReadOnlyList<string>, Task<CommentChange?>>? AskComment { get; set; }

    /// <summary>UC-80: a request to an agent asked from the note (its line's button, or Ctrl+Enter on it); the line in the note's text.</summary>
    public event Action<NoteMarks.AgentCall>? AgentAsked;

    /// <summary>The caret in the note's text while a block is edited, else null.</summary>
    public int? SourceCaret => _box is null || _editStart < 0 ? null : _editStart + _box.CaretIndex;

    private void AskAgent(int blockStart, int index)
    {
        if (_readOnly) return;
        var before = _text.Length;
        var editingStart = _editStart;
        FinishEdit();
        var shift = _text.Length - before;
        var start = blockStart > editingStart && editingStart >= 0 ? blockStart + shift : blockStart;
        if (_blocks.FirstOrDefault(b => b.Start == start) is not { } block) return;
        var calls = NoteMarks.AgentCalls(_text[block.Start..block.End]);
        if (index >= 0 && index < calls.Count) AgentAsked?.Invoke(calls[index] with { Start = calls[index].Start + block.Start });
    }

    private async Task CommentsAsync(int blockStart, int index)
    {
        if (AskComment is not { } ask) return;
        var before = _text.Length;
        var editingStart = _editStart;
        FinishEdit();
        var shift = _text.Length - before;
        var start = blockStart > editingStart && editingStart >= 0 ? blockStart + shift : blockStart;
        var block = _blocks.FirstOrDefault(b => b.Start == start);
        if (block is null) return;
        var groups = NoteMarks.CommentGroups(_text[block.Start..block.End]);
        if (index < 0 || index >= groups.Count) return;
        CommentChange? change;
        var baseline = _text;
        _prompting = true;
        try { change = await ask(groups[index].Comments); }
        finally { _prompting = false; }
        // the window never writes into a note or a version opened while it was open
        if (_readOnly || change is null || _text != baseline) return;
        var g = groups[index];
        var block0 = _text[block.Start..block.End];
        var source = change.Index is { } at ? NoteMarks.ChangeComment(block0, g, at, change.Text) : NoteMarks.AddComment(block0, g, change.Text!);
        _text = _text[..block.Start] + source + _text[block.End..];
        Rebuild();
        TextEdited?.Invoke(_text);
    }

    private async Task EditFormulaAsync(int blockStart, int index)
    {
        if (_readOnly) return;
        if (AskFormula is not { } ask) return;
        var before = _text.Length;
        var editingStart = _editStart;
        FinishEdit();
        var shift = _text.Length - before;
        var start = blockStart > editingStart && editingStart >= 0 ? blockStart + shift : blockStart;
        var block = _blocks.FirstOrDefault(b => b.Start == start);
        if (block is null) return;
        var source = _text[block.Start..block.End];
        var formulas = MathEditing.Scan(source);
        if (index < 0 || index >= formulas.Count) return;
        var f = formulas[index];
        FormulaPane.Result? r;
        _prompting = true;
        try { r = await ask(f.Tex, f.Block, true); }
        finally { _prompting = false; }
        if (r is null) return;
        // the block's new text, and a display formula that goes after it (an inline one switched to Destaque)
        string text, after = "";
        if (r.Remove || r.Tex.Length == 0) text = source[..f.Start] + source[f.End..];
        else if (r.Block == f.Block) text = source[..f.Start] + f.Open + r.Tex + f.Close + source[f.End..];
        else if (!r.Block) text = source[..f.Start] + "$" + r.Tex + "$" + source[f.End..];
        else { text = source[..f.Start] + source[f.End..]; after = "$$\n" + r.Tex + "\n$$"; }
        if (text.Trim().Length == 0) { text = after; after = ""; }
        var insert = text + (after.Length > 0 ? "\n\n" + after : "");
        _text = _text[..block.Start] + insert + _text[block.End..];
        // an emptied block leaves no trace: only the blank lines at that spot are joined (never elsewhere in the note)
        if (insert.Length == 0) Collapse(block.Start);
        Rebuild();
        TextEdited?.Invoke(_text);
    }

    public async Task FormulaAsync(Func<string, bool, Task<FormulaPane.Result?>> ask, bool block)
    {
        EnsureBox();
        if (_box is null) return;
        var (text, a, b) = Selection();
        FormulaPane.Result? r;
        _prompting = true;
        try { r = await ask(text[a..b].Trim(), block); }
        finally { _prompting = false; }
        if (r is null || r.Remove || r.Tex.Length == 0 || _box is null) { if (KeyboardFocusPolicy.AutoFocusOnOpen(OperatingSystem.IsAndroid())) _box?.Focus(); return; }
        if (!r.Block)
        {
            var raw = "$" + r.Tex + "$";
            var insert = a > 0 && !System.Text.RegularExpressions.Regex.IsMatch(text[a - 1].ToString(), @"[\s\u200b(\[{]") ? " " + raw : raw;
            Apply(new LegacyEditorTools.TextEdit(text[..a] + insert + text[b..], a + insert.Length, a + insert.Length));
            if (KeyboardFocusPolicy.AutoFocusOnOpen(OperatingSystem.IsAndroid())) _box?.Focus();
            return;
        }
        var display = "$$\n" + r.Tex + "\n$$";
        var at = _editStart;
        if (text.Trim().Length == 0)
        {
            _box.Text = display;
            FinishEdit();
        }
        else
        {
            FinishEdit();
            var current = _blocks.FirstOrDefault(x => x.Start == at);
            var after = current?.End ?? _text.Length;
            _text = _text[..after] + "\n\n" + display + _text[after..];
            Rebuild();
            at = after + 2;
        }
        var mathBlock = _blocks.FirstOrDefault(x => x.Start >= at);
        var end = mathBlock?.End ?? _text.Length;
        _text = _text[..end] + "\n\n" + _text[end..];
        Rebuild();
        TextEdited?.Invoke(_text);
        _editStart = _editEnd = end + 2;
        StartBox("", end + 2, end + 2);
    }

    /// <summary>A "/" menu choice, or a bubble/toolbar action by id (h1, h2, h3, list, task, quote, rule, noteLink, link, bold, italic, code, wiki).</summary>
    public void Run(string act)
    {
        if (_box is null) return;
        var (text, a, b) = Selection();
        switch (act)
        {
            // a lit button takes its marks off, even with only the caret inside them (UC-55)
            case "bold" or "italic" or "code": Apply(LegacyVisualEdit.ToggleMark(text, a, b, act)); break;
            case "wiki": Apply(LegacyVisualEdit.WikiOfSelection(text, a, b)); break;
            case "link": _ = LinkAsync(text, a, b); break;
            case "h1": Apply(LegacyVisualEdit.ToggleBlock(text, _box.CaretIndex, "# ")); break;
            case "h2": Apply(LegacyVisualEdit.ToggleBlock(text, _box.CaretIndex, "## ")); break;
            case "h3": Apply(LegacyVisualEdit.ToggleBlock(text, _box.CaretIndex, "### ")); break;
            case "list": Apply(LegacyVisualEdit.ToggleBlock(text, _box.CaretIndex, "- ")); break;
            case "task": Apply(LegacyVisualEdit.ToggleBlock(text, _box.CaretIndex, "- [ ] ")); break;
            case "quote": Apply(LegacyVisualEdit.ToggleBlock(text, _box.CaretIndex, "> ")); break;
            case "noteLink": Apply(LegacyEditorTools.InsertAtCursor(text, a, b, "[[")); break;
            case "rule": InsertRule(); break;
            case "pin": if (b > a) PinRequested?.Invoke(text[a..b]); break;
            case "copy": Ui.TextActions.Copy(_box); _bubble.IsVisible = false; return;
            case "cut": if (b > a && !_box.IsReadOnly) _box.Cut(); _bubble.IsVisible = false; return;
            case "paste": if (!_box.IsReadOnly) _box.Paste(); _bubble.IsVisible = false; _clipboardBubble = false; return;
            case "selectAll":
                // the block first, then (again) the whole note, as Ctrl+A
                if (a == 0 && b == text.Length && text.Length > 0) SelectWholeNote(); else _box.SelectAll();
                if (_box is { } all) { TouchTextScroll.ShowSelectionHandles(all); var (x, y) = Range(all); if (y > x) ShowBubble(x); }
                return;
            case "wordComment": _ = WordCommentAsync(text, a, b); break;
            case "codeblock": Apply(LegacyVisualEdit.CodeBlock(text, _box.CaretIndex)); break;
            case "plot": Apply(LegacyVisualEdit.Plot(text, _box.CaretIndex)); break;
            case "calc": Apply(LegacyVisualEdit.Calc(text, _box.CaretIndex)); break;
            case "data": Apply(LegacyVisualEdit.Data(text, _box.CaretIndex)); break;
            case "quiz": Apply(LegacyVisualEdit.Quiz(text, _box.CaretIndex)); break;
            case "box": _ = BoxAsync(text, a, b); break;
            case "comment":
                // from the "/" menu the typed "/query" goes first
                if (LegacyEditorTools.SlashQuery(text) is not null) { text = ""; a = b = 0; }
                Apply(LegacyVisualEdit.Comment(text, a, b));
                break;
        }
        if (act is "h2" or "quote" or "link" or "wiki" or "pin" or "wordComment") _bubble.IsVisible = false;
    }

    /// <summary>
    /// UC-49: a comment on the selected word (or the word at the caret) without a 💬 there yet — <c>{"…"}</c> right after
    /// it, or after its run of comments when it has some.
    /// </summary>
    private async Task WordCommentAsync(string text, int a, int b)
    {
        if (AskComment is not { } ask) return;
        if (b <= a) (a, b) = WordAt(text, a);
        if (b <= a) return;
        var at = b;
        var existing = NoteMarks.CommentGroups(text).FirstOrDefault(g => g.Start == b);
        if (existing is not null) at = existing.Start + existing.Length;
        CommentChange? change;
        _prompting = true;
        try { change = await ask(existing?.Comments ?? []); }
        finally { _prompting = false; }
        if (change is null || _box is null || _box.Text != text) return;
        if (change.Index is { } index && existing is not null)
        {
            var changed = NoteMarks.ChangeComment(text, existing, index, change.Text);
            var caret = Math.Min(at + changed.Length - text.Length, changed.Length);
            Apply(new LegacyEditorTools.TextEdit(changed, caret, caret));
            return;
        }
        if (string.IsNullOrWhiteSpace(change.Text)) return;
        var quoted = NoteMarks.Quote(change.Text);
        Apply(new LegacyEditorTools.TextEdit(text.Insert(at, quoted), at + quoted.Length, at + quoted.Length));
    }

    /// <summary>The host's question for a new box (UC-44): its type and optional title, or null to cancel.</summary>
    public Func<Task<(string Type, string Title)?>>? AskBox { get; set; }

    // Caixa: `:::tipo título` … `:::` around the selection of the block, or empty with the caret inside
    private async Task BoxAsync(string text, int a, int b)
    {
        if (AskBox is null) return;
        if (LegacyEditorTools.SlashQuery(text) is not null) { text = ""; a = b = 0; }
        (string Type, string Title)? r;
        _prompting = true;
        try { r = await AskBox(); }
        finally { _prompting = false; }
        if (_box is null) return;
        if (r is { } box) Apply(NoteContainers.Wrap(text, a, b, box.Type, box.Title));
        if (KeyboardFocusPolicy.AutoFocusOnOpen(OperatingSystem.IsAndroid())) _box.Focus();
    }

    private async Task LinkAsync(string text, int a, int b)
    {
        if (AskUrl is null) return;
        _prompting = true;
        string? url;
        try { url = await AskUrl(); }
        finally { _prompting = false; }
        if (url is null || _box is null) return;
        Apply(LegacyVisualEdit.Link(text, a, b, url));
        if (KeyboardFocusPolicy.AutoFocusOnOpen(OperatingSystem.IsAndroid())) _box.Focus();
    }

    private void ChooseSlash(string act)
    {
        if (_box is null) return;
        _slash.Hide();
        if (act == "rule") { InsertRule(); return; }
        // the block is cleared, then the tool runs on the empty block
        _box.Text = "";
        // math/editor.js items: startFormula(false / true) on the emptied block
        if (act is "formula" or "formulaBlock") { if (AskFormula is { } ask) _ = FormulaAsync((t, b) => ask(t, b, false), act == "formulaBlock"); return; }
        Apply(LegacyVisualEdit.Slash(act));
        if (act == "link") { _box.Text = ""; Run("link"); }
        if (act == "box") Run("box");
        // Slash("codeblock") has no edit of its own: the block becomes an empty fenced block
        if (act == "codeblock") Run("codeblock");
        if (act == "plot") Run("plot");
        if (act == "calc") Run("calc");
        if (act == "data") Run("data");
        if (act == "quiz") Run("quiz");
    }

    private void InsertRule()
    {
        if (_box is null) return;
        // hr + a new empty paragraph after it: the block becomes "---" and a fresh block is opened below
        _box.Text = "---";
        var at = _editStart;
        HandOver();
        var block = _blocks.FirstOrDefault(x => x.Start == at);
        var end = block?.End ?? _text.Length;
        _text = _text[..end] + "\n\n" + _text[end..];
        Rebuild();
        TextEdited?.Invoke(_text);
        _editStart = _editEnd = end + 2;
        StartBox("", end + 2, end + 2);
    }

    // ------------------------------------------------------------------ the selection bubble (#urbeFormatBubble)

    /// <summary>The bubble floats just above the selection (below it at the top of the screen), springing in.</summary>
    // the bubble opened by a long press with nothing selected: only Colar and Selecionar tudo, until the caret moves
    private bool _clipboardBubble;
    private int _clipboardAt = -1;
    private readonly List<Control> _formatting = [];
    private Button? _copyButton, _cutButton, _pasteButton, _allButton;

    private void ShowBubble(int selectionStart, bool clipboardOnly = false)
    {
        if (_box is null) return;
        _clipboardBubble = clipboardOnly;
        _clipboardAt = clipboardOnly ? selectionStart : -1;
        foreach (var c in _formatting) c.IsVisible = !clipboardOnly;
        var len = (_box.Text ?? "").Length;
        var (sa, sb) = Range(_box);
        if (_copyButton is not null) _copyButton.IsVisible = sb > sa;
        if (_cutButton is not null) _cutButton.IsVisible = sb > sa && !_box.IsReadOnly;
        if (_pasteButton is not null) _pasteButton.IsVisible = !_box.IsReadOnly;
        if (_allButton is not null) _allButton.IsVisible = len > 0 || _blocks.Count > 1;
        var was = _bubble.IsVisible;
        _bubble.IsVisible = true;
        _bubble.MaxWidth = Math.Max(120, Bounds.Width + PadX);
        _bubble.Measure(Size.Infinity);
        var size = _bubble.DesiredSize;
        double x = 0, y = -size.Height - 8;
        var presenter = _box.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.TextPresenter>().FirstOrDefault();
        if (presenter is not null)
        {
            var r = presenter.TextLayout.HitTestTextPosition(Math.Clamp(selectionStart, 0, (_box.Text ?? "").Length));
            if (presenter.TranslatePoint(r.TopLeft, _bubbleLayer) is { } p)
            {
                x = p.X - 16;
                y = p.Y - size.Height - 8;
                // too close to the top of the screen: under the line instead
                if (Scroll is { } scroll && presenter.TranslatePoint(r.TopLeft, scroll) is { } s && s.Y - size.Height - 8 < 0)
                    y = p.Y + Math.Max(r.Height, _box.LineHeight) + 8;
            }
        }
        var room = Math.Max(0, Bounds.Width - size.Width);
        Canvas.SetLeft(_bubble, Math.Clamp(x, -PadX / 2, room));
        Canvas.SetTop(_bubble, y);
        if (was || UrbeTokens.Motion.Reduced) return;
        _bubble.RenderTransformOrigin = RelativePoint.Center;
        _bubble.Transitions = null;
        _bubble.Opacity = 0;
        _bubble.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("scale(0.92)");
        _bubble.Transitions =
        [
            new DoubleTransition { Property = OpacityProperty, Duration = UrbeTokens.Motion.Fast, Easing = UrbeTokens.Motion.EaseOut },
            new TransformOperationsTransition { Property = RenderTransformProperty, Duration = UrbeTokens.Motion.Normal, Easing = UrbeTokens.Motion.Spring }
        ];
        _bubble.Opacity = 1;
        _bubble.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("scale(1)");
    }

    private Button BuildOpenChip()
    {
        var chip = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children =
                {
                    UrbeTheme.Icon(SlashMenu.Icons["link"], 15),
                    new TextBlock { Text = "Abrir", FontSize = UrbeTokens.Type.Label.Size, FontWeight = UrbeTokens.Type.Label.Weight, VerticalAlignment = VerticalAlignment.Center }
                }
            },
            Padding = new Thickness(12, 0), MinHeight = 36, CornerRadius = new CornerRadius(18), Focusable = false, IsVisible = false,
            Background = UrbeTheme.Brush(UrbeTheme.Surface2), Foreground = UrbeTheme.Brush(UrbeTheme.Accent),
            BorderBrush = UrbeTheme.Brush(UrbeTheme.Accent, .35), BorderThickness = new Thickness(1)
        };
        Avalonia.Automation.AutomationProperties.SetName(chip, "Abrir link");
        ToolTip.SetTip(chip, "Abrir link");
        chip.Click += (_, e) =>
        {
            e.Handled = true;
            if (_caretLink is not { } link) return;
            FinishEdit();
            if (link.Note) WikiLinkTapped?.Invoke(link.Target); else WebLinkTapped?.Invoke(link.Target);
        };
        return chip;
    }

    /// <summary>The chip sits just under the line of the caret, at the link's start, over the text (it never pushes it).</summary>
    private void ShowOpenChip(EditorLinks.Link link)
    {
        if (_box is null) return;
        _openChip.IsVisible = true;
        var presenter = _box.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.TextPresenter>().FirstOrDefault();
        if (presenter is null) return;
        var r = presenter.TextLayout.HitTestTextPosition(Math.Clamp(link.End, 0, (_box.Text ?? "").Length));
        var s = presenter.TextLayout.HitTestTextPosition(Math.Clamp(link.Start, 0, (_box.Text ?? "").Length));
        if (presenter.TranslatePoint(new Point(s.X, r.Bottom), _bubbleLayer) is { } p)
        {
            _openChip.Measure(Size.Infinity);
            Canvas.SetLeft(_openChip, Math.Clamp(p.X, 0, Math.Max(0, Bounds.Width - _openChip.DesiredSize.Width)));
            Canvas.SetTop(_openChip, p.Y + 4);
        }
    }

    private Border BuildBubble()
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        bool clipboard = true;
        Button Add(string act, Control content, string tip, bool wide = false)
        {
            var b = new Button
            {
                Content = content, Width = wide ? double.NaN : 44, MinWidth = 44, Height = 44, Padding = new Thickness(wide ? 10 : 0, 0), CornerRadius = new CornerRadius(UrbeTokens.Radius.M), Focusable = false,
                Background = Brushes.Transparent, Foreground = UrbeTheme.Brush(UrbeTheme.Text),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
            };
            b.Resources["ButtonBackgroundPointerOver"] = UrbeTheme.Brush(UrbeTheme.Surface3, .8);
            b.Resources["ButtonBackgroundPressed"] = UrbeTheme.Brush(UrbeTheme.Surface3);
            ToolTip.SetTip(b, tip);
            Avalonia.Automation.AutomationProperties.SetName(b, tip);
            Ui.UrbeMotion.Pressable(b, haptic: true);
            b.Click += (_, _) => Run(act);
            row.Children.Add(b);
            if (!clipboard) _formatting.Add(b);
            return b;
        }
        void Sep() { var sep = new Border { Width = 1, Height = 20, Margin = new Thickness(3, 0), Background = UrbeTheme.Brush(UrbeTheme.Line2) }; row.Children.Add(sep); if (!clipboard) _formatting.Add(sep); }
        Control Ic(string name) => UrbeTheme.Icon(SlashMenu.Icons[name], 18);
        TextBlock Word(string text) => new() { Text = text, FontSize = UrbeTokens.Type.Label.Size, FontWeight = UrbeTokens.Type.Label.Weight, VerticalAlignment = VerticalAlignment.Center };
        // the clipboard first, in words (as the phone's own text menu): Copiar, Recortar, Colar, Selecionar tudo
        _copyButton = Add("copy", Word("Copiar"), "Copiar", wide: true);
        _cutButton = Add("cut", Word("Recortar"), "Recortar", wide: true);
        _pasteButton = Add("paste", Word("Colar"), "Colar", wide: true);
        _allButton = Add("selectAll", Word("Tudo"), "Selecionar tudo", wide: true);
        clipboard = false;
        Sep();
        Add("bold", new TextBlock { Text = "B", FontWeight = FontWeight.Bold, FontSize = UrbeTokens.Type.Callout.Size }, "Negrito");
        Add("italic", new TextBlock { Text = "I", FontStyle = FontStyle.Italic, FontFamily = new FontFamily("Georgia, serif"), FontWeight = FontWeight.SemiBold, FontSize = UrbeTokens.Type.Callout.Size }, "Itálico");
        Add("code", Ic("code"), "Código");
        Sep();
        Add("wiki", Ic("wikilink"), "Transformar em link de nota");
        Add("link", Ic("link"), "Link externo");
        Sep();
        Add("h2", new TextBlock { Text = "H", FontWeight = FontWeight.Bold, FontSize = UrbeTokens.Type.Callout.Size }, "Título");
        Add("quote", Ic("quote"), "Citação");
        Sep();
        Add("comment", new TextBlock { Text = "%%", FontWeight = FontWeight.Bold, FontSize = UrbeTokens.Type.Footnote.Size }, "Comentário");
        Add("wordComment", new TextBlock { Text = "💬", FontSize = 14 }, "Comentar a palavra");
        Add("pin", UrbeTheme.Icon(UrbeTheme.Icons.Pin, 18), "Fixar em painel");
        // narrower than all its buttons (a phone): it scrolls sideways, never off the screen
        var card = EditorChrome.Card(new ScrollViewer
        {
            Content = row, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
        });
        card.IsVisible = true;
        card.Padding = new Thickness(4);
        card.CornerRadius = new CornerRadius(UrbeTokens.Radius.L);
        card.BoxShadow = UrbeTokens.Elevation.Mid;
        return new Border { Child = card, IsVisible = false, HorizontalAlignment = HorizontalAlignment.Left };
    }
}
