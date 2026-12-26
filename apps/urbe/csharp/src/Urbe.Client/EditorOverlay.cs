using Avalonia;
using Avalonia.Animation;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Urbe.Client.Ui;
using Urbe.Core;
using C = Urbe.Client.UrbeTokens.Color;

namespace Urbe.Client;

public enum EditorMode { Visual, Fonte }

/// <summary>
/// The 1.8.4 full editor (#editorFull) over the Explorer: top bar with back, file name and Visual/Fonte, the Markdown
/// toolbar of the Fonte mode (LegacyEditorTools, checked against the original by tools/editor-oracle.mjs), the code tools
/// of non-Markdown files, wikilink suggestions after "[[", the centred text column, the status line
/// ("MD · n linhas · m palavras") and autosave through the vault host. Visual mode is <see cref="VisualSurface"/>.
/// Text is canonical in <see cref="Editor"/> (what Fonte shows and what is saved); Visual reads it on entering and
/// writes it back on every edit, like bodyEditor in app.js.
/// </summary>
public sealed class EditorOverlay : Grid
{
    private readonly TextBlock _title = new();
    private UrbeIconButton? _modeToggle;
    /// <summary>Below this header width the Visual/Fonte switch is a single button, so the title keeps room.</summary>
    private const double CompactHeaderWidth = 520;
    private readonly TextBlock _status = new();
    private readonly Border _saveDot = new();
    private readonly TextBlock _accountNoteStatus = new() { IsVisible = false };
    private readonly UrbeToast _toast = new(top: 64);
    private Border _header = null!;
    private Border _footer = null!;
    private Button _titleButton = null!;
    private Border _done = null!;
    private readonly VisualSurface _visual = new();
    private readonly WikiSuggestList _wiki = new();
    private readonly ScrollViewer _visualScroll;
    private readonly ScrollViewer _sourceScroll;
    public event Action<string>? ScrollObserved; // opt-in on-device scroll diagnostic
    private readonly StackPanel _sourceColumn;
    public EditorLineNumbers LineNumbers { get; }
    private readonly Border _properties;

    /// <summary>The properties form (aliases, tags and the rest of the frontmatter), above the text in both modes.</summary>
    public PropertiesPanel Properties { get; } = new();
    private readonly TextBlock _propertiesText = new();

    /// <summary>propertiesFor(b) of the open note, as renderProps writes it ("---\ntítulo: …\n---"), or null when the
    /// file is not a note of the vault; the host supplies it.</summary>
    public Func<string, string?>? PropertiesFor { get; set; }
    private readonly Border _toolbarHost = new();
    private readonly StackPanel _markdownTools = new() { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(8, 0) };
    private readonly StackPanel _codeTools = new() { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(10, 0) };
    private Button _visualButton = null!, _sourceButton = null!;
    private Border _segment = null!;
    private CityNote? _note;
    private string _savedContent = string.Empty;
    private bool _saving, _fromVisual, _opening;
    private string _acceptedSourceText = string.Empty;
    private bool _restoringProtectedSource;
    // UC-48: the autosave waits for a pause in typing (each save lists, plans and verifies the vault on
    // Android), but never holds an edit longer than AutosaveMaxWait while typing goes on.
    private readonly DispatcherTimer _autosave = new() { Interval = AutosavePause };
    internal static readonly TimeSpan AutosavePause = TimeSpan.FromMilliseconds(900);
    internal static readonly TimeSpan AutosaveMaxWait = TimeSpan.FromSeconds(3);
    private DateTime _pendingSince;
    private KnowledgeIndex? _index;
    private DocumentStore? _store;
    private string? _currentId;

    public bool SaveOnClose { get; set; }
    public bool HasChanges => _note is not null && !string.Equals(Editor.Text, _savedContent, StringComparison.Ordinal);
    public event Func<CityNote, Task>? SaveRequested;

    // The host projects the persisted state of this exact local content in the current account/vault session.
    internal Func<string, string, AccountNoteStatus>? GetNoteSyncState { get; set; }
    internal Func<string, Task>? RetryNoteSync { get; set; }
    /// <summary>A save of the editor finished and the note is marked saved: its path and the text that was written.</summary>
    public event Action<string, string>? Saved;

    /// <summary>The split pane (editor.split): another note, read only, beside this one.</summary>
    public SplitPane Split { get; } = new();

    /// <summary>state.ratio: the editor's share of the width (.25–.75; the pane gets the rest).</summary>
    public double SplitRatio { get; set; } = .5;
    public EditorMode Mode { get; private set; } = EditorMode.Visual;
    /// <summary>The note's length from which Fonte edits block by block (see <see cref="ShowMode"/>).</summary>
    public const int BlocksFrom = 8000;
    private bool _blocks, _wholeText;
    /// <summary>Fonte by blocks is on (a long Markdown note in Fonte).</summary>
    public bool SourceByBlocks => _blocks;
    // where the text is edited: the block surface (Visual, or Fonte by blocks) or the whole-text box
    private bool OnSurface => Mode == EditorMode.Visual || _blocks;
    /// <summary>"Abrir notas no modo" (Personalização → editor.modoInicial): Visual unless "texto".</summary>
    public bool StartInVisual { get; set; } = true;
    /// <summary>The notes of the open vault (for [[ suggestions and wikilink targets).</summary>
    public Func<IEnumerable<CityNote>>? Notes { get; set; }
    /// <summary>CST-040: the vault's other files (images, PDFs, audio, code…), which [[…]] and ![[…]] also find.</summary>
    public Func<IEnumerable<string>>? Files { get; set; }
    /// <summary>CST-041: opens a file a link points at in the app's viewer.</summary>
    public Func<string, Task>? OpenFile { get; set; }

    /// <summary>The card of a <c>![[destino]]</c> line in the Visual mode (set by the app, which knows the vault).</summary>
    public Func<string, Control?>? EmbedFor { get => _visual.EmbedFor; set => _visual.EmbedFor = value; }

    /// <summary>CST-025: the block times of a note (by path), from its history.</summary>
    public Func<string, Urbe.Core.BlockTimes.Index?>? BlockTimesFor { get; set; }
    /// <summary>UD.prompt / UD.choose of the host.</summary>
    public UrbeDialogs? Dialogs { get; set; }
    public VisualSurface Surface => _visual;

    /// <summary>Draws the note again in Visual (the colours of the tags changed in Personalização).</summary>
    public void RefreshVisual()
    {
        if (_note is not null && OnSurface) _visual.SetText(Editor.Text ?? "");
        if (Pinned.Text is { } pinned && Pinned.SourcePath is { } from) Pinned.Pin(pinned, from);
    }

    /// <summary>"Fixar em painel" (DEC-0045, UC-39): the reference kept at the top of the editor, across notes.</summary>
    public PinnedPanel Pinned { get; } = new();

    /// <summary>The selected text (of the block in Visual, of the text in Fonte), or null.</summary>
    public string? SelectedText
    {
        get
        {
            if (_note is null) return null;
            if (OnSurface) return _visual.SelectedText;
            var all = Editor.Text ?? "";
            int a = Math.Clamp(Math.Min(Editor.SelectionStart, Editor.SelectionEnd), 0, all.Length);
            int b = Math.Clamp(Math.Max(Editor.SelectionStart, Editor.SelectionEnd), 0, all.Length);
            return b > a ? all[a..b] : null;
        }
    }

    /// <summary>Pins the selected text (of the block in Visual, of the text in Fonte), else the whole note.</summary>
    public void PinSelectionOrNote()
    {
        if (_note is null) return;
        var text = SelectedText;
        if (string.IsNullOrWhiteSpace(text)) text = Editor.Text ?? "";
        Pinned.Pin(text, _note.Path);
    }

    /// <summary>
    /// Personalização → Editor and Texto: the text column width, the Fonte font size, the line height factor and the size
    /// of the notes in Visual (--ui-editor-width, --ui-code-size, --ui-editor-line, --ui-editor-size: "Tamanho do texto").
    /// </summary>
    public void ApplyAppearance(double columnWidth, double codeSize, double lineHeight, double? textSize = null)
    {
        Editor.MaxWidth = columnWidth;
        Editor.FontSize = codeSize;
        Editor.LineHeight = codeSize * lineHeight;
        if (_highlight.IsVisible) ColourCode();
        _visual.ApplyText(textSize ?? _visual.TextSize, lineHeight);
        FitReadingColumn();
    }

