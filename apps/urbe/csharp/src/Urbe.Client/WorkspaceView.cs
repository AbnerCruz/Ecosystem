using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Urbe.Core;

namespace Urbe.Client;

/// <summary>
/// UC-84 (DEC-0053, ADD-0030): the Área de trabalho, the base of the app. Each project (a top folder) is a glass box
/// with its colour's border: what is inside shows through, as a grid of its most recent notes and files, with its
/// subfolders as smaller boxes. A box opens into a catalogue of its folder, with a way back and a search; a card
/// opens its note or file. The root's search looks in every project, grouped by box. Calm: no motion beyond a tap's,
/// and only what fits the screen is built (a box shows a few cards; an open folder, a page of them at a time).
/// </summary>
public sealed class WorkspaceView : Grid
{
    /// <summary>How many cards an open folder shows at a time (Mostrar mais brings the next ones).</summary>
    public const int Page = 60;

    private readonly ScrollViewer _scroll;
    private readonly StackPanel _body = new() { Spacing = 16, Margin = new Thickness(16, 8, 16, 24) };
    private readonly StackPanel _crumbs = new() { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _search;
    private readonly Button _sidebar;
    private readonly Grid _searchRow;
    private readonly ScrollViewer _toolsView;
    private readonly Grid _navigationDrawer = new() { IsVisible = false, ZIndex = 50 };
    private bool _searchShown, _filtersShown;
    public string? AccountStatus { get; private set; }
    public void SetAccountStatus(string? status)
    {
        if (AccountStatus == status) return;
        AccountStatus = status; RenderCrumbs();
    }
    private ExplorerState? _treeState;
    private readonly HashSet<string> _localTreeExpanded = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _treePages = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Button> _treeFolderButtons = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Button> _treeFileButtons = new(StringComparer.Ordinal);
    private string? _treeSelectedPath;

    public void UseTreeState(ExplorerState state)
    {
        if (_treeState is not null) _treeState.ExpansionChanged -= RefreshTree;
        _treeState = state; _treeState.ExpansionChanged += RefreshTree;
    }

    public event Action? TreeExpansionRequested;
    public bool TreeFolderExpanded(string folder) => _treeState?.IsExpanded(folder) ?? _localTreeExpanded.Contains(folder);
    public string? TreeSelectedPath => _treeSelectedPath;

    private void RefreshTree()
    {
        if (Folder.Length == 0) return; // home stays compact
        var offset = _scroll.Offset;
        Render();
        Dispatcher.UIThread.Post(() => _scroll.Offset = offset, DispatcherPriority.Loaded);
    }

    private void ToggleTreeFolder(string folder, bool restoreFocus)
    {
        var open = !TreeFolderExpanded(folder);
        if (_treeState is { } state) { state.Expand(folder, open); TreeExpansionRequested?.Invoke(); }
        else { if (open) _localTreeExpanded.Add(folder); else _localTreeExpanded.Remove(folder); RefreshTree(); }
        if (restoreFocus) Dispatcher.UIThread.Post(() => { if (_treeFolderButtons.TryGetValue(folder, out var b)) b.Focus(); }, DispatcherPriority.Input);
    }

    private void PaintTreeSelection(Button button, bool selected)
    {
        button.Background = selected ? UrbeTheme.Brush(UrbeTheme.Accent, .12) : Brushes.Transparent;
        AutomationProperties.SetItemStatus(button, selected ? "selecionado" : "");
    }

    private void SelectTreeItem(string path)
    {
        if (_treeSelectedPath is { } previous && _treeFileButtons.TryGetValue(previous, out var old)) PaintTreeSelection(old, false);
        _treeSelectedPath = path;
        if (_treeFileButtons.TryGetValue(path, out var button)) PaintTreeSelection(button, true);
    }
    private IReadOnlyList<string> _recentPaths = [];
    public void SetRecentPaths(IReadOnlyList<string> paths)
    {
        if (_recentPaths.SequenceEqual(paths, StringComparer.Ordinal)) return;
        _recentPaths = paths.ToArray();
        if (Folder.Length == 0) Render();
    }
    public event Action? CreateRequested, TablesRequested, StudyRequested, GraphsRequested, AssistantRequested, AccountRequested, MessagesRequested;
    public Func<bool>? HasMessages { get; set; }
    public bool NavigationDrawerOpen => _navigationDrawer.IsVisible;
    public event Action? NavigationDrawerChanged;
    public bool CloseNavigationDrawer()
    {
        if (!_navigationDrawer.IsVisible) return false;
        _navigationDrawer.IsVisible = false;
        foreach (var child in Children.Where(c => c != _navigationDrawer)) child.IsHitTestVisible = true;
        _sidebar.Focus();
        NavigationDrawerChanged?.Invoke();
        return true;
    }
    public void ShowWorkspaceSearch()
    {
        _searchShown = true;
        Render();
        Dispatcher.UIThread.Post(() => _search.Focus(), DispatcherPriority.Input);
    }
    public void ToggleWorkspaceFilters() { _filtersShown = !_filtersShown; Render(); }

    private WorkspaceIndex _index = new(Array.Empty<WorkspaceNote>());
    private string _title = "Área de trabalho";
    private int _shown = Page;
    private double _laidOutFor;
    private DispatcherTimer? _searchDelay;

    public WorkspaceView()
    {
        Background = UrbeTheme.Brush(UrbeTheme.Bg);
        RowDefinitions = new RowDefinitions("Auto,Auto,Auto,*");

        _sidebar = HeaderButton(UrbeTheme.Icons.List, "Menu de navegação");
        _sidebar.Click += (_, _) => OpenNavigationDrawer();
        var add = HeaderButton(UrbeTheme.Icons.Plus, "Novo");
        add.Click += (_, _) => CreateRequested?.Invoke();
        _add = add;
        _settings = HeaderButton(UrbeTheme.Icons.Settings, "Configurações");
        _settings.Click += (_, _) => SettingsRequested?.Invoke();
        // UC-72: the Constelação, a sky to stroll through the notes
        var sky = HeaderButton(UrbeTheme.Icons.Star, "Constelação");
        sky.Click += (_, _) => SkyRequested?.Invoke();
        var head = new DockPanel { Margin = new Thickness(8, 6, 8, 0), Height = 52, LastChildFill = true };
        DockPanel.SetDock(_sidebar, Dock.Left);
        DockPanel.SetDock(_settings, Dock.Right);
        DockPanel.SetDock(sky, Dock.Right);
        head.Children.Add(_sidebar);
        DockPanel.SetDock(add, Dock.Right); head.Children.Add(add);
        // deep inside, the trail shows its end (where you are), not its start cut short
        var crumbs = new ScrollViewer { Content = _crumbs, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(4, 0) };
        _crumbs.SizeChanged += (_, _) => crumbs.Offset = new Vector(Math.Max(0, crumbs.Extent.Width - crumbs.Viewport.Width), 0);
        crumbs.SizeChanged += (_, _) => crumbs.Offset = new Vector(Math.Max(0, crumbs.Extent.Width - crumbs.Viewport.Width), 0);
        head.Children.Add(crumbs);
        Children.Add(head);

        _search = new TextBox
        {
            PlaceholderText = "Buscar em todos os projetos", FontSize = UrbeTokens.Type.Callout.Size, MinHeight = 44, CornerRadius = new CornerRadius(14),
            Padding = new Thickness(40, 10, 12, 10), VerticalContentAlignment = VerticalAlignment.Center,
            Background = UrbeTheme.Brush(UrbeTheme.Surface2), BorderBrush = UrbeTheme.Brush(UrbeTheme.Line2)
        };
        AutomationProperties.SetName(_search, "Buscar na Área de trabalho");
        _search.TextChanged += (_, _) => { _looseOnly = false; SearchSoon(); };
        var searchIcon = UrbeTheme.Icon(UrbeTheme.Icons.Search, 18, UrbeTheme.Text3, 1.8);
        searchIcon.Margin = new Thickness(14, 0, 0, 0);
        searchIcon.HorizontalAlignment = HorizontalAlignment.Left;
        searchIcon.VerticalAlignment = VerticalAlignment.Center;
        searchIcon.IsHitTestVisible = false;
        var searchRow = _searchRow = new Grid { Margin = new Thickness(16, 4, 16, 6), Children = { _search, searchIcon } };
        SetRow(searchRow, 1);
        Children.Add(searchRow);

        var tools = _toolsView = new ScrollViewer
        {
            Content = _tools, HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled, Margin = new Thickness(16, 0, 16, 6)
        };
        SetRow(tools, 2);
        Children.Add(tools);

        _scroll = new ScrollViewer { Content = _body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        TouchIntent.Attach(_scroll);
        SetRow(_scroll, 3);
        Children.Add(_scroll);
        SetRowSpan(_navigationDrawer, 4); Children.Add(_navigationDrawer);
        _navigationDrawer.KeyDown += (_, args) =>
        {
            if (args.Key == Avalonia.Input.Key.Escape && CloseNavigationDrawer()) args.Handled = true;
            else if (args.Key == Avalonia.Input.Key.Tab)
            {
                var buttons = _navigationDrawer.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.IsEnabled).ToArray();
                if (buttons.Length == 0) return;
                var index = Array.FindIndex(buttons, b => b.IsFocused);
                bool previous = (args.KeyModifiers & Avalonia.Input.KeyModifiers.Shift) != 0;
                buttons[(index + (previous ? -1 : 1) + buttons.Length) % buttons.Length].Focus();
                args.Handled = true;
            }
        };
        SizeChanged += (_, e) =>
        {
            // the number of columns follows the width; nothing else depends on it
            if (Columns(e.NewSize.Width) != Columns(_laidOutFor) || (e.NewSize.Width >= 600) != (_laidOutFor >= 600)) Render();
        };
    }

    private readonly Button _add, _settings;
    private readonly StackPanel _tools = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
    private WorkspaceItemKind? _kind;
    private string? _tag;
    private WorkspaceOrder _order;
    private bool _asList = true;

    /// <summary>Only items of this kind (null: all), in the open box and its subfolders, or everywhere at the root.</summary>
    public WorkspaceItemKind? KindFilter { get => _kind; set { _kind = value; _shown = Page; _looseOnly = false; Render(); } }

    /// <summary>Only items with this tag (null: any).</summary>
    public string? TagFilter { get => _tag; set { _tag = value; _shown = Page; _looseOnly = false; Render(); } }

    /// <summary>How the items are ordered (kept for the open box, UC-85).</summary>
    public WorkspaceOrder Order { get => _order; set { _order = value; Render(); if (Folder.Length > 0) PresentationChanged?.Invoke(Folder); } }

    /// <summary>Items as a list of rows instead of a grid of cards (kept for the open box, UC-85).</summary>
    public bool AsList { get => _asList; set { _asList = value; Render(); if (Folder.Length > 0) PresentationChanged?.Invoke(Folder); } }

    /// <summary>The open box's order or grid/list changed.</summary>
    public event Action<string>? PresentationChanged;

    private AreaLayout _layout = new();

    /// <summary>How the boxes look and are ordered (UC-85, .urbe/area.json).</summary>
    public AreaLayout Layout { get => _layout; set { _layout = value ?? new(); Render(); } }

    /// <summary>The projects as the root shows them (their stored order first).</summary>
    public List<string> ProjectOrder => [.. _layout.Arrange(_index.Projects, p => p.Folder).Select(p => p.Folder)];

    private int ColorOf(string folder) => _layout.ColorOf(folder);

    /// <summary>The icon a box shows: its own (UC-85), else a folder.</summary>
    private string BoxIcon(string folder) => IconFor(_layout.Of(folder)?.Icon);

    /// <summary>The drawing of one of <see cref="AreaLayout.Icons"/>.</summary>
    public static string IconFor(string? id) => id switch
    {
        "livro" => UrbeTheme.Icons.Book, "estrela" => UrbeTheme.Icons.Star, "flor" => UrbeTheme.Icons.Flower, "casa" => UrbeTheme.Icons.House,
        "lista" => UrbeTheme.Icons.List, "imagem" => UrbeTheme.Icons.Image, "pagina" => UrbeTheme.Icons.Page, _ => UrbeTheme.Icons.Folder
    };

    /// <summary>A note's card was tapped.</summary>
    public event Action<string>? NoteRequested;

    /// <summary>Chooses one of the tags not shown as chips (the host's list with search); null when none was chosen.</summary>
    public Func<IReadOnlyList<string>, Task<string?>>? ChooseTag { get; set; }
    /// <summary>A file's card was tapped (a page, an image, a PDF…).</summary>
    public event Action<string>? FileRequested;
    /// <summary>A card was held (or right-clicked): its information and actions.</summary>
    public event Action<string>? ItemHeld;
    /// <summary>UC-84 fatia 4: a card dragged with the mouse onto a box: the item and the box's folder ("" = the root).</summary>
    public event Action<string, string>? ItemDropped;
    /// <summary>UC-84 fatia 4 / UC-85: a box's head dragged onto another box: the project and the one it goes before.</summary>
    public event Action<string, string>? ProjectDropped;
    /// <summary>"+ Novo projeto": a new top folder.</summary>
    public event Action? NewProjectRequested;
    /// <summary>"+" inside a folder: a new note there.</summary>
    /// <summary>A box's "⋯": the folder's options.</summary>
    public event Action<string>? FolderMenuRequested;
    /// <summary>The header's Pastas: the tree (a drawer on a phone).</summary>
    public event Action? SidebarRequested;
    /// <summary>The header's Configurações (on a phone, where the sidebar with its own is not beside it).</summary>
    public event Action? SettingsRequested;
    /// <summary>The header's Constelação (UC-72).</summary>
    public event Action? SkyRequested;

    /// <summary>The folder open now ("" for the root, the projects).</summary>
    public string Folder { get; private set; } = "";

    /// <summary>The header's Pastas button: only where the tree is not already beside the Área de trabalho.</summary>
    public bool ShowsSidebarButton { get => _sidebar.IsVisible; set => _sidebar.IsVisible = value; }

    /// <summary>The header's Configurações: where the sidebar, which has its own, is not shown beside it.</summary>
    public bool ShowsSettingsButton { get => _settings.IsVisible; set => _settings.IsVisible = value; }

    /// <summary>The name shown for the root (the vault's).</summary>
    public string Title { get => _title; set { _title = string.IsNullOrWhiteSpace(value) ? "Área de trabalho" : value; Render(); } }

    /// <summary>The vault is being read: an empty Área de trabalho says so instead of inviting to a first project.</summary>
    public bool Opening
    {
        get => _opening;
        set { if (_opening == value) return; _opening = value; Render(); }
    }

    private bool _opening;

    /// <summary>The search box (tests type in it).</summary>
    public TextBox Search => _search;

    /// <summary>What the Área de trabalho shows: the vault's notes and files, as they are now.</summary>
    public WorkspaceIndex Index => _index;

    /// <summary>The vault changed: the same folder stays open if it still exists, else the nearest one that does.</summary>
    public void SetIndex(WorkspaceIndex index)
    {
        // CST-129: the same notes as on screen (a note only read, a refresh with nothing new) leave the screen as it is
        if (index.SameAs(_index) && _laidOutFor == Bounds.Width) return;
        _index = index;
        if (_treeSelectedPath is { } selected && !index.Items(NoteLibrary.FolderOf(selected)).Any(i => i.Path == selected)) _treeSelectedPath = null;
        var folder = Folder;
        while (folder.Length > 0 && !Exists(folder)) folder = NoteLibrary.FolderOf(folder);
        Folder = folder;
        Render();
    }

    /// <summary>
    /// CST-010: Voltar inside the Área de trabalho — a search is cleared first, then each Voltar goes up one folder. False
    /// at the root with nothing to clear (the app's own exit takes over).
    /// </summary>
    public bool Back()
    {
        if (CloseNavigationDrawer()) return true;
        if (!string.IsNullOrEmpty(_search.Text)) { _search.Text = ""; Render(); return true; }
        if (_searchShown || _filtersShown || _kind is not null || _tag is not null)
        { _searchShown = _filtersShown = false; _kind = null; _tag = null; Render(); return true; }
        if (Folder.Length == 0) return false;
        Open(NoteLibrary.FolderOf(Folder));
        return true;
    }

    /// <summary>Opens a folder's box ("" for the root).</summary>
    public void Open(string folder)
    {
        CloseNavigationDrawer();
        _searchShown = _filtersShown = false;
        _looseOnly = false;
        Folder = folder;
        _shown = Page;
        _kind = null;
        _tag = null;
        // each box keeps its order and its grid or list (UC-85); the root starts from the defaults
        _order = _layout.Of(folder)?.Order ?? WorkspaceOrder.Recent;
        _asList = _layout.Of(folder)?.AsList ?? true;
        _search.Text = "";
        Render();
        _scroll.Offset = default;
    }

    /// <summary>A project opened keeping the search, kind and tag the root was filtered by (CST-197).</summary>
    public void OpenFiltered(string folder, string query)
    {
        var (kind, tag) = (_kind, _tag);
        Open(folder);
        _kind = kind; _tag = tag;
        _search.Text = query;
        Render();
    }

    private bool Exists(string folder) =>
        _index.Children(NoteLibrary.FolderOf(folder)).Contains(folder) || _index.Items(folder).Count > 0;

    // ------------------------------------------------------------------ rendering

    private static int Columns(double width) => width <= 0 ? 1 : Math.Clamp((int)((width - 32 + 16) / (380 + 16)), 1, 4);

    private void SearchSoon()
    {
        _searchDelay?.Stop();
        _searchDelay = new DispatcherTimer(TimeSpan.FromMilliseconds(120), DispatcherPriority.Background, (_, _) => { _searchDelay?.Stop(); Render(); });
        _searchDelay.Start();
    }

    /// <summary>Builds the screen for the folder and the search now.</summary>
    public void Render()
    {
        _laidOutFor = Bounds.Width;
        RenderCrumbs();
        _search.Foreground = UrbeTheme.Brush(UrbeTheme.Text);
        _search.PlaceholderForeground = UrbeTheme.Brush(UrbeTheme.Text);
        _search.PlaceholderText = Folder.Length == 0 ? "Buscar" : "Buscar em " + _index.Box(Folder).Name;
        // One creation entry point, scoped to the folder open now. The grouped menu is wired by MainView.
        _body.Children.Clear();
        _treeFolderButtons.Clear(); _treeFileButtons.Clear();
        var query = (_search.Text ?? "").Trim();
        RenderTools(query);
        _searchRow.IsVisible = _searchShown || query.Length > 0;
        _toolsView.IsVisible = _filtersShown || query.Length > 0 || _kind is not null || _tag is not null;
        if (_looseOnly && Folder.Length == 0 && (query.Length > 0 || _kind is not null || _tag is not null)) { ShowLooseMatches(query); return; }
        _looseOnly = false;
        if (query.Length > 0 || _kind is not null || _tag is not null) RenderMatches(query);
        else if (Folder.Length == 0) RenderRoot();
        else RenderFolder();
    }

    private static readonly (WorkspaceItemKind? Kind, string Label)[] Kinds =
    [
        (null, "Tudo"), (WorkspaceItemKind.Note, "Notas"), (WorkspaceItemKind.Page, "Páginas"), (WorkspaceItemKind.Image, "Imagens"),
        (WorkspaceItemKind.Pdf, "PDF"), (WorkspaceItemKind.Media, "Mídia"), (WorkspaceItemKind.Other, "Outros")
    ];

    /// <summary>The row under the search (UC-84 fatia 3): kinds and tags present here, the order and grid or list.</summary>
    private void RenderTools(string query)
    {
        _tools.Children.Clear();
        var scope = Folder.Length == 0 ? _index.Recent("", int.MaxValue) : _index.Recent(Folder, int.MaxValue);
        var present = scope.Select(i => i.Kind).ToHashSet();
        foreach (var (kind, label) in Kinds)
            if (kind is null || present.Contains(kind.Value))
                _tools.Children.Add(Chip(label, _kind == kind, () => KindFilter = kind));
        // the most used tags as chips; every other one through "+N tags" (DEC-0059: any tag can filter), and the one
        // chosen there stays shown while it filters
        var tags = _index.TagsIn(Folder);
        var shownTags = tags.Take(6).ToList();
        if (_tag is not null && !shownTags.Contains(_tag, StringComparer.OrdinalIgnoreCase) && tags.Contains(_tag, StringComparer.OrdinalIgnoreCase)) shownTags.Add(_tag);
        foreach (var tag in shownTags)
            _tools.Children.Add(Chip("#" + tag, string.Equals(_tag, tag, StringComparison.OrdinalIgnoreCase), () => TagFilter = string.Equals(_tag, tag, StringComparison.OrdinalIgnoreCase) ? null : tag));
        var rest = tags.Where(t => !shownTags.Contains(t, StringComparer.OrdinalIgnoreCase)).ToList();
        if (rest.Count > 0 && ChooseTag is { } choose)
            _tools.Children.Add(Chip("+" + rest.Count + " tags", false, async () => { if (await choose(rest) is { } picked) TagFilter = picked; }));
        var order = Chip(_order switch { WorkspaceOrder.Name => "Ordem: nome", WorkspaceOrder.Created => "Ordem: criação", _ => "Ordem: recentes" }, false,
            () => Order = _order switch { WorkspaceOrder.Recent => WorkspaceOrder.Name, WorkspaceOrder.Name => WorkspaceOrder.Created, _ => WorkspaceOrder.Recent });
        AutomationProperties.SetName(order, "Ordem");
        _tools.Children.Add(order);
        var view = HeaderButton(_asList ? UrbeTheme.Icons.Region : UrbeTheme.Icons.List, _asList ? "Ver em grade" : "Ver em lista");
        view.Click += (_, _) => AsList = !_asList;
        _tools.Children.Add(view);
    }

    private static Button Chip(string text, bool on, Action click)
    {
        var b = Ui.UrbeMotion.Pressable(new Button
        {
            Content = new TextBlock { Text = text, FontSize = UrbeTokens.Type.Footnote.Size, FontWeight = on ? FontWeight.SemiBold : FontWeight.Normal, Foreground = UrbeTheme.Brush(on ? UrbeTheme.AccentInk : UrbeTheme.Text2) },
            Padding = new Thickness(12, 6), MinHeight = 40, CornerRadius = new CornerRadius(20), VerticalContentAlignment = VerticalAlignment.Center,
            Background = on ? UrbeTheme.Brush(UrbeTheme.Accent) : UrbeTheme.Brush(UrbeTheme.Surface2), BorderBrush = UrbeTheme.Brush(on ? UrbeTheme.Accent : UrbeTheme.Line2), BorderThickness = new Thickness(1)
        });
        AutomationProperties.SetName(b, text);
        b.Click += (_, _) => click();
        return b;
    }

    private void RenderCrumbs()
    {
        _crumbs.Children.Clear();
        _crumbs.Children.Add(Crumb(_title, "", Folder.Length == 0));
        if (Folder.Length == 0) return;
        var parts = Folder.Split('/');
        bool titleInContent = string.IsNullOrWhiteSpace(_search.Text) && _kind is null && _tag is null;
        for (int i = 0; i < parts.Length - (titleInContent ? 1 : 0); i++)
        {
            _crumbs.Children.Add(new TextBlock { Text = "›", FontSize = UrbeTokens.Type.Body.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text3), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(2, 0) });
            _crumbs.Children.Add(Crumb(parts[i], string.Join("/", parts[..(i + 1)]), i == parts.Length - 1));
        }
    }

