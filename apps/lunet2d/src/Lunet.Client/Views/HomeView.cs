using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Media;
using Lunet.Client.Shell;
using Avalonia.Threading;
using Lunet.Client.Ui;
using Lunet.Core;
using Lunet.Git;

namespace Lunet.Client.Views;

/// <summary>
/// Level 1 of the shell: your games, and the action of making a new one. One place, no repeated destinations
/// (the old Home showed Projetos/Studios/Explorar/Aprender both as cards and in the bar).
/// </summary>
public sealed class HomeView : UserControl
{
    private readonly LunetShell _shell;
    private readonly WrapPanel _grid = new() { Orientation = Orientation.Horizontal };

    /// <summary>A phone: one game per row (list); wider, cards in a grid.</summary>
    private bool Compact => Bounds.Width is > 0 and < 600 || Bounds.Width <= 0;
    private readonly TextBlock _count = LunetUi.Secondary("");
    private readonly TextBox _search = new() { PlaceholderText = "Buscar jogo", Name = "HomeSearch", MinHeight = LunetTokens.MinTouch, Margin = new Thickness(0, LunetTokens.Space.S, 0, 0) };
    private readonly StackPanel _trashRow = new() { Margin = new Thickness(0, LunetTokens.Space.S, 0, 0) };
    // Sheets and the undo bar float over the Home; the Home stays in place under them (no navigation).
    private readonly Panel _overlay = new();
    private readonly Border _snackbar = new() { IsVisible = false };
    private readonly DispatcherTimer _snackbarTimer = new() { Interval = SnackbarDuration };

    /// <summary>How long "Desfazer" stays (Material: long enough to read and reach, 4–10 s).</summary>
    public static readonly TimeSpan SnackbarDuration = TimeSpan.FromSeconds(8);

    public HomeView(LunetShell shell)
    {
        _shell = shell;
        Background = LunetTokens.Brush(LunetTokens.Color.Background);
        Avalonia.Automation.AutomationProperties.SetName(_search, "Buscar jogo");
        _search.TextChanged += (_, _) => Refresh(); // the field is outside the list: typing never loses focus
        _snackbarTimer.Tick += (_, _) => HideSnackbar();
        Build();
    }

    /// <summary>The Home's destinations in the bottom navigation bar (Material 3: 3–5, in the thumb's reach).</summary>
    public enum Destination { Games, Learn, Play, Studios, More, Library, Settings }

    private readonly StackPanel _nav = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Grid _navGrid = new();
    private bool _rail;

    /// <summary>The destination selected in the bottom bar.</summary>
    public Destination Selected { get; private set; } = Destination.Games;

    /// <summary>Lays the Home out (again when the head sets <see cref="LunetShell.OpenRoute"/>).</summary>
    public void Build()
    {
        if (_grid.Parent is Panel old) old.Children.Remove(_grid);
        if (_count.Parent is Panel oldParent) oldParent.Children.Remove(_count);
        var titles = new StackPanel { Spacing = LunetTokens.Space.Xxs, Margin = new Thickness(0, LunetTokens.Space.S, 0, LunetTokens.Space.M) };
        titles.Children.Add(LunetUi.Headline("Área de trabalho")); // anexo A §4.1
        titles.Children.Add(_count);
        if (_search.Parent is Panel oldSearch) oldSearch.Children.Remove(_search);
        titles.Children.Add(_search);

        var content = new StackPanel { Margin = new Thickness(LunetTokens.Space.M, LunetTokens.Space.L, LunetTokens.Space.M, 96) };
        content.Children.Add(titles);
        content.Children.Add(_grid);
        if (_trashRow.Parent is Panel oldTrash) oldTrash.Children.Remove(_trashRow);
        content.Children.Add(_trashRow);
        if (_overlay.Parent is Panel oldOverlay) oldOverlay.Children.Remove(_overlay);
        if (_snackbar.Parent is Panel oldBar) oldBar.Children.Remove(_snackbar);
        _snackbar.VerticalAlignment = VerticalAlignment.Bottom;

        // "Novo jogo" floats bottom-right, where the thumb rests (Material extended FAB).
        // "Clonar do Git…" sits above it — same corner as Novo/Abrir on the previous Android list.
        var create = LunetUi.Button("Novo jogo", ButtonKind.Primary, LunetIcons.Plus, ShowCreate);
        create.Name = "NewProject";
        create.MinHeight = 56;
        create.CornerRadius = new CornerRadius(LunetTokens.Radius.L);
        var clone = LunetUi.Button("Clonar do Git…", ButtonKind.Secondary, LunetIcons.Download, ShowClone);
        clone.Name = "CloneFromGit";
        clone.MinHeight = LunetTokens.MinTouch;
        clone.CornerRadius = new CornerRadius(LunetTokens.Radius.L);
        var fabs = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Spacing = LunetTokens.Space.Xs,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(LunetTokens.Space.M),
            Children = { clone, create },
        };