    public EditorOverlay()
    {
        _visual.AskProgress = ConfigureProgressGuardedAsync;
        _visual.ProgressPending = result => _ = ShowPendingTasksAsync(result);
        Background = UrbeTheme.Brush(UrbeTheme.Bg);
        // top bar, find, toolbar (wide), text, footer, toolbar (narrow: on the last row, right above the soft keyboard)
        RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*,Auto,Auto");
        Editor = new TextBox
        {
            AcceptsReturn = true,
            AcceptsTab = false,
            TextWrapping = TextWrapping.Wrap,
            FontFamily = UrbeTheme.MonoFont,
            FontSize = 15,
            LineHeight = 15 * 1.7,
            Foreground = UrbeTheme.Brush(UrbeTheme.Text, MarkdownReader.BodyInk),
            FontWeight = FontWeight.Normal,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            CaretBrush = UrbeTheme.Brush(UrbeTheme.Accent),
            SelectionBrush = UrbeTheme.Brush(UrbeTheme.Accent, .35),
            SelectionForegroundBrush = UrbeTheme.Brush(UrbeTheme.Text),
            Padding = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            MinHeight = 320
        };
        // 1.8.4: the text column has no box of its own; keep Fluent from adding one on hover/focus.
        foreach (var key in new[] { "TextControlBackground", "TextControlBackgroundPointerOver", "TextControlBackgroundFocused" })
            Editor.Resources[key] = Brushes.Transparent;
        foreach (var key in new[] { "TextControlBorderBrush", "TextControlBorderBrushPointerOver", "TextControlBorderBrushFocused" })
            Editor.Resources[key] = Brushes.Transparent;
        // Fonte shows the Markdown as written; only the semantic references (@Nome) are drawn (ADR-0056)
        Editor.Template = MarkdownTextPresenter.Template(() => false, semanticOnly: true);
        AutomationProperties.SetName(Editor, "Texto da nota");
        EditorInput.ConfigureMultiline(Editor);
        // The source editor must reject changes to system-owned AI attribution before
        // they render or enter the undo/autosave path. This is separate from the save guard.
        Editor.TextChanging += (_, e) =>
        {
            if (_opening || _note is null || _restoringProtectedSource) return;
            // a change from the Visual surface was checked there (its seals come from AiAuthorship)
            if (_fromVisual) { _acceptedSourceText = Editor.Text ?? ""; return; }
            var proposed = Editor.Text ?? "";
            if (!NoteMarks.AllowsUserAuthorshipEdit(_acceptedSourceText, proposed))
            {
                // TextChangingEventArgs has no Cancel property in the shipped Avalonia.
                // Restore the last valid snapshot once, without recursive validation.
                _restoringProtectedSource = true;
                try
                {
                    int caret = Editor.CaretIndex;
                    Editor.Text = _acceptedSourceText;
                    Editor.CaretIndex = Math.Clamp(caret, 0, _acceptedSourceText.Length);
                }
                finally { _restoringProtectedSource = false; }
                _toast.Show("A marca de autoria da IA não pode ser editada ou removida.", TimeSpan.FromSeconds(3));
                return;
            }
            var normalized = NoteMarks.RemoveOrphanedAiMarks(proposed);
            if (!string.Equals(proposed, normalized, StringComparison.Ordinal))
            {
                _restoringProtectedSource = true;
                try
                {
                    int caret = Editor.CaretIndex;
                    Editor.Text = normalized;
                    Editor.CaretIndex = Math.Clamp(caret, 0, normalized.Length);
                }
                finally { _restoringProtectedSource = false; }
            }
            _acceptedSourceText = normalized;
        };
        Editor.TextChanged += (_, _) => { UiStallWatch.Doing("editar uma nota"); OnTextChanged(); KeepSourceCaretSoon(typing: true); };
        // a finger on the text: the keyboard is asked for (explicitly: after Back closed it, Android ignores implicit asks)
        Editor.AddHandler(TappedEvent, (object? _, TappedEventArgs e) =>
        {
            if (e.Pointer.Type == PointerType.Touch && !Editor.IsReadOnly) PlatformInput.ShowKeyboard?.Invoke();
        }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        Editor.PropertyChanged += (_, e) =>
        {
            if (e.Property == TextBox.CaretIndexProperty) UpdateWiki(); // A click/selection must not scroll the page.
            if (e.Property == TextBox.CaretIndexProperty || e.Property == TextBox.SelectionStartProperty || e.Property == TextBox.SelectionEndProperty)
                UpdateActiveTools();
        };
        Editor.AddHandler(KeyDownEvent, (object? _, KeyEventArgs e) => { if (_wiki.HandleKey(e.Key)) e.Handled = true; }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // CST-141: the keys of an editor of code, in a code file (a note keeps the Markdown ones)
        Editor.AddHandler(KeyDownEvent, (object? _, KeyEventArgs e) =>
        {
            if (e.Handled || !IsCode || Editor.IsReadOnly || _wiki.IsOpen) return;
            var mods = e.KeyModifiers & ~KeyModifiers.Shift;
            if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None)
            {
                e.Handled = true;
                ApplyEdit(CodeEditing.NewLine(Editor.Text ?? "", Editor.SelectionStart, Editor.SelectionEnd));
            }
            else if (e.Key == Key.Tab && mods == KeyModifiers.None)
            {
                e.Handled = true;
                ApplyEdit(CodeEditing.Indent(Editor.Text ?? "", Editor.SelectionStart, Editor.SelectionEnd, outdent: e.KeyModifiers.HasFlag(KeyModifiers.Shift)));
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        Editor.AddHandler(TextInputEvent, (object? _, TextInputEventArgs e) =>
        {
            if (e.Handled || !IsCode || Editor.IsReadOnly || e.Text is not { Length: 1 } typed) return;
            // a phone's keyboard sends Enter as a line break of text
            if (typed is "\n" or "\r")
            {
                e.Handled = true;
                ApplyEdit(CodeEditing.NewLine(Editor.Text ?? "", Editor.SelectionStart, Editor.SelectionEnd));
            }
            else if (Editor.SelectionStart == Editor.SelectionEnd && CodeEditing.Closing(Editor.Text ?? "", Editor.CaretIndex, typed[0]) is { } closing)
            {
                e.Handled = true;
                ApplyEdit(closing);
            }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // math/editor.js: Ctrl+M inserts a formula, Ctrl+Shift+M a display formula, with the focus in the text
        AddHandler(KeyDownEvent, (object? _, KeyEventArgs e) =>
        {
            var mod = e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.KeyModifiers.HasFlag(KeyModifiers.Meta);
            // UC-80: Ctrl+Enter on a &Nome&: line asks that agent
            if (mod && e.Key == Key.Enter && _note is not null && AgentAsked is not null && AgentCallAtCaret() is { } call)
            {
                e.Handled = true;
                if (OnSurface) _visual.FinishEdit();
                AgentAsked.Invoke(call);
                return;
            }
            if (!mod || e.KeyModifiers.HasFlag(KeyModifiers.Alt) || e.Key != Key.M || _note is null) return;
            e.Handled = true;
            _ = StartFormulaAsync(e.KeyModifiers.HasFlag(KeyModifiers.Shift));
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _wiki.Chosen += CommitWiki;

        _visual.UserNavigating = () => UserScrolling;
        _visual.UndoRequested += undo => { if (undo) Undo(); else Redo(); };
        _visual.TextEdited += md =>
        {
            // the Visual box never shows seals and composes them with AiAuthorship; this only catches a route that did not
            var current = Editor.Text ?? "";
            if (!_visual.Composing && !NoteMarks.AllowsUserAuthorshipEdit(current, md) && md != AiAuthorship.Attribute(current, md, null))
            {
                _visual.SetText(current);
                _toast.Show("A marca de autoria da IA não pode ser editada ou removida.", TimeSpan.FromSeconds(3));
                return;
            }
            _fromVisual = true;
            if (!string.Equals(Editor.Text, md, StringComparison.Ordinal)) ReplaceSourceText(md);
            _fromVisual = false;
            if (!_restoringHistory) _history.Record(md, Environment.TickCount64);
        };
        _visual.WebLinkTapped += url => OpenWeb?.Invoke(url);
        _visual.WikiLinkTapped += name => _ = FollowLinkAsync(name);
        _visual.PinRequested += text => { if (_note is not null) Pinned.Pin(text, _note.Path); };
        _visual.BlockTimes = () => _note is { } open ? BlockTimesFor?.Invoke(open.Path) : null;
        _visual.ActiveToolsChanged += on => { if (OnSurface) ShowActiveTools(on); };
        _visual.EditingChanged += _ => { if (_visual.IsEditing && IsVisible) SetSelectedEditing(); UpdateChrome(); WritingChanged?.Invoke(); };
        Editor.GotFocus += (_, _) => WritingChanged?.Invoke();
        Editor.LostFocus += (_, _) => WritingChanged?.Invoke();
        _visual.WikiCandidates = Candidates;
        _visual.AskUrl = AskUrlAsync;
        _visual.AskBox = AskBoxAsync;
        _visual.AgentAsked += call => AgentAsked?.Invoke(call);
        _visual.AskComment = comments => Dialogs?.CommentsEditAsync("Comentários", comments) ?? Task.FromResult<CommentChange?>(null);

        AddRow(_header = TopBar(), 0);
        // find-ui.js: the bar is prepended to #editorMain, above #mdToolbar
        // find works on the whole text: while it is used, Fonte is the whole-text box
        FindBar = new EditorFindBar(() => Editor, () => { _wholeText = true; SetMode(EditorMode.Fonte); });
        AddRow(FindBar, 1);
        AddRow(Toolbars(), ToolbarRowTop);
        SizeChanged += (_, e) => PlaceToolbar(e.NewSize.Width);
        // #propertiesBox (base.css + theme.css): above the text in Fonte only; max 720px, 12px below
        _properties = new Border
        {
            BorderBrush = UrbeTheme.Brush("#9c7b45"),
            BorderThickness = new Thickness(3, 0, 0, 0),
            Background = UrbeTheme.Brush("#111b22"),
            CornerRadius = new CornerRadius(5),
            Padding = new Thickness(10, 9),
            Margin = new Thickness(0, 0, 0, 12),
            IsVisible = false,
            Child = _propertiesText
        };
        _propertiesText.Foreground = UrbeTheme.Brush(UrbeTheme.Text3);
        _propertiesText.FontSize = 11;
        _propertiesText.LineHeight = 16.5;
        _propertiesText.TextWrapping = TextWrapping.Wrap;
        // the text column fills the width up to the column size (the textarea is width:100%)
        // CST-141: the colours of code sit under the text, glyph for glyph (the text itself goes transparent over them)
        var codeText = new Grid { Children = { _highlight, Editor } };
        LineNumbers = new EditorLineNumbers(Editor, SourceScroll);
        var numbered = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), Children = { LineNumbers, codeText } };
        Grid.SetColumn(codeText, 1);
        _sourceColumn = new StackPanel { Children = { _properties, numbered, _wiki }, HorizontalAlignment = HorizontalAlignment.Stretch };
        _sourceScroll = Column(_sourceColumn);
        // the properties form is the first thing of the text in either mode, and scrolls away with it
        _visualColumn = new StackPanel { Children = { _visual }, HorizontalAlignment = HorizontalAlignment.Stretch };
        _visualScroll = Column(_visualColumn);
        if (_visualScroll.Content is Border paper) { paper.Background = UrbeTheme.Brush(UrbeTheme.Surface); paper.Padding = new Thickness(28, 12, 28, 160); }
        // the header gives the text room while scrolling down and comes back on the way up; a caret in sight stays in
        // sight when the visible area changes (the keyboard opens), one scrolled away from is left alone
        _visualScroll.ScrollChanged += (_, e) =>
        {
            OnScrolled(_visualScroll, e);
            ScrollObserved?.Invoke("Visual y=" + Math.Round(_visualScroll.Offset.Y) + " viewport=" + Math.Round(_visualScroll.Viewport.Height));
        };
        _sourceScroll.ScrollChanged += (_, e) =>
        {
            LineNumbers.ViewportChanged();
            OnScrolled(_sourceScroll, e);
            ScrollObserved?.Invoke("Fonte y=" + Math.Round(_sourceScroll.Offset.Y) + " viewport=" + Math.Round(_sourceScroll.Viewport.Height));
        };
        _visualScroll.SizeChanged += (_, e) => { if (e.HeightChanged && !HeaderMoving) _visual.KeepCaretAfterResize(e.PreviousSize.Height); };
        _sourceScroll.SizeChanged += (_, e) =>
        {
            if (e.HeightChanged && !HeaderMoving && EditorScrolling.InSight(Editor, _sourceScroll, e.PreviousSize.Height)) KeepSourceCaretSoon(typing: true);
        };
        // #mathDock: the formula bar of Fonte, over the bottom of the text
        MathBar = new MathDock(Editor, () => !OnSurface && IsVisible);
        var text = new Grid { Children = { _sourceScroll, _visualScroll, MathBar, Context, Connections, SemanticInspector } };
        text.SizeChanged += (_, e) => { MathBar.Place(e.NewSize.Width); Context.Place(e.NewSize.Width); Connections.Place(e.NewSize.Width); SemanticInspector.Place(e.NewSize.Width); };
        // one side panel at a time
        Context.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && Context.IsVisible) { Connections.IsVisible = false; SemanticInspector.IsVisible = false; } };
        Connections.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && Connections.IsVisible) { Context.IsVisible = false; SemanticInspector.IsVisible = false; } };
        SemanticInspector.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty && SemanticInspector.IsVisible) { Context.IsVisible = false; Connections.IsVisible = false; } };
        // #urbeSplitPane: another note beside this one, (1 - ratio) of the width (editor/split-ui.js)
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto") };
        body.Children.Add(text);
        SetColumn(Split, 1);
        body.Children.Add(Split);
        // CST-141: the page of an HTML being edited, beside the code when there is room, over it on a phone
        body.Children.Add(LivePane);
        body.SizeChanged += (_, e) => { Split.Width = Math.Round(e.NewSize.Width * (1 - SplitRatio)); PlaceLive(e.NewSize.Width); };
        _body = body;
        Editor.TextChanged += (_, _) => { if (!_opening && (_live || LivePane.BrowserAddress is not null)) LivePane.CodeChanged(); };
        Editor.TextChanged += (_, _) => { if (!_opening) CodeTyped(); };
        _highlightSoon.Tick += (_, _) => ColourCode();
        _sourceInk = Editor.Foreground;
        Context.LineChosen += GoToLine;
        // the source pane (Estudo; DEC-0045, UC-39 "Fixar em painel"): above the text on a phone, beside it on a wide
        // window, with a grip between them that the finger or the mouse drags
        var bodyHost = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*"), ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*") };
        _bodyHost = bodyHost;
        SetColumnSpan(_tabStrip, 3);
        bodyHost.Children.Add(_tabStrip);
        bodyHost.Children.Add(Pinned);
        bodyHost.Children.Add(_sourceGrip);
        bodyHost.Children.Add(body);
        _sourceBody = body;
        BuildSourceGrip();
        Pinned.PropertyChanged += (_, e) => { if (e.Property == IsVisibleProperty) PlaceSource(); };
        bodyHost.SizeChanged += (_, e) => { PlaceSource(); Properties.LimitHeight(e.NewSize.Height); };
        PlaceSource();
        // the form reads and writes the note's text: in Visual the block being written is finished first
        Properties.TextSource = () => { if (OnSurface) { _visual.FinishEdit(); return _visual.Text; } return Editor.Text ?? ""; };
        Properties.Changed += ApplyPropertyText;
        _visual.HideFrontmatter = true;
        AddRow(bodyHost, 3);
        AddRow(_footer = Footer(), 4);
        // CST-143: what the bottom of the editor holds (footer, the toolbar over the keyboard), for the floating menu
        foreach (var bottom in new Control[] { _footer, _toolbarHost })
            bottom.PropertyChanged += (_, e) => { if (e.Property == BoundsProperty || e.Property == IsVisibleProperty) RaiseBottomChrome(); };
        // saving errors and short notices: a discreet toast over the text, never a dialog (UX.md P3)
        SetRowSpan(_toast, 6);
        Children.Add(_toast);
        _autosave.Tick += async (_, _) => await AutosaveTickAsync();
        ApplyOptions(null, null);
        ShowMode(EditorMode.Visual);
    }

    private ScrollViewer? SourceScroll() => _sourceScroll;

    // ------------------------------------------------------------------ source pane (Estudo)

    private Grid _bodyHost = null!;
    private Control _sourceBody = null!;
    private readonly Border _sourceGrip = new() { IsVisible = false, Background = Brushes.Transparent };
    private readonly Border _gripPill = new() { CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    /// <summary>The share of the editor the source pane takes (its height on a phone, its width when wide).</summary>
    public double SourceShare { get; private set; } = .45;
    /// <summary>The source pane sits beside the text (a wide window) rather than above it.</summary>
    public bool SourceBeside => _bodyHost.Bounds.Width >= 900;
    private double? _gripFrom;
    private double _shareFrom;

    private void BuildSourceGrip()
    {
        _gripPill.Background = UrbeTheme.Brush(UrbeTheme.Line2);
        _sourceGrip.Child = _gripPill;
        AutomationProperties.SetName(_sourceGrip, "Divisória entre a fonte e a nota");
        _sourceGrip.PointerPressed += (_, e) =>
        {
            _gripFrom = SourceBeside ? e.GetPosition(_bodyHost).X : e.GetPosition(_bodyHost).Y;
            _shareFrom = SourceShare;
            e.Pointer.Capture(_sourceGrip);
            e.Handled = true;
        };
        _sourceGrip.PointerMoved += (_, e) =>
        {
            if (_gripFrom is not { } from) return;
            var size = SourceBeside ? _bodyHost.Bounds.Width : _bodyHost.Bounds.Height - _tabStrip.Bounds.Height;
            if (size <= 0) return;
            var at = SourceBeside ? e.GetPosition(_bodyHost).X : e.GetPosition(_bodyHost).Y;
            SetSourceShare(_shareFrom + (at - from) / size);
        };
        _sourceGrip.PointerReleased += (_, e) => { _gripFrom = null; e.Pointer.Capture(null); };
        _sourceGrip.PointerCaptureLost += (_, _) => _gripFrom = null;
    }

    /// <summary>How much of the editor the source takes, kept between 20 % and 80 % so neither side vanishes.</summary>
    public void SetSourceShare(double share)
    {
        SourceShare = Math.Clamp(share, .2, .8);
        PlaceSource();
    }

    private void PlaceSource()
    {
        bool shown = Pinned.IsVisible;
        _sourceGrip.IsVisible = shown;
        bool beside = SourceBeside;
        var height = Math.Max(0, _bodyHost.Bounds.Height - _tabStrip.Bounds.Height);
        var width = _bodyHost.Bounds.Width;
        Pinned.MaxHeight = double.PositiveInfinity;
        if (beside)
        {
            SetRow(Pinned, 1); SetRowSpan(Pinned, 3); SetColumn(Pinned, 0); SetColumnSpan(Pinned, 1);
            SetRow(_sourceGrip, 1); SetRowSpan(_sourceGrip, 3); SetColumn(_sourceGrip, 1); SetColumnSpan(_sourceGrip, 1);
            SetRow(_sourceBody, 1); SetRowSpan(_sourceBody, 3); SetColumn(_sourceBody, 2); SetColumnSpan(_sourceBody, 1);
            Pinned.Height = double.NaN;
            Pinned.Width = shown && width > 0 ? Math.Round(width * SourceShare) : double.NaN;
            _sourceGrip.Width = 12; _sourceGrip.Height = double.NaN;
            _sourceGrip.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.SizeWestEast);
            _gripPill.Width = 4; _gripPill.Height = 40;
        }
        else
        {
            SetRow(Pinned, 1); SetRowSpan(Pinned, 1); SetColumn(Pinned, 0); SetColumnSpan(Pinned, 3);
            SetRow(_sourceGrip, 2); SetRowSpan(_sourceGrip, 1); SetColumn(_sourceGrip, 0); SetColumnSpan(_sourceGrip, 3);
            SetRow(_sourceBody, 3); SetRowSpan(_sourceBody, 1); SetColumn(_sourceBody, 0); SetColumnSpan(_sourceBody, 3);
            Pinned.Width = double.NaN;
            Pinned.Height = shown && height > 0 ? Math.Round(height * SourceShare) : double.NaN;
            // a finger needs room to grab it: 24 dp of touch, a 4 dp pill drawn
            _sourceGrip.Height = 24; _sourceGrip.Width = double.NaN;
            _sourceGrip.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.SizeNorthSouth);
            _gripPill.Width = 40; _gripPill.Height = 4;
        }
        Pinned.Beside = beside;
    }

    /// <summary>The height of the controls along the bottom edge (footer and the toolbar when it sits there).</summary>
    public double BottomChrome =>
        (_footer is { IsVisible: true } ? _footer.Bounds.Height : 0) +
        (ToolbarAtBottom && _toolbarHost.IsVisible ? _toolbarHost.Bounds.Height : 0);

    public event Action? BottomChromeChanged;

    /// <summary>Someone is writing: a Visual block is open or the Fonte text has the focus (the keyboard is up).</summary>
    public bool Writing => IsVisible && (_visual.IsEditing || !OnSurface && Editor.IsFocused);
    public event Action? WritingChanged;
    private double _bottomChrome = -1;

    private void RaiseBottomChrome()
    {
        var now = BottomChrome;
        if (Math.Abs(now - _bottomChrome) < .5) return;
        _bottomChrome = now;
        BottomChromeChanged?.Invoke();
    }

    public TextBox Editor { get; }
    public event EventHandler? Closed;

    /// <summary>Just before Voltar or the last tab's × hide the editor (UC-69: its leave animation).</summary>
    public event Action? Leaving;

    /// <summary>A note was opened in the editor (by any way: Notas, a search, a link, a tab).</summary>
    public event Action<string>? Shown;

    /// <summary>The formula pane (math/editor.js openPane) the host shows: the LaTeX, whether it is a display formula and
    /// whether an existing one is edited in, the answer out.</summary>
    public Func<string, bool, bool, Task<FormulaPane.Result?>>? AskFormula
    {
        get => _askFormula;
        set { _askFormula = value; _visual.AskFormula = value; }
    }
    private Func<string, bool, bool, Task<FormulaPane.Result?>>? _askFormula;

    /// <summary>
    /// startFormula (∑ in the bar, Ctrl+M; Ctrl+Shift+M for a display formula): in the Visual mode the pane opens; in Fonte
    /// the snippet goes in at the selection, $…$ or, on its own lines, $$ … $$, with the caret where the formula goes.
    /// </summary>
    public async Task StartFormulaAsync(bool block)
    {
        if (_readOnly) return;
        if (_note is null) return;
        if (OnSurface)
        {
            if (AskFormula is { } ask) await _visual.FormulaAsync((t, b) => ask(t, b, false), block);
            return;
        }
        var text = Editor.Text ?? "";
        var (a, b) = VisualSurface.Range(Editor);
        var txt = text[a..b];
        var pre = block && a > 0 && text[a - 1] != '\n' ? "\n" : "";
        var sn = MathEditing.Snippet(block ? pre + "$$\n" + (txt.Length > 0 ? txt : "●") + "\n$$\n" : "$" + (txt.Length > 0 ? txt : "●") + "$");
        ApplyEdit(new LegacyEditorTools.TextEdit(text[..a] + sn.Text + text[b..], a + sn.Caret, a + sn.Caret));
    }

    /// <summary>The formula bar of Fonte (math/editor.js #mathDock).</summary>
    public MathDock MathBar { get; }

    /// <summary>"Estrutura e backlinks" (editor/chrome.js .uec-context).</summary>
    public EditorContextPanel Context { get; } = new();

    /// <summary>"Conexões": the local graph of the note (UC-71, ADD-0029).</summary>
    public ConnectionsPanel Connections { get; } = new();

    /// <summary>"Inspetor semântico": identity, value, consumers and diagnostics of an @Nome (read-only, ADR-0056).</summary>
    public SemanticInspectorPanel SemanticInspector { get; } = new();

    /// <summary>The outline's tap: the caret at the start of that line of the text, focused.</summary>
    /// <summary>The one note a link's name means: its path, its name, or one of its aliases (null when none or several).</summary>
    private static CityNote? LinkTarget(string name, List<CityNote> all)
    {
        var exact = all.FirstOrDefault(n => string.Equals(n.Path, name, StringComparison.Ordinal) || string.Equals(n.Path, name + ".md", StringComparison.Ordinal));
        if (exact is not null) return exact;
        var named = all.Where(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (named.Count > 0) return named.Count == 1 ? named[0] : null;
        var aliased = all.Where(n => NoteProperties.AliasesOf(n.Content).Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase))).ToList();
        return aliased.Count == 1 ? aliased[0] : null;
    }

    /// <summary>The heading or block a link names, in the note open (the caret there and, in Visual, its block on screen).</summary>
    public bool RevealFragment(string fragment)
    {
        if (EmbedFragments.LineOf(Editor.Text ?? "", fragment) is not { } line) return false;
        GoToLine(line);
        return true;
    }

    /// <summary>The caret at a line of the note open (and, in Visual, its block on screen).</summary>
    public void RevealLine(int line) => GoToLine(line);

    private void GoToLine(int line)
    {
        var text = Editor.Text ?? "";
        int pos = 0;
        for (int i = 1; i < line && pos <= text.Length; i++)
        {
            int nl = text.IndexOf('\n', pos);
            if (nl < 0) { pos = text.Length; break; }
            pos = nl + 1;
        }
        pos = Math.Min(pos, text.Length);
        Editor.SelectionStart = Editor.SelectionEnd = Editor.CaretIndex = pos;
        // in Visual the block of that line comes on screen too (the outline and the links to a heading)
        if (OnSurface) _visual.RevealOffset(pos);
        if (KeyboardFocusPolicy.AutoFocusOnOpen(OperatingSystem.IsAndroid()) && !OnSurface) Editor.Focus();
    }

    /// <summary>"Localizar e substituir" (ui.find.open, Ctrl+F).</summary>
    public EditorFindBar FindBar { get; }

    // ------------------------------------------------------------------ open / close

    /// <summary>Opens a note fresh (from Notas, a search…): the trail of followed links starts over.</summary>
    public void Open(CityNote note)
    {
        UiStallWatch.Doing("abrir uma nota");
        if (IsVisible && _note is not null && ConfirmEmbeddedAtlasExitAsync is { } confirm)
        {
            var canLeave = confirm();
            if (canLeave.IsCompletedSuccessfully)
            {
                if (!canLeave.Result) return;
            }
            else { _ = OpenAfterAtlasGuardAsync(note, canLeave); return; }
        }
        OpenDirect(note);
    }

    private async Task OpenAfterAtlasGuardAsync(CityNote note, Task<bool> guard)
    {
        if (!await guard) return;
        OpenDirect(note);
    }

    /// <summary>
    /// CST-144: direct navigation (Explorer, search, recent notes) must use the same
    /// verified leave/save path as following links. Keep navigation immediate; a failed
    /// background save is retained by SaveLeftAsync for recovery, not discarded by Show.
    /// </summary>
    private void OpenDirect(CityNote note)
    {
        if (IsVisible && _note is { } current)
        {
            // A stale list/search snapshot of the same file must not overwrite a draft.
            if (current.Path == note.Path && HasChanges) return;
            // the same note with the same text (a list, a search, a refresh after a write elsewhere): the person keeps
            // writing where they are; nothing is drawn again, the box and the keyboard stay
            if (current.Path == note.Path && string.Equals(note.Content.Replace("\r\n", "\n"), (Editor.Text ?? "").Replace("\r\n", "\n"), StringComparison.Ordinal)) return;
            // the same note changed elsewhere (the Assistente wrote it, links were renamed): shown again, with the block
            // being written still written and the Fonte caret where it was, when their text is still there
            if (current.Path == note.Path && IsVisible)
            {
                var resume = _visual.Snapshot();
                var caret = Editor.CaretIndex;
                var wasFonte = !OnSurface && Editor.IsFocused;
                var offset = (OnSurface ? _visualScroll : _sourceScroll).Offset;
                Show(note);
                (OnSurface ? _visualScroll : _sourceScroll).Offset = offset;
                if (OnSurface && resume is not null) _visual.Resume(resume);
                else if (wasFonte) { Editor.CaretIndex = Math.Clamp(caret, 0, (Editor.Text ?? "").Length); Editor.Focus(); }
                return;
            }
            _ = LeaveCurrentAsync();
        }
        _trail.Clear();
        Show(note);
    }

    /// <summary>Before replacing a note, this guard handles unsaved interactive Atlas Map embeds.</summary>
    public Func<Task<bool>>? ConfirmEmbeddedAtlasExitAsync { get; set; }

    private async Task<bool> CanLeaveAtlasAsync() =>
        ConfirmEmbeddedAtlasExitAsync is not { } confirm || await confirm();


    /// <summary>
    /// Notes left by following a [[link]] or a backlink, most recent on top. The 1.8.4 always closed the editor on
    /// Voltar; here Voltar walks this trail back first and only closes when it is empty (DEC-0045, UC-37).
    /// </summary>
    private readonly Stack<string> _trail = new();

    /// <summary>How many notes Voltar goes back through before closing.</summary>
    public int TrailDepth => _trail.Count;

    /// <summary>Creates the note a [[link]] names when it does not exist yet (DEC-0045, UC-37): the host writes it to
    /// the vault and returns it without opening it, or null when it could not.</summary>
    public Func<string, Task<CityNote?>>? CreateLinked { get; set; }

    /// <summary>CST-021: asks for a name and creates a note in the open note's folder (not opened; null when cancelled).</summary>
    public Func<Task<CityNote?>>? CreateHere { get; set; }

    /// <summary>
    /// CST-021: "Nova nota" from inside the editor — the note is created next to the open one, written to the vault, and
    /// opened with the current one on the trail (Voltar comes back). Cancelling the name leaves no file.
    /// </summary>
    public async Task NewNoteHereAsync()
    {
        if (CreateHere is null || _note is null) return;
        if (!await CanLeaveAtlasAsync()) return;
        if (await CreateHere() is not { } made) return;
        var saving = LeaveCurrentAsync();
        Go(made);
        await saving;
    }

    /// <summary>Follows a link or a backlink to <paramref name="target"/>: saves the open note, remembers it and opens the target.</summary>
    public async Task NavigateAsync(CityNote target)
    {
        if (!await CanLeaveAtlasAsync()) return;
        var saving = LeaveCurrentAsync();
        Go(target);
        await saving;
    }

    /// <summary>Notes Voltar went back from, for Avançar (editor.forward); following a new link clears it.</summary>
    private readonly Stack<string> _forward = new();

    /// <summary>Avançar is possible.</summary>
    public bool CanForward => _forward.Count > 0;

    /// <summary>editor.forward: the note Voltar left, if it still exists.</summary>
    public async Task ForwardAsync()
    {
        if (!await CanLeaveAtlasAsync()) return;
        var saving = LeaveCurrentAsync();
        var notes = Notes?.Invoke().ToList() ?? [];
        while (_forward.TryPop(out var path))
        {
            if (notes.FirstOrDefault(n => n.Path == path) is not { } next) continue;
            if (_note is { } current) _trail.Push(current.Path);
            Show(next);
            break;
        }
        await saving;
    }

    /// <summary>editor.undo / editor.redo: of the text being edited (Fonte, or the block in Visual).</summary>
    public void Undo()
    {
        if (!OnSurface) Editor.Undo();
        else HistoryStep(undo: true);
    }

    public void Redo()
    {
        if (!OnSurface) Editor.Redo();
        else HistoryStep(undo: false);
    }

    // Visual's undo is the note's, across blocks (a block's box only knew its own edits since it opened)
    private readonly EditHistory _history = new();
    private bool _restoringHistory;

    /// <summary>Whether Visual has something to undo / redo (tests, the bar).</summary>
    public bool CanUndoVisual => _history.CanUndo;
    public bool CanRedoVisual => _history.CanRedo;

    private void HistoryStep(bool undo)
    {
        if (ReadOnly || _note is null) return;
        // the note may have changed outside Visual (Fonte, a form): that is a step of its own first
        _history.Record((Editor.Text ?? "").Replace("\r\n", "\n"), Environment.TickCount64, group: false);
        if ((undo ? _history.Undo() : _history.Redo()) is not { } step) return;
        _restoringHistory = true;
        try
        {
            _fromVisual = true;
            ReplaceSourceText(step.Text);
            _fromVisual = false;
            _visual.Restore(step.Text, step.Caret);
        }
        finally { _fromVisual = false; _restoringHistory = false; }
    }

    private void Go(CityNote target)
    {
        _forward.Clear();
        if (_note is { } current && current.Path != target.Path) _trail.Push(current.Path);
        Show(target.Path == _note?.Path ? Current! : target);
    }

    /// <summary>AbnerCruz/Urbe#51: closes the editor (the note is saved on the way) without going back through the trail.</summary>
    public Task CloseToHomeAsync()
    {
        _trail.Clear();
        _forward.Clear();
        return BackAsync();
    }

    /// <summary>Voltar: the previous note of the trail, or closes back to where the editor was opened from.</summary>
    public async Task BackAsync()
    {
        if (_early is { } early)
        {
            // nothing was edited: the editor closes, and the folder's reading does not bring it back
            _early = early with { Dismissed = true };
            Leaving?.Invoke();
            IsVisible = false;
            _note = null;
            return;
        }
        if (!await CanLeaveAtlasAsync()) return;
        var saving = LeaveCurrentAsync();
        var notes = Notes?.Invoke().ToList() ?? [];
        while (_trail.TryPop(out var path))
        {
            if (notes.FirstOrDefault(n => n.Path == path) is { } previous)
            {
                if (_note is { } current) _forward.Push(current.Path);
                Show(previous);
                await saving;
                return;
            }
        }
        if (Editor.IsFocused || _visual.IsKeyboardFocusWithin) FinishWriting();
        // the Explorer is back at once; the note finishes saving behind it
        Leaving?.Invoke();
        if (_live || LivePane.BrowserAddress is not null) { _live = false; LivePane.Close(); }
        IsVisible = false;
        Closed?.Invoke(this, EventArgs.Empty);
        await saving;
    }

    /// <summary>
    /// Leaving the open note never waits on the screen (UX.md P2): the edit is saved — through the same verified path —
    /// while the next note or the Explorer is already showing. The task ends when the save does (the host and tests can
    /// wait for it). A save that fails keeps the text: the note shows it again, still to be saved, and a toast offers to
    /// try again.
    /// </summary>
    private Task LeaveCurrentAsync()
    {
        _visual.FinishEdit();
        _autosave.Stop();
        if (!SaveOnClose || !HasChanges || Current is not { } note) return Task.CompletedTask;
        var previous = _savedContent;
        // A fast reopen can happen before the asynchronous save completes. Keep
        // this snapshot reachable by identity until the outstanding write ends.
        _leaving[note.Path] = (note, previous);
        return SaveLeftAsync(note, previous);
    }

    private async Task SaveLeftAsync(CityNote note, string previous)
    {
        try
        {
            if (await SaveSnapshotAsync(note)) return;
            // The newest unsaved text survives even when navigation already switched notes.
            if (!_failed.ContainsKey(note.Path)) _failed[note.Path] = (note, previous);
            else _failed[note.Path] = (note, _failed[note.Path].Previous);
        }
        finally
        {
            // Do not remove the newer draft when two leave-saves overlap for one path.
            if (_leaving.TryGetValue(note.Path, out var pending) && ReferenceEquals(pending.Note, note))
                _leaving.Remove(note.Path);
        }
    }

    /// <summary>In-flight snapshots: only for restoring a note reopened before its save completes.</summary>
    private readonly Dictionary<string, (CityNote Note, string Previous)> _leaving = new(StringComparer.Ordinal);

    /// <summary>Notes whose last save failed after the editor left them: their text and the text the vault still has.</summary>
    private readonly Dictionary<string, (CityNote Note, string Previous)> _failed = new(StringComparer.Ordinal);

    /// <summary>Notes whose text is not in the vault yet (a save failed after leaving them).</summary>
    public IReadOnlyCollection<string> UnsavedNotes => _failed.Keys;