    private Control Crumb(string text, string folder, bool current)
    {
        var label = new TextBlock
        {
            Text = text, FontSize = current ? 18 : 15, FontWeight = current ? FontWeight.SemiBold : FontWeight.Normal,
            Foreground = UrbeTheme.Brush(current ? UrbeTheme.Text : UrbeTheme.Text2), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 260
        };
        Control title = label;
        if (folder.Length == 0 && AccountStatus is { Length: > 0 } status)
        {
            var secondary = new TextBlock { Text = status, FontSize = UrbeTokens.Type.Caption.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text2),
                TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 240 };
            AutomationProperties.SetName(secondary, "Estado da sincronização");
            title = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Children = { label, secondary } };
        }
        if (current) return new Border { Child = title, Padding = new Thickness(6, 0), VerticalAlignment = VerticalAlignment.Center };
        var b = Plain(title);
        b.Padding = new Thickness(6, 6);
        b.Click += (_, _) => Open(folder);
        return Ui.UrbeMotion.Pressable(b);
    }

    private void RenderRoot()
    {
        var projects = _layout.Arrange(_index.Projects, p => p.Folder);
        var loose = _index.Loose;
        if (projects.Count == 0 && loose.Count == 0)
        {
            _body.Children.Add(_opening
                ? new TextBlock { Text = "Abrindo suas notas…", FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = UrbeTheme.Brush(UrbeTheme.Text2), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 56) }
                : new TextBlock { Text = "Comece criando um projeto para organizar suas notas e arquivos.", FontSize = UrbeTokens.Type.Body.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text3), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(12,40) });
            return;
        }
        const int limit = 2;
        var recent = _recentPaths.Select(path => _index.Items(NoteLibrary.FolderOf(path)).FirstOrDefault(item => item.Path == path && item.IsNote))
            .Where(item => item is not null).Select(item => item!)
            .Concat(_index.Recent("", limit + _recentPaths.Count).Where(item => item.IsNote))
            .DistinctBy(item => item.Path, StringComparer.Ordinal).Take(limit).ToArray();
        var continuation = new StackPanel { Spacing = 6 };
        // One direct access style: a bounded list of real notes, with no secondary
        // visual mode or layout expansion. The normal note route still handles
        // opening, holding and context actions.
        if (recent.Length > 0)
        {
            continuation.Children.Add(SectionHeading("Continuar"));
            foreach (var item in recent) continuation.Children.Add(CompactFileRow(item, quickAccess: true));
        }
        var library = new StackPanel { Spacing = 6 };
        library.Children.Add(SectionHeading("Projetos"));
        int cols = Bounds.Width < 340 ? 1 : 2;
        var tiles = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",", Enumerable.Repeat("*", cols))), ColumnSpacing = 8, RowSpacing = 8 };
        for (int i = 0; i < projects.Count; i++)
        {
            if (i % cols == 0) tiles.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var tile = CachedPreviewBox(projects[i]);
            SetRow(tile, i / cols); SetColumn(tile, i % cols); tiles.Children.Add(tile);
        }
        (_boxes, _nextBoxes) = (_nextBoxes, _boxes); _nextBoxes.Clear();
        library.Children.Add(tiles);
        if (loose.Count > 0)
        {
            var looseButton = Plain(new TextBlock { Text = "Arquivos soltos", FontSize = UrbeTokens.Type.Footnote.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Accent) });
            looseButton.MinHeight = 48;
            AutomationProperties.SetName(looseButton, "Arquivos soltos");
            looseButton.Click += (_, _) => ShowLoose();
            library.Children.Add(looseButton);
        }
        if (Bounds.Width >= 600)
        {
            var columns = new Grid { ColumnDefinitions = new ColumnDefinitions("*,1.2*"), ColumnSpacing = 22 };
            if (recent.Length > 0) { columns.Children.Add(continuation); SetColumn(library, 1); columns.Children.Add(library); _body.Children.Add(columns); }
            else _body.Children.Add(library);
        }
        else { if (recent.Length > 0) _body.Children.Add(continuation); _body.Children.Add(library); }
    }

    private void OpenNavigationDrawer()
    {
        _navigationDrawer.Children.Clear();
        var dismiss = new Button { Background = new SolidColorBrush(Color.FromArgb(110,0,0,0)),
            BorderThickness = new Thickness(0), HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch };
        AutomationProperties.SetName(dismiss, "Fechar menu");
        dismiss.Click += (_, _) => CloseNavigationDrawer();
        _navigationDrawer.Children.Add(dismiss);
        var list = new StackPanel { Spacing = 2, Margin = new Thickness(16, 17) };
        void Section(string label) => list.Children.Add(new TextBlock { Text = label, FontSize = UrbeTokens.Type.Caption.Size,
            FontWeight = FontWeight.SemiBold, Foreground = UrbeTheme.Brush(UrbeTheme.Text3), Margin = new Thickness(12,16,0,5) });
        void Item(string label, string glyph, Action run)
        {
            var icon = UrbeTheme.Icon(glyph, 20, UrbeTheme.Text2);
            var text = new TextBlock { Text = label, FontSize = UrbeTokens.Type.Body.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text), VerticalAlignment = VerticalAlignment.Center };
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Children = { icon, text } };
            var b = Plain(row); b.MinHeight = 48; b.Padding = new Thickness(12,8);
            b.HorizontalContentAlignment = HorizontalAlignment.Left; b.HorizontalAlignment = HorizontalAlignment.Stretch;
            AutomationProperties.SetName(b,label); b.Click += (_,_) => { CloseNavigationDrawer(); run(); }; list.Children.Add(b);
        }
        list.Children.Add(new TextBlock { Text = "Numa", FontSize = 26, FontWeight = FontWeight.SemiBold, Margin = new Thickness(12,6,0,10), Foreground = UrbeTheme.Brush(UrbeTheme.Text) });
        Section("Navegar");
        Item("Início", UrbeTheme.Icons.House, () => Open(""));
        Item("Pastas", UrbeTheme.Icons.Folder, () => SidebarRequested?.Invoke());
        Item("Buscar", UrbeTheme.Icons.Search, ShowWorkspaceSearch);
        Item("Filtros e ordem", UrbeTheme.Icons.List, ToggleWorkspaceFilters);
        Section("Ferramentas");
        Item("Tabelas", UrbeTheme.Icons.List, () => TablesRequested?.Invoke());
        Item("Estudo", UrbeTheme.Icons.Book, () => StudyRequested?.Invoke());
        Item("Grafos", UrbeTheme.Icons.Layers, () => GraphsRequested?.Invoke());
        Item("Constelação", UrbeTheme.Icons.Star, () => SkyRequested?.Invoke());
        Item("Assistente", UrbeTheme.Icons.Assistant, () => AssistantRequested?.Invoke());
        if (HasMessages?.Invoke() == true) Item("Mensagens", UrbeTheme.Icons.Notes, () => MessagesRequested?.Invoke());
        Section("Conta");
        Item("Conta e arquivos", UrbeTheme.Icons.Settings, () => AccountRequested?.Invoke());
        if (Folder.Length > 0) Item("Opções desta pasta", UrbeTheme.Icons.Folder, () => FolderMenuRequested?.Invoke(Folder));
        var pane = new Border { Width = Math.Min(320, Math.Max(230, Bounds.Width * .82)),
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Stretch,
            Background = UrbeTheme.Brush(UrbeTheme.Surface), Child = new ScrollViewer { Content = list, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled } };
        _navigationDrawer.Children.Add(pane);
        _navigationDrawer.IsVisible = true;
        Ui.UrbeMotion.Enter(pane, dx: -24, dy: 0);
        foreach (var child in Children.Where(c => c != _navigationDrawer)) child.IsHitTestVisible = false;
        list.Children.OfType<Button>().FirstOrDefault()?.Focus();
        NavigationDrawerChanged?.Invoke();
    }

    private Control SectionHeading(string title, string? action = null, Action? run = null)
    {
        var line = new DockPanel { Margin = new Thickness(0, 4, 0, 6) };
        if (action is not null)
        {
            var b = Plain(new TextBlock { Text = action, Foreground = UrbeTheme.Brush(UrbeTheme.Accent), FontSize = UrbeTokens.Type.Footnote.Size,
                FontWeight = FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center });
            b.MinHeight = 48; b.Padding = new Thickness(10, 4); AutomationProperties.SetName(b, action);
            b.Click += (_, _) => run?.Invoke();
            DockPanel.SetDock(b, Dock.Right); line.Children.Add(b);
        }
        line.Children.Add(new TextBlock { Text = title, FontSize = 21, FontWeight = FontWeight.SemiBold,
            Foreground = UrbeTheme.Brush(UrbeTheme.Text), VerticalAlignment = VerticalAlignment.Center });
        return line;
    }

    private Control FolderTitle(string title, int? count = null, string? folder = null)
    {
        var line = new DockPanel();
        if (folder is not null)
        {
            var context = new Ui.UrbeIconButton(UrbeTheme.Icons.MoreUi, "Opções de " + title, 18);
            context.Click += (_, _) => FolderMenuRequested?.Invoke(folder);
            DockPanel.SetDock(context, Dock.Right); line.Children.Add(context);
        }
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = title, FontSize = Bounds.Width < 340 ? 23 : 30, FontWeight = FontWeight.SemiBold,
            Foreground = UrbeTheme.Brush(UrbeTheme.Text), TextWrapping = TextWrapping.Wrap, MaxLines = 2 });
        if (count is { } c) text.Children.Add(new TextBlock { Text = c == 1 ? "1 item" : c + " itens", FontSize = UrbeTokens.Type.Caption.Size,
            Foreground = UrbeTheme.Brush(UrbeTheme.Text3) });
        line.Children.Add(text); return line;
    }

    // Arquivo groups folders and files into a dense, familiar list. Per-row menus stay accessible.
    private Control CompactFolderRow(WorkspaceBox box, bool expanded)
    {
        var menu = new Ui.UrbeIconButton(UrbeTheme.Icons.MoreUi, "Opções de " + box.Name, 18);
        menu.Click += (_, _) => FolderMenuRequested?.Invoke(box.Folder);
        var line = new DockPanel { LastChildFill = true, MinHeight = 48 };
        DockPanel.SetDock(menu, Dock.Right); line.Children.Add(menu);
        var content = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), ColumnSpacing = 8 };
        var arrow = UrbeTheme.Icon(expanded ? "M6 9l6 6 6-6" : UrbeTheme.Icons.Chevron, 16, UrbeTheme.Text3);
        var icon = UrbeTheme.Icon(UrbeTheme.Icons.Folder, 22, UrbeTheme.Accent);
        var title = new TextBlock { Text = box.Name, FontSize = UrbeTokens.Type.Body.Size, FontWeight = FontWeight.Medium,
            Foreground = UrbeTheme.Brush(UrbeTheme.Text), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var count = new TextBlock { Text = box.Count.ToString(), FontSize = UrbeTokens.Type.Footnote.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text3), VerticalAlignment = VerticalAlignment.Center };
        SetColumn(icon, 1); SetColumn(title, 2); SetColumn(count, 3);
        content.Children.Add(arrow); content.Children.Add(icon); content.Children.Add(title); content.Children.Add(count);
        var button = Plain(content); button.MinHeight = 48; button.Padding = new Thickness(10,4);
        button.HorizontalAlignment = HorizontalAlignment.Stretch; button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        AutomationProperties.SetName(button, box.Name);
        AutomationProperties.SetItemStatus(button, expanded ? "expandida" : "recolhida");
        ToolTip.SetTip(button, (expanded ? "Recolher " : "Expandir ") + box.Name);
        _treeFolderButtons[box.Folder] = button;
        button.Click += (_, _) => { if (TouchIntent.IsIntended(button)) ToggleTreeFolder(box.Folder, button.IsFocused); };
        line.Children.Add(button);
        return DropOn(new Border { BorderBrush = UrbeTheme.Brush(UrbeTheme.Line), BorderThickness = new Thickness(0,0,0,1), Child = line }, box.Folder);
    }

    private Control CompactFileRow(WorkspaceItem item, bool detail = false, bool quickAccess = false, bool treeSelection = false)
    {
        var line = new DockPanel { LastChildFill = true, MinHeight = 48 };
        if (!quickAccess)
        {
            var more = new Ui.UrbeIconButton(UrbeTheme.Icons.MoreUi, "Opções de " + item.Title, 18);
            more.Click += (_, _) => ItemHeld?.Invoke(item.Path); DockPanel.SetDock(more, Dock.Right); line.Children.Add(more);
        }
        var body = new DockPanel { LastChildFill = true };
        var icon = UrbeTheme.Icon(IconOf(item.Kind), 20, UrbeTheme.Text2); icon.Margin = new Thickness(0,0,10,0);
        DockPanel.SetDock(icon, Dock.Left); body.Children.Add(icon);
        var text = new StackPanel { Spacing = 3, VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(new TextBlock { Text = item.Title, FontSize = UrbeTokens.Type.Body.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text),
            TextTrimming = TextTrimming.CharacterEllipsis });
        if (detail && item.Folder.Length > 0)
            text.Children.Add(new TextBlock { Text = item.Folder, FontSize = UrbeTokens.Type.Caption.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text3),
                TextTrimming = TextTrimming.CharacterEllipsis });
        body.Children.Add(text);
        var button = Plain(body); button.MinHeight = detail ? 56 : 48; button.Padding = new Thickness(10,4);
        button.HorizontalAlignment = HorizontalAlignment.Stretch; button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
        button.Background = Brushes.Transparent;
        if (treeSelection)
        {
            _treeFileButtons[item.Path] = button;
            PaintTreeSelection(button, item.Path == _treeSelectedPath);
        }
        line.Children.Add(Openable(button, item, treeSelection));
        return new Border { BorderBrush = UrbeTheme.Brush(UrbeTheme.Line),
            BorderThickness = new Thickness(0,0,0,1), Child = line };
    }

    /// <summary>The boxes in columns that fill down (a box keeps its height; no row waits on the tallest box).</summary>
    private Control Columned(IReadOnlyList<Control> boxes)
    {
        int cols = Columns(Bounds.Width);
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions(string.Join(",", Enumerable.Repeat("*", cols))) };
        for (int c = 0; c < cols; c++)
        {
            var column = new StackPanel { Spacing = 16, Margin = new Thickness(c == 0 ? 0 : 8, 0, c == cols - 1 ? 0 : 8, 0) };
            for (int i = c; i < boxes.Count; i += cols) column.Children.Add(boxes[i]);
            SetColumn(column, c);
            grid.Children.Add(column);
        }
        return grid;
    }

    private Control EmptyRoot()
    {
        var plus = UrbeTheme.Icon(UrbeTheme.Icons.Plus, 28, UrbeTheme.Accent, 2);
        plus.HorizontalAlignment = HorizontalAlignment.Center;
        var start = Ui.UrbeMotion.Pressable(new Button
        {
            Content = new StackPanel
            {
                Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center,
                Children =
                {
                    plus,
                    new TextBlock { Text = "Novo projeto", FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = UrbeTheme.Brush(UrbeTheme.Text), HorizontalAlignment = HorizontalAlignment.Center },
                    new TextBlock
                    {
                        Text = "Comece criando um projeto para organizar suas notas e arquivos.",
                        FontSize = 14, LineHeight = 21, Foreground = UrbeTheme.Brush(UrbeTheme.Text3), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center, MaxWidth = 320
                    }
                }
            },
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center,
            Padding = new Thickness(20, 40), Margin = new Thickness(0, 24, 0, 0), CornerRadius = new CornerRadius(20),
            Background = UrbeTheme.Brush(UrbeTheme.Accent, .05), BorderBrush = UrbeTheme.Brush(UrbeTheme.Accent, .45), BorderThickness = new Thickness(1.5)
        });
        AutomationProperties.SetName(start, "Novo projeto");
        start.Click += (_, _) => NewProjectRequested?.Invoke();
        return start;
    }

    private Control NewProjectTile()
    {
        var b = Ui.UrbeMotion.Pressable(new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 10, HorizontalAlignment = HorizontalAlignment.Center,
                Children = { UrbeTheme.Icon(UrbeTheme.Icons.Plus, 18, UrbeTheme.Text2, 2), new TextBlock { Text = "Novo projeto", FontSize = UrbeTokens.Type.Callout.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text2), VerticalAlignment = VerticalAlignment.Center } }
            },
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, Padding = new Thickness(16, 18),
            CornerRadius = new CornerRadius(18), Background = Brushes.Transparent, BorderBrush = UrbeTheme.Brush(UrbeTheme.Line2), BorderThickness = new Thickness(1.5)
        });
        AutomationProperties.SetName(b, "Novo projeto");
        b.Click += (_, _) => NewProjectRequested?.Invoke();
        return b;
    }

    /// <summary>A project on the root: its head, its subfolders, its most recent items through the glass, and Ver tudo.</summary>
    /// <summary>
    /// CST-129: a project's box is built again only when something it shows changed (its head, subfolders, cards and
    /// their dates, its look). After an edit, one box is new and the others stay as they were.
    /// </summary>
    private Control CachedPreviewBox(WorkspaceBox box)
    {
        int cardCols = Bounds.Width / Columns(Bounds.Width) >= 520 ? 3 : 2;
        var key = new System.Text.StringBuilder()
            .Append(cardCols).Append('|').Append(box).Append('|').Append(ColorOf(box.Folder)).Append('|').Append(BoxIcon(box.Folder)).Append('|')
            .Append(_layout.Of(box.Folder)?.Border).Append('|').Append(box.Modified is { } m ? When(m) : null).Append('|');
        var subs = _index.Children(box.Folder);
        key.Append(subs.Count).Append('|');
        foreach (var s in subs.Take(6)) key.Append(_index.Box(s)).Append(ColorOf(s)).Append(BoxIcon(s)).Append('|');
        foreach (var i in _index.Recent(box.Folder, cardCols * 3))
            key.Append(i.Path).Append('\u0001').Append(i.Title).Append('\u0001').Append(i.Kind).Append('\u0001')
               .Append(i.Modified is { } im ? When(im) : null).Append('\u0001').Append(i.Snippet).Append('|');
        var text = key.ToString();
        if (_boxes.TryGetValue(box.Folder, out var kept) && kept.Key == text)
        {
            if (kept.Box.Parent is Panel parent) parent.Children.Remove(kept.Box);
            _nextBoxes[box.Folder] = kept;
            return kept.Box;
        }
        var built = PreviewBox(box);
        _nextBoxes[box.Folder] = (text, built);
        return built;
    }

    private Dictionary<string, (string Key, Control Box)> _boxes = new(StringComparer.Ordinal);
    private Dictionary<string, (string Key, Control Box)> _nextBoxes = new(StringComparer.Ordinal);

    private Control PreviewBox(WorkspaceBox box)
    {
        var head = BoxHead(box, open: true, tile: true);
        // Explicit box decoration remains available; default cards are neutral.
        if (_layout.Of(box.Folder)?.Border is not null) return Glass(box.Folder, head);
        return DropOn(new Border { Child = head, Padding = new Thickness(10), MinHeight = 68,
            CornerRadius = new CornerRadius(12), Background = UrbeTheme.Brush(UrbeTheme.Surface) }, box.Folder);
    }

    private Control LooseBox(IReadOnlyList<WorkspaceItem> loose)
    {
        var head = new TextBlock { Text = "Soltas", FontSize = UrbeTokens.Type.Button.Size, FontWeight = UrbeTokens.Type.Button.Weight, Foreground = UrbeTheme.Brush(UrbeTheme.Text2) };
        var hint = new TextBlock { Text = "Na raiz do vault, fora dos projetos", FontSize = UrbeTokens.Type.Caption.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text3) };
        int cardCols = Bounds.Width / Columns(Bounds.Width) >= 520 ? 3 : 2;
        var content = new StackPanel { Spacing = 10, Children = { new StackPanel { Spacing = 2, Children = { head, hint } }, Cards(loose.Take(cardCols * 2).ToList(), cardCols) } };
        if (loose.Count > cardCols * 2)
        {
            var all = Plain(new TextBlock { Text = "Ver tudo (" + loose.Count + ")", FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UrbeTheme.Brush(UrbeTheme.Text2) });
            all.HorizontalAlignment = HorizontalAlignment.Left;
            all.Padding = new Thickness(4, 6);
            all.Click += (_, _) => { _search.Text = ""; ShowLoose(); };
            content.Children.Add(Ui.UrbeMotion.Pressable(all));
        }
        return DropOn(new Border
        {
            Child = content, Padding = new Thickness(14), CornerRadius = new CornerRadius(18),
            BorderBrush = UrbeTheme.Brush(UrbeTheme.Line2), BorderThickness = new Thickness(1), Background = UrbeTheme.Brush(UrbeTheme.Surface, .6)
        }, "");
    }

    private void ShowLoose()
    {
        _body.Children.Clear();
        _body.Children.Add(new TextBlock { Text = "Soltas", FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = UrbeTheme.Brush(UrbeTheme.Text) });
        foreach (var item in _index.Loose) _body.Children.Add(CompactFileRow(item));
    }

    /// <summary>Every loose note matching the root's search and filters (CST-197), not only the first ones.</summary>
    // "Ver todos os N soltos" was chosen: a refresh of the vault (Render) shows that list again, not the preview of 12
    private bool _looseOnly;

    private void ShowLooseMatches(string query)
    {
        _looseOnly = true;
        IEnumerable<WorkspaceItem> pool = query.Length > 0 ? _index.Search(query, null) : _index.Recent("", int.MaxValue);
        var loose = WorkspaceIndex.Arrange(pool, _kind, _tag, _order).Where(i => WorkspaceIndex.ProjectOf(i.Path).Length == 0).ToList();
        _body.Children.Clear();
        _body.Children.Add(new TextBlock { Text = "Soltas · " + loose.Count, FontSize = 17, FontWeight = FontWeight.SemiBold, Foreground = UrbeTheme.Brush(UrbeTheme.Text) });
        _body.Children.Add(ItemsView(loose.Take(_shown).ToList(), CardColumns()));
        if (loose.Count > _shown)
        {
            var more = Plain(new TextBlock { Text = "Mostrar mais (" + (loose.Count - _shown) + ")", FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UrbeTheme.Brush(UrbeTheme.Text2) });
            more.HorizontalAlignment = HorizontalAlignment.Center;
            more.Click += (_, _) => { _shown += Page; ShowLooseMatches(query); };
            _body.Children.Add(Ui.UrbeMotion.Pressable(more));
        }
    }

    private void RenderFolder()
    {
        var box = _index.Box(Folder);
        _body.Children.Add(FolderTitle(box.Name, Folder.Contains('/') ? null : box.Count, Folder));
        var rows = new StackPanel { Spacing = 0 };
        RenderTreeBranch(rows, Folder, depth: 0);
        _body.Children.Add(rows);
    }

    // A project remains the active screen while its folders expand inline. Only
    // expanded branches are materialized. Each branch keeps its own pagination.
    private void RenderTreeBranch(StackPanel rows, string parent, int depth)
    {
        var subs = _index.Children(parent);
        var items = WorkspaceIndex.Arrange(_index.Items(parent), order: _order);
        foreach (var folder in subs)
        {
            bool open = TreeFolderExpanded(folder);
            rows.Children.Add(CompactFolderRow(_index.Box(folder), open));
            if (!open) continue;
            var branch = new StackPanel { Spacing = 0 };
            RenderTreeBranch(branch, folder, depth + 1);
            rows.Children.Add(new Border
            {
                Child = branch,
                Margin = new Thickness(depth < 5 ? 20 : 0,0,0,0),
                Padding = new Thickness(depth < 5 ? 6 : 0,0,0,0),
                BorderThickness = new Thickness(1,0,0,0), BorderBrush = UrbeTheme.Brush(UrbeTheme.Line)
            });
        }
        int shown = depth == 0 ? _shown : _treePages.GetValueOrDefault(parent, Page);
        // Keep an explicit existing grid preference for the project's direct files,
        // but descendants of expanded branches always retain the tree hierarchy.
        if (depth == 0 && !_asList) rows.Children.Add(Cards(items.Take(shown).ToList(), CardColumns()));
        else foreach (var item in items.Take(shown)) rows.Children.Add(CompactFileRow(item, treeSelection: true));
        if (items.Count > shown)
        {
            var more = new Ui.UrbeButton("Mostrar mais", Ui.ButtonKind.Ghost);
            more.Click += (_, _) =>
            {
                if (depth == 0) _shown += Page;
                else _treePages[parent] = shown + Page;
                RefreshTree();
            };
            rows.Children.Add(more);
        }
        if (subs.Count == 0 && items.Count == 0)
            rows.Children.Add(new TextBlock { Text = "Pasta vazia", Foreground = UrbeTheme.Brush(UrbeTheme.Text3), Margin = new Thickness(depth > 0 ? 12 : 0,8) });
    }

    /// <summary>A search, a kind or a tag: in the open box (and its subfolders) as one catalogue, at the root grouped by project.</summary>
    private void RenderMatches(string query)
    {
        IEnumerable<WorkspaceItem> pool = query.Length > 0 ? _index.Search(query, Folder.Length == 0 ? null : Folder) : _index.Recent(Folder, int.MaxValue);
        var all = WorkspaceIndex.Arrange(pool, _kind, _tag, _order);
        if (all.Count == 0) { _body.Children.Add(Nothing(query)); return; }
        if (Folder.Length > 0)
        {
            // CST-197: every match is reachable, a page at a time, never cut off silently
            _body.Children.Add(ItemsView(all.Take(_shown).ToList(), CardColumns()));
            if (all.Count > _shown)
            {
                var more = Plain(new TextBlock { Text = "Mostrar mais (" + (all.Count - _shown) + ")", FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UrbeTheme.Brush(PaletteHex(ColorOf(Folder))) });
                more.HorizontalAlignment = HorizontalAlignment.Center;
                more.Click += (_, _) => { _shown += Page; Render(); };
                _body.Children.Add(Ui.UrbeMotion.Pressable(more));
            }
            return;
        }
        // the root: grouped by project, the loose ones last
        var boxes = new List<Control>();
        foreach (var group in all.GroupBy(i => WorkspaceIndex.ProjectOf(i.Path)).OrderBy(g => g.Key.Length == 0 ? 1 : 0).ThenBy(g => g.Key, StringComparer.CurrentCultureIgnoreCase))
        {
            var list = group.ToList();
            int cardCols = Bounds.Width / Columns(Bounds.Width) >= 520 ? 3 : 2;
            var content = new StackPanel { Spacing = 10 };
            if (group.Key.Length == 0) content.Children.Add(new TextBlock { Text = "Soltas", FontSize = UrbeTokens.Type.Button.Size, FontWeight = UrbeTokens.Type.Button.Weight, Foreground = UrbeTheme.Brush(UrbeTheme.Text2) });
            else content.Children.Add(BoxHead(_index.Box(group.Key), open: true, count: list.Count));
            content.Children.Add(ItemsView(list.Take(12).ToList(), cardCols));
            if (list.Count > 12)
            {
                // the rest of this project's matches: the project opened with the same search and filters
                string project = group.Key;
                var rest = Plain(new TextBlock { Text = "Ver todos os " + list.Count + (project.Length == 0 ? " soltos" : " em " + _index.Box(project).Name), FontSize = 14, FontWeight = FontWeight.SemiBold,
                    Foreground = UrbeTheme.Brush(project.Length == 0 ? UrbeTheme.Text2 : PaletteHex(ColorOf(project))) });
                rest.Click += (_, _) => { if (project.Length == 0) { _shown = Page; ShowLooseMatches(query); } else OpenFiltered(project, query); };
                content.Children.Add(Ui.UrbeMotion.Pressable(rest));
            }
            boxes.Add(content);
        }
        _body.Children.Add(Columned(boxes));
    }

    private static Control Nothing(string query) => new TextBlock
    {
        Text = query.Length > 0 ? "Nada com “" + query + "”." : "Nada com esse filtro.", FontSize = UrbeTokens.Type.Callout.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text3), HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 40)
    };

    private int CardColumns() => Math.Clamp((int)((Bounds.Width - 32 - 28) / 180), 2, 6);

    // ------------------------------------------------------------------ pieces

    /// <summary>
    /// The glass: a translucent surface tinted by the project's colour, a light edge on top, the colour's border — plain,
    /// dashed, double or glowing, as the box was set (UC-85).
    /// </summary>
    private Control Glass(string folder, Control content)
    {
        var c = Color.Parse(PaletteHex(ColorOf(folder)));
        var style = _layout.Of(WorkspaceIndex.ProjectOf(folder + "/"))?.Border ?? "continua";
        var glass = new Border
        {
            Child = content, Padding = new Thickness(14), CornerRadius = new CornerRadius(18), BorderThickness = new Thickness(style is "tracejada" ? 0 : 1.5),
            BorderBrush = new SolidColorBrush(c, style == "brilho" ? .85 : .6),
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(0, 1, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(Color.FromArgb(34, c.R, c.G, c.B), 0),
                    new GradientStop(Color.FromArgb(150, 0x15, 0x16, 0x1a), .55),
                    new GradientStop(Color.FromArgb(190, 0x15, 0x16, 0x1a), 1)
                }
            },
            BoxShadow = style == "brilho"
                ? new BoxShadows(new BoxShadow { Blur = 22, Spread = 1, Color = Color.FromArgb(110, c.R, c.G, c.B) })
                : new BoxShadows(new BoxShadow { OffsetY = 6, Blur = 24, Color = Color.FromArgb(70, 0, 0, 0) })
        };
        if (style == "dupla")
            return DropOn(new Border { Child = glass, Padding = new Thickness(3), CornerRadius = new CornerRadius(21), BorderThickness = new Thickness(1), BorderBrush = new SolidColorBrush(c, .45) }, folder);
        if (style == "tracejada")
            return DropOn(new Panel
            {
                Children =
                {
                    glass,
                    new Avalonia.Controls.Shapes.Rectangle
                    {
                        RadiusX = 18, RadiusY = 18, Stroke = new SolidColorBrush(c, .75), StrokeThickness = 1.5,
                        StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 5, 4 }, IsHitTestVisible = false
                    }
                }
            }, folder);
        return DropOn(glass, folder);
    }

    /// <summary>A box's head: its icon in its colour, its name, how many items and when; tapping it opens the box.</summary>
    private Control BoxHead(WorkspaceBox box, bool open, int? count = null, bool tile = false)
    {
        var hex = _layout.Of(WorkspaceIndex.ProjectOf(box.Folder + "/"))?.Color is not null ? PaletteHex(ColorOf(box.Folder)) : UrbeTheme.Accent;
        var icon = new Border
        {
            Width = 36, Height = 36, CornerRadius = new CornerRadius(11), Background = UrbeTheme.Brush(hex, .16),
            Child = UrbeTheme.Icon(BoxIcon(box.Folder), 19, hex, 1.8)
        };
        var n = count ?? box.Count;
        var meta = (n == 1 ? "1 item" : n + " itens") + (box.Modified is { } m && When(m) is { } w ? " · " + w : "");
        var text = new StackPanel
        {
            Spacing = 1, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0),
            Children =
            {
                new TextBlock { Text = box.Name, FontSize = UrbeTokens.Type.BodyStrong.Size, FontWeight = UrbeTokens.Type.BodyStrong.Weight, Foreground = UrbeTheme.Brush(UrbeTheme.Text), TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = meta, FontSize = UrbeTokens.Type.Caption.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text3) }
            }
        };
        var row = new DockPanel();
        if (!tile)
        {
            var menu = HeaderButton(UrbeTheme.Icons.MoreUi, "Opções de " + box.Name);
            menu.Click += (_, _) => FolderMenuRequested?.Invoke(box.Folder);
            DockPanel.SetDock(menu, Dock.Right);
            row.Children.Add(menu);
        }
        // The home tile is a single target. Project options are available inside
        // the project, and also on hold or right click on the tile.
        var title = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), VerticalAlignment = VerticalAlignment.Center };
        title.Children.Add(icon); SetColumn(text, 1); title.Children.Add(text);
        if (!open) { row.Children.Add(title); return row; }
        var b = Plain(title);
        b.MinHeight = 44;
        b.HorizontalAlignment = HorizontalAlignment.Stretch;
        b.HorizontalContentAlignment = HorizontalAlignment.Left;
        AutomationProperties.SetName(b, box.Name);
        // a project's head dragged with the mouse onto another project puts it in that one's place (UC-85)
        if (!box.Folder.Contains('/'))
            WireDrag(b, box.Name, BoxIcon(box.Folder), target =>
            {
                var project = WorkspaceIndex.ProjectOf(target + "/");
                if (target.Length > 0 && project != box.Folder) ProjectDropped?.Invoke(box.Folder, project);
            });
        bool held = false;
        if (tile)
        {
            b.AddHandler(Avalonia.Input.InputElement.PointerPressedEvent, (_, _) => held = false, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
            b.AddHandler(Avalonia.Input.InputElement.HoldingEvent, (object? _, Avalonia.Input.HoldingRoutedEventArgs e) =>
            {
                if (e.HoldingState != Avalonia.Input.HoldingState.Started || !TouchIntent.IsIntended(b)) return;
                held = true; e.Handled = true; Ui.PlatformHaptics.Hold(); FolderMenuRequested?.Invoke(box.Folder);
            });
            b.ContextRequested += (_, e) => { e.Handled = true; if (!held) FolderMenuRequested?.Invoke(box.Folder); };
        }
        b.Click += (_, _) =>
        {
            if (_dragged) { _dragged = false; return; }
            if (held) { held = false; return; }
            if (TouchIntent.IsIntended(b)) Open(box.Folder);
        };
        row.Children.Add(Ui.UrbeMotion.Pressable(b));
        return row;
    }

    private Control SubfolderChip(WorkspaceBox box)
    {
        var hex = PaletteHex(ColorOf(box.Folder));
        var b = Ui.UrbeMotion.Pressable(new Button
        {
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                Children =
                {
                    UrbeTheme.Icon(UrbeTheme.Icons.Folder, 14, hex, 1.8),
                    new TextBlock { Text = box.Name, FontSize = UrbeTokens.Type.Footnote.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text), VerticalAlignment = VerticalAlignment.Center, MaxWidth = 180, TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = box.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), FontSize = UrbeTokens.Type.Caption.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text3), VerticalAlignment = VerticalAlignment.Center }
                }
            },
            Padding = new Thickness(10, 6), MinHeight = 40, Margin = new Thickness(0, 0, 6, 6), CornerRadius = new CornerRadius(10),
            Background = UrbeTheme.Brush(hex, .08), BorderBrush = UrbeTheme.Brush(hex, .35), BorderThickness = new Thickness(1)
        });
        AutomationProperties.SetName(b, box.Name);
        DropOn(b, box.Folder);
        b.Click += (_, _) => { if (TouchIntent.IsIntended(b)) Open(box.Folder); };
        return b;
    }

    /// <summary>A subfolder in an open box: a small glass box of its own.</summary>
    private Control SubfolderTile(WorkspaceBox box)
    {
        var hex = PaletteHex(ColorOf(box.Folder));
        var b = Ui.UrbeMotion.Pressable(new Button
        {
            Content = new StackPanel
            {
                Spacing = 8,
                Children =
                {
                    UrbeTheme.Icon(UrbeTheme.Icons.Folder, 22, hex, 1.8),
                    new TextBlock { Text = box.Name, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UrbeTheme.Brush(UrbeTheme.Text), TextTrimming = TextTrimming.CharacterEllipsis },
                    new TextBlock { Text = box.Count == 1 ? "1 item" : box.Count + " itens", FontSize = UrbeTokens.Type.Caption.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text3) }
                }
            },
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Top,
            Height = 104, Padding = new Thickness(12), Margin = new Thickness(0, 0, 8, 8), CornerRadius = new CornerRadius(14),
            Background = UrbeTheme.Brush(hex, .07), BorderBrush = UrbeTheme.Brush(hex, .45), BorderThickness = new Thickness(1.2)
        });
        AutomationProperties.SetName(b, box.Name);
        b.Click += (_, _) => { if (TouchIntent.IsIntended(b)) Open(box.Folder); };
        return b;
    }

    /// <summary>The items as cards in a grid, or as rows of a list.</summary>
    private Control ItemsView(IReadOnlyList<WorkspaceItem> items, int columns)
    {
        if (!_asList) return Cards(items, columns);
        var list = new StackPanel { Spacing = 2 };
        foreach (var i in items) list.Children.Add(CompactFileRow(i));
        return list;
    }

    /// <summary>A note or file as a row: its kind, title, where it is and when it changed. Tap and hold as a card.</summary>
    private Control Row(WorkspaceItem item)
    {
        var line = new DockPanel { LastChildFill = true };
        if (item.Modified is { } m && When(m) is { } when)
        {
            var date = new TextBlock { Text = when, FontSize = UrbeTokens.Type.Caption.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text3), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            DockPanel.SetDock(date, Dock.Right);
            line.Children.Add(date);
        }
        var icon = UrbeTheme.Icon(IconOf(item.Kind), 18, item.IsNote ? UrbeTheme.Text2 : UrbeTheme.Accent, 1.8);
        icon.Margin = new Thickness(0, 0, 12, 0);
        DockPanel.SetDock(icon, Dock.Left);
        line.Children.Add(icon);
        line.Children.Add(new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                new TextBlock { Text = item.Title, FontSize = UrbeTokens.Type.Callout.Size, FontWeight = FontWeight.Medium, Foreground = UrbeTheme.Brush(UrbeTheme.Text), TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = item.Folder.Length == 0 ? "Soltas" : item.Folder, FontSize = UrbeTokens.Type.Caption.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text3), TextTrimming = TextTrimming.CharacterEllipsis }
            }
        });
        var b = new Button
        {
            Content = line, MinHeight = 56, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(12, 6), CornerRadius = new CornerRadius(10), Background = Brushes.Transparent, BorderThickness = new Thickness(0)
        };
        return Openable(b, item);
    }

    private Control Cards(IReadOnlyList<WorkspaceItem> items, int columns)
    {
        var grid = new UniformGrid { Columns = columns };
        foreach (var i in items) grid.Children.Add(Card(i));
        return grid;
    }

    /// <summary>A note's or file's card: its kind, title, the start of its text and when it changed. A tap opens it.</summary>
    private Control Card(WorkspaceItem item)
    {
        var top = new DockPanel();
        var when = item.Modified is { } m ? When(m) : null;
        if (when is not null)
        {
            var date = new TextBlock { Text = when, FontSize = 11, Foreground = UrbeTheme.Brush(UrbeTheme.Text3), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(date, Dock.Right);
            top.Children.Add(date);
        }
        var kind = UrbeTheme.Icon(IconOf(item.Kind), 16, item.IsNote ? UrbeTheme.Text2 : UrbeTheme.Accent, 1.8);
        kind.HorizontalAlignment = HorizontalAlignment.Left;
        top.Children.Add(kind);
        var stack = new StackPanel
        {
            Spacing = 6,
            Children =
            {
                top,
                new TextBlock { Text = item.Title, FontSize = 14, FontWeight = FontWeight.SemiBold, Foreground = UrbeTheme.Brush(UrbeTheme.Text), TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis }
            }
        };
        if (item.Snippet.Length > 0)
            stack.Children.Add(new TextBlock { Text = item.Snippet, FontSize = UrbeTokens.Type.Caption.Size, LineHeight = 17, Foreground = UrbeTheme.Brush(UrbeTheme.Text3), TextWrapping = TextWrapping.Wrap, MaxLines = 2, TextTrimming = TextTrimming.CharacterEllipsis });
        else if (!item.IsNote)
            stack.Children.Add(new TextBlock { Text = KindName(item.Kind), FontSize = UrbeTokens.Type.Caption.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text3) });
        var b = Ui.UrbeMotion.Pressable(new Button
        {
            Content = stack, Height = 118, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            VerticalContentAlignment = VerticalAlignment.Top, Padding = new Thickness(12, 10), Margin = new Thickness(0, 0, 8, 8),
            CornerRadius = new CornerRadius(12), Background = UrbeTheme.Brush(UrbeTheme.Surface2, .78), BorderBrush = UrbeTheme.Brush(UrbeTheme.Line2), BorderThickness = new Thickness(1)
        });
        return Openable(b, item);
    }

    /// <summary>A tap opens the item; a hold (touch) or a right click shows its information and actions.</summary>
    private Button Openable(Button b, WorkspaceItem item, bool treeSelection = false)
    {
        AutomationProperties.SetName(b, item.Title);
        ToolTip.SetTip(b, item.Path);
        // a hold (touch) or a right click shows the item's information and actions; the release after a hold opens nothing
        bool held = false;
        b.AddHandler(Avalonia.Input.InputElement.PointerPressedEvent, (_, _) => held = false, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        b.AddHandler(Avalonia.Input.InputElement.HoldingEvent, (object? _, Avalonia.Input.HoldingRoutedEventArgs e) =>
        {
            if (e.HoldingState != Avalonia.Input.HoldingState.Started || !TouchIntent.IsIntended(b)) return;
            held = true;
            e.Handled = true;
            Ui.PlatformHaptics.Hold();
            ItemHeld?.Invoke(item.Path);
        });
        b.ContextRequested += (_, e) =>
        {
            e.Handled = true;
            if (!held) ItemHeld?.Invoke(item.Path);
        };
        WireDrag(b, item.Title, IconOf(item.Kind), folder => { if (folder != item.Folder) ItemDropped?.Invoke(item.Path, folder); });
        b.Click += (_, _) =>
        {
            if (_dragged) { _dragged = false; return; }
            if (held) { held = false; return; }
            if (!TouchIntent.IsIntended(b)) return;
            if (treeSelection) SelectTreeItem(item.Path);
            if (item.IsNote) NoteRequested?.Invoke(item.Path); else FileRequested?.Invoke(item.Path);
        };
        return b;
    }

    // ------------------------------------------------------------------ dragging (UC-84 fatia 4)

    private const string DropClass = "ws-drop";
    private Button? _pressed;
    private Button? _dragging;
    private bool _dragged;
    private Point _dragFrom;
    private Control? _dropTarget;
    private Border? _ghost;

    /// <summary>A box (or a subfolder chip) that takes a dragged card: its folder.</summary>
    private static T DropOn<T>(T c, string folder) where T : Control
    {
        c.Classes.Add(DropClass);
        c.Tag = folder;
        return c;
    }

    /// <summary>With the mouse, a card (or a box's head) pressed and moved follows the pointer; released on a box, <paramref name="drop"/> gets its folder.</summary>
    private void WireDrag(Button b, string title, string icon, Action<string> drop)
    {
        b.AddHandler(Avalonia.Input.InputElement.PointerPressedEvent, (_, e) =>
        {
            if (e.Pointer.Type != Avalonia.Input.PointerType.Mouse || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
            _pressed = b;
            _dragged = false;   // a new press starts a new gesture: a drag that ended without a click is forgotten here
            _dragFrom = e.GetPosition(this);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        b.AddHandler(Avalonia.Input.InputElement.PointerMovedEvent, (_, e) =>
        {
            if (!ReferenceEquals(_pressed, b) || e.Pointer.Type != Avalonia.Input.PointerType.Mouse) return;
            var at = e.GetPosition(this);
            if (_dragging is null && Math.Abs(at.X - _dragFrom.X) + Math.Abs(at.Y - _dragFrom.Y) < 8) return;
            _dragging = b;
            MoveGhost(title, icon, at);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        b.AddHandler(Avalonia.Input.InputElement.PointerReleasedEvent, (_, e) =>
        {
            _pressed = null;
            if (!ReferenceEquals(_dragging, b)) return;
            var folder = DropTargetAt(e.GetPosition(this))?.Tag as string;
            EndDrag();
            // the click this release may raise is not an "open": it is consumed by the click handler, or forgotten at the
            // next press (never cleared by a timed post, which could run before the click under load)
            _dragged = true;
            if (folder is not null) drop(folder);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
    }

    private void MoveGhost(string title, string icon, Point at)
    {
        if (_ghost is null)
        {
            _ghost = new Border
            {
                IsHitTestVisible = false, ZIndex = 20, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Padding = new Thickness(10, 6), CornerRadius = new CornerRadius(10), Background = UrbeTheme.Brush(UrbeTheme.Surface2), Opacity = .92,
                BorderBrush = UrbeTheme.Brush(UrbeTheme.Accent, .6), BorderThickness = new Thickness(1),
                BoxShadow = new BoxShadows(new BoxShadow { OffsetY = 6, Blur = 18, Color = Color.FromArgb(90, 0, 0, 0) }),
                Child = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 6,
                    Children = { UrbeTheme.Icon(icon, 14, UrbeTheme.Text2, 1.8), new TextBlock { Text = title, FontSize = UrbeTokens.Type.Footnote.Size, Foreground = UrbeTheme.Brush(UrbeTheme.Text), MaxWidth = 220, TextTrimming = TextTrimming.CharacterEllipsis } }
                }
            };
            SetRowSpan(_ghost, 4);
            Children.Add(_ghost);
        }
        _ghost.Margin = new Thickness(at.X + 12, at.Y + 8, 0, 0);
        var target = DropTargetAt(at);
        if (ReferenceEquals(target, _dropTarget)) return;
        if (_dropTarget is not null) _dropTarget.Opacity = 1;
        _dropTarget = target;
        if (_dropTarget is not null) _dropTarget.Opacity = .7;
    }

    private Control? DropTargetAt(Point at) =>
        (Avalonia.Input.InputExtensions.InputHitTest(this, at) as Visual)?.GetSelfAndVisualAncestors().OfType<Control>().FirstOrDefault(c => c.Classes.Contains(DropClass));

    private void EndDrag()
    {
        _dragging = null;
        if (_dropTarget is not null) _dropTarget.Opacity = 1;
        _dropTarget = null;
        if (_ghost is not null) { Children.Remove(_ghost); _ghost = null; }
    }

    private static string IconOf(WorkspaceItemKind kind) => kind switch
    {
        WorkspaceItemKind.Note => UrbeTheme.Icons.File,
        WorkspaceItemKind.Page => UrbeTheme.Icons.Page,
        WorkspaceItemKind.Image => UrbeTheme.Icons.Image,
        WorkspaceItemKind.Pdf => UrbeTheme.Icons.Book,
        WorkspaceItemKind.Media => UrbeTheme.Icons.Mic,
        _ => UrbeTheme.Icons.FileOther
    };

    private static string KindName(WorkspaceItemKind kind) => kind switch
    {
        WorkspaceItemKind.Page => "Página",
        WorkspaceItemKind.Image => "Imagem",
        WorkspaceItemKind.Pdf => "PDF",
        WorkspaceItemKind.Media => "Áudio ou vídeo",
        _ => "Arquivo"
    };

    /// <summary>The colours of the projects (the same as Conexões).</summary>
    public static string PaletteHex(int color) => ConnectionsGraph.PaletteHex[Math.Clamp(color, 0, ConnectionsGraph.PaletteHex.Count - 1)];

    /// <summary>When an item changed, short: hoje, ontem, or the date.</summary>
    public static string? When(string modified, DateTime? now = null)
    {
        if (!DateTimeOffset.TryParse(modified, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var at)) return null;
        var day = at.ToLocalTime().Date;
        var today = (now ?? DateTime.Now).Date;
        if (day == today) return "hoje";
        if (day == today.AddDays(-1)) return "ontem";
        return day.Year == today.Year ? day.ToString("dd/MM", System.Globalization.CultureInfo.InvariantCulture) : day.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
    }

    private static Button Plain(Control content) => new()
    {
        Content = content, Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(0), CornerRadius = new CornerRadius(10)
    };

    private static Button HeaderButton(string icon, string tip)
    {
        var b = Ui.UrbeMotion.Pressable(new Button
        {
            Content = UrbeTheme.Icon(icon, 22, UrbeTheme.Text2, 1.8), Width = 44, Height = 44, Padding = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(22), VerticalAlignment = VerticalAlignment.Center
        });
        ToolTip.SetTip(b, tip);
        AutomationProperties.SetName(b, tip);
        return b;
    }
}
