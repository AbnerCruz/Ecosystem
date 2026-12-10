using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace Urbe.Client;

/// <summary>
/// The Notas screen of the 1.8.4 (src/explorer/mobile-ui.js, styles/explorer-mobile.css + theme.css #urbeMobileExplorer),
/// the base of the app since the city left it (ADD-0028): header with the vault's name and save state, Nova, Mais
/// opções and the host's actions, the "Buscar notas" field, the expandable tree of folders and notes, Recentes,
/// Favoritos, the Lixeira and the floating selection bar. It never reads or writes the vault: the notes come from
/// MainView/Urbe.Core and every action is raised as an event.
/// </summary>
public sealed class NotesExplorer : Border
{
    /// <summary>model.js folderId: how a folder is kept in the selection.</summary>
    public const string FolderPrefix = "folder:";

    private static readonly StringComparer Locale = StringComparer.InvariantCulture; // localeCompare

    private readonly TextBlock _title = new() { Text = "Explorer", FontSize = 24, FontWeight = FontWeight.Bold, LetterSpacing = -0.48, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _status = new() { FontSize = UrbeTokens.Type.Caption.Size, TextTrimming = TextTrimming.CharacterEllipsis, IsVisible = false };
    private readonly Border _mark = new() { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
    private string _homeTitle = "Explorer";
    private readonly Button _back, _new, _more, _close;
    private readonly Border _searchBox;
    private readonly TextBox _search = new()
    {
        PlaceholderText = "Buscar arquivos",
        FontSize = UrbeTokens.Type.Body.Size,
        FontWeight = FontWeight.Medium,
        Background = Brushes.Transparent,
        BorderThickness = new Thickness(0),
        Padding = new Thickness(0),
        MinHeight = 0,
        VerticalAlignment = VerticalAlignment.Center,
        VerticalContentAlignment = VerticalAlignment.Center
    };
    private readonly StackPanel _list = new() { Margin = new Thickness(8, 0, 8, 88) };
    private readonly Border _bar = new();
    private readonly TextBlock _newLabel = new() { Text = "Nova", FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UrbeTheme.Brush(UrbeTheme.Accent), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _count = new() { FontSize = 14, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0) };
    private readonly List<Button> _noteActions = [];
    private Button? _moveAction;
    private Button _renameAction = new();
    private readonly List<CityNote> _notes = [];
    private readonly List<string> _files = [];
    private readonly Dictionary<Control, string> _folderRows = [];
    private Control? _dropTarget;
    private readonly HashSet<string> _extraFolders = new(StringComparer.Ordinal);
    private readonly List<string> _selected = [];
    private readonly HashSet<string> _localExpanded = new(StringComparer.Ordinal) { "" };
    private readonly List<string> _visibleNotes = [];
    private readonly List<string> _visibleFolders = [];
    private string _view = "tree";
    private IReadOnlyList<TrashEntry>? _trash;
    private Collection? _collection;
    private bool _overlaid;

    public NotesExplorer()
    {
        Background = UrbeTheme.Brush(UrbeTheme.Bg);
        AddHandler(PointerMovedEvent, OnDragMoved, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, OnDragReleased, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        _title.Foreground = UrbeTheme.Brush(UrbeTheme.Text);
        _back = HeaderButton(UrbeTheme.Icons.Back, "Voltar para todas as notas");
        _back.Margin = new Thickness(-12, 0, 0, 0);
        _back.Click += (_, _) => Show("tree");
        _new = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    UrbeTheme.Icon(UrbeTheme.Icons.Plus, 18, UrbeTheme.Accent, 1.8),
                    _newLabel
                }
            },
            Height = 44,
            MinWidth = 44,
            Padding = new Thickness(10, 0, 14, 0),
            CornerRadius = new CornerRadius(12),
            Background = UrbeTheme.AccentSoft,
            BorderThickness = new Thickness(0),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(_new, "Nova nota");
        Avalonia.Automation.AutomationProperties.SetName(_new, "Nova nota");
        Ui.UrbeMotion.Pressable(_new);
        _new.Click += (_, _) => NewRequested?.Invoke();
        _more = HeaderButton(UrbeTheme.Icons.MoreUi, "Mais opções");
        _more.Click += (_, _) => MoreRequested?.Invoke();
        _close = HeaderButton(UrbeTheme.Icons.CloseUi, "Fechar");
        _close.Click += (_, _) => Closed?.Invoke();

        _close.IsVisible = false;

        // #urbeMobileExplorer>header: min-height 60px, padding 0 8px 0 20px, gap 4px; strong flex 1; buttons gap 2px
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { _new, _more, HeaderActions, _close } };
        _status.Foreground = UrbeTheme.Brush(UrbeTheme.Text3);
        var titles = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { _title, _status } };
        _syncLine.PointerPressed += (_, e) => { if (_syncLine.IsVisible) { e.Handled = true; SyncRequested?.Invoke(); } };
        var header = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), MinHeight = 60, Margin = new Thickness(20, 0, 8, 0) };
        Grid.SetColumn(_back, 0);
        Grid.SetColumn(_mark, 1);
        Grid.SetColumn(titles, 2);
        Grid.SetColumn(buttons, 3);
        header.Children.Add(_back);
        header.Children.Add(_mark);
        header.Children.Add(titles);
        header.Children.Add(buttons);
        // a narrow drawer (a phone): "+ Nova" becomes "+" and the title a size smaller, so the name of the vault and
        // its status fit instead of "Expl…" / "Nenhuma pa…"
        header.SizeChanged += (_, e) =>
        {
            bool narrow = e.NewSize.Width < 420;
            _newLabel.IsVisible = !narrow;
            _new.Padding = narrow ? new Thickness(0) : new Thickness(10, 0, 14, 0);
            _new.Width = narrow ? 44 : double.NaN;
            ((StackPanel)_new.Content!).HorizontalAlignment = narrow ? HorizontalAlignment.Center : HorizontalAlignment.Left;
            _title.FontSize = narrow ? 20 : 24;
        };

        // .ume-search: 12px above (measured in the 1.8.4: the field at y 72 under a 60px header), 16px sides, 8px below; label 44px, padding 0 14px, gap 10px, radius 12, surface-2
        _search.Foreground = UrbeTheme.Brush(UrbeTheme.Text);
        var searchIcon = UrbeTheme.Icon(UrbeTheme.Icons.SearchUi, 18, UrbeTheme.Text3, 1.8);
        searchIcon.VerticalAlignment = VerticalAlignment.Center;
        searchIcon.Margin = new Thickness(0, 0, 10, 0);
        DockPanel.SetDock(searchIcon, Dock.Left);
        _searchBox = new Border
        {
            Height = 44,
            Margin = new Thickness(16, 12, 16, 8),
            Padding = new Thickness(14, 0),
            CornerRadius = new CornerRadius(12),
            Background = UrbeTheme.Brush(UrbeTheme.Surface2),
            BorderBrush = Brushes.Transparent,
            BorderThickness = new Thickness(1),
            Child = new DockPanel { Children = { searchIcon, _search } }
        };
        _search.GotFocus += (_, _) => _searchBox.BorderBrush = UrbeTheme.Brush(UrbeTheme.Line2);
        _search.LostFocus += (_, _) => _searchBox.BorderBrush = Brushes.Transparent;
        _search.TextChanged += (_, _) => Show((_search.Text ?? "").Trim().Length > 0 ? "search" : "tree");

        var scroll = new ScrollViewer
        {
            Content = _list,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        _scroll = scroll;
        // UC-78: with many rows only the ones near the screen are made; scrolling makes the next ones
        scroll.ScrollChanged += (_, _) => { if (_rows is not null) Realize(); };
        // a finger that scrolls the list, or only stops it, neither opens nor selects the row under it (22/10/2026)
        TouchIntent.Attach(scroll);
        var layout = new Grid { RowDefinitions = new RowDefinitions("Auto,Auto,*") };
        // the sync line is a row of its own under the header, the whole width: it never competes with the buttons for room
        var top = new StackPanel { Children = { header, _syncLine } };
        Grid.SetRow(top, 0);
        Grid.SetRow(_searchBox, 1);
        Grid.SetRow(scroll, 2);
        layout.Children.Add(top);
        layout.Children.Add(_searchBox);
        layout.Children.Add(scroll);
        var bar = SelectionBar();
        Grid.SetRow(bar, 2);
        layout.Children.Add(bar);
        Child = layout;

        KeyDown += (_, e) =>
        {
            // F2 (UC-83): the one item selected is renamed in its row
            if (e.Key == Key.F2 && _selected.Count == 1 && BeginRename(_selected.First())) { e.Handled = true; return; }
            // Escape: clears the search, otherwise goes back to the tree, or to the editor when shown over it
            if (e.Key != Key.Escape) return;
            if ((_search.Text ?? "").Length > 0) SearchText = "";
            else if (_view is "trash" or "collection") Show("tree");
            else if (_overlaid) Closed?.Invoke();
            else return;
            e.Handled = true;
        };
        Render();
    }

    /// <summary>Fechar, while Notas is shown over the editor (<see cref="Overlaid"/>).</summary>
    public event Action? Closed;
    /// <summary>The header's Nova (newMenu: "Criar").</summary>
    public event Action? NewRequested;
    /// <summary>The header's "Mais opções" (moreMenu).</summary>
    public event Action? MoreRequested;
    /// <summary>The empty tree's "Criar primeira nota" (createNote).</summary>
    public event Action? CreateFirstNoteRequested;
    /// <summary>Lixeira: Restaurar (the trashed document's id).</summary>
    public event Action<string>? RestoreRequested;
    /// <summary>Lixeira: ✕ Excluir de vez (the trashed document's id).</summary>
    public event Action<string>? PurgeRequested;
    /// <summary>Lixeira: Esvaziar.</summary>
    public event Action? EmptyTrashRequested;

    /// <summary>Restaurar tudo, in the Lixeira.</summary>
    public event Action? RestoreAllRequested;
    public event Action<CityNote>? NoteRequested;

    /// <summary>A tap on a file that is not a note (an image, a PDF…): the host shows it (DEC-0045, UC-38).</summary>
    public event Action<string>? FileRequested;

    /// <summary>The "⋯" of a folder row: the host shows what can be done with that folder (DEC-0045, UC-38).</summary>
    public event Action<string>? FolderMenuRequested;

    /// <summary>Notes and folders held and dragged onto a folder row: move them there (DEC-0045, UC-38, UC-54); notes by
    /// path, folders as "folder:" + their path.</summary>
    public event Action<IReadOnlyList<string>, string>? MoveRequested;

    /// <summary>A file that is not a note, held and dragged onto a folder row: move it there (UC-54).</summary>
    public event Action<string, string>? FileMoveRequested;
    /// <summary>An action of the selection bar (.ume-actions): "open", "favorite", "move", "duplicate", "group" or "delete",
    /// with the selection: notes by path, folders as "folder:" + their path (model.js folderId).</summary>
    public event Action<string, IReadOnlyList<string>>? SelectionAction;

    /// <summary>Where the folders open in the tree are kept (model.expanded); without one, for the session only.</summary>
    public ExplorerState? State { get; set; }

    /// <summary>How long a press must last to be a hold (mobile-ui.js HOLD: 430 ms).</summary>
    public TimeSpan HoldDelay { get; set; } = TimeSpan.FromMilliseconds(430);

    /// <summary>One item of the trash as the Lixeira lists it (renderTrash): the document's id and title, its path.</summary>
    public sealed record TrashEntry(string Id, string Title, string OriginalPath);

    /// <summary>
    /// UC-83: the tree starts with Favoritos and Recentes (with how many each holds) and a "Projetos" heading, as a
    /// sidebar does; off, the tree is the 1.8.4's.
    /// </summary>
    public bool ShowsSections { get => _sections; set { _sections = value; Render(); } }

    private bool _sections;

    /// <summary>A section of the sidebar was chosen ("favorites" or "recent").</summary>
    public event Action<string>? SectionRequested;

    /// <summary>A collection view (Recentes, Favoritos: renderCollection).</summary>
    public sealed record Collection(string Title, IReadOnlyList<CityNote> Notes, string EmptyTitle, string EmptyText);

    /// <summary>The Lixeira view (show('trash')); null goes back to the tree.</summary>
    public void ShowTrash(IReadOnlyList<TrashEntry>? items)
    {
        _trash = items;
        if (items is not null) { _collection = null; _view = "trash"; }
        else if (_view == "trash") _view = "tree";
        Render();
    }

    /// <summary>show('recent') / show('favorites'); null goes back to the tree.</summary>
    public void ShowCollection(Collection? collection)
    {
        _collection = collection;
        if (collection is not null) { _trash = null; _view = "collection"; }
        else if (_view == "collection") _view = "tree";
        Render();
    }

    /// <summary>The title of the collection shown, or null.</summary>
    public string? CollectionTitle => _view == "collection" ? _collection?.Title : null;

    /// <summary>The Lixeira is shown.</summary>
    public bool ShowingTrash => _view == "trash";

    /// <summary>The selection (model.selection), in the order it was made: notes by path, folders as "folder:" + path.</summary>
    public IReadOnlyList<string> SelectedPaths => _selected.ToList();

    /// <summary>currentFolder(): the first selected folder, or the root ("") — where Nova creates.</summary>
    public string CurrentFolder => _selected.FirstOrDefault(x => x.StartsWith(FolderPrefix, StringComparison.Ordinal)) is { } f ? f[FolderPrefix.Length..] : "";

    public string SearchText
    {
        get => _search.Text ?? string.Empty;
        set
        {
            _search.Text = value;
            Show(value.Trim().Length > 0 ? "search" : "tree"); // deterministic even before Avalonia raises TextChanged
        }
    }

    /// <summary>The notes whose rows are shown, in order.</summary>
    public IReadOnlyList<string> VisibleNotePaths { get { Fresh(); return _visibleNotes.ToArray(); } }

    /// <summary>The folders whose rows are shown, in order.</summary>
    public IReadOnlyList<string> VisibleFolderPaths { get { Fresh(); return _visibleFolders.ToArray(); } }

    /// <summary>Notas shown over the open editor ("Mostrar nas notas"): it has Fechar, which goes back to the editor.</summary>
    public bool Overlaid
    {
        get => _overlaid;
        set
        {
            _overlaid = value;
            _close.IsVisible = value;
        }
    }

    private readonly DockPanel _syncLine = new() { IsVisible = false, Margin = new Thickness(20, -8, 8, 6), MinHeight = 28, Background = Brushes.Transparent, LastChildFill = true };
    private readonly Border _syncDot = new() { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
    private readonly TextBlock _syncText = new() { FontSize = UrbeTokens.Type.Caption.Size, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>The sync line was tapped: the host opens Sincronização.</summary>
    public event Action? SyncRequested;

    /// <summary>
    /// The state of the vault's sync, under the title (null hides it: sync is off, the default). The words carry the state; the
    /// dot only repeats it in <paramref name="color"/> (UX.md P12).
    /// </summary>
    public void SetSyncLine(string? text, string color = UrbeTheme.Text3)
    {
        if (_syncLine.Children.Count == 0) { DockPanel.SetDock(_syncDot, Dock.Left); _syncLine.Children.Add(_syncDot); _syncLine.Children.Add(_syncText); }
        _syncLine.IsVisible = !string.IsNullOrEmpty(text);
        _syncText.Text = text ?? "";
        _syncText.Foreground = UrbeTheme.Brush(color == UrbeTheme.Text3 ? UrbeTheme.Text3 : color);
        _syncDot.Background = UrbeTheme.Brush(color);
        Avalonia.Automation.AutomationProperties.SetName(_syncLine, text is null ? "" : "Sincronização: " + text + ". Toque para abrir.");
        ToolTip.SetTip(_syncLine, text);
    }

    /// <summary>The sync line as shown (tests); null when hidden.</summary>
    public string? SyncLine => _syncLine.IsVisible ? _syncText.Text : null;

    /// <summary>The host's buttons in the header, after Mais opções (plugins, Configurações).</summary>
    public StackPanel HeaderActions { get; } = new() { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };

    /// <summary>The title of the tree: the vault's name ("Explorer" without one).</summary>
    public string HomeTitle
    {
        get => _homeTitle;
        set { _homeTitle = string.IsNullOrWhiteSpace(value) ? "Explorer" : value; Render(); }
    }

    /// <summary>A short line under the title (no folder open, read only, a save that failed); null hides it.</summary>
    public string? Status
    {
        get => _status.IsVisible ? _status.Text : null;
        set { _status.Text = value ?? ""; _status.IsVisible = !string.IsNullOrEmpty(value); }
    }

    /// <summary>
    /// The vault is being read: an empty list says so instead of "Nenhuma nota ainda" (observation of 22/10/2026: the
    /// opening showed no notes, as if there were no vault).
    /// </summary>
    public bool Opening
    {
        get => _opening;
        set { if (_opening == value) return; _opening = value; Render(); }
    }

    private bool _opening;

    /// <summary>What stands before the title (the save state's dot).</summary>
    public Control? TitleMark
    {
        get => _mark.Child;
        set => _mark.Child = value;
    }

    /// <summary>The title shown now (the view's: the vault, Lixeira, Busca or a collection).</summary>
    public string Title => _title.Text ?? "";

    /// <summary>
    /// The notes of the vault (documents) and the folders the tree shows even without notes (model.folders: the
    /// folders recorded in .urbe/notas.json, empty ones too). The selection is cleared; the open
    /// folders stay open, as the 1.8.4 keeps them.
    /// </summary>
    public void SetNotes(IEnumerable<CityNote> notes, IEnumerable<string>? folders = null)
    {
        ArgumentNullException.ThrowIfNull(notes);
        var before = TreeSignature();
        _notes.Clear();
        _notes.AddRange(notes.Where(n => !string.IsNullOrWhiteSpace(n.Path)));
        _extraFolders.Clear();
        foreach (var f in folders ?? []) if (!string.IsNullOrEmpty(f)) _extraFolders.Add(f);
        // an action that changed the tree (moved, duplicated, deleted) ends the selection, as a file manager does; a
        // refresh that changed nothing (a save, the folder read again) keeps a selection being made (observation of
        // 15/11/2026: "não consigo organizar meu vault")
        if (TreeSignature() != before) _selected.Clear();
        Render();
    }

    private string TreeSignature() =>
        string.Join("\n", _notes.Select(n => n.Path)) + "\u001f" + string.Join("\n", _extraFolders.Order(StringComparer.Ordinal));

    /// <summary>
    /// The files of the vault that are not notes (images, PDFs, other attachments). The 1.8.4 listed only the notes;
    /// the owner asked for every file with its extension (DEC-0045, UC-38).
    /// </summary>
    public void SetFiles(IEnumerable<string> paths)
    {
        _files.Clear();
        _files.AddRange(paths.Where(p => !string.IsNullOrWhiteSpace(p) && _notes.TrueForAll(n => n.Path != p)).Distinct(StringComparer.Ordinal));
        Render();
    }

    /// <summary>The non-note file rows shown now.</summary>
    public IReadOnlyList<string> VisibleFilePaths { get { Fresh(); return _visibleFiles.ToArray(); } }

    private readonly List<string> _visibleFiles = [];

    /// <summary>The icon of a file by its extension: notes and texts, pages, images, code and data, other files.</summary>
    public static string IconFor(string path)
    {
        var p = path.ToLowerInvariant();
        if (p.EndsWith(".page.json", StringComparison.Ordinal) || p.EndsWith(".template.json", StringComparison.Ordinal)) return UrbeTheme.Icons.Page;
        var ext = System.IO.Path.GetExtension(p);
        return ext switch
        {
            ".md" or ".markdown" or ".txt" => UrbeTheme.Icons.File,
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".svg" or ".bmp" or ".avif" => UrbeTheme.Icons.Image,
            ".pdf" => UrbeTheme.Icons.Book,
            _ when Urbe.Core.VaultTextFiles.IsText(p) => UrbeTheme.Icons.FileCode,
            _ => UrbeTheme.Icons.FileOther
        };
    }

    /// <summary>A tap on a visible non-note file row.</summary>
    public bool TryOpenFile(string path)
    {
        Fresh();
        if (!_visibleFiles.Contains(path)) return false;
        // while selecting, a file is chosen like a note (images, PDFs and audio are organized with them)
        if (_selected.Count > 0) { Toggle(path); return true; }
        FileRequested?.Invoke(path);
        return true;
    }

    /// <summary>A visible file joins the selection (or starts it): "Selecionar" in its menu, a hold while selecting.</summary>
    public bool SelectFile(string path)
    {
        Fresh();
        if (!_visibleFiles.Contains(path)) return false;
        if (!_selected.Contains(path)) Toggle(path);
        return true;
    }

    /// <summary>Holding a non-note file (menuEntradaExplorer: Visualizar, Renomear, Mover, Excluir).</summary>
    public event Action<string>? FileMenuRequested;

    /// <summary>A hold on a visible non-note file row.</summary>
    public bool HoldFile(string path)
    {
        Fresh();
        if (!_visibleFiles.Contains(path)) return false;
        FileMenuRequested?.Invoke(path);
        return true;
    }

    /// <summary>The "⋯" of a visible folder row.</summary>
    public bool OpenFolderMenu(string folder)
    {
        Fresh();
        if (!_visibleFolders.Contains(folder)) return false;
        FolderMenuRequested?.Invoke(folder);
        return true;
    }

    /// <summary>
    /// Drops the selection on <paramref name="folder"/> (what a drag onto a folder row does): the notes not already
    /// there and the folders that can go there (not the folder itself, one above it or one already in it), each folder
    /// with what is inside it. False when nothing would move.
    /// </summary>
    public bool DropSelectionOn(string folder)
    {
        var folders = _selected.Where(x => x.StartsWith(FolderPrefix, StringComparison.Ordinal)).Select(x => x[FolderPrefix.Length..])
            .Where(f => f.Length > 0 && f != folder && !folder.StartsWith(f + "/", StringComparison.Ordinal) && Dir(f) != folder).ToList();
        folders = folders.Where(f => !folders.Any(g => f.StartsWith(g + "/", StringComparison.Ordinal))).ToList();
        var notes = _selected.Where(x => !x.StartsWith(FolderPrefix, StringComparison.Ordinal) && Dir(x) != folder
            && !folders.Any(f => x.StartsWith(f + "/", StringComparison.Ordinal))).ToList();
        if (notes.Count == 0 && folders.Count == 0) return false;
        MoveRequested?.Invoke([.. folders.Select(f => FolderPrefix + f), .. notes], folder);
        return true;
    }

    /// <summary>Drops a visible file that is not a note on <paramref name="folder"/>. False when it is already there.</summary>
    public bool DropFileOn(string path, string folder)
    {
        Fresh();
        if (!_visibleFiles.Contains(path) || Dir(path) == folder) return false;
        FileMoveRequested?.Invoke(path, folder);
        return true;
    }

    /// <summary>Selects every note and file shown now (with what was selected already); the rows and the bar change, not the tree.</summary>
    public void SelectAllShown()
    {
        Fresh();
        // the files shown (images, PDFs, audio) too: a folder of pictures moves in one tap
        foreach (var path in _visibleNotes.Concat(_visibleFiles))
        {
            if (_selected.Contains(path)) continue;
            _selected.Add(path);
            if (_rowButtons.TryGetValue(path, out var b)) PaintSelected(b, true);
        }
        RenderBar();
    }

    /// <summary>
    /// CST-010: Voltar inside Notas closes what is going on there first: a selection, a name being typed, then the
    /// Lixeira, a collection or a search (back to the tree). False when there is nothing to close here.
    /// </summary>
    public bool HandleBack()
    {
        if (_selected.Count > 0) { ClearSelection(); return true; }
        if (_renaming is not null) { _renaming = null; Render(); return true; }
        if (_view is "trash" or "collection") { Show("tree"); return true; }
        if (_view == "search" || (_search.Text ?? "").Length > 0) { _search.Text = ""; Show("tree"); return true; }
        return false;
    }

    /// <summary>The tree ordered again (Ordenar, in the Explorer's ⋯).</summary>
    public void Resort() => Render(force: true);

    /// <summary>model.clear().</summary>
    public void ClearSelection()
    {
        _selected.Clear();
        Render();
    }

    /// <summary>isExpanded(path).</summary>
    public bool IsExpanded(string folder) => State?.IsExpanded(folder) ?? _localExpanded.Contains(folder);

    private void Expand(string folder, bool value)
    {
        if (State is { } s) s.Expand(folder, value);
        else if (value) _localExpanded.Add(folder);
        else _localExpanded.Remove(folder);
    }

    /// <summary>A tap on a visible folder row (activate): toggles it in the selection while one exists, otherwise opens or
    /// closes it in the tree.</summary>
    public bool TapFolder(string folder)
    {
        Fresh();
        if (!_visibleFolders.Contains(folder)) return false;
        if (_selected.Count > 0) { Toggle(FolderPrefix + folder); return true; }
        Expand(folder, !IsExpanded(folder));
        Render();
        return true;
    }

    /// <summary>Opens a visible folder in the tree (or, while selecting, toggles it, as a tap does); false when it is not
    /// shown.</summary>
    public bool TryEnterFolder(string folder)
    {
        Fresh();
        if (!_visibleFolders.Contains(folder)) return false;
        if (_selected.Count > 0) { Toggle(FolderPrefix + folder); return true; }
        if (!IsExpanded(folder)) { Expand(folder, true); Render(); }
        return true;
    }

    /// <summary>The hold of a visible folder row: model.select('folder:' + path, 'toggle').</summary>
    public bool HoldFolder(string folder)
    {
        Fresh();
        if (!_visibleFolders.Contains(folder)) return false;
        // a hold selects (and starts a drag); it never takes a selected row out: a tap does that (CST-037)
        if (!_selected.Contains(FolderPrefix + folder)) Toggle(FolderPrefix + folder);
        return true;
    }

    /// <summary>A tap on a visible note row (activate): toggles it while a selection exists, otherwise opens it.</summary>
    public bool TryOpenNote(string path)
    {
        Fresh();
        if (!_visibleNotes.Contains(path)) return false;
        if (_selected.Count > 0) { Toggle(path); return true; }
        if (_notes.Find(n => n.Path == path) is { } note) NoteRequested?.Invoke(note);
        return true;
    }

    /// <summary>The hold of a visible note row (what the gesture raises): model.select(id,'toggle').</summary>
    public bool HoldNote(string path)
    {
        Fresh();
        if (!_visibleNotes.Contains(path)) return false;
        if (!_selected.Contains(path)) Toggle(path);
        return true;
    }

    /// <summary>model.select(id,'toggle'): only the row and the bar change, the tree is not rebuilt (a tap while
    /// selecting answers at once, however big the vault is).</summary>
    private void Toggle(string id)
    {
        if (!_selected.Remove(id)) _selected.Add(id);
        if (_rowButtons.TryGetValue(id, out var button)) PaintSelected(button, _selected.Contains(id));
        else Render();
        RenderBar();
    }

    /// <summary>The button of each note and folder row made now (its path, or <see cref="FolderPrefix"/> and the folder).</summary>
    private readonly Dictionary<string, Button> _rowButtons = new(StringComparer.Ordinal);

    private Control Registered(string key, Control row)
    {
        if ((row as Button ?? (row as Panel)?.Children.OfType<Button>().FirstOrDefault()) is { } b)
        {
            _rowButtons[key] = b;
            if (_selected.Contains(key)) Avalonia.Automation.AutomationProperties.SetItemStatus(b, "selecionada");
        }
        return row;
    }

    private static void PaintSelected(Button button, bool selected)
    {
        button.Background = selected ? UrbeTheme.AccentSoft : Brushes.Transparent;
        button.BorderBrush = selected ? UrbeTheme.Brush(UrbeTheme.Accent, .35) : Brushes.Transparent;
        // CST-105: the screen reader says the row is chosen, not only the colour shows it
        Avalonia.Automation.AutomationProperties.SetItemStatus(button, selected ? "selecionada" : null);
    }

    /// <summary>What the screen reader says of the row's state ("selecionada" or null; tests).</summary>
    public string? RowStatus(string key) => _rowButtons.TryGetValue(key, out var b) ? Avalonia.Automation.AutomationProperties.GetItemStatus(b) : null;

    /// <summary>Whether the row of this item is drawn selected now (tests).</summary>
    public bool IsRowSelected(string key) => _rowButtons.TryGetValue(key, out var b) && b.Background is { } bg && !ReferenceEquals(bg, Brushes.Transparent);

    private void Show(string view)
    {
        _view = view;
        if (view != "trash") _trash = null;
        if (view != "collection") _collection = null;
        Render();
    }

    // ------------------------------------------------------------------ render

    private bool _stale;

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && IsVisible && _stale) Render();
    }

    /// <summary>The list as it is now, even while hidden (what callers read of it is never out of date).</summary>
    private void Fresh()
    {
        if (_stale) Render(force: true);
    }

    private void Render(bool force = false)
    {
        // hidden: the list is rebuilt when it shows again, not on every save of a note behind the editor (UC-48)
        if (!IsVisible && !force) { _stale = true; return; }
        _stale = false;
        // setHeader: the title of the view; back outside tree/search; the search field only in tree/search
        _title.Text = _view switch { "trash" => "Lixeira", "search" => "Busca", "collection" => _collection?.Title ?? _homeTitle, _ => _homeTitle };
        _mark.IsVisible = _view is "tree" or "search";
        _back.IsVisible = _view is "trash" or "collection";
        _searchBox.IsVisible = _view is "tree" or "search";
        _list.Children.Clear();
        _rows = null;
        _made.Clear();
        _visibleNotes.Clear();
        _visibleFolders.Clear();
        _visibleFiles.Clear();
        _folderRows.Clear();
        _rowButtons.Clear();
        switch (_view)
        {
            case "trash": RenderTrash(_trash ?? []); break;
            case "collection" when _collection is { } c: RenderCollection(c); break;
            case "search": RenderSearch(); break;
            default: RenderTree(); break;
        }
        RenderBar();
    }

    /// <summary>model.tree(): folders (model.folders and the folders of the documents) and documents; in each folder the
    /// folders first, then by name (localeCompare); flatten() shows the children of the open folders.</summary>
    private void RenderTree()
    {
        var folders = new HashSet<string>(StringComparer.Ordinal);
        void Ensure(string path) { for (var f = path; f.Length > 0 && folders.Add(f); f = Dir(f)) { } }
        foreach (var f in _extraFolders) Ensure(f);
        foreach (var n in _notes) Ensure(Dir(n.Path));
        foreach (var f in _files) Ensure(Dir(f));
        // what is in each folder, gathered once (it was searched again for every folder: slow with many notes — UC-48)
        var inside = new Dictionary<string, List<(int Kind, string Path, string Name)>>(StringComparer.Ordinal);
        void Put(string parent, (int, string, string) item)
        {
            if (!inside.TryGetValue(parent, out var list)) inside[parent] = list = [];
            list.Add(item);
        }
        foreach (var f in folders) Put(Dir(f), (0, f, Base(f)));
        // how many notes each folder holds, its subfolders included: where the vault grows shows in the tree
        _noteCounts.Clear();
        foreach (var n in _notes)
            for (var f = Dir(n.Path); f.Length > 0; f = Dir(f)) _noteCounts[f] = _noteCounts.GetValueOrDefault(f) + 1;
        var notesByPath = new Dictionary<string, CityNote>(StringComparer.Ordinal);
        foreach (var n in _notes) { notesByPath.TryAdd(n.Path, n); Put(Dir(n.Path), (1, n.Path, Base(n.Path))); }
        foreach (var f in _files) Put(Dir(f), (2, f, Base(f)));
        void Walk(string parent, int depth)
        {
            if (!inside.TryGetValue(parent, out var here)) return;
            // folders first, then every file by its name with the extension (notes and attachments together)
            // folders first, by name; then the notes and files by name, or the notes newest first (then the files)
            var sort = State?.Sort ?? "nome";
            string When(string path) => notesByPath.TryGetValue(path, out var n) ? (sort == "criadas" ? n.Created : n.Modified) ?? "" : "";
            var kids = sort == "nome"
                ? here.OrderBy(k => k.Kind == 0 ? 0 : 1).ThenBy(k => k.Name, Locale).ToList()
                : here.OrderBy(k => k.Kind).ThenByDescending(k => k.Kind == 1 ? When(k.Path) : "", StringComparer.Ordinal).ThenBy(k => k.Name, Locale).ToList();
            foreach (var k in kids)
            {
                if (k.Kind == 0)
                {
                    bool open = IsExpanded(k.Path);
                    _visibleFolders.Add(k.Path);
                    var folder = k.Path;
                    var name = k.Name;
                    var d = depth;
                    if (_renaming == FolderPrefix + folder) Emit(() => RenameRow(FolderPrefix + folder, name, d));
                    else Emit(() =>
                    {
                        var row = FolderRow(folder, name, d, open);
                        _folderRows[row] = folder;
                        return row;
                    });
                    if (open) Walk(k.Path, depth + 1);
                }
                else if (k.Kind == 1) AddNoteRow(notesByPath[k.Path], depth, withPath: false);
                else AddFileRow(k.Path, depth, withPath: false);
            }
        }
        if (_sections && (_notes.Count > 0 || _files.Count > 0 || folders.Count > 0)) AddSections();
        _pending = [];
        Walk("", 0);
        var rows = _pending;
        _pending = null;
        if (rows.Count <= VirtualFrom) foreach (var make in rows) _list.Children.Add(make());
        else
        {
            _rows = rows;
            _rowsAt = _list.Children.Count;
            _realized = (-1, -1);
            Realize();
        }
        if (_list.Children.Count == 0)
            _list.Children.Add(_opening ? Empty("Abrindo suas notas…", "")
                : EmptyWithAction("Nenhuma nota ainda", "Suas notas são arquivos Markdown na pasta que você escolher.", "Criar primeira nota"));
    }

    // ------------------------------------------------------------------ renaming in place (UC-83)

    private string? _renaming;

    /// <summary>A row renamed in place: the item (a note's path, or <see cref="FolderPrefix"/> and the folder) and the name typed.</summary>
    public event Action<string, string>? RenameCommitted;

    /// <summary>The item being renamed in place now, or null (tests).</summary>
    public string? Renaming => _renaming;

    /// <summary>
    /// Turns the row of a note (its path) or folder (<see cref="FolderPrefix"/> and the folder) into a box with its name:
    /// Enter (or leaving the box) renames it, Esc leaves it as it was. False when the row is not in the tree now.
    /// </summary>
    public bool BeginRename(string key)
    {
        bool folder = key.StartsWith(FolderPrefix, StringComparison.Ordinal);
        if (_view != "tree" || (folder ? !_visibleFolders.Contains(key[FolderPrefix.Length..]) : !_visibleNotes.Contains(key))) return false;
        _selected.Clear();
        _renaming = key;
        Render();
        return true;
    }

    private Control RenameRow(string key, string name, int depth)
    {
        bool folder = key.StartsWith(FolderPrefix, StringComparison.Ordinal);
        var box = new TextBox
        {
            Text = name, FontSize = UrbeTokens.Type.Callout.Size, MinHeight = 40, VerticalContentAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8 + depth * 16, 2, 8, 2), CornerRadius = new CornerRadius(10),
            Background = UrbeTheme.Brush(UrbeTheme.Surface2), Foreground = UrbeTheme.Brush(UrbeTheme.Text), BorderBrush = UrbeTheme.Brush(UrbeTheme.Accent)
        };
        Avalonia.Automation.AutomationProperties.SetName(box, "Novo nome");
        bool done = false;
        void Finish(bool keep)
        {
            if (done) return;
            done = true;
            _renaming = null;
            var typed = (box.Text ?? "").Trim();
            Render();
            if (keep && typed.Length > 0 && typed != name) RenameCommitted?.Invoke(key, typed);
        }
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.Enter) { e.Handled = true; Finish(true); }
            else if (e.Key == Avalonia.Input.Key.Escape) { e.Handled = true; Finish(false); }
        };
        box.LostFocus += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => Finish(true));
        box.AttachedToVisualTree += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            box.Focus();
            // the name without its extension is selected, as a file explorer does
            int dot = folder ? -1 : name.LastIndexOf('.');
            box.SelectionStart = 0;
            box.SelectionEnd = dot > 0 ? dot : name.Length;
        });
        return box;
    }

    // ------------------------------------------------------------------ many rows (UC-78)

    /// <summary>From this many rows of the tree on, only the ones near the screen are made.</summary>
    public const int VirtualFrom = 150;
    private const int Spare = 40;            // rows made above and below the screen
    private ScrollViewer? _scroll;
    private List<Func<Control>>? _pending;  // the rows of the tree being walked
    private List<Func<Control>>? _rows;     // all the rows, when they are many
    private int _rowsAt;                     // where they start in the list (after the sections)
    private (int First, int Last) _realized;
    private double _rowHeight = 48;
    private readonly Dictionary<int, Control> _made = [];

    /// <summary>How many rows of the tree are made now (tests).</summary>
    public int MadeRows => _rows is null ? _list.Children.Count : _made.Count;

    private void Emit(Func<Control> make)
    {
        if (_pending is not null) _pending.Add(make);
        else _list.Children.Add(make());
    }

    /// <summary>The rows near the screen, between two spacers the height of the rest.</summary>
    private void Realize()
    {
        if (_rows is not { } rows || _scroll is null) return;
        double top = Math.Max(0, _scroll.Offset.Y - _rowsAt * _rowHeight);
        double height = _scroll.Viewport.Height > 0 ? _scroll.Viewport.Height : 900;
        int first = Math.Clamp((int)(top / _rowHeight) - Spare, 0, rows.Count);
        int last = Math.Clamp((int)((top + height) / _rowHeight) + Spare, first, rows.Count);
        // scrolling inside what is made already changes nothing
        if (_realized.First >= 0 && first >= _realized.First && last <= _realized.Last) return;
        first = Math.Max(0, first - Spare / 2);
        last = Math.Min(rows.Count, last + Spare / 2);
        while (_list.Children.Count > _rowsAt) _list.Children.RemoveAt(_list.Children.Count - 1);
        foreach (var gone in _made.Keys.Where(i => i < first || i >= last).ToList()) _made.Remove(gone);
        _list.Children.Add(new Border { Height = first * _rowHeight });
        for (int i = first; i < last; i++)
        {
            if (!_made.TryGetValue(i, out var row)) _made[i] = row = rows[i]();
            _list.Children.Add(row);
        }
        _list.Children.Add(new Border { Height = (rows.Count - last) * _rowHeight });
        _realized = (first, last);
        // the rows' real height, once one has been laid out
        if (_made.Values.FirstOrDefault(r => r.Bounds.Height > 20) is { } laid && Math.Abs(laid.Bounds.Height + laid.Margin.Top + laid.Margin.Bottom - _rowHeight) > .5)
            _rowHeight = laid.Bounds.Height + laid.Margin.Top + laid.Margin.Bottom;
    }

    /// <summary>UC-83: Favoritos and Recentes as the sidebar's first rows, then the "Projetos" heading over the tree.</summary>
    private void AddSections()
    {
        foreach (var (id, label, icon, count) in new[]
                 {
                     ("favorites", "Favoritos", UrbeTheme.Icons.Star, State?.Favorites.Count ?? 0),
                     ("recent", "Recentes", UrbeTheme.Icons.Clock, State?.Recent.Count ?? 0)
                 })
        {
            var section = id;
            var counter = new TextBlock { Text = count.ToString(System.Globalization.CultureInfo.InvariantCulture), FontSize = UrbeTokens.Type.Caption.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text3), VerticalAlignment = VerticalAlignment.Center };
            var row = new Button
            {
                Content = RowFrame(icon, label, null, false, false, counter), Background = Brushes.Transparent, BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(12), Padding = RowPadding(0), HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center, MinHeight = 44
            };
            Avalonia.Automation.AutomationProperties.SetName(row, label);
            row.Click += (_, _) => { if (TouchIntent.IsIntended(row)) SectionRequested?.Invoke(section); };
            _list.Children.Add(Ui.UrbeMotion.Pressable(row));
        }
        _list.Children.Add(new TextBlock
        {
            Text = "PROJETOS", FontSize = 11, FontWeight = FontWeight.SemiBold, LetterSpacing = 1.2, Foreground = UrbeTheme.Brush(UrbeTheme.Text3),
            Margin = new Thickness(14, 14, 0, 6)
        });
    }

    /// <summary>renderSearch: documents whose path or title holds the query (lower case), with their folder; all of them (DEC-0059: before, 200), the rows made as they come into view.</summary>
    private void RenderSearch()
    {
        var query = (_search.Text ?? "").Trim();
        var q = query.ToLowerInvariant();
        foreach (var n in _notes.Where(n => n.Path.ToLowerInvariant().Contains(q, StringComparison.Ordinal)
                     || (n.Title ?? "").ToLowerInvariant().Contains(q, StringComparison.Ordinal)))
            AddNoteRow(n, 0, withPath: true);
        foreach (var f in _files.Where(f => f.ToLowerInvariant().Contains(q, StringComparison.Ordinal)))
            AddFileRow(f, 0, withPath: true);
        if (_list.Children.Count == 0) _list.Children.Add(Empty("Nada encontrado", "Nenhum arquivo com “" + query + "”."));
        else if (_visibleNotes.Count > 1 && SelectionAction is not null)
        {
            // CST-135: the notes found, as a publication (they stay where they are; the publication points to them)
            var found = _visibleNotes.ToList();
            var make = new Button { Content = "Criar publicação com as " + found.Count + " notas encontradas", MinHeight = 44, Margin = new Thickness(8, 8, 8, 4), HorizontalAlignment = HorizontalAlignment.Stretch };
            make.Click += (_, _) => SelectionAction?.Invoke("publication", found);
            _list.Children.Add(make);
        }
    }

    private void RenderCollection(Collection c)
    {
        foreach (var n in c.Notes) AddNoteRow(n, 0, withPath: true);
        if (_list.Children.Count == 0) _list.Children.Add(Empty(c.EmptyTitle, c.EmptyText));
    }

    private void AddNoteRow(CityNote n, int depth, bool withPath, string? name = null)
    {
        _visibleNotes.Add(n.Path);
        var path = n.Path;
        if (_renaming == path) { Emit(() => RenameRow(path, Base(path), depth)); return; }
        // the file name with its extension, as an explorer shows it (the 1.8.4 showed the title)
        Emit(() => Registered(path, PressableRow(RowFrame(IconFor(path), name ?? Base(path), withPath && path.Contains('/') ? Dir(path) : null, false, false, null),
            depth, _selected.Contains(path), () => TryOpenNote(path), () => { if (HoldNote(path)) ArmDrag(); }, () => HoldDelay)));
    }

    private void AddFileRow(string path, int depth, bool withPath)
    {
        _visibleFiles.Add(path);
        Emit(() => Registered(path, Row(IconFor(path), Base(path), withPath && path.Contains('/') ? Dir(path) : null, depth, false, false, _selected.Contains(path),
            () => TryOpenFile(path), () => { if (_selected.Count > 0) Toggle(path); else ArmDrag(path); })));
    }

    /// <summary>A folder row: the caret and a "⋯" with the folder's options (the 1.8.4 showed none, DEC-0045).</summary>
    private readonly Dictionary<string, int> _noteCounts = new(StringComparer.Ordinal);

    /// <summary>How many notes a folder of the tree holds, its subfolders included (tests).</summary>
    public int NoteCountOf(string folder) => _noteCounts.GetValueOrDefault(folder);

    private Control FolderRow(string folder, string name, int depth, bool open)
    {
        var more = new Button
        {
            Content = UrbeTheme.Icon(UrbeTheme.Icons.MoreUi, 18, UrbeTheme.Text3, 1.8),
            Width = 44, Height = 44, Padding = new Thickness(0), CornerRadius = new CornerRadius(10),
            Background = Brushes.Transparent, BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(more, "Opções da pasta");
        more.Click += (_, e) => { e.Handled = true; OpenFolderMenu(folder); };
        var caret = UrbeTheme.Icon(UrbeTheme.Icons.Chevron, 16, UrbeTheme.Text3, 1.8);
        caret.VerticalAlignment = VerticalAlignment.Center;
        caret.RenderTransform = open ? new RotateTransform(90) : null;
        var trailing = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Children = { more, caret } };
        if (_noteCounts.GetValueOrDefault(folder) is > 0 and var count)
        {
            var counter = new TextBlock
            {
                Text = count.ToString(System.Globalization.CultureInfo.InvariantCulture), FontSize = UrbeTokens.Type.Footnote.Size,
                Foreground = UrbeTheme.Brush(UrbeTheme.Text3), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 2, 0)
            };
            counter.Classes.Add("urbe-folder-count");
            trailing.Children.Insert(0, counter);
        }
        return Registered(FolderPrefix + folder, PressableRow(RowFrame(UrbeTheme.Icons.Folder, name, null, true, open, trailing), depth, _selected.Contains(FolderPrefix + folder),
            () => TapFolder(folder), () => { if (HoldFolder(folder)) ArmDrag(); }, () => HoldDelay));
    }

    // A held note or folder can be dragged onto a folder row (the 1.8.4 did nothing, DEC-0045, UC-38, UC-54). The hold
    // re-renders the list, so the drag is followed here, on the whole explorer, not on the row that was pressed. A held
    // file that is not a note drags alone; let go without dragging, it shows its options (menuEntradaExplorer).
    private bool _dragArmed, _dragging;
    private Point? _dragFrom;
    private string? _dragFile;

    private void ArmDrag(string? file = null)
    {
        _dragFile = file;
        _dragArmed = true;
        _dragging = false;
        _dragFrom = null;
    }

    private void OnDragMoved(object? sender, Avalonia.Input.PointerEventArgs e)
    {
        if (!_dragArmed) return;
        // a held row follows the finger: the list does not scroll under it
        e.PreventGestureRecognition();
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) { EndDrag(); return; }
        var at = e.GetPosition(_list);
        _dragFrom ??= at;
        if (!_dragging && Math.Sqrt(Math.Pow(at.X - _dragFrom.Value.X, 2) + Math.Pow(at.Y - _dragFrom.Value.Y, 2)) <= 12) return;
        _dragging = true;
        Highlight(FolderRowAt(at));
    }

    private void OnDragReleased(object? sender, Avalonia.Input.PointerReleasedEventArgs e)
    {
        var file = _dragFile;
        if (_dragging && FolderRowAt(e.GetPosition(_list)) is { } row && _folderRows.TryGetValue(row, out var folder))
        {
            EndDrag();
            if (file is not null) DropFileOn(file, folder);
            else DropSelectionOn(folder);
            return;
        }
        bool dragged = _dragging;
        EndDrag();
        if (file is not null && !dragged) HoldFile(file);
    }

    private void EndDrag()
    {
        _dragArmed = _dragging = false;
        _dragFrom = null;
        _dragFile = null;
        Highlight(null);
    }

    private Control? FolderRowAt(Point at)
    {
        foreach (var (row, _) in _folderRows)
            if (row.Bounds.Contains(at)) return row;
        return null;
    }

    private void Highlight(Control? row)
    {
        if (_dropTarget is { } old && old != row && ButtonOf(old) is { } oldButton)
            oldButton.BorderBrush = _folderRows.TryGetValue(old, out var f) && _selected.Contains(FolderPrefix + f) ? UrbeTheme.Brush(UrbeTheme.Accent, .35) : Brushes.Transparent;
        _dropTarget = row;
        if (row is not null && ButtonOf(row) is { } target) target.BorderBrush = UrbeTheme.Brush(UrbeTheme.Accent);
    }

    /// <summary>A row's button (a nested row is the button with its tree guides).</summary>
    private static Button? ButtonOf(Control row) => row as Button ?? (row as Panel)?.Children.OfType<Button>().FirstOrDefault();

    /// <summary>Whether a held note, folder or file is being dragged now (tests).</summary>
    public bool Dragging => _dragging;

    /// <summary>renderTrash: "n item(ns) · restaure ou exclua de vez" with Esvaziar, then each item with Restaurar and ✕.</summary>
    private void RenderTrash(IReadOnlyList<TrashEntry> items)
    {
        if (items.Count == 0)
        {
            _list.Children.Add(Empty("A lixeira está vazia", "Notas excluídas ficam aqui e podem ser restauradas."));
            return;
        }
        // .ume-trash-head: padding 6px 12px 10px, 13px text-3; Esvaziar .ui-btn 36px, danger
        var empty = SmallButton(UrbeTheme.Icons.Trash, "Esvaziar", UrbeTheme.Danger);
        empty.Click += (_, _) => EmptyTrashRequested?.Invoke();
        // everything back at once (a folder or a selection deleted by mistake), each note to where it was
        var all = SmallButton(UrbeTheme.Icons.Restore, "Restaurar tudo", UrbeTheme.Text);
        all.Margin = new Thickness(0, 0, 6, 0);
        all.Click += (_, _) => RestoreAllRequested?.Invoke();
        Avalonia.Automation.AutomationProperties.SetName(all, "Restaurar tudo");
        Avalonia.Automation.AutomationProperties.SetName(empty, "Esvaziar a lixeira");
        var head = new DockPanel { Margin = new Thickness(12, 6, 12, 10) };
        DockPanel.SetDock(empty, Dock.Right);
        DockPanel.SetDock(all, Dock.Right);
        head.Children.Add(empty);
        head.Children.Add(all);
        head.Children.Add(new TextBlock { Text = items.Count + " item(ns) · restaure ou exclua de vez", FontSize = UrbeTokens.Type.Footnote.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text3), VerticalAlignment = VerticalAlignment.Center });
        _list.Children.Add(head);
        // many items (UC-78, observation of 15/11/2026: the trash was slow): only the rows near the screen are made
        var rows = new List<Func<Control>>(items.Count);
        foreach (var item in items) { var entry = item; rows.Add(() => TrashRow(entry)); }
        if (rows.Count <= VirtualFrom) foreach (var make in rows) _list.Children.Add(make());
        else
        {
            _rows = rows;
            _rowsAt = _list.Children.Count;
            _realized = (-1, -1);
            Realize();
        }
    }

    private Control TrashRow(TrashEntry entry)
    {
        {
            var restore = SmallButton(UrbeTheme.Icons.Restore, "Restaurar", UrbeTheme.Text);
            restore.Click += (_, _) => RestoreRequested?.Invoke(entry.Id);
            var purge = new Button
            {
                Content = UrbeTheme.Icon(UrbeTheme.Icons.CloseUi, 17, UrbeTheme.Text3, 1.8),
                Width = 44,
                Height = 44,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(10),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            ToolTip.SetTip(purge, "Excluir de vez");
            purge.Click += (_, _) => PurgeRequested?.Invoke(entry.Id);
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { restore, purge } };
            return new Border
            {
                MinHeight = 48,
                Padding = RowPadding(0),
                CornerRadius = new CornerRadius(12),
                Child = RowFrame(UrbeTheme.Icons.File, entry.Title, entry.OriginalPath, false, false, actions)
            };
        }
    }

    private static Control Empty(string title, string text) => new StackPanel
    {
        // .ume-empty: padding 56px 24px, centred, 15px text-3; strong 17px 600 text, 6px below
        Margin = new Thickness(24, 56),
        HorizontalAlignment = HorizontalAlignment.Center,
        Children =
        {
            new TextBlock { Text = title, FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = UrbeTheme.Brush(UrbeTheme.Text), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 6), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center },
            new TextBlock { Text = text, FontSize = UrbeTokens.Type.Callout.Size, LineHeight = 22.5, Foreground = UrbeTheme.Brush(UrbeTheme.Text3), HorizontalAlignment = HorizontalAlignment.Center, TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center }
        }
    };

    private Control EmptyWithAction(string title, string text, string action)
    {
        var panel = (StackPanel)Empty(title, text);
        // .ui-btn.ui-btn-primary, 18px above
        var create = new Button
        {
            Content = new TextBlock { Text = action, FontSize = UrbeTokens.Type.Button.Size, FontWeight = UrbeTokens.Type.Button.Weight, Foreground = UrbeTheme.Brush(UrbeTheme.AccentInk) },
            MinHeight = 48,
            Padding = new Thickness(18, 0),
            Margin = new Thickness(0, 18, 0, 0),
            CornerRadius = new CornerRadius(12),
            Background = UrbeTheme.Brush(UrbeTheme.Accent),
            BorderThickness = new Thickness(0),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center
        };
        create.Click += (_, _) => CreateFirstNoteRequested?.Invoke();
        panel.Children.Add(create);
        return panel;
    }

    /// <summary>A .ui-btn of the Lixeira (36px, padding 0 12px, 13px 600, a 17px icon, surface-3 with a line-2 border).</summary>
    private static Button SmallButton(string icon, string label, string color) => new()
    {
        Content = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                UrbeTheme.Icon(icon, 17, color, 1.8),
                new TextBlock { Text = label, FontSize = UrbeTokens.Type.Label.Size, FontWeight = UrbeTokens.Type.Label.Weight, Foreground = UrbeTheme.Brush(color), VerticalAlignment = VerticalAlignment.Center }
            }
        },
        MinHeight = 44,
        Padding = new Thickness(12, 0),
        CornerRadius = new CornerRadius(12),
        Background = UrbeTheme.Brush(UrbeTheme.Surface3),
        BorderBrush = UrbeTheme.Brush(UrbeTheme.Line2),
        BorderThickness = new Thickness(1),
        VerticalAlignment = VerticalAlignment.Center,
        VerticalContentAlignment = VerticalAlignment.Center
    };

    private static Button HeaderButton(string icon, string tip)
    {
        // header button: 44×44, radius 12, text-2, a 22px .ui-icon
        var b = new Button
        {
            Content = UrbeTheme.Icon(icon, 22, UrbeTheme.Text2, 1.8),
            Width = 44,
            Height = 44,
            Padding = new Thickness(0),
            CornerRadius = new CornerRadius(12),
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        ToolTip.SetTip(b, tip);
        return Ui.UrbeMotion.Pressable(b);
    }

    /// <summary>The look of a .ume-row: 48px tall, columns 28px | name | caret or actions with a 10px gap, padding
    /// 6px 12px 6px (12 + depth·18)px, radius 12; the icon 20px text-3 (a folder's in the accent), the name 15px 500, the
    /// folder 12px text-3 under it; selected: accent-soft with an accent 35 % line.</summary>
    private static Grid RowFrame(string icon, string name, string? small, bool folder, bool open, Control? trailing)
    {
        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("28,*,Auto"),
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            VerticalAlignment = VerticalAlignment.Center
        };
        var ico = UrbeTheme.Icon(icon, 20, folder ? UrbeTheme.Accent : UrbeTheme.Text3, 1.8);
        ico.VerticalAlignment = VerticalAlignment.Center;
        ico.HorizontalAlignment = HorizontalAlignment.Center;
        Grid.SetRowSpan(ico, 2);
        grid.Children.Add(ico);
        var label = new TextBlock
        {
            Text = name,
            FontSize = UrbeTokens.Type.Callout.Size,
            FontWeight = FontWeight.Medium,
            LineHeight = 19.5,
            Foreground = UrbeTheme.Brush(UrbeTheme.Text),
            TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(10, 0),
            VerticalAlignment = small is null ? VerticalAlignment.Center : VerticalAlignment.Bottom
        };
        Grid.SetColumn(label, 1);
        if (small is null) Grid.SetRowSpan(label, 2);
        grid.Children.Add(label);
        if (small is not null)
        {
            var sub = new TextBlock
            {
                Text = small,
                FontSize = UrbeTokens.Type.Caption.Size,
                LineHeight = 15.6,
                Foreground = UrbeTheme.Brush(UrbeTheme.Text3),
                TextTrimming = TextTrimming.CharacterEllipsis,
                Margin = new Thickness(10, 0)
            };
            Grid.SetColumn(sub, 1);
            Grid.SetRow(sub, 1);
            grid.Children.Add(sub);
        }
        if (folder && trailing is null)
        {
            // .ume-caret: 16px chevron, text-3, turned 90° when the folder is open
            var caret = UrbeTheme.Icon(UrbeTheme.Icons.Chevron, 16, UrbeTheme.Text3, 1.8);
            caret.VerticalAlignment = VerticalAlignment.Center;
            caret.RenderTransform = open ? new RotateTransform(90) : null;
            trailing = caret;
        }
        if (trailing is not null)
        {
            Grid.SetColumn(trailing, 2);
            Grid.SetRowSpan(trailing, 2);
            grid.Children.Add(trailing);
        }
        return grid;
    }

    /// <summary>The padding of a .ume-row at that depth: 6px 12px 6px (12 + depth·18)px.</summary>
    private static Thickness RowPadding(int depth) => new(12 + depth * 18, 6, 12, 6);

    private Control Row(string icon, string name, string? small, int depth, bool folder, bool open, bool selected, Action click, Action hold) =>
        PressableRow(RowFrame(icon, name, small, folder, open, null), depth, selected, click, hold, () => HoldDelay);

    private static Control PressableRow(Grid frame, int depth, bool selected, Action click, Action hold, Func<TimeSpan> holdDelay)
    {
        var button = new Button
        {
            Content = frame,
            Background = selected ? UrbeTheme.AccentSoft : Brushes.Transparent,
            BorderBrush = selected ? UrbeTheme.Brush(UrbeTheme.Accent, .35) : Brushes.Transparent,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = RowPadding(depth),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Center,
            MinHeight = 48
        };
        // the hold: 430 ms without moving more than 12 px selects, and the click that follows opens nothing. The finger is
        // measured on the screen, not on the row: the row scrolls with the finger, so on it a scroll looked still and a
        // slow scroll selected the row and armed its drag (22/10/2026). A scroll, or a touch that only stops one, never
        // holds nor opens (TouchIntent).
        bool held = false;
        Avalonia.Threading.DispatcherTimer? timer = null;
        Point start = default;
        void Cancel() { timer?.Stop(); timer = null; }
        button.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(button).Properties.IsRightButtonPressed) return;
            held = false;
            start = e.GetPosition(null);
            Cancel();
            // the list this touch began in: the row may be rebuilt (and leave the screen) while the list scrolls
            var list = TouchIntent.Of(button);
            timer = new Avalonia.Threading.DispatcherTimer { Interval = holdDelay() };
            timer.Tick += (_, _) =>
            {
                Cancel();
                if (!TouchIntent.IsIntended(button) || list is { } l && !l.Intent.Allows(l.Scroll.Offset.Y)) return;
                held = true;
                hold();
            };
            timer.Start();
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel | Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        button.AddHandler(PointerMovedEvent, (_, e) =>
        {
            var p = e.GetPosition(null);
            if (timer is not null && Math.Sqrt(Math.Pow(p.X - start.X, 2) + Math.Pow(p.Y - start.Y, 2)) > 12) Cancel();
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel | Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        button.AddHandler(PointerReleasedEvent, (_, _) => Cancel(),
            Avalonia.Interactivity.RoutingStrategies.Tunnel | Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        // the list took the finger to scroll
        button.AddHandler(PointerCaptureLostEvent, (_, _) => Cancel(), Avalonia.Interactivity.RoutingStrategies.Direct | Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        button.Click += (_, _) =>
        {
            if (held) { held = false; return; }
            if (!TouchIntent.IsIntended(button)) return;
            click();
        };
        if (depth == 0) return button;
        // UC-83: the tree's guides, one thin line per level, under the parent's icon
        var guides = new Panel { IsHitTestVisible = false };
        for (int i = 0; i < depth; i++)
            guides.Children.Add(new Border { Width = 1, Background = UrbeTheme.Brush(UrbeTheme.Line2), HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(12 + i * 18 + 10, 0, 0, 0) });
        return new Panel { Children = { button, guides } };
    }

    // ------------------------------------------------------------------ selection bar

    /// <summary>The .ume-actions bar, floating 12px from the sides and the bottom (60px, padding 6px, gap 2px, radius 16):
    /// Limpar and the count on the left, then Abrir, Favoritar, Mover para pasta, Duplicar and Mover para a lixeira on the
    /// right (38×44 transparent buttons, 20px icons in text-2, the trash in danger; disabled at 30 %). Compor joins with
    /// the compositions.</summary>
    private Control SelectionBar()
    {
        Button Act(string icon, string tip, string? action, string color, string? label = null)
        {
            var b = new Button
            {
                Content = label is null ? UrbeTheme.Icon(icon, 20, color, 1.8) : new StackPanel
                {
                    Spacing = 3, HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        UrbeTheme.Icon(icon, 20, color, 1.8),
                        new TextBlock { Text = label, FontSize = UrbeTokens.Type.Caption.Size, Foreground = UrbeTheme.Brush(color), HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis }
                    }
                },
                Width = label is null ? 38 : double.NaN,
                HorizontalAlignment = label is null ? HorizontalAlignment.Left : HorizontalAlignment.Stretch,
                MinHeight = label is null ? 44 : 56,
                Padding = new Thickness(0),
                CornerRadius = new CornerRadius(8),
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                HorizontalContentAlignment = HorizontalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            b.Resources["ButtonBackgroundDisabled"] = Brushes.Transparent;
            b.PropertyChanged += (_, e) => { if (e.Property == IsEnabledProperty) b.Opacity = b.IsEnabled ? 1 : .3; };
            ToolTip.SetTip(b, tip);
            // CST-105: the screen reader says what each action does, not only "botão"
            Avalonia.Automation.AutomationProperties.SetName(b, tip);
            if (action is null) return b;
            b.Click += (_, _) => { if (_selected.Count > 0) SelectionAction?.Invoke(action, _selected.ToList()); };
            // renderBar: the actions that only apply to notes are disabled when only folders are selected
            if (action == "move") _moveAction = b;
            else if (action != "delete") _noteActions.Add(b);
            return b;
        }
        var clear = Act(UrbeTheme.Icons.CloseUi, "Limpar seleção", null, UrbeTheme.Text2);
        // UC-83: one item selected is renamed right there, in its row
        _renameAction = Act(UrbeTheme.Icons.Pencil, "Renomear", null, UrbeTheme.Text2, "Renomear");
        Avalonia.Automation.AutomationProperties.SetName(_renameAction, "Renomear");
        _renameAction.Click += (_, _) => { if (_selected.Count == 1) BeginRename(_selected.First()); };
        clear.Click += (_, _) => ClearSelection();
        _count.Foreground = UrbeTheme.Brush(UrbeTheme.Text);
        _count.FontSize = UrbeTokens.Type.Callout.Size;
        _count.FontWeight = FontWeight.SemiBold;
        _count.Margin = new Thickness(6, 0);
        _count.VerticalAlignment = VerticalAlignment.Center;
        // every action in sight, with its name (observation of 15/11/2026: organizing was hard; on the phone the
        // actions were icons only, scrolled off the bar or under the floating button): two rows of four
        var actions = new Avalonia.Controls.Primitives.UniformGrid
        {
            Columns = 4, Margin = new Thickness(0, 4, 0, 0),
            Children =
            {
                Act(UrbeTheme.Icons.Move, "Mover para pasta", "move", UrbeTheme.Text2, "Mover"),
                Act(UrbeTheme.Icons.Folder, "Agrupar em nova pasta", "group", UrbeTheme.Text2, "Nova pasta"),
                Act(UrbeTheme.Icons.Copy, "Duplicar", "duplicate", UrbeTheme.Text2, "Duplicar"),
                Act(UrbeTheme.Icons.Trash, "Mover para a lixeira", "delete", UrbeTheme.Danger, "Lixeira"),
                Act(UrbeTheme.Icons.Open, "Abrir", "open", UrbeTheme.Text2, "Abrir"),
                _renameAction,
                Act(UrbeTheme.Icons.Star, "Favoritar", "favorite", UrbeTheme.Text2, "Favoritar"),
                // CST-135: a publication of the selected notes, in the order they were chosen (references, not copies)
                Act(UrbeTheme.Icons.Page, "Criar publicação com estas notas", "publication", UrbeTheme.Text2, "Publicação")
            }
        };
        // every note shown (the open folders of the tree, or every result of a search) in one tap: a big vault is
        // organized in one move, not note by note (observation of 15/11/2026)
        var all = new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children = { UrbeTheme.Icon(UrbeTheme.Icons.Check, 17, UrbeTheme.Accent, 2), new TextBlock { Text = "Selecionar tudo", FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UrbeTheme.Brush(UrbeTheme.Accent), VerticalAlignment = VerticalAlignment.Center } }
            },
            MinHeight = 44, Padding = new Thickness(10, 0), CornerRadius = new CornerRadius(10), Background = Brushes.Transparent,
            BorderThickness = new Thickness(0), VerticalContentAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right
        };
        ToolTip.SetTip(all, "Selecionar tudo");
        Avalonia.Automation.AutomationProperties.SetName(all, "Selecionar tudo");
        all.Click += (_, _) => SelectAllShown();
        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        Grid.SetColumn(_count, 1);
        Grid.SetColumn(all, 2);
        head.Children.Add(clear);
        head.Children.Add(_count);
        head.Children.Add(all);
        var row = new StackPanel { Children = { head, actions } };
        _bar.Child = row;
        _bar.Background = UrbeTheme.Brush(UrbeTheme.Surface2);
        _bar.BorderBrush = UrbeTheme.Brush(UrbeTheme.Line2);
        _bar.BorderThickness = new Thickness(1);
        _bar.CornerRadius = new CornerRadius(16);
        _bar.BoxShadow = BoxShadows.Parse("0 18 60 0 #8C000000");
        _bar.Padding = new Thickness(6);
        _bar.MinHeight = 60;
        _bar.Margin = new Thickness(12, 0, 12, 12);
        _bar.VerticalAlignment = VerticalAlignment.Bottom;
        _bar.IsVisible = false;
        return _bar;
    }

    /// <summary>renderBar: shown while something is selected (never in the Lixeira); "1 pasta · 2 notas".</summary>
    /// <summary>Whether the selection bar is up (the floating menu steps aside so it covers none of its actions).</summary>
    public bool Selecting => _bar.IsVisible;

    /// <summary>The selection bar came up or went away.</summary>
    public event Action? SelectingChanged;

    private void RenderBar()
    {
        bool was = _bar.IsVisible;
        _bar.IsVisible = _selected.Count > 0 && _view != "trash";
        // the last rows can always be scrolled above the bar
        _list.Margin = new Thickness(8, 0, 8, _bar.IsVisible ? 170 : 88);
        if (was != _bar.IsVisible) SelectingChanged?.Invoke();
        int f = _selected.Count(x => x.StartsWith(FolderPrefix, StringComparison.Ordinal));
        int k = _selected.Count(x => !x.StartsWith(FolderPrefix, StringComparison.Ordinal) && _files.Contains(x));
        int d = _selected.Count - f - k;
        static string Plural(int n, string one, string many) => n + " " + (n == 1 ? one : many);
        _count.Text = string.Join(" · ", new[]
        {
            f > 0 ? Plural(f, "pasta", "pastas") : "", d > 0 ? Plural(d, "nota", "notas") : "", k > 0 ? Plural(k, "arquivo", "arquivos") : ""
        }.Where(x => x.Length > 0));
        // the actions of notes need a note; moving takes notes and files; a file is renamed from its own menu
        foreach (var b in _noteActions) b.IsEnabled = d > 0;
        if (_moveAction is not null) _moveAction.IsEnabled = d + k > 0;
        _renameAction.IsEnabled = _selected.Count == 1 && k == 0;
    }

    private static string Dir(string path) => path.Contains('/') ? path[..path.LastIndexOf('/')] : "";
    private static string Base(string path) => path[(path.LastIndexOf('/') + 1)..];
}