#if NUMA_IDENTITY_PILOT
    internal bool CanSwitchAccountVault => !_saving && _leaving.Count == 0 && _failed.Count == 0;

    // CloseToHome hides a document for quick reopening. A different vault must not reuse it,
    // even when the new folder contains a note with exactly the same path.
    internal void ForgetAccountDocument()
    {
        if (!CanSwitchAccountVault || IsVisible) throw new InvalidOperationException("Gravação de nota em andamento.");
        _autosave.Stop();
        _trail.Clear();
        _forward.Clear();
        _note = null;
        _savedContent = "";
        Editor.Text = "";
        RestoreSession([], null);
        RefreshNoteSyncStatus();
    }
#endif

    /// <summary>"Tentar de novo": saves again the notes whose save failed (the open one included).</summary>
    public async Task RetrySavesAsync()
    {
        foreach (var (path, (note, _)) in _failed.ToList())
        {
            if (path == _note?.Path) continue;
            if (await SaveSnapshotAsync(note)) _failed.Remove(path);
        }
        if (_note is not null && HasChanges) await SaveAsync();
    }

    /// <summary>A save failed while the editor was closed: the host shows it (message), with "Tentar de novo".</summary>
    public event Action<string>? SaveFailed;

    private void Show(CityNote note)
    {
        _opening = true;
        _statsUpdate.Stop();
        _edited = false;
        _autosave.Stop();
        _saveError = null;
        // a note whose save failed comes back with the text that was not saved, still pending
        var pendingFrom = (string?)null;
        if (_leaving.TryGetValue(note.Path, out var inFlight))
        {
            // A newer leave-save may be waiting while an older one has failed.
            // The latest in-flight draft takes precedence over that older recovery copy.
            note = note with { Content = inFlight.Note.Content };
            pendingFrom = inFlight.Previous;
        }
        else if (_failed.Remove(note.Path, out var failed)) { note = note with { Content = failed.Note.Content }; pendingFrom = failed.Previous; }
        _note = note;
        _contextPlace = null;
        _acceptedSourceText = note.Content;
        _savedContent = pendingFrom ?? note.Content;
        ShowHeader(animate: false);
        _title.Text = CanVisual(note.Path) ? System.IO.Path.GetFileNameWithoutExtension(note.Path) : System.IO.Path.GetFileName(note.Path);
        _propertiesShown = _selectedEdit = _createdAppearance = false; Properties.Expand(false);
        RestoreSelectedPaper(); PlaceSwitch(); SelectedEditChromeChanged?.Invoke();
        TouchTab(note.Path);
        Shown?.Invoke(note.Path);
        Editor.Text = note.Content;
        _history.Reset(note.Content.Replace("\r\n", "\n"));
        _opening = false;
        RebuildIndex();
        var canVisual = CanVisual(note.Path);
        PlaceSwitch();
        _wholeText = false;
        ShowMode(canVisual && StartInVisual ? EditorMode.Visual : EditorMode.Fonte);
        ApplyCodeSwitch();
        ColourCode();
        UpdateChrome();
        UpdateStatus(changed: false);
        RefreshProperties();
        IsVisible = true;
        if (pendingFrom is not null) ScheduleAutosave();
        // Focus after the overlay is laid out; on Android this brings up the soft keyboard (Fonte; Visual edits on tap).
        if (KeyboardFocusPolicy.AutoFocusOnOpen(OperatingSystem.IsAndroid()) && !OnSurface) Dispatcher.UIThread.Post(FocusSource, DispatcherPriority.Loaded);
    }

    /// <summary>The Fonte text gets the focus and the phone's keyboard comes up (a focus set by the app does not always bring it).</summary>
    private void FocusSource()
    {
        if (!IsVisible || OnSurface || !KeyboardFocusPolicy.AutoFocusOnOpen(OperatingSystem.IsAndroid())) return;
        Editor.Focus();
        PlatformInput.ShowKeyboard?.Invoke();
    }

    /// <summary>The title was tapped: the host renames the note (renomearNota).</summary>
    public event Action? RenameRequested;

    /// <summary>The "Mais ações" button (v23 overflow): the host shows the note's menu.</summary>
    public event Func<EditorOverlay, Task>? MoreRequested;

    /// <summary>The Assistente button of the top bar (owner, UC-48: "não está com o botão da IA").</summary>

    /// <summary>UC-80: an agent's suggestion shown in the note (in Visual), or null to take it away.</summary>
    public void ShowSuggestion(VisualSurface.Suggestion? suggestion)
    {
        if (suggestion is not null && !OnSurface) SetMode(EditorMode.Visual);
        _visual.ShowSuggestion(suggestion);
    }

    /// <summary>The suggestion shown in the note now, or null.</summary>
    public VisualSurface.Suggestion? Suggestion => _visual.ShownSuggestion;

    /// <summary>UC-80: a <c>&amp;Nome&amp;:</c> line of the note asked its agent (the line's button, or Ctrl+Enter on it).</summary>
    public event Action<NoteMarks.AgentCall>? AgentAsked;

    /// <summary>The request line under the caret (Fonte, or the block being edited in Visual), or null.</summary>
    private NoteMarks.AgentCall? AgentCallAtCaret()
    {
        var text = Editor.Text ?? "";
        int? caret = OnSurface ? _visual.SourceCaret : Editor.CaretIndex;
        return caret is { } at ? NoteMarks.AgentCalls(text).FirstOrDefault(c => at >= c.Start && at <= c.Start + c.Length) : null;
    }

    /// <summary>The open note's file was renamed (renomearNota → v21RefreshEditorChrome): the same text,
    /// what was saved and the editor state are kept; only its path and the title change.</summary>
    public void Renamed(string path)
    {
        if (_note is null) return;
        var index = _tabs.IndexOf(_note.Path);
        if (index >= 0) _tabs[index] = path;
        if (_activeTabPath == _note.Path) _activeTabPath = path;
        _note = _note with { Path = path };
        _title.Text = System.IO.Path.GetFileName(path);
        RebuildIndex();
        var canVisual = CanVisual(path);
        PlaceSwitch();
        if (!canVisual && OnSurface) ShowMode(EditorMode.Fonte);
        ApplyCodeSwitch();
        UpdateChrome();
        UpdateStatus(changed: HasChanges);
        RenderTabs();
        TabsChanged?.Invoke();
    }

    // ------------------------------------------------------------------ tabs (v21OpenTabs)

    /// <summary>Explicit workspace slots. Ordinary navigation replaces the active slot.</summary>
    private readonly List<string> _tabs = [];
    private string? _activeTabPath;
    private readonly Grid _tabStrip = new() { ColumnDefinitions = new ColumnDefinitions("*,Auto"), IsVisible = false };
    private readonly StackPanel _tabRow = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(4, 0) };
    private readonly ScrollViewer _tabBar = new()
    {
        HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto,
        VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
    };

    /// <summary>The open tabs (tests and the host).</summary>
    public IReadOnlyList<string> Tabs => _tabs;
    public event Action? NewTabRequested;
    public event Action? TabsChanged;

    /// <summary>editor.session.restore: the tabs of a session (the existing notes), the active one shown.</summary>
    public void RestoreSession(IReadOnlyList<string> tabs, string? active)
    {
        var notes = Notes?.Invoke().ToList() ?? [];
        if (IsVisible && HasChanges) _ = LeaveCurrentAsync();
        _tabs.Clear();
        _activeTabPath = null;
        foreach (var t in tabs) if (notes.Any(n => n.Path == t) && !_tabs.Contains(t)) _tabs.Add(t);
        var show = notes.FirstOrDefault(n => n.Path == active) ?? notes.FirstOrDefault(n => n.Path == _tabs.LastOrDefault());
        _activeTabPath = show?.Path;
        if (EndEarly() is { } early)
        {
            // the person closed it while the folder was read: it stays closed
            if (early.Dismissed) { RenderTabs(); return; }
            // the note shown at once is the vault's: it becomes editable where it is (caret, scroll and mode kept)
            if (show is not null && early.Path == show.Path && string.Equals(show.Content, Editor.Text, StringComparison.Ordinal))
            {
                _note = show;
                _savedContent = _acceptedSourceText = show.Content;
                TouchTab(show.Path);
                RebuildIndex();
                RefreshProperties();
                UpdateChrome();
                UpdateStatus(changed: false);
                return;
            }
        }
        if (show is null) { RenderTabs(); return; }
        IsVisible = true;
        Show(show);
    }

    // ------------------------------------------------------------------ the last note before the folder is read

    private (string Path, bool ReadOnlyBefore, bool Dismissed)? _early;

    /// <summary>The note shown before the folder is read (read only until then).</summary>
    public bool ShowingEarly => _early is not null;

    /// <summary>
    /// The opening's last note, read alone before the whole folder (FeaturesCheck: "abertura imediata"). It is seen and
    /// scrolled at once; it is not edited, and nothing is saved from it, until the folder is read and the note is the
    /// vault's (<see cref="RestoreSession"/>).
    /// </summary>
    public void ShowEarly(CityNote note)
    {
        if (IsVisible || _note is not null) return;
        var before = ReadOnly;
        Show(note);
        ReadOnly = true;
        _early = (note.Path, before, false);
        Notify("Abrindo a pasta… a nota já pode ser lida.");
    }

    /// <summary>Ends the early note: what it was, or null when there was none.</summary>
    private (string Path, bool ReadOnlyBefore, bool Dismissed)? EndEarly()
    {
        if (_early is not { } early) return null;
        _early = null;
        ReadOnly = early.ReadOnlyBefore;
        return early;
    }

    /// <summary>The folder could not be read: the note shown at once goes away.</summary>
    public void CancelEarly()
    {
        if (EndEarly() is null) return;
        IsVisible = false;
        _note = null;
        Editor.Text = "";
    }

    /// <summary>Reuse the active slot; only OpenInNewTabAsync adds an extra slot.</summary>
    private void TouchTab(string path)
    {
        if (Notes?.Invoke().Select(n => n.Path).ToHashSet(StringComparer.Ordinal) is { } existing)
            _tabs.RemoveAll(t => t != path && !existing.Contains(t));
        if (!_tabs.Contains(path))
        {
            var slot = _activeTabPath is { } active ? _tabs.IndexOf(active) : -1;
            if (slot >= 0) _tabs[slot] = path;
            else _tabs.Add(path);
        }
        _activeTabPath = path;
        RenderTabs();
    }

    /// <summary>
    /// The tab strip shows only when there is more than one tab: with a single note it would only take a row of the
    /// phone's screen. Tabs are flat (name, × on the active one), the active one underlined, like a mobile browser's;
    /// the whole tab is the touch target. "Nova aba" lives in the editor's menu and at the end of the strip.
    /// </summary>
    private void RenderTabs()
    {
        _tabBar.Content ??= _tabRow;
        if (_tabStrip.Children.Count == 0)
        {
            _tabStrip.Children.Add(_tabBar);
            var add = new Button
            {
                Content = UrbeTheme.Icon(UrbeTheme.Icons.Plus, 16, UrbeTheme.Text2),
                MinWidth = 44, MinHeight = TabHeight, Padding = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                Background = Brushes.Transparent, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(0)
            };
            AutomationProperties.SetName(add, "Abrir nova aba");
            ToolTip.SetTip(add, "Abrir nova aba");
            add.Click += (_, _) => NewTabRequested?.Invoke();
            SetColumn(add, 1);
            _tabStrip.Children.Add(add);
            _tabStrip.Children.Add(new Border
            {
                Height = 1, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false,
                Background = UrbeTheme.Brush(UrbeTheme.Line), [Grid.ColumnSpanProperty] = 2
            });
        }
        _tabRow.Children.Clear();
        foreach (var path in _tabs)
        {
            bool active = path == _note?.Path;
            var tab = path;
            var label = new TextBlock
            {
                Text = System.IO.Path.GetFileNameWithoutExtension(path), FontFamily = UrbeTheme.UiFont, FontSize = 13, MaxWidth = 140,
                FontWeight = active ? FontWeight.SemiBold : FontWeight.Normal, TextTrimming = TextTrimming.CharacterEllipsis,
                Foreground = UrbeTheme.Brush(active ? UrbeTheme.Text : UrbeTheme.Text3), VerticalAlignment = VerticalAlignment.Center
            };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { label } };
            if (active)
            {
                var close = new Button
                {
                    Content = UrbeTheme.Icon(UrbeTheme.Icons.CloseUi, 11, UrbeTheme.Text2, 2),
                    Width = 32, Height = TabHeight, Padding = new Thickness(0), Margin = new Thickness(0, 0, -8, 0),
                    Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                    HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
                };
                ToolTip.SetTip(close, "Fechar aba");
                AutomationProperties.SetName(close, "Fechar aba " + System.IO.Path.GetFileName(path));
                close.Click += async (_, e) => { e.Handled = true; await CloseTabAsync(tab); };
                row.Children.Add(close);
            }
            var button = new Button
            {
                Content = row, MinHeight = TabHeight, Padding = new Thickness(14, 0, active ? 8 : 14, 0),
                Background = Brushes.Transparent, CornerRadius = new CornerRadius(0),
                BorderBrush = UrbeTheme.Brush(active ? UrbeTheme.Accent : UrbeTheme.Line, active ? 1 : 0),
                BorderThickness = new Thickness(0, 0, 0, active ? 2 : 0),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            Avalonia.Automation.AutomationProperties.SetName(button, "Aba " + System.IO.Path.GetFileName(path));
            button.Click += async (_, _) => await SwitchTabAsync(tab);
            _tabRow.Children.Add(button);
        }
        _tabStrip.IsVisible = _tabs.Count > 1;
    }

    private const double TabHeight = 40;

    /// <summary>The explicit new-tab action, using the same leave/save/recovery pipeline as navigation.</summary>
    public async Task OpenInNewTabAsync(string path)
    {
        if (!await CanLeaveAtlasAsync()) return;
        if (Notes?.Invoke().FirstOrDefault(n => n.Path == path) is not { } note) return;
        if (_tabs.Contains(path)) { await SwitchTabAsync(path); return; }
        var saving = LeaveCurrentAsync();
        _tabs.Add(path);
        _trail.Clear();
        Show(note);
        await saving;
    }

    /// <summary>A tab tapped: the open note is saved, then the tab's note opens.</summary>
    public async Task SwitchTabAsync(string path)
    {
        if (path == _note?.Path || !await CanLeaveAtlasAsync()) return;
        if (Notes?.Invoke().FirstOrDefault(n => n.Path == path) is not { } note) { _tabs.Remove(path); RenderTabs(); return; }
        var saving = LeaveCurrentAsync();
        _trail.Clear();
        Show(note);
        await saving;
    }

    /// <summary>× of a tab: it closes; if it was the open note, the last tab opens, or the editor closes when none is left.</summary>
    public async Task CloseTabAsync(string path)
    {
        if (path == _note?.Path && !await CanLeaveAtlasAsync()) return;
        if (path != _note?.Path)
        {
            _tabs.Remove(path);
            RenderTabs();
            TabsChanged?.Invoke();
            return;
        }
        var saving = LeaveCurrentAsync();
        _tabs.Remove(path);
        var notes = Notes?.Invoke().ToList() ?? [];
        while (_tabs.Count > 0)
        {
            var next = _tabs[^1];
            if (notes.FirstOrDefault(n => n.Path == next) is { } note) { _trail.Clear(); Show(note); await saving; return; }
            _tabs.RemoveAt(_tabs.Count - 1);
        }
        RenderTabs();
        _activeTabPath = null;
        TabsChanged?.Invoke();
        Leaving?.Invoke();
        IsVisible = false;
        Closed?.Invoke(this, EventArgs.Empty);
        await saving;
    }

    /// <summary>Text currently in the editor, as a note.</summary>
    public CityNote? Current => _note is null ? null : _note with { Content = Editor.Text ?? "" };

    /// <summary>Personalização → editor: largura (estreita 600, media 720, larga 920, total) and modoInicial.</summary>
    public void ApplyOptions(string? width, string? initialMode, bool blockTimes = false)
    {
        _visual.ShowBlockTimes = blockTimes;
        var max = width switch { "estreita" => 600.0, "larga" => 920.0, "total" => double.PositiveInfinity, _ => 720.0 };
        _sourceColumn.MaxWidth = max;
        _columnWidth = width ?? "media";
        _columnMax = max;
        FitReadingColumn();
        StartInVisual = initialMode != "texto";
    }

    private string _lineNumbers = EditorLineNumbers.Always;

    /// <summary>
    /// CST-147: Personalização → "Números das linhas" (sempre, codigo, nunca). Only Fonte has them: a Visual block is a
    /// rendered paragraph, table or formula whose source lines are not where it is drawn, so numbers there would point
    /// at nothing; the references go to the source, where the line is.
    /// </summary>
    public string LineNumbersMode
    {
        get => _lineNumbers;
        set
        {
            _lineNumbers = value is EditorLineNumbers.CodeOnly or EditorLineNumbers.Never ? value : EditorLineNumbers.Always;
            PlaceLineNumbers();
        }
    }

    private void PlaceLineNumbers()
    {
        if (LineNumbers is { } gutter) gutter.IsVisible = _lineNumbers == EditorLineNumbers.Always || _lineNumbers == EditorLineNumbers.CodeOnly && IsCode;
    }

    private string _columnWidth = "media";
    private double _columnMax = 720;

    /// <summary>
    /// The reading column of Visual: on a large screen the default ("Média") keeps lines at about 70 characters, centred,
    /// like a book page; the other widths are the person's choice and are kept.
    /// </summary>
    private void FitReadingColumn() =>
        _visual.MaxWidth = _columnWidth == "media" ? Math.Min(_columnMax, Math.Round(_visual.TextSize * 38)) : _columnMax;

    private static bool CanVisual(string path) => Kind(path) is "md" or "markdown";

    // ------------------------------------------------------------------ CST-141: Código | Prévia of an HTML

    /// <summary>The live page of the HTML being edited.</summary>
    public LiveHtmlPane LivePane { get; } = new();

    private Grid? _body;
    private bool _live;

    private bool IsHtml => _note is not null && Kind(_note.Path) is "html" or "htm";

    private bool _compactHeader;

    /// <summary>The two-way switch only where there are two ways to see the file: Visual | Fonte of a note, Prévia | Código of an HTML (a phone shows one button).</summary>
    private void PlaceSwitch()
    {
        PlaceLineNumbers();
        // Visual/Fonte is an action in the contextual note menu, not permanent tabs.
        _segment.IsVisible = false;
        if (_modeToggle is not null) _modeToggle.IsVisible = SelectedEditChrome && HasContextMode;
        if (_selectedProperties is not null) _selectedProperties.IsVisible = SelectedEditChrome && IsMarkdown;
    }

    // ------------------------------------------------------------------ CST-141: the colours of code

    private readonly TextBlock _highlight = new() { IsHitTestVisible = false, IsVisible = false, TextWrapping = TextWrapping.Wrap };
    private readonly DispatcherTimer _highlightSoon = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private IBrush? _sourceInk;
    private string? _colouredText;

    /// <summary>The code is shown in colour now (tests).</summary>
    public bool CodeColoured => _highlight.IsVisible;

    /// <summary>The coloured pieces shown (tests): the text of each and its colour.</summary>
    public IReadOnlyList<(string Text, IBrush? Colour)> CodeColours =>
        [.. (_highlight.Inlines ?? []).OfType<Avalonia.Controls.Documents.Run>().Where(r => r.Foreground is not null).Select(r => (r.Text ?? "", r.Foreground))];

    /// <summary>While typing, the text in its own colour; a moment after, the colours again (never a frame where they do not match the text).</summary>
    private void CodeTyped()
    {
        if (_highlight.IsVisible && string.Equals(Editor.Text, _colouredText, StringComparison.Ordinal)) return;   // the same text set again
        if (_highlight.IsVisible) ShowCodePlain();
        if (Urbe.Core.CodeHighlighter.LanguageOf(_note?.Path ?? "") is null) return;
        _highlightSoon.Stop();
        _highlightSoon.Start();
    }

    private void ShowCodePlain()
    {
        _highlightSoon.Stop();
        _highlight.IsVisible = false;
        if (_sourceInk is not null) Editor.Foreground = _sourceInk;
    }

    private void ColourCode()
    {
        _highlightSoon.Stop();
        if (_note is null || OnSurface || Urbe.Core.CodeHighlighter.LanguageOf(_note.Path) is not { } language) { ShowCodePlain(); return; }
        var text = Editor.Text ?? "";
        var inlines = new Avalonia.Controls.Documents.InlineCollection();
        int at = 0;
        foreach (var token in Urbe.Core.CodeHighlighter.Tokens(text, language))
        {
            if (token.Start > at) inlines.Add(new Avalonia.Controls.Documents.Run(text[at..token.Start]));
            inlines.Add(new Avalonia.Controls.Documents.Run(text.Substring(token.Start, token.Length)) { Foreground = CodeColour(token.Kind) });
            at = token.Start + token.Length;
        }
        if (at < text.Length) inlines.Add(new Avalonia.Controls.Documents.Run(text[at..]));
        // the same letters, size, lines and wrapping as the text box, so every colour lies under its own character
        _highlight.FontFamily = Editor.FontFamily;
        _highlight.FontSize = Editor.FontSize;
        _highlight.FontWeight = Editor.FontWeight;
        _highlight.LineHeight = Editor.LineHeight;
        _highlight.Padding = Editor.Padding;
        _highlight.Foreground = _sourceInk;
        _highlight.Inlines = inlines;
        _colouredText = text;
        _highlight.IsVisible = true;
        Editor.Foreground = Brushes.Transparent;
    }

    // Syntax ink follows the actual surface and falls back to readable text for custom themes.
    private static IBrush CodeColour(Urbe.Core.CodeTokenKind kind)
    {
        var background = UrbeTheme.Current(UrbeTheme.Bg);
        var light = LegacyCustomizeTheme.Luminance(background) > .4;
        var color = light ? kind switch
        {
            Urbe.Core.CodeTokenKind.Keyword => "#6D28A1",
            Urbe.Core.CodeTokenKind.String => "#166534",
            Urbe.Core.CodeTokenKind.Comment => "#515B6D",
            Urbe.Core.CodeTokenKind.Number => "#92400E",
            Urbe.Core.CodeTokenKind.Literal => "#0E7490",
            Urbe.Core.CodeTokenKind.Tag => "#B91C1C",
            Urbe.Core.CodeTokenKind.Attribute => "#92400E",
            _ => "#2453C6"
        } : kind switch
        {
            Urbe.Core.CodeTokenKind.Keyword => "#c792ea",
            Urbe.Core.CodeTokenKind.String => "#a5d68a",
            Urbe.Core.CodeTokenKind.Comment => "#7f8b99",
            Urbe.Core.CodeTokenKind.Number => "#f2a65a",
            Urbe.Core.CodeTokenKind.Literal => "#6fd3e3",
            Urbe.Core.CodeTokenKind.Tag => "#f07178",
            Urbe.Core.CodeTokenKind.Attribute => "#ffcb6b",
            _ => "#82aaff"
        };
        return LegacyCustomizeTheme.Contrast(color, background) >= 4.5 ? UrbeTheme.Brush(color) : UrbeTheme.Brush(UrbeTheme.Text);
    }

    /// <summary>A code file: a text type of the vault that is neither a note nor plain text or a table.</summary>
    private bool IsCode => _note is not null && !IsMarkdown && VaultTextFiles.IsText(_note.Path) && Kind(_note.Path) is not ("txt" or "csv" or "tsv");

    /// <summary>The page is shown (Prévia) for the HTML being edited.</summary>
    public bool LivePreviewOn => _live;

    /// <summary>Prévia on or off (Código).</summary>
    public void SetLive(bool on)
    {
        var note = IsHtml ? _note : null;
        if (note is null) on = false;
        _live = on;
        if (on) LivePane.Show(note!.Path, () => Editor.Text ?? "", () => Notes?.Invoke() ?? []);
        else LivePane.Hide();
        PlaceLive(_body?.Bounds.Width ?? Bounds.Width);
        StyleSwitch();
    }

    /// <summary>The switch says Prévia | Código for an HTML and Visual | Fonte for a note; another file stops a preview.</summary>
    private void ApplyCodeSwitch()
    {
        bool html = IsHtml;
        if (_visualButton is not null) { _visualButton.Content = html ? "Prévia" : "Visual"; _sourceButton.Content = html ? "Código" : "Fonte"; }
        if (!html) { if (_live || LivePane.BrowserAddress is not null) { _live = false; LivePane.Close(); } }
        else if (_live) LivePane.Show(_note!.Path, () => Editor.Text ?? "", () => Notes?.Invoke() ?? []);
        PlaceLive(_body?.Bounds.Width ?? Bounds.Width);
        StyleSwitch();
    }

    private void StyleSwitch()
    {
        if (_visualButton is null) return;
        bool first = IsHtml ? _live : Mode == EditorMode.Visual;
        Style(_visualButton, first);
        Style(_sourceButton, !first);
        if (_modeToggle is not null && IsHtml)
        {
            var tip = _live ? "Mostrar o código" : "Mostrar a prévia";
            ToolTip.SetTip(_modeToggle, tip);
            AutomationProperties.SetName(_modeToggle, tip);
        }
    }

    /// <summary>Beside the code from 900 px (half the width); below that, over the code.</summary>
    private void PlaceLive(double width)
    {
        bool wide = width >= 900;
        SetColumn(LivePane, wide ? 2 : 0);
        SetColumnSpan(LivePane, wide ? 1 : 3);
        LivePane.Width = wide ? Math.Round(width * .5) : double.NaN;
        LivePane.BorderThickness = new Thickness(wide ? 1 : 0, 0, 0, 0);
    }
    private static string Kind(string path) => System.IO.Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
    private bool IsMarkdown => _note is not null && CanVisual(_note.Path);

    private bool _hasProperties;
    private bool _propertiesShown;
    private bool _selectedEdit, _createdAppearance;
    private Button? _selectedProperties;
    internal bool SelectedEditChrome => _selectedEdit || _propertiesShown || _createdAppearance;
    internal event Action? SelectedEditChromeChanged;
    private void RestoreSelectedPaper()
    {
        if (_visualScroll.Content is Border paper) paper.Padding = new Thickness(_createdAppearance ? 24 : 28, 12, _createdAppearance ? 24 : 28, 160);
    }
    internal void SetCreatedAppearance()
    {
        _createdAppearance = true;
        RestoreSelectedPaper(); PlaceSwitch(); SelectedEditChromeChanged?.Invoke();
    }
    private void SetSelectedEditing()
    {
        if (_selectedEdit) return;
        _selectedEdit = true; PlaceSwitch(); SelectedEditChromeChanged?.Invoke();
    }
    private readonly StackPanel _visualColumn;

    /// <summary>The form goes above the text of the mode on the screen.</summary>
    private void PlaceProperties()
    {
        var into = OnSurface ? _visualColumn : _sourceColumn;
        if (Properties.Parent is Panel parent && parent != into) parent.Children.Remove(Properties);
        if (Properties.Parent is null) into.Children.Insert(0, Properties);
    }

    /// <summary>renderProps(b) on loadFile; the box is a div, so its line breaks collapse into spaces. Asked again once
    /// the vault's notes are known (a note restored at the opening).</summary>
    public void RefreshProperties()
    {
        var props = _note is null ? null : PropertiesFor?.Invoke(_note.Path);
        _propertiesText.Text = props is null ? "" : System.Text.RegularExpressions.Regex.Replace(props, @"\s+", " ");
        // the note's summary (título, tags, datas) is for notes; a code file shows only its code (DEC-0059)
        _hasProperties = props is not null && IsMarkdown;
        UpdateProperties();
        Properties.Dialogs = Dialogs;
        Properties.IsVisible = IsMarkdown && _propertiesShown;
        if (IsMarkdown) Properties.Sync(Editor.Text ?? "", force: true);
    }

    /// <summary>The form changed the properties: the text becomes the new one (saved like any edit) and Visual redraws.</summary>
    private void ApplyPropertyText(string text)
    {
        if (ReadOnly || _note is null) return;
        Editor.Text = text;
        if (OnSurface) _visual.SetText(text);
    }

    private bool _readOnly;

    /// <summary>Reading only, in Fonte and in Visual (24/10/2026): the text cannot be changed, the formatting bar goes away and the properties are shown, not edited. Stays while notes change.</summary>
    public bool ReadOnly
    {
        get => _readOnly;
        set
        {
            if (_readOnly == value) return;
            _visual.FinishEdit();
            _readOnly = value;
            Editor.IsReadOnly = value;
            _visual.ReadOnly = value;
            Properties.ReadOnly = value;
            _toolbarHost.IsVisible = !value;
            UpdateReadChip();
            ReadOnlyChanged?.Invoke(value);
        }
    }

    /// <summary>The reading/editing switch changed.</summary>
    public event Action<bool>? ReadOnlyChanged;

    private readonly Button _readChip = new();

    private void UpdateReadChip()
    {
        var text = _readOnly ? "Leitura" : "Edição";
        _readChip.Content = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 5,
            Children =
            {
                UrbeTheme.Icon(_readOnly ? UrbeTheme.Icons.Book : UrbeTheme.Icons.Pencil, 13, _readOnly ? UrbeTheme.Accent : C.TextTertiary, 1.8),
                new TextBlock { Text = text, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Foreground = UrbeTheme.Brush(_readOnly ? UrbeTheme.Accent : C.TextTertiary) }
            }
        };
        _readChip.Background = _readOnly ? UrbeTheme.Brush(UrbeTheme.Accent, .14) : Brushes.Transparent;
        AutomationProperties.SetName(_readChip, _readOnly ? "Modo leitura: tocar para editar" : "Modo edição: tocar para ler");
        ToolTip.SetTip(_readChip, _readOnly ? "Modo leitura — tocar para editar" : "Modo edição — tocar para só ler");
    }

    /// <summary>#editorScroll.previewMode #propertiesBox{display:none}.</summary>
    private void UpdateProperties() => _properties.IsVisible = _hasProperties && !OnSurface;

    /// <summary>The block being written goes into the text (before the Assistente reads the note, from any button).</summary>
    public void FinishEditing() => _visual.FinishEdit();

    public void SetMode(EditorMode mode) => ShowMode(mode == EditorMode.Visual && (_note is null || CanVisual(_note.Path)) ? EditorMode.Visual : EditorMode.Fonte);

    private void ShowMode(EditorMode mode)
    {
        var wasEditing = Editor.IsFocused || _visual.IsKeyboardFocusWithin;
        var nextBlocks = mode == EditorMode.Fonte && !_wholeText && IsMarkdown && (Editor.Text?.Length ?? 0) >= BlocksFrom;
        // serialise what was edited when the surface goes away or changes how it draws
        if (OnSurface && (mode != EditorMode.Visual && !nextBlocks || nextBlocks != _blocks)) _visual.FinishEdit();
        if (OperatingSystem.IsAndroid() && IsVisible && Mode != mode && wasEditing)
        {
            Focusable = true;
            Focus(); // noneditable overlay: closes the old IME without selecting the new field
        }
        Mode = mode;
        // Fonte by blocks for a long note: the same block surface, each block as its plain Markdown, so a key costs one
        // block and not the whole note (a TextBox lays the whole text out on every key: ~30 ms for 15 KB on the runner)
        _blocks = nextBlocks;
        _visual.Raw = _blocks;
        _visual.RawLineNumbers = _blocks && _lineNumbers == EditorLineNumbers.Always;
        PlaceProperties();
        ShowActiveTools(new HashSet<string>());
        UpdateActiveTools();
        UpdateProperties();
        MathBar?.Update();
        var visual = mode == EditorMode.Visual;
        _visualScroll.IsVisible = OnSurface;
        _sourceScroll.IsVisible = !OnSurface;
        if (OnSurface) _visual.SetText(Editor.Text ?? "");
        else _wiki.Hide();
        if (_modeToggle is not null)
        {
            _modeToggle.Content = UrbeTheme.Icon(visual ? UrbeTheme.Icons.FileCode : UrbeTheme.Icons.Book, 22, C.TextSecondary, 1.8);
            var tip = visual ? "Mudar para Fonte" : "Mudar para Visual";
            ToolTip.SetTip(_modeToggle, tip);
            AutomationProperties.SetName(_modeToggle, tip);
        }
        StyleSwitch();
        UpdateChrome();
        if (!visual && IsVisible && KeyboardFocusPolicy.AutoFocusOnOpen(OperatingSystem.IsAndroid())) Dispatcher.UIThread.Post(FocusSource, DispatcherPriority.Loaded);
        // the text switching modes fades in briefly (≤ 150 ms): it is the same note, seen another way
        if (IsVisible && !UrbeTokens.Motion.Reduced) UrbeMotion.Enter(visual ? _visualScroll : _sourceScroll, 0, 0, UrbeTokens.Motion.Fast);
    }

    // ------------------------------------------------------------------ the header that gives way while scrolling

    /// <summary>The header's height (56 dp, the 1.8.4 #editorTop).</summary>
    public const double HeaderHeight = 56;

    /// <summary>The header is folded away (the reader scrolled down).</summary>
    public bool HeaderHidden { get; private set; }

    private double _scrollRun;
    private long _headerMovedAt = -10_000;
    private bool _pointerOnText;
    private long _userScrollAt = -10_000;

    /// <summary>A scroll caused by the reader: a finger or the mouse on the text, the glide after it, or the wheel.</summary>
    /// <summary>The header is folding or unfolding: the text's height changes with it, and that is not the keyboard.</summary>
    private bool HeaderMoving => Environment.TickCount64 - _headerMovedAt < UrbeTokens.Motion.Fast.TotalMilliseconds + 250;

    private bool UserScrolling => _pointerOnText || Environment.TickCount64 - _userScrollAt < 1500;

    // only the reader's own scrolling folds the header: the editor's moves (caret, a block kept in place) do not
    private void OnScrolled(ScrollViewer scroll, ScrollChangedEventArgs e)
    {
        var dy = e.OffsetDelta.Y;
        if (dy == 0 || !UserScrolling || EditorScrolling.MovedByEditor(scroll) || Environment.TickCount64 - _headerMovedAt < 320) return;
        if (Math.Sign(dy) != Math.Sign(_scrollRun)) _scrollRun = 0;
        _scrollRun += dy;
        var y = scroll.Offset.Y;
        var room = scroll.Extent.Height - scroll.Viewport.Height;
        if (_scrollRun > 24 && !HeaderHidden && y > HeaderHeight && room - y > HeaderHeight && room > HeaderHeight * 3) HideHeader();
        else if ((_scrollRun < -24 || y <= 0) && HeaderHidden) ShowHeader(animate: true);
    }

    private void HideHeader()
    {
        HeaderHidden = true;
        _headerMovedAt = Environment.TickCount64;
        _scrollRun = 0;
        MoveHeader(0, animate: true);
    }

    private void ShowHeader(bool animate)
    {
        if (_header is null) return;
        if (HeaderHidden) _headerMovedAt = Environment.TickCount64;
        HeaderHidden = false;
        _scrollRun = 0;
        MoveHeader(HeaderHeight, animate);
    }

    private void MoveHeader(double height, bool animate)
    {
        _header.Transitions = animate && !UrbeTokens.Motion.Reduced
            ? [new DoubleTransition { Property = HeightProperty, Duration = UrbeTokens.Motion.Fast, Easing = UrbeTokens.Motion.Standard },
               new DoubleTransition { Property = OpacityProperty, Duration = UrbeTokens.Motion.Fast, Easing = UrbeTokens.Motion.Standard }]
            : null;
        _header.Height = height;
        _header.Opacity = height > 0 ? 1 : 0;
        _header.IsHitTestVisible = height > 0;
    }

    // ------------------------------------------------------------------ the caret in sight (Fonte)

    private bool _sourceKeepPending, _sourceKeepTyping;

    private void KeepSourceCaretSoon(bool typing)
    {
        if (OnSurface || _opening) return;
        _sourceKeepTyping |= typing;
        if (_sourceKeepPending) return;
        _sourceKeepPending = true;
        Dispatcher.UIThread.Post(() =>
        {
            _sourceKeepPending = false;
            var t = _sourceKeepTyping;
            _sourceKeepTyping = false;
            if (!OnSurface && IsVisible && EditorScrolling.ShouldKeepCaret(Editor.IsFocused, UserScrolling))
                EditorScrolling.KeepCaret(Editor, _sourceScroll, t);
        }, DispatcherPriority.Loaded);
    }

    // ------------------------------------------------------------------ layout

    private const int ToolbarRowTop = 2, ToolbarRowBottom = 5;

    /// <summary>Below this width (a phone) the formatting bar sits at the bottom, next to the keyboard (DEC-0045, UC-37).</summary>
    public const double ToolbarBottomBelow = 720;

    /// <summary>Whether the formatting bar is on the bottom row, next to the soft keyboard.</summary>
    public bool ToolbarAtBottom => GetRow(_toolbarHost) == ToolbarRowBottom;

    // The 1.8.4 kept #mdToolbar at the top, far from the thumbs while typing on the phone (owner, DEC-0045). On a phone
    // it is the last row: the app ends where the keyboard starts (MainView.KeyboardCover), so it sits right on the keys.
    private void PlaceToolbar(double width)
    {
        var bottom = width > 0 && width < ToolbarBottomBelow;
        if (bottom == ToolbarAtBottom && _toolbarPlaced) return;
        _toolbarPlaced = true;
        SetRow(_toolbarHost, bottom ? ToolbarRowBottom : ToolbarRowTop);
        _toolbarHost.BorderThickness = bottom ? new Thickness(0, 1, 0, 0) : new Thickness(0, 0, 0, 1);
        _done.IsVisible = bottom;
        UpdateChrome();
    }

    private bool _toolbarPlaced;

    private void AddRow(Control control, int row)
    {
        SetRow(control, row);
        Children.Add(control);
    }

    private ScrollViewer Column(Control content)
    {
        // room below the last line, so it can be written in the upper part of the screen too
        var host = new Border { Child = content, Padding = new Thickness(UrbeTokens.Space.L, UrbeTokens.Space.L, UrbeTokens.Space.L, 160), HorizontalAlignment = HorizontalAlignment.Stretch };
        var scroll = new ScrollViewer
        {
            Content = host,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalContentAlignment = HorizontalAlignment.Center,
            BringIntoViewOnFocusChange = false // IME/tap focus must not redirect the reader's viewport
        };
        TouchTextScroll.Attach(scroll);
        // a tap or a hold that scrolled the note, or only stopped it, is not for the block under the finger (22/10/2026)
        TouchIntent.Attach(scroll, () => EditorScrolling.MovedByEditor(scroll));
        // the reader's own scrolling: a finger or the mouse on the text (and the glide after it), or the wheel
        scroll.AddHandler(PointerPressedEvent, (_, _) => { _pointerOnText = true; _userScrollAt = Environment.TickCount64; }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        scroll.AddHandler(PointerReleasedEvent, (_, _) => { _pointerOnText = false; _userScrollAt = Environment.TickCount64; }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        scroll.AddHandler(PointerCaptureLostEvent, (_, _) => { _pointerOnText = false; _userScrollAt = Environment.TickCount64; }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        scroll.AddHandler(PointerWheelChangedEvent, (_, _) => _userScrollAt = Environment.TickCount64, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        return scroll;
    }

    /// <summary>
    /// The header (UX.md P4, P5, P9): Voltar, the note's title (a tap renames it) with the save dot, the Assistente, the
    /// Visual/Fonte switch and "Mais ações" — every target 48 dp, tokens only. No Salvar: the note saves by itself.
    /// </summary>
    private sealed record ContextPlace(string Path, string Text, EditorMode Mode, bool Surface,
        int Caret, int SelectionStart, int SelectionEnd, Vector Offset, VisualSurface.WritingSnapshot? Visual);
    private ContextPlace? _contextPlace;

    // Avalonia may move the caret to the start of the selection when the contextual menu takes focus.
    // Retain the original selection and scroll only for the same, still-unchanged document.
    internal void CaptureContextPlace(bool replace = false)
    {
        if (_note is null || _contextPlace is not null && !replace) return;
        _contextPlace = new(_note.Path, Editor.Text ?? "", Mode, OnSurface,
            Editor.CaretIndex, Editor.SelectionStart, Editor.SelectionEnd,
            (OnSurface ? _visualScroll : _sourceScroll).Offset, OnSurface ? _visual.Snapshot() : null);
    }

    internal void ClearContextPlace() => _contextPlace = null;

    internal void RestoreContextPlace()
    {
        var place = _contextPlace; _contextPlace = null;
        if (place is null || _note?.Path != place.Path || !IsVisible || Mode != place.Mode ||
            OnSurface != place.Surface || !string.Equals(Editor.Text ?? "", place.Text, StringComparison.Ordinal)) return;
        if (!OnSurface)
        {
            var length = Editor.Text?.Length ?? 0;
            Editor.CaretIndex = Math.Clamp(place.Caret, 0, length);
            Editor.SelectionStart = Math.Clamp(place.SelectionStart, 0, length);
            Editor.SelectionEnd = Math.Clamp(place.SelectionEnd, 0, length);
        }
        else if (place.Visual is { } snapshot && !_visual.IsEditing) _visual.Resume(snapshot);
        (OnSurface ? _visualScroll : _sourceScroll).Offset = place.Offset;
    }

    internal bool HasContextMode => _note is not null && (CanVisual(_note.Path) || IsHtml);
    internal bool HasContextProperties => IsMarkdown;
    internal string ContextModeLabel => IsHtml ? (_live ? "Ver código" : "Ver prévia") : Mode == EditorMode.Visual ? "Editar fonte" : "Visual";
    internal void ToggleContextMode() { SetSelectedEditing(); if (IsHtml) SetLive(!_live); else SetMode(Mode == EditorMode.Visual ? EditorMode.Fonte : EditorMode.Visual); }
    internal void ToggleContextProperties()
    {
        if (!IsMarkdown) return;
        if (_propertiesShown) { CloseContextProperties(); return; }
        _propertiesShown = true;
        Properties.IsVisible = true;
        Properties.Sync(Editor.Text ?? "", force: true);
        Properties.Expand(true); PlaceSwitch(); SelectedEditChromeChanged?.Invoke();
    }
    internal bool CloseContextProperties()
    {
        if (!_propertiesShown) return false;
        _propertiesShown = false;
        Properties.Expand(false); Properties.IsVisible = false;
        PlaceSwitch(); SelectedEditChromeChanged?.Invoke();
        return true;
    }

    private Border TopBar()
    {
        var back = new UrbeIconButton(UrbeTheme.Icons.Back, "Voltar", 24, C.TextPrimary);
        back.Click += async (_, _) => await BackAsync();
        UrbeTokens.Type.BodyStrong.Apply(_title);
        _title.LineHeight = double.NaN;
        _title.Foreground = UrbeTheme.Brush(C.TextPrimary);
        _title.VerticalAlignment = VerticalAlignment.Center;
        _title.TextTrimming = TextTrimming.CharacterEllipsis;

        // the save state: a tiny dot after the title — calm when saved, warm while pending, red on an error (P2, P3)
        _saveDot.Width = _saveDot.Height = 8;
        _saveDot.CornerRadius = new CornerRadius(4);
        _saveDot.VerticalAlignment = VerticalAlignment.Center;
        _saveDot.Margin = new Thickness(UrbeTokens.Space.Xs, 0, 0, 0);
        _saveDot.RenderTransformOrigin = RelativePoint.Center;
        var titleRow = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(_saveDot, Dock.Right);
        titleRow.Children.Add(_saveDot);
        UrbeTokens.Type.Caption.Apply(_accountNoteStatus);
        _accountNoteStatus.Foreground = UrbeTheme.Brush(C.TextSecondary);
        _accountNoteStatus.TextTrimming = TextTrimming.CharacterEllipsis;
        titleRow.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title, _accountNoteStatus } });
        _titleButton = new Button
        {
            Content = titleRow, MinHeight = UrbeTokens.MinTouch, Padding = new Thickness(UrbeTokens.Space.Xs, 0),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(UrbeTokens.Radius.M),
            HorizontalAlignment = HorizontalAlignment.Left, HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center
        };
        _titleButton.Resources["ButtonBackgroundPointerOver"] = UrbeTheme.Brush(C.SurfaceOverlay, .6);
        _titleButton.Resources["ButtonBackgroundPressed"] = UrbeTheme.Brush(C.SurfaceOverlay);
        ToolTip.SetTip(_titleButton, "Renomear");
        UrbeMotion.Pressable(_titleButton);
        _titleButton.Click += (_, _) => { _visual.FinishEdit(); RenameRequested?.Invoke(); };

        _visualButton = Segment("Visual");
        _sourceButton = Segment("Fonte");
        _visualButton.Click += (_, _) => { if (IsHtml) SetLive(true); else SetMode(EditorMode.Visual); };
        _sourceButton.Click += (_, _) => { if (IsHtml) SetLive(false); else SetMode(EditorMode.Fonte); };
        Style(_visualButton, true);
        Style(_sourceButton, false);
        _segment = new Border
        {
            Background = UrbeTheme.Brush(C.SurfaceRaised),
            CornerRadius = new CornerRadius(UrbeTokens.Radius.M),
            Padding = new Thickness(2),
            Height = 40,
            VerticalAlignment = VerticalAlignment.Center,
            Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _visualButton, _sourceButton } }
        };
        // v23: the overflow "Mais ações" after Visual/Fonte (the note's actions; a bottom sheet on a phone)
        var more = new UrbeIconButton(UrbeTheme.Icons.MoreUi, "Mais ações");
        long pressed = 0;
        more.AddHandler(PointerPressedEvent, (_, _) =>
        {
            pressed = Environment.TickCount64;
            CaptureContextPlace(replace: true);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        more.Click += async (_, _) =>
        {
            if (pressed == 0 || Environment.TickCount64 - pressed > 1500) CaptureContextPlace(replace: true);
            pressed = 0;
            _visual.FinishEdit();
            if (MoreRequested is not null && _note is not null) await MoreRequested(this);
        };
        // CST-105/106: on a phone the two-word switch left the title no room; there Visual/Fonte is one button
        _modeToggle = new UrbeIconButton(UrbeTheme.Icons.FileCode, "Mudar para Fonte") { IsVisible = false };
        _modeToggle.Click += (_, _) => { if (IsHtml) SetLive(!_live); else SetMode(Mode == EditorMode.Visual ? EditorMode.Fonte : EditorMode.Visual); };
        _selectedProperties = new UrbeIconButton(UrbeTheme.Icons.List, "Propriedades") { IsVisible = false };
        _selectedProperties.Click += (_, _) => ToggleContextProperties();
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Children = { PluginButtons, _selectedProperties, _segment, _modeToggle, more } };
        var bar = new DockPanel { Margin = new Thickness(UrbeTokens.Space.Xxs, 0), LastChildFill = true };
        bar.PropertyChanged += (_, e) =>
        {
            if (e.Property != BoundsProperty) return;
            _compactHeader = bar.Bounds.Width < CompactHeaderWidth;
            PlaceSwitch();
        };
        DockPanel.SetDock(back, Dock.Left);
        DockPanel.SetDock(right, Dock.Right);
        bar.Children.Add(back);
        bar.Children.Add(right);
        bar.Children.Add(_titleButton);
        return new Border
        {
            Height = HeaderHeight,
            ClipToBounds = true,
            Background = UrbeTheme.Brush(C.Background),
            BorderBrush = UrbeTheme.Brush(C.Border),
            BorderThickness = new Thickness(0, 0, 0, 1),
            Child = bar
        };
    }

    /// <summary>
    /// The order of the formatting bar (UX.md P4, P5): what is used most comes first, within reach of the thumb; the
    /// rest scrolls sideways. "|" is a separator. The buttons and what they do are the 1.8.4's (LegacyEditorTools).
    /// </summary>
    /// <summary>The buttons of the bar, in <paramref name="order"/> ("|" a separator).</summary>
    private void BuildMarkdownTools(IReadOnlyList<string> order)
    {
        _markdownTools.Children.Clear();
        var tools = LegacyEditorTools.Toolbar.ToDictionary(t => t.Id);
        // Navigation stays available even when an older editor.json customizes formatting.
        foreach (var id in new[] { "undo", "redo" }.Concat(order.Where(id => id is not ("undo" or "redo"))))
        {
            if (id is "undo" or "redo")
            {
                var undo = id == "undo";
                var button = ToolButtonView(UrbeTheme.Icon(undo ? UrbeTheme.Icons.Undo : UrbeTheme.Icons.Redo,
                    22, C.TextSecondary, 1.8), undo ? "Desfazer — Ctrl+Z" : "Refazer — Ctrl+Y");
                button.Click += (_, _) => { if (undo) Undo(); else Redo(); };
                _markdownTools.Children.Add(button);
                continue;
            }
            if (id == "|") { _markdownTools.Children.Add(new Border { Width = 1, Height = 24, Margin = new Thickness(UrbeTokens.Space.Xxs, 0), Background = UrbeTheme.Brush(C.BorderStrong), VerticalAlignment = VerticalAlignment.Center }); continue; }
            if (tools.TryGetValue(id, out var tool)) { _markdownTools.Children.Add(ToolButton(tool)); continue; }
            if (id == "progress")
            {
                var progress = ToolButtonView(new TextBlock { Text = "%", FontSize = 19 }, "Inserir progresso");
                progress.Click += async (_, _) => await InsertProgressAsync();
                _markdownTools.Children.Add(progress);
                continue;
            }
            if (id is not ("math" or "box")) continue;
            // math/editor.js ∑ (mdMath) and the UC-44 Caixa, a `:::tipo` container (not 1.8.4 #mdToolbar buttons)
            var (content, tip, run) = id == "math"
                ? ((Control)new TextBlock { Text = "∑", FontFamily = new FontFamily("Georgia, serif"), FontWeight = FontWeight.Normal, FontSize = 19 }, "Fórmula (LaTeX) — Ctrl+M", (Func<Task>)(() => StartFormulaAsync(false)))
                : (UrbeTheme.Icon(SlashMenu.Icons["box"], 22, C.TextSecondary, 1.8), "Caixa", InsertBoxAsync);
            var b = ToolButtonView(content, tip);
            b.Click += async (_, _) => await run();
            _markdownTools.Children.Add(b);
        }
    }

    /// <summary>UC-61: the bar and the "/" menu as Personalização/editor.json asks (null: the default).</summary>
    public void ApplyLayout(IReadOnlyList<string>? bar, IReadOnlyList<string>? menu)
    {
        BuildMarkdownTools(bar ?? ToolbarOrder);
        _visual.SlashOrder = menu;
    }

    /// <summary>The names of the bar's buttons, in order ("|" a separator) — tests.</summary>
    public IReadOnlyList<string> ToolbarNames => [.. _markdownTools.Children.Select(c => c is Button b ? AutomationProperties.GetName(b) ?? "" : "|")];

    /// <summary>The name of a button of the bar, as its tooltip says it (Personalização → Editor).</summary>
    public static string ToolbarTitle(string id) => id switch
    {
        "undo" => "Desfazer",
        "redo" => "Refazer",
        "math" => "Fórmula",
        "box" => "Caixa",
        "progress" => "Progresso",
        _ => LegacyEditorTools.Toolbar.FirstOrDefault(t => t.Id == id)?.Title ?? id
    };

    /// <summary>The ids the bar knows.</summary>
    public static IReadOnlyCollection<string> ToolbarIds => [.. ToolbarOrder.Where(x => x != "|")];

    public static readonly string[] ToolbarOrder =
        ["undo", "redo", "|", "bold", "italic", "list", "task", "progress", "|", "h1", "h2", "h3", "quote", "|", "noteLink", "link", "code", "box", "math", "rule"];

    // #mdToolbar (Markdown, in Fonte and in Visual, where it acts on the block of the caret) or .v21CodeTools (other text files, Fonte)
    private Control Toolbars()
    {
        BuildMarkdownTools(ToolbarOrder);
        // Non-Markdown source files use a separate bar but need the same edit history actions.
        foreach (var (path, title, run) in new (string, string, Action)[]
                 {
                     (UrbeTheme.Icons.Undo, "Desfazer — Ctrl+Z", Undo),
                     (UrbeTheme.Icons.Redo, "Refazer — Ctrl+Y", Redo)
                 })
        {
            var button = ToolButtonView(UrbeTheme.Icon(path, 22, C.TextSecondary, 1.8), title);
            button.Click += (_, _) => run();
            _codeTools.Children.Add(button);
        }
        foreach (var (label, run) in new (string, Action)[]
                 {
                     ("⇥ Indentar", () => ApplyEdit(LegacyEditorTools.IndentSelection(Editor.Text ?? "", Editor.SelectionStart, Editor.SelectionEnd))),
                     ("{ } Formatar", FormatCurrent)
                 })
        {
            var b = new UrbeButton(label, ButtonKind.Ghost) { Focusable = false, MinHeight = UrbeTokens.MinTouch };
            b.Click += (_, _) => run();
            _codeTools.Children.Add(b);
        }
        var scroll = new ScrollViewer
        {
            Content = new Grid { Children = { _markdownTools, _codeTools } },
            // #mdToolbar{scrollbar-width:none}: it scrolls sideways with no bar
            HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        // "Concluir" (phone): leaves the block and lowers the keyboard — the way back to calm reading, one tap away
        var doneButton = new UrbeIconButton(UrbeTheme.Icons.Check, "Concluir edição", 22, C.Primary) { Focusable = false };
        doneButton.Click += (_, _) => FinishWriting();
        _done = new Border
        {
            Child = doneButton, IsVisible = false, VerticalAlignment = VerticalAlignment.Center, Padding = new Thickness(UrbeTokens.Space.Xxs, 0),
            BorderBrush = UrbeTheme.Brush(C.Border), BorderThickness = new Thickness(1, 0, 0, 0)
        };
        var row = new DockPanel { LastChildFill = true, Height = 56 };
        DockPanel.SetDock(_done, Dock.Right);
        row.Children.Add(_done);
        row.Children.Add(scroll);
        _toolbarHost.Background = UrbeTheme.Brush(C.Surface);
        _toolbarHost.BorderBrush = UrbeTheme.Brush(C.Border);
        _toolbarHost.BorderThickness = new Thickness(0, 0, 0, 1);
        _toolbarHost.Child = row;
        AutomationProperties.SetName(_toolbarHost, "Formatação");
        return _toolbarHost;
    }

    /// <summary>Leaves the block being written (Visual) or the text (Fonte): the keyboard goes down, the note reads calm.</summary>
    /// <summary>Select the whole note, not just the active visual block; also works with Android's selection handles.</summary>
    public void SelectEntireNote()
    {
        if (_note is null) return;
        if (_blocks) { _visual.SelectWholeNote(); return; }
        if (OnSurface) SetMode(EditorMode.Fonte);
        Dispatcher.UIThread.Post(() =>
        {
            if (!IsVisible || OnSurface) return;
            Editor.Focus();
            Editor.SelectAll();
            TouchTextScroll.ShowSelectionHandles(Editor);
        }, DispatcherPriority.Loaded);
    }

    public void FinishWriting()
    {
        _wiki.Hide();
        if (OnSurface) _visual.FinishEdit();
        // the focus leaves the text (the overlay takes it): the platform lowers the keyboard
        Focusable = true;
        Focus();
    }

    /// <summary>A button of the bar: 48 dp, the pressed feedback and a haptic tick; it never takes the focus (the caret and the keyboard stay).</summary>
    private static Button ToolButtonView(Control content, string tip)
    {
        var b = new Button
        {
            Content = content, Width = UrbeTokens.MinTouch, Height = UrbeTokens.MinTouch, Padding = new Thickness(0), CornerRadius = new CornerRadius(UrbeTokens.Radius.M), Focusable = false,
            Background = Brushes.Transparent, Foreground = UrbeTheme.Brush(C.TextSecondary), BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        b.Resources["ButtonBackgroundPointerOver"] = UrbeTheme.Brush(C.SurfaceOverlay, .7);
        b.Resources["ButtonBackgroundPressed"] = UrbeTheme.Brush(C.SurfaceOverlay);
        b.Resources["ButtonForegroundPointerOver"] = UrbeTheme.Brush(C.TextPrimary);
        b.Resources["ButtonForegroundPressed"] = UrbeTheme.Brush(C.TextPrimary);
        ToolTip.SetTip(b, tip);
        AutomationProperties.SetName(b, tip.Split(" — ")[0]);
        return UrbeMotion.Pressable(b, haptic: true);
    }

    private Control ToolButton(LegacyEditorTools.ToolbarButton tool)
    {
        (Control Off, Control On) content = tool.Id switch
        {
            "h1" or "h2" or "h3" => (Label(tool.Id.ToUpperInvariant(), FontWeight.SemiBold), Label(tool.Id.ToUpperInvariant(), FontWeight.SemiBold)),
            "bold" => (Label("B", FontWeight.Bold), Label("B", FontWeight.Bold)),
            "italic" => (Italic(), Italic()),
            _ => (UrbeTheme.Icon(SlashMenu.Icons[tool.Icon], 22, C.TextSecondary, 1.8), UrbeTheme.Icon(SlashMenu.Icons[tool.Icon], 22, C.Primary, 2))
        };
        var b = ToolButtonView(content.Off, tool.Title);
        b.Click += async (_, _) => await RunToolAsync(tool);
        _toolButtons[tool.Id] = (b, content.Off, content.On);
        return b;
        static TextBlock Label(string t, FontWeight w) => new() { Text = t, FontWeight = w, FontSize = 16, FontFamily = UrbeTheme.UiFont };
        static TextBlock Italic() => new() { Text = "I", FontFamily = new FontFamily("Georgia, serif"), FontStyle = FontStyle.Italic, FontSize = 18 };
    }

    private readonly Dictionary<string, (Button Button, Control Off, Control On)> _toolButtons = new(StringComparer.Ordinal);

    /// <summary>The toolbar buttons that show as on now (tests and the host).</summary>
    public IReadOnlySet<string> ActiveTools { get; private set; } = new HashSet<string>();

    // Fonte: the state of the buttons is the Markdown under the caret (DEC-0045, UC-37)
    private void UpdateActiveTools()
    {
        if (OnSurface) return;
        var text = Editor.Text ?? "";
        ShowActiveTools(LegacyEditorTools.ActiveTools(text, Editor.SelectionStart, Editor.SelectionEnd));
    }

    // a lit button: a soft accent fill and its mark in the accent (never colour alone: the fill shows it too, P12)
    private void ShowActiveTools(IReadOnlySet<string> on)
    {
        ActiveTools = on;
        foreach (var (id, (button, off, lit)) in _toolButtons)
        {
            var active = on.Contains(id);
            button.Background = active ? UrbeTheme.Brush(C.Primary, .16) : Brushes.Transparent;
            button.Foreground = UrbeTheme.Brush(active ? C.Primary : C.TextSecondary);
            var want = active ? lit : off;
            if (!ReferenceEquals(button.Content, want)) button.Content = want;
            AutomationProperties.SetItemStatus(button, active ? "ativo" : "");
        }
    }

    private Border Footer()
    {
        UrbeTokens.Type.Caption.Apply(_status);
        _status.FontWeight = FontWeight.Normal;
        _status.Foreground = UrbeTheme.Brush(C.TextTertiary);
        _status.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(_status, "Estatísticas da nota");
        // CST-105: a tap target, not a 17 px line (the footer grows a little)
        _readChip.Padding = new Thickness(12, 4);
        _readChip.MinHeight = 48;
        _readChip.CornerRadius = new CornerRadius(999);
        _readChip.BorderThickness = new Thickness(0);
        _readChip.VerticalAlignment = VerticalAlignment.Center;
        _readChip.Click += (_, _) =>
        {
            ReadOnly = !ReadOnly;
            if (!ReadOnly) SetSelectedEditing();
            else { _selectedEdit = _createdAppearance = false; RestoreSelectedPaper(); PlaceSwitch(); SelectedEditChromeChanged?.Invoke(); }
        };
        UpdateReadChip();
        var line = new DockPanel { LastChildFill = true };
        // CST-143: the phone's radial menu floats above the footer and the toolbar (BottomChrome), so the switch keeps
        // its usual place on the right
        DockPanel.SetDock(_readChip, Dock.Right);
        line.Children.Add(_readChip);
        line.Children.Add(_status);
        return new Border { Height = 48, Background = UrbeTheme.Brush(UrbeTheme.Bg), BorderBrush = UrbeTheme.Brush(UrbeTheme.Line), BorderThickness = new Thickness(0,1,0,0), Padding = new Thickness(UrbeTokens.Space.M, 0, UrbeTokens.Space.S, 0), Child = line };
    }

    /// <summary>The calm reading mode (UX.md P3, P11): on a phone, Visual with no block being written shows only the text.</summary>
    public bool Reading => OnSurface && !_visual.IsEditing && ToolbarAtBottom;

    private void UpdateChrome()
    {
        var fonte = Mode == EditorMode.Fonte;
        // v23AtualizarToolbar: #mdToolbar shows for Markdown in both modes; the code tools only in Fonte — but not
        // while just reading on a phone: the bar comes with the keyboard, right above it
        var show = (fonte || IsMarkdown) && !Reading;
        if (show != _toolbarHost.IsVisible)
        {
            _toolbarHost.IsVisible = show;
            if (show && ToolbarAtBottom && !UrbeTokens.Motion.Reduced) UrbeMotion.Enter(_toolbarHost, 0, 12, UrbeTokens.Motion.Fast);
        }
        _markdownTools.IsVisible = IsMarkdown;
        _codeTools.IsVisible = !IsMarkdown;
        // writing a block on a phone: the numbers of the footer give their line to the text
        if (_footer is not null) _footer.IsVisible = !(ToolbarAtBottom && OnSurface && _visual.IsEditing);
    }

    // ------------------------------------------------------------------ text changes, status, autosave

    private bool _edited;
    // Expensive full-note statistics are rendered at rest, never on the keyboard's critical path.
    private readonly DispatcherTimer _statsUpdate = new() { Interval = TimeSpan.FromMilliseconds(240) };
    private bool _statsConfigured;

    private void ScheduleStatsUpdate()
    {
        if (!_statsConfigured)
        {
            _statsConfigured = true;
            _statsUpdate.Tick += (_, _) => { _statsUpdate.Stop(); if (_note is not null) UpdateStatus(changed: true); };
        }
        _statsUpdate.Stop();
        _statsUpdate.Start();
    }

    private void OnTextChanged()
    {
        if (_opening) return;
        if (_note is not null && !string.Equals(Editor.Text, _note.Content, StringComparison.Ordinal)) _edited = true;
        // Keep cheap/small note feedback synchronous. Large-note full scans run after a short typing pause.
        if ((Editor.Text?.Length ?? 0) < 4096) { _statsUpdate.Stop(); UpdateStatus(changed: true); }
        else { UpdateSaveDot(); ScheduleStatsUpdate(); }
        if (IsMarkdown && Properties.IsVisible) Properties.Sync(Editor.Text ?? "");
        if (!_fromVisual && !OnSurface) { UpdateWiki(); UpdateActiveTools(); }
        ScheduleAutosave();
    }

    private void UpdateStatus(bool changed)
    {
        // v21RefreshEditorChrome shows "MD · n linhas" when a note opens; updateStats (on input) adds the words
        var kind = _note is null ? "md" : Kind(_note.Path);
        _status.Text = _edited ? LegacyEditorTools.Stats(Editor.Text ?? "", kind) : LegacyEditorTools.ChromeStats(Editor.Text ?? "", kind);
        _ = changed;
        UpdateSaveDot();
    }

    private string? _saveError;

    /// <summary>
    /// The save state the dot shows (UX.md P2): "saved" (in the vault, verified), "pending" (changed or being written:
    /// the same quiet dot, so a save never flickers), "error" (the last save failed; a toast offers to try again) or
    /// "preview" (no vault: nothing is written).
    /// </summary>
    public string SaveState =>
        !SaveOnClose || SaveRequested is null ? "preview" : _saveError is not null ? "error" : HasChanges || _saving ? "pending" : "saved";

    private string _shownSaveState = "";

    internal void RefreshNoteSyncStatus()
    {
        _accountNoteStatus.Text = _note is not { } note || GetNoteSyncState is not { } get
            ? null : SaveState switch
            {
                "pending" => "Salvando neste aparelho…",
                "error" => "Erro ao salvar neste aparelho",
                "saved" => get(note.Path, _savedContent) switch
                {
                    AccountNoteStatus.Pending => "Salvo aqui · aguardando sincronização",
                    AccountNoteStatus.Offline => "Salvo aqui · aguardando conexão",
                    AccountNoteStatus.Syncing => "Sincronizando…",
                    AccountNoteStatus.Confirmed => "Sincronizado",
                    AccountNoteStatus.Error => "Salvo aqui · erro de sincronização",
                    AccountNoteStatus.Conflict => "Salvo aqui · conflito de sincronização",
                    _ => "Salvo neste aparelho"
                },
                _ => null
            };
        _accountNoteStatus.IsVisible = _accountNoteStatus.Text is not null;
    }

    internal AccountNoteStatus RecoverableSyncState(string path)
    {
        if (_note?.Path != path || SaveState != "saved" || RetryNoteSync is null) return AccountNoteStatus.LocalOnly;
        var state = GetNoteSyncState?.Invoke(path, _savedContent);
        return state is AccountNoteStatus.Offline or AccountNoteStatus.Error or AccountNoteStatus.Conflict ? state.Value : AccountNoteStatus.LocalOnly;
    }

    internal Task RetryCurrentNoteSyncAsync(string path) =>
        RecoverableSyncState(path) is AccountNoteStatus.Offline or AccountNoteStatus.Error or AccountNoteStatus.Conflict && RetryNoteSync is { } retry
            ? retry(path)
            : Task.CompletedTask;

    private void UpdateSaveDot()
    {
        RefreshNoteSyncStatus();
        var state = SaveState;
        if (state == _shownSaveState) return;
        var was = _shownSaveState;
        _shownSaveState = state;
        (string color, double opacity, string tip) = state switch
        {
            "saved" => (C.Success, .7, GetNoteSyncState is null ? "Salvo e verificado no vault" : "Salvo e verificado neste aparelho"),
            "pending" => (C.Warning, .9, "Alterações sendo salvas"),
            "error" => (C.Danger, 1.0, "Erro ao salvar: " + _saveError),
            _ => (C.TextTertiary, .8, "Prévia: não grava no vault")
        };
        _saveDot.Background = state == "preview" ? Brushes.Transparent : UrbeTheme.Brush(color, opacity);
        _saveDot.BorderBrush = UrbeTheme.Brush(color, opacity);
        _saveDot.BorderThickness = new Thickness(state == "preview" ? 1.5 : 0);
        ToolTip.SetTip(_saveDot, tip);
        AutomationProperties.SetName(_saveDot, tip);
        AutomationProperties.SetName(_titleButton, (_title.Text ?? "") + " — " + tip + ". Toque para renomear");
        // done: a small warm pulse of the dot (the pleasure of a saved note, without a word in the way)
        if (state == "saved" && was == "pending" && !UrbeTokens.Motion.Reduced)
        {
            _saveDot.Transitions = null;
            _saveDot.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("scale(1.8)");
            _saveDot.Transitions = [new TransformOperationsTransition { Property = RenderTransformProperty, Duration = UrbeTokens.Motion.Slow, Easing = UrbeTokens.Motion.Spring }];
            _saveDot.RenderTransform = Avalonia.Media.Transformation.TransformOperations.Parse("scale(1)");
        }
    }

    /// <summary>
    /// CST-144: a note's text typed and not saved yet (path, the saved text it started from, the text), or a null text
    /// once that note is saved: the host keeps it outside the vault so a crash before the autosave loses nothing.
    /// </summary>
    public event Action<string, string, string?>? DraftChanged;

    /// <summary>CST-144: the whole text replaced by a recovered draft, as an unsaved edit that saves by itself.</summary>
    public void RestoreText(string text)
    {
        if (_note is null) return;
        _visual.FinishEdit();
        ApplyEdit(new LegacyEditorTools.TextEdit(text, 0, 0));
        if (OnSurface) _visual.SetText(Editor.Text ?? "");
    }

    private void ScheduleAutosave()
    {
        if (!SaveOnClose || SaveRequested is null || _note is null || !HasChanges) return;
        DraftChanged?.Invoke(_note.Path, _savedContent, Editor.Text ?? "");
        var now = DateTime.UtcNow;
        if (!_autosave.IsEnabled) { _pendingSince = now; _autosave.Start(); return; }
        // still typing: push the save to the next pause, unless the edit has waited long enough
        if (now - _pendingSince < AutosaveMaxWait) { _autosave.Stop(); _autosave.Start(); }
    }

    /// <summary>Writes a pending edit now (the app is leaving the foreground): the pause of the autosave
    /// must not cost the last words.</summary>
    public async Task FlushAsync()
    {
        if (!_autosave.IsEnabled) return;
        await AutosaveTickAsync();
    }

    private async Task AutosaveTickAsync()
    {
        _autosave.Stop();
        if (!HasChanges) return;
        if (!_saving && await SaveAsync() && HasChanges) ScheduleAutosave();
        else if (_saving) ScheduleAutosave();
    }

    /// <summary>Save only via the native vault adapter, never silently to an in-memory preview.</summary>
    public Task<bool> SaveAsync() => Current is { } note ? SaveSnapshotAsync(note) : Task.FromResult(false);

    // one save at a time: a save running (the autosave) is waited for, then what changed since is saved too
    private async Task<bool> SaveSnapshotAsync(CityNote note)
    {
        bool waited = false;
        while (_saving && _saveRun is { } running) { await running; waited = true; }
        if (_saving) return false;
        var open = note.Path == _note?.Path;
        if (open && waited) { if (!HasChanges) return true; note = Current!; }
        var done = new TaskCompletionSource();
        _saveRun = done.Task;
        try { return await SaveNowAsync(note); }
        finally { done.SetResult(); }
    }

    private Task? _saveRun;

    /// <summary>
    /// The seals of <paramref name="content"/> as the save accepts them after <paramref name="previous"/> (the last saved
    /// text). Visual composes seals block by block as the person writes; across several blocks and saves they can come
    /// out different from what the save's guard reads from the last saved text, which then refused the save. Only the
    /// seals are read again from the saved text (by the same AiAuthorship rule); the person's text never changes and no
    /// seal can be made up (AiAuthorship only carries seals that were already there).
    /// </summary>
    public static string SealsForSave(string previous, string content)
    {
        if (!content.Contains("{ia:", StringComparison.Ordinal) && !previous.Contains("{ia:", StringComparison.Ordinal)) return content;
        if (NoteMarks.PreservesAiAuthorship(previous, content) || content == AiAuthorship.Attribute(previous, content, null)) return content;
        return AiAuthorship.Attribute(previous, content, null);
    }

    private async Task<bool> SaveNowAsync(CityNote note)
    {
        if (note.Path == _note?.Path && IsMarkdown && SealsForSave(_savedContent, note.Content) is var sealed_ && !string.Equals(sealed_, note.Content, StringComparison.Ordinal))
        {
            note = note with { Content = sealed_ };
            // the open text takes the same seals now, unless a block is being written (it takes them when it is left)
            if (!OnSurface || !_visual.IsEditing)
            {
                _fromVisual = true;
                try { ReplaceSourceText(sealed_); }
                finally { _fromVisual = false; }
                if (OnSurface) _visual.SetText(sealed_);
            }
        }
        if (SaveRequested is null)
        {
            UpdateSaveDot();
            return false;
        }
        _saving = true;
        UpdateSaveDot();
        try
        {
            await SaveRequested(note);
            // the note shown may be another one by now (leaving never waits): only its own save marks it saved
            if (note.Path == _note?.Path) { _savedContent = note.Content; _saveError = null; }
            if (note.Path != _note?.Path || !HasChanges) DraftChanged?.Invoke(note.Path, note.Content, null);
            _failed.Remove(note.Path);
            Saved?.Invoke(note.Path, note.Content);
            return true;
        }
        catch (Exception ex)
        {
            // workspace:saveError → 'Erro ao salvar': the dot turns red and a toast offers to try again (nothing is lost)
            if (note.Path == _note?.Path) _saveError = ex.Message;
            var name = System.IO.Path.GetFileNameWithoutExtension(note.Path);
            var message = $"Não foi possível salvar “{name}”. {ex.Message}";
            if (IsVisible) _toast.Show(message, TimeSpan.FromSeconds(8), "Tentar de novo", () => _ = RetrySavesAsync(), ToastKind.Warning);
            else SaveFailed?.Invoke(message);
            PlatformHaptics.Error();
            return false;
        }
        finally
        {
            _saving = false;
            UpdateSaveDot();
        }
    }

    /// <summary>A short notice over the text (a discreet toast that goes away by itself, UX.md P3).</summary>
    public void Notify(string message) => _toast.Show(message, TimeSpan.FromSeconds(3));

    /// <summary>The notice shown now, or null (tests).</summary>
    public string? NoticeText => _toast.Text;

    // ------------------------------------------------------------------ Fonte tools (app.js .mdBtn handlers)

    /// <summary>The plugins' buttons in the editor's top bar (native plugin API, "onde": "editor").</summary>
    public StackPanel PluginButtons { get; } = new() { Orientation = Orientation.Horizontal, Spacing = 2 };

    /// <summary>A plugin's text at the caret (Fonte) or at the end of the note (Visual); the note saves by itself.</summary>
    public void InsertText(string insert, bool append = false)
    {
        if (_note is null || insert.Length == 0) return;
        _visual.FinishEdit();
        var text = Editor.Text ?? "";
        var (a, b) = VisualSurface.Range(Editor);
        if (append || OnSurface)
        {
            a = b = text.Length;
            if (text.Length > 0 && !text.EndsWith('\n')) insert = "\n" + insert;
        }
        ApplyEdit(new LegacyEditorTools.TextEdit(text[..a] + insert + text[b..], a + insert.Length, a + insert.Length));
        if (OnSurface) _visual.SetText(Editor.Text ?? "");
    }

    public Func<string, Task<string?>>? DataReader
    {
        get => _visual.DataReader;
        set => _visual.DataReader = value;
    }

    public Func<string, string?>? ProgressNoteResolver
    {
        get => _visual.ProgressNoteResolver;
        set => _visual.ProgressNoteResolver = value;
    }

    public async Task InsertProgressAsync()
    {
        if (_note is null || !IsMarkdown || Dialogs is null) return;
        _visual.FinishEdit();
        var note = _note;
        var baseline = Editor.Text;
        var headings = MarkdownEngine.SplitFrontmatter(baseline).Body.Split('\n')
            .Select(l => System.Text.RegularExpressions.Regex.Match(l, @"^ {0,3}#{1,6}\s+(.+?)\s*#*\s*$"))
            .Where(m => m.Success).Select(m => m.Groups[1].Value).ToList();
        var unique = headings.Where(h => headings.Count(x => x == h) == 1).ToList();
        var options = new List<DialogItem> { new("Meta numérica", Detail: "Valor atual, meta e quantidade restante"), new("Checklist desta nota", Detail: "Contagem automática de todas as tarefas") };
        if (unique.Count > 0) options.Add(new("Checklist de uma seção", Detail: "Só as tarefas sob um título"));
        var kind = await Dialogs.ChooseAsync("Inserir progresso", options);
        string? insert = null;
        if (kind == 0) insert = await ConfigureProgressAsync("label: Progresso\nvalue: 0\ntotal: 100");
        else if (kind == 1) insert = "```progress\nlabel: Tarefas\nsource: tasks\n```";
        else if (kind == 2 && await Dialogs.ChooseAsync("Seção", unique.Select(h => new DialogItem(h)).ToList()) is int pick)
            insert = "```progress\nlabel: " + unique[pick] + "\nsource: tasks\nsection: " + unique[pick] + "\n```";
        if (insert is null || !ReferenceEquals(note, _note) || Editor.Text != baseline) return;
        InsertText("\n\n" + insert + "\n");
    }

    /// <summary>CST-228: the pending tasks a summary counted; choosing one takes the caret (and the screen) to it.</summary>
    private async Task ShowPendingTasksAsync(NoteProgressResult result)
    {
        if (Dialogs is null) return;
        var note = _note;
        var baseline = Editor.Text;
        var pick = await Dialogs.ChooseAsync(result.Label + " — pendentes", result.Pending.Select(p => new DialogItem(p.Text.Length > 0 ? p.Text : "(tarefa sem texto)", Detail: "Linha " + (p.Line + 1))).ToList());
        if (pick is int i && ReferenceEquals(note, _note) && Editor.Text == baseline) GoToLine(result.Pending[i].Line + 1);
    }

    private async Task<string?> ConfigureProgressAsync(string body)
    {
        if (Dialogs is null) return null;
        var fields = body.Split('\n').Where(l => l.Contains(':')).Select(l => (Key: l[..l.IndexOf(':')].Trim(), Value: l[(l.IndexOf(':') + 1)..].Trim())).ToList();
        string Field(string key, string fallback) => fields.FirstOrDefault(p => p.Key == key).Value ?? fallback;
        // Property and linked-task directives are edited as Markdown through the same block editor.
        if (Field("source", "") == "tasks" || body.Contains('$') || fields.Any(f => f.Key == "note"))
        {
            var config = await Dialogs.PromptAsync(new PromptOptions("Configurar progresso", "Campos (campo: valor)", Value: body, Confirm: "Aplicar",
                Validate: v => NoteProgress.Evaluate(v, Editor.Text ?? "", ProgressNoteResolver).Error));
            return config is null ? null : "```progress\n" + config.Trim() + "\n```";
        }
        var label = await Dialogs.PromptAsync(new PromptOptions("Progresso", "Nome", Value: Field("label", "Progresso"), Confirm: "Continuar"));
        if (label is null) return null;
        static bool Number(string v, out decimal n) => decimal.TryParse(v.Replace(',', '.'), System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out n);
        var total = await Dialogs.PromptAsync(new PromptOptions("Progresso", "Meta", Value: Field("total", "100"), Confirm: "Continuar",
            Validate: v => Number(v, out var n) && n > 0 ? null : "Informe uma meta maior que zero."));
        if (total is null || !Number(total, out var maximum)) return null;
        var value = await Dialogs.PromptAsync(new PromptOptions("Progresso", "Valor atual", Value: Field("value", "0"), Confirm: "Aplicar",
            Validate: v => Number(v, out var n) && n <= maximum ? null : "Informe um valor de zero até a meta."));
        return value is not null && Number(value, out var current) ? NoteProgress.Manual(label, current, maximum) : null;
    }

    private async Task<string?> ConfigureProgressGuardedAsync(string body)
    {
        var note = _note;
        var baseline = Editor.Text;
        var result = await ConfigureProgressAsync(body);
        return ReferenceEquals(note, _note) && Editor.Text == baseline ? result : null;
    }

    // Commands and Visual changes enter Avalonia's input/undo path. Assigning Text
    // directly does not record an input operation and loses the ability to undo it.
    private void ReplaceSourceText(string next)
    {
        EditorInput.Replace(Editor, next);
    }

    private void ApplyEdit(LegacyEditorTools.TextEdit edit)
    {
        ReplaceSourceText(edit.Text);
        // the caret first: set after the selection, it collapsed it (CST-020)
        Editor.CaretIndex = edit.SelectionEnd;
        Editor.SelectionStart = edit.SelectionStart;
        Editor.SelectionEnd = edit.SelectionEnd;
        if (KeyboardFocusPolicy.AutoFocusOnOpen(OperatingSystem.IsAndroid())) Editor.Focus();
    }

    private async Task RunToolAsync(LegacyEditorTools.ToolbarButton tool)
    {
        // v23: in the Visual mode the bar acts on the block of the caret
        if (OnSurface) { _visual.Toolbar(tool.Id); return; }
        var text = Editor.Text ?? "";
        var (a, b) = (Editor.SelectionStart, Editor.SelectionEnd);
        if (tool.Special == "noteLink")
        {
            var names = Notes?.Invoke().Where(n => n.Path != _note?.Path).Select(n => n.Name).ToList() ?? [];
            if (names.Count == 0 || Dialogs is null)
            {
                Notify("Crie outra nota para poder vinculá-la.");   // informs only: the editor's toast (UC-69)
                return;
            }
            var pick = await Dialogs.ChooseAsync("Vincular nota", names.Select(n => new DialogItem(n, "file")).ToList());
            if (pick is not { } i) return;
            ApplyEdit(LegacyEditorTools.NoteLink(Editor.Text ?? text, a, b, names[i]));
            return;
        }
        // UC-55: a lit button turns its state off (the 1.8.4's insertAtCursor, ApplySource, only added marks: a lit B added
        // another pair), and Código puts the caret between the backticks; off buttons otherwise insert as the 1.8.4 did.
        var (s, e) = VisualSurface.Range(Editor);
        if (tool.Id is "bold" or "italic" or "code" && LegacyEditorTools.EnclosingMark(text, s, e, tool.Id) is not null)
        { ApplyEdit(LegacyVisualEdit.ToggleMark(text, s, e, tool.Id)); return; }
        if (tool.Id == "code") { ApplyEdit(LegacyVisualEdit.InlineCode(text, s, e)); return; }
        // bold and italic as in Visual: marks hugging the text (spaces outside), one pair per line, * inside a word
        if (tool.Id is "bold" or "italic") { ApplyEdit(LegacyVisualEdit.ToggleMark(text, s, e, tool.Id)); return; }
        // a heading, list, task or quote mark goes at the start of the line (never in the middle of a word), and comes
        // off when it is there: as in Visual
        if (tool.Id is "h1" or "h2" or "h3" or "list" or "task" or "quote" && tool.Md is { } mark)
        { ApplyEdit(LegacyVisualEdit.ToggleBlock(text, s, mark)); return; }
        if (LegacyEditorTools.ApplySource(tool, text, a, b) is { } edit) ApplyEdit(edit);
    }

    private void FormatCurrent()
    {
        if (_note is null) return;
        var (result, message) = LegacyEditorTools.Format(Editor.Text ?? "", Kind(_note.Path));
        if (result is not null) Editor.Text = result;
        if (message.Length > 0) Notify(message);
    }

    // ------------------------------------------------------------------ [[ suggestions

    /// <summary>
    /// The [[ suggestions' index of the vault's notes. It was rebuilt on every note opened (every note parsed and
    /// indexed, a vault of hundreds of notes per tap); now opening only marks it stale, and it is built the first time
    /// a [[ list needs it.
    /// </summary>
    private void RebuildIndex()
    {
        _index?.Dispose();
        _index = null;
        _store = null;
        _currentId = null;
        _indexStale = true;
    }

    private bool _indexStale = true;

    private KnowledgeIndex? Index()
    {
        if (!_indexStale) return _index;
        _indexStale = false;
        if (Notes is null) return null;
        var store = new DocumentStore();
        foreach (var n in Notes().Where(n => CanVisual(n.Path)))
            store.Upsert(new DocumentInput { Path = n.Path, Content = n.Path == _note?.Path ? _note.Content : n.Content });
        _store = store;
        _currentId = _note is null ? null : store.Get(_note.Path)?.Id;
        _index = new KnowledgeIndex(store);
        return _index;
    }

    /// <summary>
    /// wikiCandidates(query): knowledge.search(query, 20) without the open note, names the document titles; then the
    /// vault's other files (CST-040), by their name or, when two share it, their path. Names that start with what was
    /// typed come first, notes before files.
    /// </summary>
    /// <summary>The names the "[[" list shows now (tests).</summary>
    public IReadOnlyList<string> WikiSuggestions => _wiki.IsOpen ? _wiki.Names : [];

    private IReadOnlyList<string> Candidates(string query)
    {
        // CST-120: after "Nota#" the note's headings, after "Nota#^" its blocks; "#" alone is this note's
        if (query.IndexOf('#') is var hash and >= 0)
        {
            var notePart = query[..hash].Trim();
            var part = query[(hash + 1)..];
            var markdown = notePart.Length == 0 ? Editor.Text : LinkTarget(notePart, Notes?.Invoke().ToList() ?? [])?.Content;
            if (markdown is null) return [];
            bool blocks = part.StartsWith('^');
            var wanted = Urbe.Core.Assistant.AssistantTools.Fold(part.TrimStart('^').Trim());
            var names = blocks ? EmbedFragments.BlockIds(markdown).Select(id => "^" + id) : EmbedFragments.Headings(markdown);
            return [.. names.Where(n => Urbe.Core.Assistant.AssistantTools.Fold(n.TrimStart('^')).Contains(wanted, StringComparison.Ordinal))
                .Distinct().Select(n => notePart + "#" + n)];
        }
        // DEC-0059: every match (the list scrolls); before, 20 notes and 20 files
        var notes = Index() is not { } index ? [] : index.Search(query, int.MaxValue).Where(d => d.Id != _currentId).Select(d => d.Title).ToList();
        var all = Files?.Invoke().ToList() ?? [];
        if (all.Count == 0) return notes;
        var files = WikiTargets.Files(all, query, int.MaxValue).Select(f => WikiTargets.LinkName(f, all)).ToList();
        var q = Urbe.Core.Assistant.AssistantTools.Fold(query.Trim());
        bool Starts(string name) => q.Length > 0 && Urbe.Core.Assistant.AssistantTools.Fold(name).StartsWith(q, StringComparison.Ordinal);
        // nothing typed: the most recent notes and files first, as before, then all the others
        if (q.Length == 0) return [.. notes.Take(12), .. files.Take(8), .. notes.Skip(12), .. files.Skip(8)];
        return [.. notes.Where(Starts), .. files.Where(Starts), .. notes.Where(n => !Starts(n)), .. files.Where(f => !Starts(f))];
    }

    private void UpdateWiki()
    {
        if (OnSurface) return;
        var ctx = LegacyEditorTools.FindWikiContext(Editor.Text ?? "", Editor.CaretIndex);
        if (ctx is null) _wiki.Hide(); else _wiki.Show(Candidates(ctx.Query));
    }

    private void CommitWiki(string name)
    {
        if (LegacyEditorTools.CommitWiki(Editor.Text ?? "", Editor.CaretIndex, name) is { } edit) ApplyEdit(edit);
        _wiki.Hide();
    }

    /// <summary>
    /// Caixa (UC-44): asks for the type and an optional title, then `:::tipo título` … `:::` goes around the selection
    /// (Fonte) or the selection of the block being edited (Visual); with none, an empty box with the caret inside.
    /// </summary>
    public async Task InsertBoxAsync()
    {
        if (_note is null || !IsMarkdown) return;
        if (OnSurface) { _visual.Toolbar("box"); return; }
        var text = Editor.Text ?? "";
        var (a, b) = VisualSurface.Range(Editor);
        if (await AskBoxAsync() is not { } box) { if (KeyboardFocusPolicy.AutoFocusOnOpen(OperatingSystem.IsAndroid())) Editor.Focus(); return; }
        if (NoteContainers.Wrap(Editor.Text ?? text, a, b, box.Type, box.Title) is { } edit) ApplyEdit(edit);
    }

    private async Task<(string Type, string Title)?> AskBoxAsync()
    {
        if (Dialogs is null) return null;
        var type = await Dialogs.PromptAsync(new PromptOptions("Inserir caixa", "Tipo", Placeholder: "Ex.: ficha, aviso, dica",
            Hint: "Uma palavra, sem espaços. Vira :::tipo no texto.", Confirm: "Continuar",
            Validate: v => NoteContainers.IsType(v.Trim()) ? null : "Use uma palavra só (letras, números, - ou _)."));
        if (type is null) return null;
        var title = await Dialogs.PromptAsync(new PromptOptions("Inserir caixa", "Título (opcional)", Placeholder: "Ex.: Gandalf",
            Confirm: "Inserir", Required: false));
        if (title is null) return null;
        return (type.Trim(), title.Trim());
    }

    private async Task<string?> AskUrlAsync() =>
        Dialogs is null ? null : await Dialogs.PromptAsync(new PromptOptions("Inserir link", "Endereço", "https://", Confirm: "Inserir",
            Validate: v => LegacyVisualEdit.IsValidUrl(v) ? null : "Use um endereço começando com https://"));

    /// <summary>bindPreviewWikiLinks: open the note a wikilink names (exact path/title, else the single case-insensitive title match).</summary>
    public Action<string>? OpenWeb { get; set; }
    public async Task FollowLinkAsync(string name)
    {
        if(ReaderUris.Web(name) is { } web && OpenWeb is { } open){open(web.AbsoluteUri);return;}
        // CST-120: [[Nota#Título]] / [[Nota#^id]] open the note at that part; [[#Título]] is a part of this note
        var (linkTarget, fragment) = EmbedFragments.Split(name);
        if (fragment is not null)
        {
            if (linkTarget.Length == 0) { if (!RevealFragment(fragment)) Notify("Esta nota não tem “" + fragment + "”."); return; }
            name = linkTarget;
        }
        var all = Notes?.Invoke().ToList() ?? [];
        var exact = all.FirstOrDefault(n => string.Equals(n.Path, name, StringComparison.Ordinal) || string.Equals(n.Path, name + ".md", StringComparison.Ordinal));
        var matches = all.Where(n => string.Equals(n.Name, name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (exact is null && matches.Count == 0 && LinkTarget(name, all) is { } aliased) { exact = aliased; }
        var target = exact ?? (matches.Count == 1 ? matches[0] : null);
        // an alias of the properties (aliases: […]) names the note too
        if (target is null && matches.Count == 0 &&
            all.Count(n => NoteProperties.AliasesOf(n.Content).Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase))) > 1)
        { Notify("Alias ambíguo: mais de uma nota usa “" + name + "”."); return; }
        if (target is not null)
        {
            await NavigateAsync(target);
            if (fragment is not null && !RevealFragment(fragment)) Notify("A nota abriu, mas não tem “" + fragment + "”.");
            return;
        }
        if (matches.Count > 1) { Notify("Link ambíguo: use o caminho da nota."); return; }
        // CST-041: a link to a file that is not a note opens the file, never a new note named after it
        if (Files?.Invoke() is { } files && WikiTargets.ResolveFile(name, files) is { } file)
        {
            if (OpenFile is not null) await OpenFile(file + ((file.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) && PdfSourceReference.Parse(fragment) is not null || PartSourceReference.Parse(fragment) is not null) ? "#" + fragment : "")); else Notify("Arquivo: " + file);
            return;
        }
        // The 1.8.4 only said the note did not exist (owner, DEC-0045): offer to create it, next to this one.
        if (CreateLinked is null || Dialogs is null || !LegacyEditorTools.IsCreatableLinkName(name)) { Notify("A nota vinculada não existe."); return; }
        if (!await Dialogs.ConfirmAsync("Criar nota", $"A nota “{name}” ainda não existe. Criar agora?", "Criar nota")) return;
        if (!await CanLeaveAtlasAsync()) return;
        var saving = LeaveCurrentAsync();
        if (await CreateLinked(name) is { } made) Go(made);
        await saving;
    }

    // ------------------------------------------------------------------ small controls

    // a half of the Visual/Fonte switch: 36 dp tall inside the 40 dp track (the header row is the touch area, 48 dp+)
    private static Button Segment(string text)
    {
        var b = new Button
        {
            Content = text,
            Height = 36,
            MinWidth = 60,
            Padding = new Thickness(UrbeTokens.Space.S, 0),
            CornerRadius = new CornerRadius(UrbeTokens.Radius.M - 2),
            FontFamily = UrbeTheme.UiFont,
            FontWeight = FontWeight.SemiBold,
            FontSize = UrbeTokens.Type.Label.Size,
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        AutomationProperties.SetName(b, text);
        ToolTip.SetTip(b, text == "Visual" ? "Ver a nota formatada" : "Ver o Markdown");
        return UrbeMotion.Pressable(b, haptic: true);
    }

    private static void Style(Button b, bool active)
    {
        b.Background = active ? UrbeTheme.Brush(C.SurfaceOverlay) : Brushes.Transparent;
        b.Foreground = UrbeTheme.Brush(active ? C.TextPrimary : C.TextTertiary);
        b.Resources["ButtonBackgroundPointerOver"] = active ? UrbeTheme.Brush(C.SurfaceOverlay) : UrbeTheme.Brush(C.SurfaceOverlay, .5);
        b.Resources["ButtonBackgroundPressed"] = UrbeTheme.Brush(C.SurfaceOverlay);
        b.Resources["ButtonForegroundPointerOver"] = b.Foreground;
        b.Resources["ButtonForegroundPressed"] = UrbeTheme.Brush(C.TextPrimary);
        AutomationProperties.SetItemStatus(b, active ? "selecionado" : "");
    }
}