        var page = new Grid { Children = { new ScrollViewer { Content = content }, fabs, _snackbar, _overlay } };
        BuildNav();
        if (_navGrid.Parent is Border oldNav) oldNav.Child = null;
        var nav = new Border
        {
            Child = _navGrid, Background = LunetTokens.Brush(LunetTokens.Color.Surface),
            BorderBrush = LunetTokens.Brush(LunetTokens.Color.Border), BorderThickness = new Thickness(0, 1, 0, 0),
        };
        var root = new DockPanel();
        // ≥ 840 dp: a rail on the left with the same five destinations (anexo A §4.1); below, the bottom bar.
        if (_rail)
        {
            nav.BorderThickness = new Thickness(0, 0, 1, 0);
            nav.Width = 88;
            DockPanel.SetDock(nav, Avalonia.Controls.Dock.Left);
        }
        else DockPanel.SetDock(nav, Avalonia.Controls.Dock.Bottom);
        root.Children.Add(nav);
        root.Children.Add(page);
        Content = root;
        Refresh();
    }

    /// <summary>
    /// The global bar (anexo A §4.1): Início (the work area), Jogar, Aprender, Studios and Mais — the same five on the
    /// phone and on wide screens. Mais holds Lunet IA, Documentação, Biblioteca, Explorar (where its screen exists) and
    /// Ajustes. "Área de trabalho" is shortened to "Início" so five labels fit at 320–412 dp.
    /// </summary>
    private void BuildNav()
    {
        var items = NavDestinations.Select(d => (Destination: d, NavItem(d).Label, NavItem(d).Icon)).ToList();
        _navGrid.Children.Clear();
        _navGrid.ColumnDefinitions = _rail ? new ColumnDefinitions("*") : new ColumnDefinitions(string.Join(",", items.Select(_ => "*")));
        _navGrid.RowDefinitions = _rail ? new RowDefinitions(string.Join(",", items.Select(_ => "Auto"))) : new RowDefinitions("*");
        _navGrid.Margin = _rail ? new Thickness(0, LunetTokens.Space.M, 0, 0) : new Thickness(0);
        for (var i = 0; i < items.Count; i++)
        {
            var (destination, label, icon) = items[i];
            var tab = LunetUi.Tab(icon, label, destination == Selected, () => Go(destination));
            tab.Name = "Nav-" + destination;
            if (_rail) { Grid.SetRow(tab, i); Grid.SetColumn(tab, 0); tab.Margin = new Thickness(0, 0, 0, LunetTokens.Space.S); }
            else { Grid.SetColumn(tab, i); Grid.SetRow(tab, 0); }
            _navGrid.Children.Add(tab);
        }
    }

    /// <summary>Goes to a destination of the bottom bar (the same path as a tap).</summary>
    public void Go(Destination destination)
    {
        switch (destination)
        {
            case Destination.Games: CloseOverlay(); break;
            case Destination.Learn: ShowLearn(); break;
            case Destination.Play: ShowPlay(); break;
            case Destination.Studios: ShowStudios(); break;
            case Destination.More: ShowMore(); break;
            case Destination.Library: ShowLibrary(); break;
            case Destination.Settings: ShowSettings(); break;
        }
    }

    private bool ReplaceNavTab(Destination destination)
    {
        var old = _navGrid.Children.OfType<Button>().FirstOrDefault(b => b.Name == "Nav-" + destination);
        if (old is null) return !NavDestinations.Contains(destination); // not on the bar: nothing to change
        var (label, icon) = NavItem(destination);
        var tab = LunetUi.Tab(icon, label, destination == Selected, () => Go(destination));
        tab.Name = old.Name;
        Grid.SetRow(tab, Grid.GetRow(old)); Grid.SetColumn(tab, Grid.GetColumn(old)); tab.Margin = old.Margin;
        _navGrid.Children[_navGrid.Children.IndexOf(old)] = tab;
        return true;
    }

    private static readonly Destination[] NavDestinations = [Destination.Games, Destination.Play, Destination.Learn, Destination.Studios, Destination.More];

    private static (string Label, string Icon) NavItem(Destination d) => d switch
    {
        Destination.Games => ("Início", LunetIcons.Game), Destination.Play => ("Jogar", LunetIcons.Play),
        Destination.Learn => ("Aprender", LunetIcons.Book), Destination.Studios => ("Studios", LunetIcons.Art),
        _ => ("Mais", LunetIcons.More),
    };

    private void Select(Destination destination)
    {
        if (Selected == destination) return;
        var previous = Selected;
        Selected = destination;
        // Latency (LUNET-549): only the two tabs whose state changed are replaced, not the whole bar.
        if (!ReplaceNavTab(previous) || !ReplaceNavTab(destination)) BuildNav();
    }

    /// <summary>Mais: the destinations that still live in the previous screens.</summary>
    private void ShowMore()
    {
        var list = new StackPanel { Spacing = LunetTokens.Space.Xxs };
        foreach (var (route, label, icon, detail) in new[]
        {
            ("ai", "Lunet IA", LunetIcons.Code, "Conversa sem jogo aberto: dúvidas de C# e ideias"),
            ("docs", "Documentação", LunetIcons.Book, "Manual e referência da API, offline"),
            ("library", "Biblioteca", LunetIcons.Folder, "Recursos seus para usar em qualquer jogo"),
            ("explore", "Explorar", LunetIcons.Map, "Referências e inspiração"),
            ("settings", "Ajustes", LunetIcons.Speed, "Aparência, pasta de projetos, IA"),
        }.Where(d => (d.Item1 != "ai" || _shell.AiHost is not null) && (d.Item1 != "explore" || _shell.OpenRoute is not null)))
        {
            var stack = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
            stack.Children.Add(LunetUi.Text(label, LunetTokens.Type.Callout, weight: FontWeight.SemiBold));
            stack.Children.Add(LunetUi.Text(detail, LunetTokens.Type.Caption, LunetTokens.Color.TextSecondary));
            var row = new DockPanel();
            var ic = LunetIcons.Create(icon, LunetTokens.Color.Primary, 22);
            ic.Margin = new Thickness(0, 0, LunetTokens.Space.M, 0);
            DockPanel.SetDock(ic, Avalonia.Controls.Dock.Left);
            row.Children.Add(ic);
            row.Children.Add(stack);
            var b = new Button
            {
                Content = row, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
                MinHeight = 56, Padding = new Thickness(LunetTokens.Space.S), Background = LunetTokens.Brush("#00000000"), BorderThickness = new Thickness(0),
                CornerRadius = new CornerRadius(LunetTokens.Radius.M), Name = "Route-" + route,
            };
            AutomationProperties.SetName(b, label);
            var r = route;
            // Biblioteca (A6) and Ajustes (P7) live in the shell now; Explorar still opens the previous screen.
            b.Click += (_, _) =>
            {
                CloseOverlay();
                if (r == "ai") ShowGlobalAi();
                else if (r == "docs") ShowDocs();
                else if (r == "library") ShowLibrary();
                else if (r == "settings") ShowSettings();
                else _shell.OpenRoute?.Invoke(r, null);
            };
            list.Children.Add(b);
        }
        Open("Mais", list);
    }

    /// <summary>The project names currently shown, in order (for tests and screen readers).</summary>
    public IReadOnlyList<string> Shown { get; private set; } = [];

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        var rail = e.NewSize.Width >= Lunet.Client.Shell.ShellState.ExpandedMinWidth;
        if (rail != _rail) { _rail = rail; Build(); return; } // bottom bar ↔ rail
        if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 1) Refresh(); // card columns follow the width
    }

    /// <summary>The Home's arrangement now (Continuar, Fixados, the rest by last edit) — tests and screen readers.</summary>
    public HomeOrder.Arrangement Arranged { get; private set; } = new(null, [], []);

    /// <summary>The search typed above the games (accents and case ignored).</summary>
    public string Query { get => _search.Text ?? ""; set { _search.Text = value; Refresh(); } }

    public void Refresh()
    {
        _grid.Children.Clear();
        IReadOnlyList<string> names;
        IReadOnlyList<Lunet.Core.TrashedProject> trash;
        _trashRow.Children.Clear();
        try
        {
            names = _shell.Workspace.Projects();
            trash = _shell.Workspace.Store.Trash();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Shown = [];
            Arranged = new(null, [], []);
            _search.IsVisible = false;
            _count.Text = "";
            _grid.Children.Add(Full(LunetUi.Notice("Pasta de projetos indisponível. Reconecte em Ajustes. " + ex.Message, LunetTokens.Color.Danger)));
            return;
        }
        _count.Text = names.Count switch { 0 => "Comece criando um jogo", 1 => "1 jogo", _ => $"{names.Count} jogos" };
        _search.IsVisible = names.Count > 1;
        var games = names.Select(n => new HomeGame(n, GameIdOf(n), LastEdited(n))).ToList();
        var prefs = _shell.LauncherPreferences();
        var pins = prefs?.PinnedProjectIds.ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        Arranged = HomeOrder.Arrange(games, pins, _search.IsVisible ? _search.Text : null, prefs?.LastProjectId);
        Shown = [.. Arranged.Pinned.Concat(Arranged.Others).Select(g => g.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)];
        if (names.Count == 0)
        {
            var first = LunetUi.Button("Criar o primeiro jogo", ButtonKind.Primary, LunetIcons.Plus, ShowCreate);
            var firstClone = LunetUi.Button("Clonar do Git…", ButtonKind.Secondary, LunetIcons.Download, ShowClone);
            firstClone.Name = "CloneFromGitEmpty";
            var emptyActions = new StackPanel { Spacing = LunetTokens.Space.Xs, Children = { first, firstClone } };
            _grid.Children.Add(LunetUi.EmptyState(LunetIcons.Game, "Nenhum jogo ainda",
                "Crie um jogo: o código, a arte, o som e o jogo rodando ficam juntos, a um toque de distância.",
                emptyActions));
        }
        else
        {
            if (Arranged.Continue is { } resume)
            {
                // Tonal, not violet: "Novo jogo" is the screen's one primary action (linguagem visual, uma ação principal).
                var go = LunetUi.Button("Continuar " + resume.Name, ButtonKind.Secondary, LunetIcons.Play, () => _shell.OpenProject(resume.Name));
                go.Name = "Continue";
                go.HorizontalContentAlignment = HorizontalAlignment.Left;
                go.Margin = new Thickness(0, 0, 0, LunetTokens.Space.S);
                var row = Full(new Border { Child = go });
                go.HorizontalAlignment = HorizontalAlignment.Left;
                go.Width = Math.Min(480, row.Width); // a full row on the phone, not a bar across a wide screen
                _grid.Children.Add(row);
            }
            if (Arranged.Pinned.Count > 0)
            {
                _grid.Children.Add(Full(SectionLabel("Fixados")));
                foreach (var g in Arranged.Pinned) _grid.Children.Add(Compact ? ProjectRow(g.Name) : ProjectCard(g.Name));
                if (Arranged.Others.Count > 0) _grid.Children.Add(Full(SectionLabel("Recentes")));
            }
            foreach (var g in Arranged.Others) _grid.Children.Add(Compact ? ProjectRow(g.Name) : ProjectCard(g.Name));
            if (Arranged.Pinned.Count + Arranged.Others.Count == 0)
                _grid.Children.Add(Full(LunetUi.Secondary("Nenhum jogo com esse nome.")));
        }
        if (trash.Count > 0)
        {
            var b = LunetUi.Button($"Lixeira ({trash.Count})", ButtonKind.Ghost, LunetIcons.Trash, ShowTrash);
            b.Name = "Trash";
            b.HorizontalAlignment = HorizontalAlignment.Left;
            _trashRow.Children.Add(b);
        }
    }

    private Control Full(Control c)
    {
        // A whole row of the wrap panel (cards are laid side by side on wide screens).
        c.Width = Math.Max(0, (Bounds.Width > 0 ? Bounds.Width : 412) - (_rail ? 88 : 0) - 2 * LunetTokens.Space.M); // minus the rail
        return c;
    }

    private static TextBlock SectionLabel(string text)
    {
        var t = LunetUi.Text(text, LunetTokens.Type.Label, LunetTokens.Color.Info, FontWeight.SemiBold);
        t.Margin = new Thickness(0, LunetTokens.Space.S, 0, LunetTokens.Space.Xxs);
        return t;
    }

    private string? GameIdOf(string name)
    {
        try { return _shell.Workspace.Store.Open(name).Manifest.GameId; }
        // A damaged lunet.json must not take the Home down: the game is listed, just not pinnable (E-04).
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidDataException or ArgumentException or Lunet.Core.ProjectException) { return null; }
    }

    /// <summary>Pins (or unpins) a game at the top of the Home, saved by GameId in the settings.</summary>
    public void TogglePin(string name)
    {
        if (GameIdOf(name) is not { } id) return;
        if (_shell.LauncherPreferences() is not { } prefs) { _shell.Report("As preferências de início estão danificadas; o arquivo foi preservado e nada foi alterado."); return; }
        try { prefs.SetPinnedProject(name, id, !prefs.IsPinnedProject(id)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { _shell.Report("Não foi possível salvar: " + e.Message); return; }
        Refresh();
    }

    public bool IsPinned(string name) => GameIdOf(name) is { } id && _shell.LauncherPreferences()?.IsPinnedProject(id) == true;

    /// <summary>A stable colour per game (its name hashed onto the accent family), so cards are told apart at a glance.</summary>
    public static string CardColor(string name)
    {
        string[] palette = ["#3A2F7A", "#1E3F78", "#2E3A8C", "#4A2F78", "#213F66", "#3B2A66"];
        uint h = 2166136261;
        foreach (var c in name) h = (h ^ c) * 16777619;
        return palette[h % (uint)palette.Length];
    }

    /// <summary>"editado agora", "há 5 min", "há 3 h", "ontem", "há 4 dias" or the date (D5).</summary>
    public static string Edited(DateTime utc, DateTime nowUtc)
    {
        // ZIP imports and shared-folder copies stamp files with a fixed old date: say nothing rather than a false date.
        if (utc.Year < 2010 || utc > nowUtc.AddDays(1)) return "";
        var d = nowUtc - utc;
        if (d < TimeSpan.FromMinutes(1)) return "editado agora";
        if (d < TimeSpan.FromHours(1)) return $"editado há {(int)d.TotalMinutes} min";
        if (d < TimeSpan.FromDays(1)) return $"editado há {(int)d.TotalHours} h";
        if (d < TimeSpan.FromDays(2)) return "editado ontem";
        if (d < TimeSpan.FromDays(30)) return $"editado há {(int)d.TotalDays} dias";
        return "editado em " + utc.ToLocalTime().ToString("dd/MM/yyyy");
    }

    // Latency (LUNET-549): "editado há…" walked every file of every game on each return to the Home. Games change
    // through the Lunet, so a game's time is kept until it is opened again (Forget) or the app restarts.
    private readonly Dictionary<string, DateTime> _edited = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Drops the remembered edit time of a game (the shell calls it for the game being left).</summary>
    public void Forget(string? name) { if (name is not null) _edited.Remove(name); }

    private DateTime LastEdited(string name)
    {
        if (_edited.TryGetValue(name, out var known)) return known;
        var time = ScanLastEdited(name);
        _edited[name] = time;
        return time;
    }

    private DateTime ScanLastEdited(string name)
    {
        if (_shell.Workspace.Store.Root.LocalDirectory is not { } root) return DateTime.MinValue;
        var folder = Path.Combine(root, name);
        if (!Directory.Exists(folder)) return DateTime.MinValue;
        try
        {
            var latest = DateTime.MinValue;
            bool any = false;
            var pending = new Stack<DirectoryInfo>([new DirectoryInfo(folder)]);
            while (pending.TryPop(out var dir))
            {
                foreach (var entry in dir.EnumerateFileSystemInfos())
                {
                    if (entry is DirectoryInfo sub) { if (sub.Name != ".lunet") pending.Push(sub); continue; }
                    any = true;
                    if (entry.LastWriteTimeUtc > latest) latest = entry.LastWriteTimeUtc;
                }
            }
            return any ? latest : Directory.GetLastWriteTimeUtc(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return DateTime.MinValue; }
    }

    private static Control Cover(string name, double size, double radius) => new Border
    {
        Width = size, Height = size, CornerRadius = new CornerRadius(radius), Background = LunetTokens.Brush(CardColor(name)),
        Child = new TextBlock
        {
            Text = name.Length > 0 ? char.ToUpperInvariant(name[0]).ToString() : "?", FontFamily = LunetTokens.UiFont,
            FontSize = size * 0.42, FontWeight = FontWeight.Bold, Foreground = LunetTokens.Brush(LunetTokens.Color.TextPrimary),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
        },
    };

    private Button MoreButton(string name)
    {
        var more = LunetUi.IconButton(LunetIcons.More, "Ações de " + name, () => ShowActions(name), LunetTokens.Color.TextSecondary);
        more.Name = "Actions-" + name;
        return more;
    }

    /// <summary>A phone row (72 dp): cover, name, last edit, and ⋮ in the thumb's reach on the right.</summary>
    private Control ProjectRow(string name)
    {
        var text = new StackPanel { Spacing = 2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(LunetTokens.Space.M, 0, 0, 0) };
        var title = LunetUi.Text(name, LunetTokens.Type.Body, weight: FontWeight.SemiBold);
        title.TextWrapping = TextWrapping.NoWrap; title.TextTrimming = TextTrimming.CharacterEllipsis;
        text.Children.Add(title);
        var edited = Edited(LastEdited(name), DateTime.UtcNow);
        if (edited.Length > 0) text.Children.Add(LunetUi.Text(edited, LunetTokens.Type.Caption, LunetTokens.Color.TextSecondary));
        var body = new DockPanel();
        var cover = Cover(name, 48, LunetTokens.Radius.M);
        DockPanel.SetDock(cover, Avalonia.Controls.Dock.Left);
        body.Children.Add(cover);
        body.Children.Add(text);
        var open = new Button
        {
            Content = body, MinHeight = 72, Padding = new Thickness(LunetTokens.Space.S, LunetTokens.Space.Xs, 56, LunetTokens.Space.Xs),
            HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Background = LunetTokens.Brush("#00000000"), BorderThickness = new Thickness(0), CornerRadius = new CornerRadius(LunetTokens.Radius.L),
        };
        AutomationProperties.SetName(open, "Abrir " + name);
        open.Click += (_, _) => _shell.OpenProject(name);
        open.ContextRequested += (_, e) => { ShowActions(name); e.Handled = true; };
        var more = MoreButton(name);
        more.HorizontalAlignment = HorizontalAlignment.Right;
        more.VerticalAlignment = VerticalAlignment.Center;
        more.Margin = new Thickness(0, 0, LunetTokens.Space.Xxs, 0);
        // The row fills the width (WrapPanel would size it to its content).
        var width = Bounds.Width > 0 ? Bounds.Width - 2 * LunetTokens.Space.M : double.NaN;
        return new Panel { Width = width, Children = { open, more } };
    }

    /// <summary>A card of the grid on wide screens.</summary>
    private Control ProjectCard(string name)
    {
        var stack = new StackPanel { Spacing = 2 };
        var cover = Cover(name, 96, LunetTokens.Radius.M);
        ((Border)cover).Width = double.NaN; ((Border)cover).Height = 112;
        ((TextBlock)((Border)cover).Child!).FontSize = 40;
        cover.Margin = new Thickness(0, 0, 0, LunetTokens.Space.S);
        stack.Children.Add(cover);
        var title = LunetUi.Text(name, LunetTokens.Type.Body, weight: FontWeight.SemiBold);
        title.TextWrapping = TextWrapping.NoWrap; title.TextTrimming = TextTrimming.CharacterEllipsis;
        stack.Children.Add(title);
        var edited = Edited(LastEdited(name), DateTime.UtcNow);
        stack.Children.Add(LunetUi.Text(edited.Length > 0 ? edited : " ", LunetTokens.Type.Caption, LunetTokens.Color.TextSecondary));
        var open = new Button
        {
            Content = LunetUi.Card(stack, LunetTokens.Space.S), Width = 220,
            Padding = new Thickness(0), Background = LunetTokens.Brush("#00000000"), BorderThickness = new Thickness(0),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        open.Classes.Add("lunet-card");
        AutomationProperties.SetName(open, "Abrir " + name);
        open.Click += (_, _) => _shell.OpenProject(name);
        open.ContextRequested += (_, e) => { ShowActions(name); e.Handled = true; };
        var more = MoreButton(name);
        more.HorizontalAlignment = HorizontalAlignment.Right;
        more.VerticalAlignment = VerticalAlignment.Bottom;
        more.Margin = new Thickness(0, 0, LunetTokens.Space.Xxs, LunetTokens.Space.Xxs);
        return new Panel { Margin = new Thickness(0, 0, LunetTokens.Space.S, LunetTokens.Space.S), Children = { open, more } };
    }

    // ---- Sheets: creating, renaming, the actions of a game and the trash ----

    /// <summary>The sheet open over the Home, or null.</summary>
    public Control? Sheet { get; private set; }

    /// <summary>The last message of the undo bar (tests and screen readers).</summary>
    public string? SnackbarText { get; private set; }

    /// <summary>Closes the open sheet; false when none was open (Back then leaves the Home as before).</summary>
    public bool CloseSheet()
    {
        if (Sheet is null) return false;
        if (Sheet is LearnView learn) return learn.Back(); // its pages first; at the catalog it calls CloseOverlay
        if (Sheet is LibraryView library) return library.Back();
        if (Sheet is StudiosView studios) return studios.Back();
        if (Sheet is GlobalAiView ai) return ai.Back();
        if (Sheet is SettingsView settings && settings.Back()) return true;
        if (Sheet is PlayView or SettingsView) return CloseOverlay();
        return CloseOverlay();
    }

    private bool CloseOverlay()
    {
        if (Sheet is null) return false;
        LeaveSheet();
        Sheet = null;
        Select(Destination.Games);
        return true;
    }

    /// <summary>
    /// Another destination takes the screen: a Studio open on the Studios page closes the way Back closes it, which
    /// saves (a new drawing or song exists only in memory until then), and the sheet is replaced.
    /// </summary>
    private void LeaveSheet()
    {
        if (Sheet is StudiosView { Studio: not null } studios) studios.Back();
        _overlay.Children.Clear();
    }

    private void Open(string title, Control body)
    {
        LeaveSheet();
        var compact = Bounds.Width is > 0 and < 600;
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, LunetTokens.Space.S) };
        var close = LunetUi.IconButton(LunetIcons.Close, "Fechar", () => CloseSheet());
        DockPanel.SetDock(close, Avalonia.Controls.Dock.Right);
        header.Children.Add(close);
        var t = LunetUi.Title(title); t.VerticalAlignment = VerticalAlignment.Center;
        header.Children.Add(t);
        var card = new Border
        {
            // §6.5: a sheet is ink 5 with the floating shadow; a hairline on top catches the light.
            Background = LunetTokens.Brush(LunetTokens.Color.SurfaceOverlay),
            BorderBrush = LunetTokens.Brush(LunetTokens.Color.Hairline), BorderThickness = new Thickness(compact ? 0 : 1, 1, compact ? 0 : 1, compact ? 0 : 1),
            CornerRadius = compact ? new CornerRadius(LunetTokens.Radius.Xl, LunetTokens.Radius.Xl, 0, 0) : new CornerRadius(LunetTokens.Radius.Xl),
            Padding = new Thickness(LunetTokens.Space.L, LunetTokens.Space.M, LunetTokens.Space.M, LunetTokens.Space.L),
            Width = compact ? double.NaN : 440, MaxWidth = 520, MaxHeight = Bounds.Height > 0 ? Bounds.Height * 0.85 : double.PositiveInfinity,
            HorizontalAlignment = compact ? HorizontalAlignment.Stretch : HorizontalAlignment.Center,
            VerticalAlignment = compact ? VerticalAlignment.Bottom : VerticalAlignment.Center,
            BoxShadow = LunetTokens.Low,
            Child = new DockPanel { Children = { DockTop(header), new ScrollViewer { Content = body } } },
        };
        // A scrim that closes on tap: the sheet is light, nothing is lost by dismissing it.
        var scrim = new Border { Background = LunetTokens.Brush(LunetTokens.Color.Scrim) };
        scrim.PointerPressed += (_, _) => CloseSheet();
        _overlay.Children.Add(LunetUi.Enter(scrim, 0, LunetTokens.Motion.Fast));
        _overlay.Children.Add(LunetUi.Enter(card, 24, LunetTokens.Motion.Slow));
        Sheet = card;
    }

    private static Control DockTop(Control c) { DockPanel.SetDock(c, Avalonia.Controls.Dock.Top); return c; }

    /// <summary>Aprender, full screen over the Home (Back walks its pages, then closes it).</summary>
    public LearnView ShowLearn()
    {
        LeaveSheet();
        var learn = new LearnView(_shell, () => CloseOverlay());
        _overlay.Children.Add(LunetUi.Enter(learn));
        Sheet = learn;
        Select(Destination.Learn);
        return learn;
    }

    /// <summary>The AI without a game (LUNET-521), full screen over the Home; null when the head has no key vault.</summary>
    public GlobalAiView? ShowGlobalAi(bool settings = false)
    {
        if (_shell.AiHost is not { } host) return null;
        LeaveSheet();
        var ai = new GlobalAiView(_shell, host, () => CloseOverlay());
        if (settings) ai.OpenSettings();
        _overlay.Children.Add(LunetUi.Enter(ai));
        Sheet = ai;
        Select(Destination.More);
        return ai;
    }

    /// <summary>Documentação, full screen over the Home: the same offline reader as inside a game (anexo A §6.7).</summary>
    public DocsView ShowDocs()
    {
        LeaveSheet();
        var docs = new DocsView();
        var back = LunetUi.IconButton(LunetIcons.Back, "Voltar", () => CloseSheet());
        var title = LunetUi.Title("Documentação");
        title.VerticalAlignment = VerticalAlignment.Center;
        var bar = new DockPanel { Height = 56, Margin = new Thickness(LunetTokens.Space.Xxs, 0, LunetTokens.Space.M, 0) };
        DockPanel.SetDock(back, Avalonia.Controls.Dock.Left);
        bar.Children.Add(back);
        bar.Children.Add(title);
        var page = new DockPanel { Background = LunetTokens.Brush(LunetTokens.Color.Background) };
        DockPanel.SetDock(bar, Avalonia.Controls.Dock.Top);
        page.Children.Add(bar);
        page.Children.Add(docs);
        _overlay.Children.Add(LunetUi.Enter(page));
        Sheet = docs;
        Select(Destination.More);
        return docs;
    }

    /// <summary>Ajustes, full screen over the Home (P7).</summary>
    public SettingsView ShowSettings()
    {
        LeaveSheet();
        var settings = new SettingsView(_shell);
        _overlay.Children.Add(LunetUi.Enter(settings));
        Sheet = settings;
        Select(Destination.More);
        return settings;
    }

    /// <summary>Jogar, full screen over the Home (P4).</summary>
    public PlayView ShowPlay()
    {
        LeaveSheet();
        var play = new PlayView(_shell, () => CloseOverlay());
        _overlay.Children.Add(LunetUi.Enter(play));
        Sheet = play;
        Select(Destination.Play);
        return play;
    }

    /// <summary>Studios without a game, full screen over the Home (Back closes the open Studio, then the page).</summary>
    public StudiosView ShowStudios()
    {
        LeaveSheet();
        var studios = new StudiosView(_shell, () => CloseOverlay(), (root, path) => ShowLibrary().ShowPublishStudio(root, path));
        _overlay.Children.Add(LunetUi.Enter(studios));
        Sheet = studios;
        Select(Destination.Studios);
        return studios;
    }

    /// <summary>The Biblioteca, full screen over the Home (Back walks its pages, then closes it).</summary>
    public LibraryView ShowLibrary()
    {
        LeaveSheet();
        var library = new LibraryView(_shell, () => CloseOverlay());
        _overlay.Children.Add(LunetUi.Enter(library));
        Sheet = library;
        Select(Destination.More);
        return library;
    }

    /// <summary>A game's actions: Abrir, Renomear, Duplicar, Apagar.</summary>
    public void ShowActions(string name)
    {
        var list = new StackPanel { Spacing = LunetTokens.Space.Xxs };
        void Item(string label, string icon, Action action, string color = LunetTokens.Color.TextPrimary)
        {
            var b = LunetUi.Button(label, ButtonKind.Ghost, icon, action);
            b.HorizontalAlignment = HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment = HorizontalAlignment.Left;
            if (color != LunetTokens.Color.TextPrimary) foreach (var tb in b.GetLogicalDescendants().OfType<TextBlock>()) tb.Foreground = LunetTokens.Brush(color);
            b.Name = "Action-" + label;
            list.Children.Add(b);
        }
        Item("Editar", LunetIcons.Code, () => { CloseSheet(); _shell.OpenProject(name); });
        Item("Jogar", LunetIcons.Play, () => { CloseSheet(); _shell.Play(name); }); // same path as the Jogar grid
        Item(IsPinned(name) ? "Desafixar" : "Fixar no início", LunetIcons.Star, () => { CloseSheet(); TogglePin(name); });
        Item("Renomear", LunetIcons.Edit, () => ShowRename(name));
        Item("Duplicar", LunetIcons.Copy, () => Run(() =>
        {
            var copy = _shell.DuplicateProject(name);
            CloseSheet();
            ShowSnackbar($"Cópia criada: {copy}", null);
        }));
        Item("Exportar ZIP", LunetIcons.Share, () => { CloseSheet(); _ = ExportZip(name); });
        Item("Apagar", LunetIcons.Trash, () => Delete(name), LunetTokens.Color.Danger);
        Open(name, list);
    }

    /// <summary>Moves a game to the trash at once, with "Desfazer" (reversible, so no confirmation).</summary>
    public void Delete(string name) => Run(() =>
    {
        var trashed = _shell.DeleteProject(name);
        CloseSheet();
        ShowSnackbar($"\"{name}\" foi para a lixeira", () => Run(() => _shell.RestoreProject(trashed.Id)));
    });

    public void ShowRename(string name)
    {
        var box = NameBox(name);
        var error = LunetUi.Text("", LunetTokens.Type.Caption, LunetTokens.Color.Danger);
        error.IsVisible = false;
        void Save()
        {
            try
            {
                _shell.RenameProject(name, box.Text ?? "");
                CloseSheet();
            }
            catch (Exception ex) when (ex is ProjectException or IOException or UnauthorizedAccessException)
            {
                error.Text = ex.Message; error.IsVisible = true;
            }
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Save(); e.Handled = true; } };
        var body = new StackPanel { Spacing = LunetTokens.Space.S };
        body.Children.Add(box);
        body.Children.Add(error);
        body.Children.Add(LunetUi.Text("O jogo instalado a partir dele continua atualizando: a identidade do APK não muda.", LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary));
        body.Children.Add(Actions(LunetUi.Button("Salvar", ButtonKind.Primary, null, Save)));
        Open("Renomear", body);
        box.AttachedToVisualTree += (_, _) => { box.Focus(); box.SelectAll(); };
    }

    /// <summary>The starting points a new game can have (the templates of the core).</summary>
    public static readonly IReadOnlyList<(ProjectTemplate Template, string Title, string Body)> Templates =
    [
        (ProjectTemplate.Blank, "Vazio", "Só o esqueleto do jogo: Update, Draw e um SpriteBatch."),
        (ProjectTemplate.CoinCatcher, "Pegar moedas", "Um jogo pequeno e completo para mexer e aprender."),
        (ProjectTemplate.Animation, "Animação", "Sprites animados e tween ao tocar."),
        (ProjectTemplate.Particles, "Partículas", "Explosões e fluxo contínuo de partículas."),
        (ProjectTemplate.Lab, "Laboratório", "Toque, sensores, som e vibração do aparelho, para testar."),
    ];

    /// <summary>"Novo jogo": a name (already filled), where to start and the orientation. One tap on Criar.</summary>
    public void ShowCreate()
    {
        var box = NameBox(_shell.NextProjectName());
        var template = ProjectTemplate.Blank;
        var orientation = "landscape";
        var error = LunetUi.Text("", LunetTokens.Type.Caption, LunetTokens.Color.Danger);
        error.IsVisible = false;

        var templates = new StackPanel { Spacing = LunetTokens.Space.Xs };
        void DrawTemplates()
        {
            templates.Children.Clear();
            foreach (var (t, title, text) in Templates)
            {
                var selected = t == template;
                var stack = new StackPanel { Spacing = 2 };
                stack.Children.Add(LunetUi.Text(title, LunetTokens.Type.Callout, selected ? LunetTokens.Color.Primary : LunetTokens.Color.TextPrimary, FontWeight.SemiBold));
                stack.Children.Add(LunetUi.Text(text, LunetTokens.Type.Caption, LunetTokens.Color.TextSecondary));
                var b = new Button
                {
                    Content = stack, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
                    Padding = new Thickness(LunetTokens.Space.S), MinHeight = LunetTokens.MinTouch,
                    // §6.4/§6.6: selection by tone (violet soft, violet title), never a border.
                    Background = LunetTokens.Brush(selected ? LunetTokens.Color.PrimarySoft : LunetTokens.Color.Surface), BorderThickness = new Thickness(0),
                    CornerRadius = new CornerRadius(LunetTokens.Radius.M), Name = "Template-" + t,
                };
                AutomationProperties.SetName(b, title + (selected ? ", escolhido" : ""));
                var chosen = t;
                b.Click += (_, _) => { template = chosen; DrawTemplates(); };
                templates.Children.Add(b);
            }
        }
        DrawTemplates();

        var orientations = new StackPanel { Orientation = Orientation.Horizontal, Spacing = LunetTokens.Space.Xs };
        void DrawOrientations()
        {
            orientations.Children.Clear();
            foreach (var (value, label) in new[] { ("landscape", "Paisagem"), ("portrait", "Retrato") })
            {
                var b = LunetUi.Button(label, value == orientation ? ButtonKind.Selected : ButtonKind.Secondary, null, () => { orientation = value; DrawOrientations(); });
                b.Name = "Orientation-" + value;
                orientations.Children.Add(b);
            }
        }
        DrawOrientations();

        void Create()
        {
            try
            {
                _shell.CreateProject(box.Text ?? "", template, orientation);
                CloseSheet();
            }
            catch (Exception ex) when (ex is ProjectException or IOException or UnauthorizedAccessException)
            {
                error.Text = ex.Message; error.IsVisible = true;
            }
        }
        box.KeyDown += (_, e) => { if (e.Key == Key.Enter) { Create(); e.Handled = true; } };

        var body = new StackPanel { Spacing = LunetTokens.Space.S };
        body.Children.Add(Label("Nome"));
        body.Children.Add(box);
        body.Children.Add(error);
        body.Children.Add(Label("Começar com"));
        body.Children.Add(templates);
        body.Children.Add(Label("Tela"));
        body.Children.Add(orientations);
        var create = LunetUi.Button("Criar", ButtonKind.Primary, LunetIcons.Plus, Create);
        create.Name = "CreateGame";
        var import = LunetUi.Button("Importar ZIP", ButtonKind.Ghost, LunetIcons.Download, () => { CloseSheet(); _ = ImportZip(); });
        import.Name = "ImportZip";
        var clone = LunetUi.Button("Clonar do Git…", ButtonKind.Ghost, LunetIcons.Download, () => { CloseSheet(); ShowClone(); });
        clone.Name = "CloneFromGitSheet";
        var row = new DockPanel { Margin = new Thickness(0, LunetTokens.Space.Xs, 0, 0) };
        DockPanel.SetDock(create, Avalonia.Controls.Dock.Right);
        row.Children.Add(create);
        var secondary = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = LunetTokens.Space.Xs,
            HorizontalAlignment = HorizontalAlignment.Left,
            Children = { import, clone },
        };
        row.Children.Add(secondary);
        body.Children.Add(row);
        Open("Novo jogo", body);
    }

    /// <summary>
    /// Clonar do Git…: URL, pasta de destino (padrão: pasta de projetos) e conta Git opcional.
    /// Progresso visível, cancelável; ao terminar abre o jogo clonado. Offline: mensagem, sem travar.
    /// </summary>
    public void ShowClone()
    {
        var urlBox = new TextBox
        {
            PlaceholderText = "https://github.com/usuario/projeto.git",
            MinHeight = LunetTokens.MinTouch,
            FontFamily = LunetTokens.UiFont,
            FontSize = LunetTokens.Type.Body,
            VerticalContentAlignment = VerticalAlignment.Center,
            Name = "CloneUrl",
        };
        Avalonia.Input.TextInput.TextInputOptions.SetContentType(urlBox, Avalonia.Input.TextInput.TextInputContentType.Url);
        AutomationProperties.SetName(urlBox, "Endereço do repositório");

        var folderBox = new TextBox
        {
            PlaceholderText = "Nome da pasta (opcional)",
            MinHeight = LunetTokens.MinTouch,
            FontFamily = LunetTokens.UiFont,
            FontSize = LunetTokens.Type.Body,
            VerticalContentAlignment = VerticalAlignment.Center,
            Name = "CloneFolder",
        };
        AutomationProperties.SetName(folderBox, "Pasta de destino");

        var account = new GitAccountStore(_shell.GitAccountPath).Load();
        var userBox = new TextBox
        {
            Text = account.Username,
            PlaceholderText = "Usuário (opcional)",
            MinHeight = LunetTokens.MinTouch,
            FontFamily = LunetTokens.UiFont,
            FontSize = LunetTokens.Type.Body,
            VerticalContentAlignment = VerticalAlignment.Center,
            Name = "CloneUser",
        };
        var tokenBox = new TextBox
        {
            Text = account.Token,
            PlaceholderText = "Token (opcional, repositórios privados)",
            MinHeight = LunetTokens.MinTouch,
            FontFamily = LunetTokens.UiFont,
            FontSize = LunetTokens.Type.Body,
            VerticalContentAlignment = VerticalAlignment.Center,
            PasswordChar = '•',
            Name = "CloneToken",
        };
        AutomationProperties.SetName(userBox, "Usuário do servidor");
        AutomationProperties.SetName(tokenBox, "Token de acesso");

        var saf = ProjectCloneService.IsSafStore(_shell.Workspace.Store.Root);
        var projectsRoot = _shell.Workspace.Store.RootDirectory;
        var rootHint = LunetUi.Text(
            saf
                ? "Pasta escolhida (sem caminho de disco): o clone usa uma pasta interna temporária e copia o jogo para cá."
                : "Destino padrão: " + (string.IsNullOrEmpty(projectsRoot) ? "pasta de projetos do app" : projectsRoot),
            LunetTokens.Type.Caption,
            saf ? LunetTokens.Color.Info : LunetTokens.Color.TextTertiary);
        rootHint.Name = "CloneDestinationHint";
        var accountHint = LunetUi.Text(
            account.Token.Length > 0
                ? "Conta salva com token — usada neste clone (não altera o armazenamento de segredos)."
                : "Sem token salvo: só repositórios públicos. Preencha abaixo só para este clone.",
            LunetTokens.Type.Caption,
            LunetTokens.Color.TextSecondary);

        var error = LunetUi.Text("", LunetTokens.Type.Caption, LunetTokens.Color.Danger);
        error.IsVisible = false;
        error.Name = "CloneError";
        var progress = LunetUi.Text("", LunetTokens.Type.Caption, LunetTokens.Color.Info);
        progress.IsVisible = false;
        progress.Name = "CloneProgress";

        CancellationTokenSource? cts = null;
        var busy = false;

        void ShowCloneFailure(Exception ex)
        {
            var detail = ProjectCloneService.DescribeError(ex);
            error.Text = detail;
            error.IsVisible = true;
            progress.IsVisible = false;
            // Banner: CloneProjectAsync already publishes; validation-only paths need it here.
            if (_shell.Notifications.Current?.Kind != ShellNotifications.KindClone)
            {
                _shell.ReportError(
                    ShellNotifications.KindClone,
                    "Não foi possível clonar",
                    detail,
                    new ShellNotificationAction("Fechar", () => _shell.Notifications.Dismiss(), "ErrorBannerCloseClone"));
            }
        }

        void SetBusy(bool value)
        {
            busy = value;
            urlBox.IsEnabled = !value;
            folderBox.IsEnabled = !value;
            userBox.IsEnabled = !value;
            tokenBox.IsEnabled = !value;
        }

        async Task StartClone()
        {
            if (busy) return;
            error.IsVisible = false;
            error.Text = "";
            var url = (urlBox.Text ?? "").Trim();
            var folder = (folderBox.Text ?? "").Trim();
            try { ProjectCloneService.ValidateUrl(url); }
            catch (Exception ex) when (ex is GitException or ProjectException)
            {
                ShowCloneFailure(ex);
                return;
            }

            cts?.Dispose();
            cts = new CancellationTokenSource();
            SetBusy(true);
            progress.Text = saf ? "Clonando para pasta interna…" : "Conectando…";
            progress.IsVisible = true;

            var forClone = new GitAccount
            {
                Name = account.Name,
                Email = account.Email,
                Username = (userBox.Text ?? "").Trim(),
                Token = (tokenBox.Text ?? "").Trim(),
            };
            var report = new Progress<string>(msg =>
            {
                if (!busy) return;
                progress.Text = msg;
                progress.IsVisible = true;
            });

            try
            {
                var result = await _shell.CloneProjectAsync(
                    url,
                    folder.Length > 0 ? folder : null,
                    forClone,
                    report,
                    cts.Token);
                CloseSheet();
                var message = result.InstalledIntoChosenFolder
                    ? $"Projeto \"{result.ProjectName}\" clonado na pasta escolhida"
                    : $"Projeto \"{result.ProjectName}\" clonado";
                ShowSnackbar(message, null);
                Haptics.Confirm?.Invoke();
            }
            catch (Exception ex) when (
                ex is OperationCanceledException or GitException or ProjectException
                    or IOException or UnauthorizedAccessException or HttpRequestException
                    or InvalidDataException or TaskCanceledException or ArgumentException)
            {
                ShowCloneFailure(ex);
            }
            catch (Exception ex)
            {
                // Nunca falhar em silêncio: qualquer erro aparece no formulário e no banner.
                ShowCloneFailure(ex);
            }
            finally
            {
                SetBusy(false);
                cts?.Dispose();
                cts = null;
            }
        }

        void CancelClone()
        {
            if (cts is null) { CloseSheet(); return; }
            cts.Cancel();
            progress.Text = "Cancelando…";
        }

        var cloneBtn = LunetUi.Button("Clonar", ButtonKind.Primary, LunetIcons.Download, () => _ = StartClone());
        cloneBtn.Name = "CloneStart";
        var cancelBtn = LunetUi.Button("Cancelar", ButtonKind.Ghost, null, CancelClone);
        cancelBtn.Name = "CloneCancel";
        var actions = new DockPanel { Margin = new Thickness(0, LunetTokens.Space.Xs, 0, 0) };
        DockPanel.SetDock(cloneBtn, Avalonia.Controls.Dock.Right);
        actions.Children.Add(cloneBtn);
        cancelBtn.HorizontalAlignment = HorizontalAlignment.Left;
        actions.Children.Add(cancelBtn);

        var body = new StackPanel { Spacing = LunetTokens.Space.S };
        body.Children.Add(Label("Endereço do repositório"));
        body.Children.Add(urlBox);
        body.Children.Add(Label("Pasta de destino"));
        body.Children.Add(folderBox);
        body.Children.Add(rootHint);
        body.Children.Add(Label("Conta Git (opcional)"));
        body.Children.Add(accountHint);
        body.Children.Add(userBox);
        body.Children.Add(tokenBox);
        body.Children.Add(error);
        body.Children.Add(progress);
        body.Children.Add(actions);
        Open("Clonar do Git", body);
        urlBox.AttachedToVisualTree += (_, _) => urlBox.Focus();
    }

    /// <summary>
    /// Saves a game as a ZIP where the person chooses (Android: the system's document picker, so Drive or Downloads;
    /// desktop: the save dialog). The file is written off the UI thread.
    /// </summary>
    public async Task ExportZip(string name)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanSave: true } storage) { ShowSnackbar("Este aparelho não oferece onde salvar arquivos.", null); return; }
        var file = await storage.SaveFilePickerAsync(new Avalonia.Platform.Storage.FilePickerSaveOptions
        {
            Title = "Exportar " + name, SuggestedFileName = name + ".zip", DefaultExtension = "zip",
            FileTypeChoices = [ZipType],
        });
        if (file is null) return;
        try
        {
            await using var stream = await file.OpenWriteAsync();
            await Task.Run(() => _shell.ExportProjectZip(name, stream));
            ShowSnackbar($"\"{name}\" exportado como ZIP", null);
            Haptics.Confirm?.Invoke();
        }
        catch (Exception ex) when (ex is ProjectException or IOException or UnauthorizedAccessException)
        {
            ShowSnackbar("Não deu para exportar: " + ex.Message, null);
        }
    }

    /// <summary>Brings a game in from a ZIP the person picks; nothing appears until every file was checked.</summary>
    public async Task ImportZip()
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanOpen: true } storage) { ShowSnackbar("Este aparelho não oferece como abrir arquivos.", null); return; }
        var files = await storage.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "Importar jogo (ZIP)", AllowMultiple = false,
            // Some providers report ZIP as octet-stream; the core checks the content.
            FileTypeFilter = [ZipType, Avalonia.Platform.Storage.FilePickerFileTypes.All],
        });
        if (files.Count == 0) return;
        ShowSnackbar("Importando…", null);
        try
        {
            await using var stream = await files[0].OpenReadAsync();
            var name = await Task.Run(() => _shell.ImportProjectZip(stream));
            Refresh();
            ShowSnackbar($"Jogo importado: {name}", null);
            Haptics.Confirm?.Invoke();
        }
        catch (Exception ex) when (ex is ProjectException or IOException or UnauthorizedAccessException or InvalidDataException)
        {
            ShowSnackbar("Não deu para importar: " + ex.Message, null);
        }
    }

    private static readonly Avalonia.Platform.Storage.FilePickerFileType ZipType = new("Jogo do Lunet (ZIP)")
    {
        Patterns = ["*.zip"], MimeTypes = ["application/zip", "application/x-zip-compressed"],
    };

    /// <summary>The trash: restore a game, or erase it for good (asks once, inline: it cannot be undone).</summary>
    public void ShowTrash()
    {
        var list = new StackPanel { Spacing = LunetTokens.Space.Xs };
        var trash = _shell.Workspace.Store.Trash();
        if (trash.Count == 0) list.Children.Add(LunetUi.Secondary("A lixeira está vazia."));
        foreach (var item in trash)
        {
            var row = new DockPanel { MinHeight = LunetTokens.MinTouch };
            var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = LunetTokens.Space.Xxs };
            var restore = LunetUi.Button("Restaurar", ButtonKind.Secondary, null, () => Run(() =>
            {
                var name = _shell.RestoreProject(item.Id);
                ShowTrash();
                ShowSnackbar($"\"{name}\" voltou para os seus jogos", null);
            }));
            restore.Name = "Restore-" + item.Id;
            var armed = false;
            Button? purge = null;
            purge = LunetUi.Button("Apagar de vez", ButtonKind.Ghost, null, () =>
            {
                if (!armed)
                {
                    armed = true;
                    foreach (var tb in purge!.GetLogicalDescendants().OfType<TextBlock>()) { tb.Text = "Tocar de novo apaga"; tb.Foreground = LunetTokens.Brush(LunetTokens.Color.Danger); }
                    return;
                }
                Run(() => { _shell.PurgeProject(item.Id); ShowTrash(); });
            });
            purge.Name = "Purge-" + item.Id;
            actions.Children.Add(restore);
            actions.Children.Add(purge);
            DockPanel.SetDock(actions, Avalonia.Controls.Dock.Right);
            row.Children.Add(actions);
            var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            var title = LunetUi.Text(item.Name, LunetTokens.Type.Callout, weight: FontWeight.SemiBold);
            title.TextTrimming = TextTrimming.CharacterEllipsis; title.TextWrapping = TextWrapping.NoWrap;
            text.Children.Add(title);
            text.Children.Add(LunetUi.Text(Edited(item.DeletedUtc, DateTime.UtcNow).Replace("editado", "apagado"), LunetTokens.Type.Caption, LunetTokens.Color.TextSecondary));
            row.Children.Add(text);
            list.Children.Add(row);
        }
        list.Children.Add(LunetUi.Text("Jogos na lixeira ficam na pasta de projetos, em .lixeira, até você apagá-los de vez.", LunetTokens.Type.Caption, LunetTokens.Color.TextTertiary));
        Open("Lixeira", list);
    }

    /// <summary>The undo bar: a message and, when the action can be undone, "Desfazer".</summary>
    public void ShowSnackbar(string text, Action? undo)
    {
        SnackbarText = text;
        var row = new DockPanel();
        if (undo is not null)
        {
            var b = LunetUi.Button("Desfazer", ButtonKind.Ghost, null, () => { HideSnackbar(); undo(); });
            b.Name = "Undo";
            foreach (var tb in b.GetLogicalDescendants().OfType<TextBlock>()) tb.Foreground = LunetTokens.Brush(LunetTokens.Color.Primary);
            DockPanel.SetDock(b, Avalonia.Controls.Dock.Right);
            row.Children.Add(b);
        }
        var message = LunetUi.Text(text, LunetTokens.Type.Callout);
        message.VerticalAlignment = VerticalAlignment.Center;
        row.Children.Add(message);
        _snackbar.Child = row;
        _snackbar.Background = LunetTokens.Brush(LunetTokens.Color.SurfaceOverlay);
        _snackbar.CornerRadius = new CornerRadius(LunetTokens.Radius.M);
        _snackbar.Padding = new Thickness(LunetTokens.Space.M, LunetTokens.Space.Xxs, LunetTokens.Space.Xxs, LunetTokens.Space.Xxs);
        _snackbar.Margin = new Thickness(LunetTokens.Space.M);
        _snackbar.MinHeight = LunetTokens.MinTouch;
        _snackbar.MaxWidth = 560;
        _snackbar.BoxShadow = LunetTokens.Low;
        _snackbar.IsVisible = true;
        _snackbarTimer.Stop();
        _snackbarTimer.Start();
    }

    private void HideSnackbar()
    {
        _snackbarTimer.Stop();
        _snackbar.IsVisible = false;
    }

    /// <summary>Runs a file action; a failure (disk, permission, name) is said in the undo bar, never lost.</summary>
    private void Run(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is ProjectException or IOException or UnauthorizedAccessException)
        {
            ShowSnackbar(ex.Message, null);
        }
    }

    private static TextBox NameBox(string text)
    {
        var box = new TextBox
        {
            Text = text, MinHeight = LunetTokens.MinTouch, FontFamily = LunetTokens.UiFont, FontSize = LunetTokens.Type.Body,
            VerticalContentAlignment = VerticalAlignment.Center, MaxLength = 60, Name = "ProjectName",
        };
        AutomationProperties.SetName(box, "Nome do jogo");
        return box;
    }

    private static TextBlock Label(string text) => LunetUi.Text(text, LunetTokens.Type.Caption, LunetTokens.Color.TextSecondary, FontWeight.SemiBold);

    private static Control Actions(Control primary)
    {
        primary.HorizontalAlignment = HorizontalAlignment.Right;
        primary.Margin = new Thickness(0, LunetTokens.Space.Xs, 0, 0);
        return primary;
    }
}
