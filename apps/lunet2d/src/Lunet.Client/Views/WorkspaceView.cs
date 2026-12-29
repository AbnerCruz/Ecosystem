using Avalonia.Automation;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.VisualTree;
using Lunet.Client.Shell;
using Lunet.Client.Ui;
using Lunet.Core;

namespace Lunet.Client.Views;

/// <summary>
/// Level 2 of the shell: one game, with persistent workspace entries (Código · Jogo · Recursos · Notas), the Explorer
/// for the folder tree, and support panels (Console, Problemas) as a bottom sheet on a phone or a side column on a
/// wide screen. No main flow uses a modal dialog. The heavy controls (editor, game) are created once and moved between
/// layouts, so nothing is lost on resize.
/// </summary>
public sealed class WorkspaceView : UserControl
{
    /// <summary>Persistent workspace destinations — always reachable, including from an empty Blank project.</summary>
    private static readonly (WorkspaceTab Tab, string Icon, string Label)[] Tabs =
    [
        (WorkspaceTab.Code, LunetIcons.Code, "Código"),
        (WorkspaceTab.Game, LunetIcons.Game, "Jogo"),
        (WorkspaceTab.Art, LunetIcons.Art, "Recursos"),
        (WorkspaceTab.Notes, LunetIcons.Notes, "Notas"),
    ];

    private readonly LunetShell _shell;
    private readonly DocumentEditor _code;
    private readonly DocumentEditor _notes;
    private readonly GameView _game;
    private readonly SupportPanelView _support;
    private readonly TextBlock _title = LunetUi.Title("");
    private Control? _tabBar, _sheet;
    private readonly Border _topHost = new();

    /// <summary>Redraws only the top bar (state, problems), never moving the editor (that would close the keyboard).</summary>
    public void RefreshTopBar() { _topHost.Child = TopBar(); _statusHost.Child = StatusBar(); }
    private bool _keyboardOpen;

    /// <summary>
    /// While the phone's keyboard is open the tab bar and the bottom sheet step aside, so the code, the code bar and
    /// the caret keep the space (changes visibility only: re-parenting the editor would close the keyboard).
    /// On a short expanded landscape the support column collapses the same way unless the person is typing inside it.
    /// </summary>
    public void SetKeyboardOpen(bool open)
    {
        _keyboardOpen = open;
        // A field inside the sheet (the AI's message, the Inspector) is what the keyboard opened for: hiding the sheet
        // would take the focus from it and Android would close the keyboard at once ("teclado não abre na IA").
        var focused = FocusedField();
        _typingInSheet = open && _sheet is not null && focused is Visual f && _sheet.IsVisualAncestorOf(f);
        _typingInSupport = open && focused is Visual v
            && (_rightColumn.IsVisualAncestorOf(v) || (_bottomSupport is not null && _bottomSupport.IsVisualAncestorOf(v)));
        if (_tabBar is not null) _tabBar.IsVisible = !open;
        if (_bottomPanel is not null) _bottomPanel.IsVisible = _panelFull || !open;
        if (_sheet is not null) _sheet.IsVisible = !open || _typingInSheet;
        // Expanded bottom support (tall portrait) stays: only the side column collapses, and only when short.
        // Short expanded landscape: collapse the side support so the keyboard never covers the editor.
        if (_shell.State.Layout == ShellLayout.Expanded && _shell.State.ShortHeight
            && _rightColumn.Child is not null && _rightColumn.Parent is not null)
            _rightColumn.IsVisible = !open || _typingInSupport;
        else if (_rightColumn.Child is not null && _rightColumn.Parent is not null)
            _rightColumn.IsVisible = true;
        UpdateCursor();
        PlaceRunButton();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        if (_shell.State.Panel == SupportPanel.Ai && _sheet is Border sheet)
            sheet.Height = CompactAiHeight(e.NewSize.Height);
        if (_bottomSupport is Border bottom)
            bottom.Height = ExpandedSupportHeight(e.NewSize.Height);
        SizeExpandedColumns(e.NewSize.Width);
    }

    private static double CompactAiHeight(double height) =>
        height <= 0 ? 280 : Math.Min(Math.Max(0, height - 54), Math.Max(240, Math.Round(height * 0.5)));

    /// <summary>
    /// Height of the expanded support strip under the editor. Keeps at least ~120 dp for the code (top bar + tabs +
    /// status ≈ 152 dp of chrome); short windows never take this path (they dock beside instead).
    /// </summary>
    private double ExpandedSupportHeight(double height)
    {
        if (height <= 0) return 240;
        const double chrome = 56 + LunetTokens.MinTouch + LunetTokens.MinTouch; // top + tabs + status
        var remaining = Math.Max(0, height - chrome);
        var editorFloor = 120;
        var maxForSupport = Math.Max(0, remaining - editorFloor);
        var fraction = _preferredPanelFraction ?? 0.32;
        fraction = Math.Clamp(fraction, WorkspaceLayout.MinPanelFraction, WorkspaceLayout.MaxPanelFraction);
        return Math.Min(Math.Max(160, Math.Round(remaining * fraction)), maxForSupport);
    }

    /// <summary>
    /// Explorer and support column widths that leave the editor at least <see cref="TextScaleHost.MinLogicalWidth"/>
    /// whenever the window can afford it (840–1200 dp tablets; never invents a new width breakpoint).
    /// Prefers widths restored from <c>.lunet/ide-layout.json</c>, clamped to the current window.
    /// </summary>
    private void SizeExpandedColumns(double width)
    {
        if (width <= 0) width = ShellState.ExpandedMinWidth;
        var explorer = _preferredExplorerWidth is int pe
            ? Math.Clamp(pe, WorkspaceLayout.MinExplorerWidth, WorkspaceLayout.MaxExplorerColumnWidth)
            : Math.Clamp(Math.Round(width * 0.22), WorkspaceLayout.MinExplorerWidth, WorkspaceLayout.MaxExplorerColumnWidth);
        var support = _preferredSupportWidth is int ps
            ? Math.Clamp(ps, WorkspaceLayout.MinExplorerWidth, WorkspaceLayout.MaxSupportWidth)
            : Math.Clamp(Math.Round(width * 0.28), WorkspaceLayout.MinExplorerWidth, WorkspaceLayout.MaxSupportWidth);
        var minBody = TextScaleHost.MinLogicalWidth;
        if (explorer + support + minBody > width)
        {
            support = Math.Max(WorkspaceLayout.MinExplorerWidth, width - explorer - minBody);
            if (explorer + support + minBody > width)
                explorer = Math.Max(WorkspaceLayout.MinExplorerWidth, width - support - Math.Min(minBody, Math.Floor(width / 3)));
        }
        _leftColumn.Width = explorer;
        _rightColumn.Width = support;
    }

    private bool _typingInSheet;
    private bool _typingInSupport;
    private Border? _bottomSupport;

    /// <summary>
    /// True when the code editor is on screen (Código, or code and game side by side). Only then does the code bar
    /// count as "keyboard open": in Jogo, Recursos or Notas it used to hide the workspace tabs, leaving no way back to
    /// the code but Back (capture 4-jogo, 26/11).
    /// </summary>
    public bool CodeVisible => _shell.State.Tab == WorkspaceTab.Code
        || (_shell.State.Tab == WorkspaceTab.Game && !PreviewFull && _shell.Game.State is GameState.Running or GameState.Paused);
    private (WorkspaceTab, SupportPanel) _place;

    /// <summary>The text field of this workspace that has the focus (code, notes, a field of a panel), or null.</summary>
    private InputElement? FocusedField() =>
        TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is InputElement e
        && (e is TextBox || e is AvaloniaEdit.Editing.TextArea) && e is Visual v && this.IsVisualAncestorOf(v) ? e : null;

    /// <summary>
    /// Gives the focus back to the field that had it before a rebuild moved it (moving clears the focus). Tries now and
    /// once more after layout, when the new tree is attached.
    /// </summary>
    private static void Refocus(InputElement? field)
    {
        if (field is null || field.IsFocused) return;
        if (((Visual)field).IsAttachedToVisualTree() && field.IsEffectivelyVisible && field.Focus()) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (((Visual)field).IsAttachedToVisualTree() && field.IsEffectivelyVisible) field.Focus(); },
            Avalonia.Threading.DispatcherPriority.Loaded);
    }

    public bool TabBarVisible => _tabBar?.IsVisible ?? false;

    public WorkspaceView(LunetShell shell)
    {
        _shell = shell;
        _code = new DocumentEditor(shell, WorkspaceTab.Code);
        _notes = new DocumentEditor(shell, WorkspaceTab.Notes);
        _game = new GameView(shell);
        _support = new SupportPanelView(shell);
        _title.TextWrapping = TextWrapping.NoWrap;
        _title.TextTrimming = TextTrimming.CharacterEllipsis;
        _title.VerticalAlignment = VerticalAlignment.Center;
        Background = LunetTokens.Brush(LunetTokens.Color.Background);
        // The status bar's "Ln, Col" follows the caret of the code and of the notes.
        foreach (var editor in new[] { _code, _notes })
            if (editor.Surface is CodeSurface surface) surface.Editor.TextArea.Caret.PositionChanged += (_, _) => UpdateCursor();
    }

    public GameView Game => _game;
    public DocumentEditor Code => _code;
    public DocumentEditor Notes => _notes;
    public SupportPanelView Support => _support;

    /// <summary>Opens the project's documents (entry point in Código, first note in Notas) and restores the panel layout.</summary>
    public void Load()
    {
        _panelFull = false;
        _studio = null; // Home may leave a Studio in memory; layout file decides Testes/Versões.
        _title.Text = _shell.State.Project ?? "";
        _code.OpenSession(_shell.Workspace.Project!.Manifest.EntryPoint);
        _notes.OpenSession(null);
        LoadIdeLayout();
        Rebuild();
        OpenStudioFromLayout();
    }

    /// <summary>Reloads the open documents from disk (another screen may have changed them); unsaved edits here win.</summary>
    public void ReloadFromDisk()
    {
        // A file that no longer exists (an AI run undone that had created it, a delete outside) closes its tab instead
        // of being read again (that crashed: "Could not find file", 27/11).
        var files = _shell.Workspace.Project is null ? [] : _shell.Workspace.Files().ToHashSet(StringComparer.Ordinal);
        foreach (var editor in new[] { _code, _notes })
        {
            if (editor.IsDirty) continue;
            if (editor.OpenPath is { } open && !files.Contains(open)) editor.FilesMoved(open, null);
            else editor.Load(editor.OpenPath);
        }
        _explorer?.Fill();
        Rebuild();
    }

    /// <summary>
    /// After Versões changed the files on disk: reloads the open documents and drops the cached Recursos page, so the
    /// Studios' entry and thumbnails come from the new files. Studios themselves read the disk when they open.
    /// </summary>
    internal void ReloadAfterGit()
    {
        _resourcesKey = null;
        ReloadFromDisk();
    }

    /// <summary>
    /// Relative path of the last document (or Studio) that failed inside <see cref="SaveAll"/>, or null when the
    /// last call succeeded. Used by Gerar APK / Exportar ZIP to name the file in the block message.
    /// </summary>
    public string? LastSaveFailurePath { get; private set; }

    /// <summary>Saves every open document and the open Studio (before running, leaving or closing). Verified write, never memory-only.</summary>
    public bool SaveAll()
    {
        LastSaveFailurePath = null;
        var codeSaved = _code.Save();
        if (!codeSaved) LastSaveFailurePath = _code.OpenPath;
        var notesSaved = _notes.Save();
        if (!notesSaved) LastSaveFailurePath ??= _notes.OpenPath;
        _code.SaveSession();
        _notes.SaveSession();
        SaveIdeLayout();
        var studioSaved = _shell.SaveStudio(_studio);
        if (!studioSaved && LastSaveFailurePath is null)
            LastSaveFailurePath = (_studio as ISaveable)?.DocumentPath ?? "Studio";
        return codeSaved && notesSaved && studioSaved;
    }

    internal async Task<bool> SaveEditorBuffersAsync(LunetProject project)
    {
        if (!await _code.SaveAsync() || !ReferenceEquals(project, _shell.Workspace.Project)) return false;
        return await _notes.SaveAsync() && ReferenceEquals(project, _shell.Workspace.Project);
    }

    private Control? _studio;

    /// <summary>The Studio open over the workspace (Sprite or Tile), or null.</summary>
    public Control? Studio => _studio;

    /// <summary>Opens the Sprite Studio on a sprite of the game, full screen; leaving saves and comes back here (or to <paramref name="reopen"/>).</summary>
    public SpriteStudioView OpenSprite(string path, Action? reopen = null)
    {
        var view = new SpriteStudioView(_shell, path, () => { _studio = null; if (reopen is not null) reopen(); else Rebuild(); });
        _studio = view;
        Rebuild();
        return view;
    }

    /// <summary>Opens the Tile Studio on a map of the game (A2).</summary>
    public TileStudioView OpenMap(string path)
    {
        var view = new TileStudioView(_shell, path, () => { _studio = null; Rebuild(); });
        view.OpenImportedMap = imported => OpenMap(imported);
        _studio = view;
        Rebuild();
        return view;
    }

    /// <summary>Opens the sound effects Studio (A4).</summary>
    public SoundStudioView OpenSound(string path)
    {
        var view = new SoundStudioView(_shell, path, () => { _studio = null; Rebuild(); });
        _studio = view;
        Rebuild();
        return view;
    }

    /// <summary>Opens a mind map of the game as an outline (P2).</summary>
    public MindMapView OpenMindMap(string path)
    {
        var view = new MindMapView(_shell, path, () =>
        {
            _studio = null;
            if (_shell.State.Tab == WorkspaceTab.Notes) _notes.RefreshFileTabs();
            Rebuild();
        });
        _studio = view;
        Rebuild();
        return view;
    }

    public MindMapView NewMindMap() => OpenMindMap(MindMapView.NewPath(_shell));

    /// <summary>Opens Versões (Git) of the game (P6).</summary>
    public GitView OpenGit()
    {
        var view = new GitView(_shell, () => { _studio = null; Rebuild(); SaveIdeLayout(); });
        _studio = view;
        Rebuild();
        SaveIdeLayout();
        return view;
    }

    /// <summary>Opens the WAV editor on a game's .wav (cut, volume, loop; saves a copy).</summary>
    public WaveEditorView OpenWave(string path)
    {
        var storage = new Lunet.Core.StudioAssetWorkspace(_shell.Workspace.Project!.Files);
        var audio = Lunet.Studio.WaveAudioDocument.Parse(storage.ReadBytes(path, Lunet.Studio.WaveAudioDocument.MaxSourceBytes));
        var view = new WaveEditorView(_shell, storage, audio, Path.GetFileNameWithoutExtension(path), () => { _studio = null; Rebuild(); });
        _studio = view;
        Rebuild();
        return view;
    }

    /// <summary>Opens Conexões of the game (P8).</summary>
    public ConnectionsView OpenConnections()
    {
        var view = new ConnectionsView(_shell, () => { _studio = null; Rebuild(); });
        _studio = view;
        Rebuild();
        return view;
    }

    /// <summary>Opens Gerar APK (P5).</summary>
    public ApkView OpenApk()
    {
        // A Studio still open here is saved with everything else before the APK is generated.
        var previous = _studio is ISaveable ? _studio : null;
        var view = new ApkView(_shell, () => { _studio = previous is ISaveable { IsDirty: true } ? previous : null; Rebuild(); })
        {
            DisplacedStudio = previous,
        };
        _studio = view;
        Rebuild();
        return view;
    }

    /// <summary>Opens Testes do jogo (LUN-R06 UI): runs <c>[LunetTest]</c> via WorkspaceSession.RunUserTests.</summary>
    public TestsView OpenTests()
    {
        var view = new TestsView(_shell, () => { _studio = null; Rebuild(); SaveIdeLayout(); });
        _studio = view;
        Rebuild();
        SaveIdeLayout();
        return view;
    }

    public ModuleStudioView OpenModule(string? path = null)
    {
        var storage = new StudioAssetWorkspace(_shell.Workspace.Project!.Files);
        path ??= ModuleStudioView.NewPath(storage);
        var view = new ModuleStudioView(storage, path, () => { _studio = null; Rebuild(); },
            sprite => OpenSprite(sprite, () => OpenModule(path)));
        _studio = view;
        Rebuild();
        return view;
    }

    public InterfaceStudioView OpenInterface(string? path = null)
    {
        var storage = new StudioAssetWorkspace(_shell.Workspace.Project!.Files);
        var view = new InterfaceStudioView(storage, path ?? InterfaceStudioView.NewPath(storage), () => { _studio = null; Rebuild(); });
        _studio = view;
        Rebuild();
        return view;
    }

    public VectorStudioView OpenVector(string? path = null)
    {
        var storage = new StudioAssetWorkspace(_shell.Workspace.Project!.Files);
        var view = new VectorStudioView(storage, path ?? VectorStudioView.NewPath(storage), () => { _studio = null; Rebuild(); });
        _studio = view;
        Rebuild();
        return view;
    }

    public AtlasStudioView OpenAtlas(string? path = null)
    {
        var storage = new StudioAssetWorkspace(_shell.Workspace.Project!.Files);
        var view = new AtlasStudioView(storage, path ?? AtlasStudioView.NewPath(storage), () => { _studio = null; Rebuild(); });
        _studio = view;
        Rebuild();
        return view;
    }

    public PhysicsStudioView OpenPhysics(string? path = null)
    {
        var storage = new StudioAssetWorkspace(_shell.Workspace.Project!.Files);
        var view = new PhysicsStudioView(storage, path ?? PhysicsStudioView.NewPath(storage), () => { _studio = null; Rebuild(); });
        _studio = view;
        Rebuild();
        return view;
    }

    public CompositionStudioView OpenComposition(string? path = null)
    {
        var storage = new StudioAssetWorkspace(_shell.Workspace.Project!.Files);
        var view = new CompositionStudioView(storage, path ?? CompositionStudioView.NewPath(storage), () => { _studio = null; Rebuild(); });
        _studio = view;
        Rebuild();
        return view;
    }

    public AnimationStudioView OpenAnimation(string? path = null)
    {
        var storage = new StudioAssetWorkspace(_shell.Workspace.Project!.Files);
        var view = new AnimationStudioView(storage, path ?? AnimationStudioView.NewPath(storage), () => { _studio = null; Rebuild(); });
        _studio = view;
        Rebuild();
        return view;
    }

    public ShaderStudioView OpenShader(string? path = null, string? materialShader = null)
    {
        var storage = new StudioAssetWorkspace(_shell.Workspace.Project!.Files);
        var view = new ShaderStudioView(storage, path ?? ShaderStudioView.NewPath(storage), () => { _studio = null; Rebuild(); },
            shader => OpenShader(ShaderStudioView.NewMaterialPath(storage), shader), materialShader);
        _studio = view;
        Rebuild();
        return view;
    }

    public GeometryStudioView OpenGeometry(string path)
    {
        var storage = new StudioAssetWorkspace(_shell.Workspace.Project!.Files);
        var view = new GeometryStudioView(storage, path, () => { _studio = null; Rebuild(); });
        _studio = view;
        Rebuild();
        return view;
    }

    public GeometryStudioView NewGeometry()
    {
        var storage = new StudioAssetWorkspace(_shell.Workspace.Project!.Files);
        return OpenGeometry(GeometryStudioView.NewPath(storage));
    }

    /// <summary>Opens a data table of the game (A5, Data Studio).</summary>
    public DataView OpenData(string path)
    {
        var view = new DataView(_shell, path, () => { _studio = null; Rebuild(); });
        _studio = view;
        Rebuild();
        return view;
    }

    public DataView NewData(string name = "dados") => OpenData(DataView.Create(_shell, name));

    /// <summary>Opens the game's palette (A5).</summary>
    public PaletteView OpenPalette()
    {
        var view = new PaletteView(_shell, () => { _studio = null; Rebuild(); });
        _studio = view;
        Rebuild();
        return view;
    }

    /// <summary>Opens the particles Studio (A5).</summary>
    public ParticleStudioView OpenParticles(string path)
    {
        var view = new ParticleStudioView(_shell, path, () => { _studio = null; Rebuild(); });
        _studio = view;
        Rebuild();
        return view;
    }

    public ParticleStudioView NewParticles() => OpenParticles(ParticleStudioView.NewPath(_shell));

    /// <summary>Opens the Music Studio (A3).</summary>
    public MusicStudioView OpenMusic(string path)
    {
        var view = new MusicStudioView(_shell, path, () => { _studio = null; Rebuild(); });
        _studio = view;
        Rebuild();
        return view;
    }

    public MusicStudioView NewMusic() => OpenMusic(MusicStudioView.NewPath(_shell));

    /// <summary>A new sound effect.</summary>
    public SoundStudioView NewSound() => OpenSound(SoundStudioView.NewPath(_shell));

    /// <summary>A new map with its editable tileset.</summary>
    public TileStudioView NewMap() => OpenMap(TileStudioView.Create(_shell));

    /// <summary>A new sprite in Content/Textures (its PNG is where the game loads textures from).</summary>
    public SpriteStudioView NewSprite()
    {
        var files = _shell.Workspace.Files();
        var n = 1;
        while (files.Contains($"Content/Textures/sprite-{n}.sprite.json")) n++;
        return OpenSprite($"Content/Textures/sprite-{n}.sprite.json");
    }

    /// <summary>Back with a Studio open: save and leave it. False when none is open.</summary>
    public bool CloseStudio() => _studio switch
    {
        SpriteStudioView sprite => sprite.Close(),
        ModuleStudioView module => module.Close(),
        InterfaceStudioView ui => ui.Close(),
        VectorStudioView vector => vector.Close(),
        AtlasStudioView atlas => atlas.Close(),
        PhysicsStudioView physics => physics.Close(),
        CompositionStudioView composition => composition.Close(),
        AnimationStudioView animation => animation.Close(),
        ShaderStudioView shader => shader.Close(),
        GeometryStudioView geometry => geometry.Close(),
        TileStudioView map => map.Close(),
        SoundStudioView sound => sound.Close(),
        MindMapView mind => mind.Close(),
        MusicStudioView music => music.Close(),
        GitView git => git.Close(),
        ParticleStudioView particles => particles.Close(),
        PaletteView palette => palette.Close(),
        DataView data => data.Back(),
        ApkView apk => apk.Close(),
        TestsView tests => tests.Close(),
        ConnectionsView connections => connections.Close(),
        WaveEditorView wave => wave.Close(),
        _ => _resources?.CloseSheet() ?? false,
    };

    /// <summary>Lays the workspace out for the current state (layout, tab, panel).</summary>
    public void Rebuild()
    {
        if (_studio is not null)
        {
            foreach (var c in new Control[] { _code, _notes, _game, _support }) Detach(c);
            if (_explorer is not null) Detach(_explorer);
            if (!ReferenceEquals(_studio, _entered)) { LunetUi.Enter(_studio); _entered = _studio; } // §8: a Studio enters once
            Content = _studio;
            return;
        }
        // Same tab and panel (a game state change, turning the phone): the field being written keeps the focus. A new tab or
        // panel is the person going elsewhere, and the keyboard rightly goes.
        var place = (_shell.State.Tab, _shell.State.Panel);
        if (_place.Item1 == WorkspaceTab.Game && place.Tab != WorkspaceTab.Game) _panelFull = false;
        if (place.Tab == WorkspaceTab.Notes && _place.Item1 != WorkspaceTab.Notes) _notes.RefreshFileTabs();
        var focused = place == _place ? FocusedField() : null;
        _keyboardOpen = _shell.KeyboardOpen || (CodeVisible && _code.KeyboardVisible); // per tab, recomputed on each switch
        _place = place;
        _tabBar = _sheet = _bottomPanel = _bottomSupport = null;
        var state = _shell.State;
        var expanded = state.Layout == ShellLayout.Expanded && state.Tab != WorkspaceTab.Game;
        _support.HeaderInPanel = false;
        _rightColumn.IsVisible = true;

        if (state.AiExpanded)
        {
            _support.Refresh();
            Detach(_support);
            Content = new Border
            {
                Name = "AiExpandedHost",
                Background = LunetTokens.Brush(LunetTokens.Color.Background),
                Child = _support,
            };
            Refocus(focused);
            return;
        }

        // The Preview starts at full workspace height. The same panel can shrink to show the editor underneath.
        // Latency (04/12): the root and the hosts around the heavy controls (editor, panels, game) persist between states;
        // a control only leaves the tree when its place changes. Re-attaching the editor re-measured every visible line,
        // and that was about 85% of a tab or panel switch (sampling profile in the PR).
        var root = _root;
        var children = new List<Control>();
        _topHost.Child = TopBar();
        DockPanel.SetDock(_topHost, Dock.Top);
        children.Add(_topHost);
        _statusHost.Child = StatusBar();
        _statusHost.IsVisible = !_keyboardOpen;
        DockPanel.SetDock(_statusHost, Dock.Bottom);
        children.Add(_statusHost);
        // Persistent Código · Jogo · Recursos · Notas — above the status bar on every width (incl. 320 dp).
        var tabBar = WorkspaceTabBar();
        DockPanel.SetDock(tabBar, Dock.Bottom);
        _tabBar = tabBar;
        tabBar.IsVisible = !_keyboardOpen;
        children.Add(tabBar);

        if (expanded)
        {
            SizeExpandedColumns(Bounds.Width);
            if (!_explorerHidden)
            {
                Host(_leftColumn, Explorer);
                DockPanel.SetDock(_leftColumn, Dock.Left);
                children.Add(_leftColumn);
            }
            var supportOpen = state.Panel is not (SupportPanel.None or SupportPanel.Explorer);
            if (supportOpen)
            {
                // Short / landscape: column on the right so the editor keeps its height. Portrait expanded: under the
                // editor with a capped height so the caret stays on screen (never a drawer overlay at ≥ 840).
                if (state.SupportBeside(Bounds.Width, Bounds.Height))
                {
                    Host(_rightColumn, _support);
                    DockPanel.SetDock(_rightColumn, Dock.Right);
                    // Only short landscape collapses the side column for the keyboard; a tall/wide rebuild must keep it.
                    var collapseSide = state.ShortHeight && _keyboardOpen && !_typingInSupport
                        && !ReferenceEquals(focused, _support.Ai.Input);
                    _rightColumn.IsVisible = !collapseSide;
                    children.Add(_rightColumn);
                }
                else
                {
                    var bottom = _expandedBottom;
                    bottom.Height = ExpandedSupportHeight(Bounds.Height);
                    Host(bottom, _support);
                    DockPanel.SetDock(bottom, Dock.Bottom);
                    _bottomSupport = bottom;
                    bottom.IsVisible = true; // tall portrait: keyboard never hides expanded support under the editor
                    children.Add(bottom);
                }
            }
            children.Add(Body());
            Place(root, children);
            _support.Refresh();
            ShowRoot(null);
            Refocus(focused);
            return;
        }

        var inPanel = state.Panel is SupportPanel.Console or SupportPanel.Problems;
        var sheetPanel = state.Panel is not (SupportPanel.None or SupportPanel.Explorer) && !inPanel;
        if (sheetPanel)
        {
            // AI, Inspector, Documentação…: a sheet over the bottom; the game stays above it when it is running.
            var sheet = _sheetHost;
            sheet.Height = state.Panel == SupportPanel.Ai ? CompactAiHeight(Bounds.Height)
                : state.Panel is SupportPanel.Inspector or SupportPanel.Performance or SupportPanel.Docs or SupportPanel.Objectives or SupportPanel.Debug && Bounds.Height > 0
                    ? Math.Max(280, Math.Round(Bounds.Height * 0.5)) : 280;
            Host(sheet, _support);
            DockPanel.SetDock(sheet, Dock.Bottom);
            _sheet = sheet;
            sheet.IsVisible = !_keyboardOpen || _typingInSheet || ReferenceEquals(focused, _support.Ai.Input);
            children.Add(sheet);
            children.Add(state.Tab == WorkspaceTab.Game ? _game : Body());
        }
        else if (state.Tab == WorkspaceTab.Game || inPanel)
        {
            var panel = BottomPanel(inPanel);
            _bottomPanel = panel;
            panel.IsVisible = _panelFull || !_keyboardOpen;
            if (_panelFull)
            {
                panel.ClearValue(HeightProperty);
                children.Add(panel);
            }
            else
            {
                panel.Height = Bounds.Height > 0 ? Math.Max(240, Math.Round(Bounds.Height * 0.45)) : 320;
                DockPanel.SetDock(panel, Dock.Bottom);
                children.Add(panel);
                children.Add(state.Tab is WorkspaceTab.Notes ? _notes : _code);
            }
        }
        else children.Add(Body());
        Place(root, children);
        _support.Refresh();

        if (state.Panel == SupportPanel.Explorer)
        {
            // The Explorer as a drawer from the left, over the code; a tap outside closes it.
            var scrim = new Border { Background = LunetTokens.Brush(LunetTokens.Color.Scrim), Name = "ExplorerScrim" };
            scrim.PointerPressed += (_, e) => { CancelFileCreation(); _shell.State.ShowPanel(SupportPanel.None); e.Handled = true; };
            if (Explorer.Parent is not null && !ReferenceEquals(Explorer.Parent, _drawer)) Detach(Explorer);
            _drawer.Child = Explorer;
            _drawer.Width = Bounds.Width > 0 ? Math.Min(340, Math.Round(Bounds.Width * 0.85)) : 320;
            ShowRoot([LunetUi.Enter(scrim, 0, LunetTokens.Motion.Fast), LunetUi.Enter(_drawer, 0, LunetTokens.Motion.Fast)]);
        }
        else ShowRoot(null);
        Refocus(focused);
    }

    // Persistent hosts (see Rebuild): created once, reused in every state.
    private readonly DockPanel _root = new();
    private readonly Grid _frame = new() { Name = "WorkspaceFrame" };
    private readonly Border _sheetHost = new()
    {
        Background = LunetTokens.Brush(LunetTokens.Color.SurfaceRaised),
        CornerRadius = new CornerRadius(LunetTokens.Radius.Xl, LunetTokens.Radius.Xl, 0, 0),
        BorderBrush = LunetTokens.Brush(LunetTokens.Color.BorderStrong), BorderThickness = new Thickness(0, 1, 0, 0),
        BoxShadow = LunetTokens.Low,
    };
    private readonly Border _expandedBottom = new()
    {
        Name = "SupportBottom",
        Background = LunetTokens.Brush(LunetTokens.Color.Surface),
        BorderBrush = LunetTokens.Brush(LunetTokens.Color.Border), BorderThickness = new Thickness(0, 1, 0, 0),
    };
    private readonly Border _leftColumn = new()
    {
        Width = 260, Background = LunetTokens.Brush(LunetTokens.Color.Surface),
        BorderBrush = LunetTokens.Brush(LunetTokens.Color.Border), BorderThickness = new Thickness(0, 0, 1, 0), Name = "ExplorerColumn",
    };
    private readonly Border _rightColumn = new()
    {
        Width = 380, Background = LunetTokens.Brush(LunetTokens.Color.Surface),
        BorderBrush = LunetTokens.Brush(LunetTokens.Color.Border), BorderThickness = new Thickness(1, 0, 0, 0),
        Name = "SupportColumn",
    };
    private readonly Border _drawer = new()
    {
        HorizontalAlignment = HorizontalAlignment.Left, Background = LunetTokens.Brush(LunetTokens.Color.SurfaceRaised),
        BoxShadow = LunetTokens.Low, Name = "ExplorerDrawer",
    };
    private readonly Border _bottomHost = new()
    {
        Name = "BottomPanel", Background = LunetTokens.Brush(LunetTokens.Color.Surface),
        BorderBrush = LunetTokens.Brush(LunetTokens.Color.Border), BorderThickness = new Thickness(0, 1, 0, 0),
    };
    private readonly DockPanel _bottomBody = new();
    private readonly Grid _sideBySide = new() { ColumnDefinitions = new ColumnDefinitions("*,1,*") };
    private readonly Control _sideDivider = LunetUi.Divider(vertical: true);

    /// <summary>The root in the frame, with overlays (the Explorer drawer) above it; the root itself never moves.</summary>
    private void ShowRoot(Control[]? overlays)
    {
        var want = new List<Control> { _root };
        if (overlays is not null) want.AddRange(overlays);
        Place(_frame, want);
        if (!ReferenceEquals(Content, _frame))
        {
            if (_root.Parent is not null && !ReferenceEquals(_root.Parent, _frame)) Detach(_root);
            Content = _frame;
        }
    }

    /// <summary>Makes <paramref name="panel"/> hold exactly <paramref name="want"/>, in order, moving only what changed.</summary>
    private static void Place(Panel panel, IReadOnlyList<Control> want)
    {
        var keep = new HashSet<Control>(want);
        for (int i = panel.Children.Count - 1; i >= 0; i--)
            if (!keep.Contains(panel.Children[i])) panel.Children.RemoveAt(i);
        for (int i = 0; i < want.Count; i++)
        {
            var c = want[i];
            int at = panel.Children.IndexOf(c);
            if (at == i) continue;
            if (at >= 0) { panel.Children.Move(at, i); continue; }
            if (c.Parent is not null) Detach(c);
            panel.Children.Insert(Math.Min(i, panel.Children.Count), c);
        }
    }

    /// <summary>Puts <paramref name="child"/> in <paramref name="host"/>, leaving it attached when it is already there.</summary>
    private static void Host(Decorator host, Control child)
    {
        if (ReferenceEquals(host.Child, child)) return;
        if (child.Parent is not null) Detach(child);
        host.Child = child;
    }

    private Border? _bottomPanel;
    private bool _panelFull;
    public bool PreviewFull => _shell.State.Tab == WorkspaceTab.Game && _panelFull;

    public void OpenPreview()
    {
        _panelFull = true;
        _shell.State.OpenPreview();
    }
    private bool _explorerHidden;
    private LayoutStore? _layoutStore;
    private int? _preferredExplorerWidth;
    private int? _preferredSupportWidth;
    private double? _preferredPanelFraction;
    private string _pendingStudioPage = "none";
    private readonly Border _statusHost = new() { Name = "StatusBar" };
    private ExplorerView? _explorer;

    /// <summary>Layout atual do chrome (testes / restauração); nulo antes de abrir um jogo.</summary>
    public WorkspaceLayout? IdeLayout => _layoutStore?.Current;

    /// <summary>
    /// Restaura o preset «Padrão»: Explorer visível, suporte fechado, colunas pela fórmula da janela atual.
    /// Grava em <c>.lunet/ide-layout.json</c> (nunca em <c>lunet.json</c>).
    /// </summary>
    public void RestoreDefaultLayout()
    {
        EnsureLayoutStore();
        _layoutStore!.Apply("Padrão");
        _preferredExplorerWidth = _preferredSupportWidth = null;
        _preferredPanelFraction = null;
        _pendingStudioPage = "none";
        if (_studio is TestsView or GitView) { _studio = null; }
        ApplyIdeLayout(_layoutStore.Current);
        SaveIdeLayout();
        Rebuild();
    }

    private void EnsureLayoutStore()
    {
        var project = _shell.Workspace.Project;
        if (project is null) return;
        var path = Path.Combine(project.Directory, LayoutStore.ProjectRelativePath.Replace('/', Path.DirectorySeparatorChar));
        if (_layoutStore is null || !string.Equals(path, _layoutStorePath, StringComparison.Ordinal))
        {
            _layoutStorePath = path;
            _layoutStore = new LayoutStore(path);
        }
    }
    private string? _layoutStorePath;

    private void LoadIdeLayout()
    {
        EnsureLayoutStore();
        if (_layoutStore is null) return;
        _layoutStore.Load();
        if (_layoutStore.LastLoadWarning is { } warning)
            _shell.Report(warning);
        var layout = _layoutStore.Current.ClampToViewport(Bounds.Width > 0 ? Bounds.Width : _shell.Bounds.Width,
            Bounds.Height > 0 ? Bounds.Height : _shell.Bounds.Height);
        ApplyIdeLayout(layout);
    }

    private void ApplyIdeLayout(WorkspaceLayout layout)
    {
        layout.Normalized();
        _explorerHidden = !layout.ExplorerVisible;
        _preferredExplorerWidth = layout.ExplorerWidthDp;
        _preferredSupportWidth = layout.SupportWidthDp;
        _preferredPanelFraction = layout.PanelFraction;
        _pendingStudioPage = layout.StudioPage;
        if (!layout.ShowPanel)
            _shell.State.ShowPanel(SupportPanel.None);
        else if (TryParseSupportPanel(layout.PanelTab, out var panel))
            _shell.State.ShowPanel(panel);
        else
            _shell.State.ShowPanel(SupportPanel.Problems);
    }

    private void OpenStudioFromLayout()
    {
        switch (_pendingStudioPage)
        {
            case "tests": OpenTests(); break;
            case "versions": OpenGit(); break;
        }
    }

    private void SaveIdeLayout()
    {
        // GoHome dispara SaveAll de novo já com Panel=None; não sobrescrever o layout gravado no TrySaveAll anterior.
        if (_shell.State.Level != ShellLevel.Workspace || _shell.Workspace.Project is null) return;
        EnsureLayoutStore();
        if (_layoutStore is null) return;
        var layout = CaptureIdeLayout();
        layout.ClampToViewport(Bounds.Width > 0 ? Bounds.Width : _shell.Bounds.Width,
            Bounds.Height > 0 ? Bounds.Height : _shell.Bounds.Height);
        _layoutStore.Current = layout;
        try { _layoutStore.Save(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _shell.Report("Não foi possível salvar o layout: " + ex.Message);
        }
    }

    private WorkspaceLayout CaptureIdeLayout()
    {
        var panel = _shell.State.Panel;
        var compactExplorer = _shell.State.Layout == ShellLayout.Compact && panel == SupportPanel.Explorer;
        var showSupport = panel is not (SupportPanel.None or SupportPanel.Explorer);
        // Expanded: column visibility. Compact: keep last expanded preference so widening restores it.
        var explorerVisible = _shell.State.Layout == ShellLayout.Expanded
            ? !_explorerHidden
            : (_layoutStore?.Current.ExplorerVisible ?? true);
        var panelTab = panel == SupportPanel.None
            ? (_layoutStore?.Current.PanelTab ?? "problems")
            : PanelTabName(panel);
        if (compactExplorer) panelTab = "explorer";
        return new WorkspaceLayout
        {
            ShowPanel = showSupport || compactExplorer,
            PanelTab = panelTab,
            ExplorerVisible = explorerVisible,
            ExplorerWidthDp = _leftColumn.Width > 0 ? (int)Math.Round(_leftColumn.Width) : (_preferredExplorerWidth ?? 300),
            SupportWidthDp = _rightColumn.Width > 0 ? (int)Math.Round(_rightColumn.Width) : (_preferredSupportWidth ?? 280),
            PanelFraction = _preferredPanelFraction
                ?? (_bottomSupport is { Height: > 0 } b && Bounds.Height > 0
                    ? Math.Clamp(b.Height / Math.Max(1, Bounds.Height), WorkspaceLayout.MinPanelFraction, WorkspaceLayout.MaxPanelFraction)
                    : 0.3),
            StudioPage = _studio is TestsView ? "tests" : _studio is GitView ? "versions" : "none",
            Dock = PanelDock.Auto,
        }.Normalized();
    }

    private static string PanelTabName(SupportPanel panel) => panel switch
    {
        SupportPanel.Console => "console",
        SupportPanel.Problems => "problems",
        SupportPanel.More => "more",
        SupportPanel.Commands => "commands",
        SupportPanel.Ai => "ai",
        SupportPanel.Inspector => "inspector",
        SupportPanel.Performance => "performance",
        SupportPanel.Docs => "docs",
        SupportPanel.Objectives => "objectives",
        SupportPanel.Explorer => "explorer",
        SupportPanel.Debug => "debug",
        _ => "problems",
    };

    private static bool TryParseSupportPanel(string tab, out SupportPanel panel)
    {
        panel = tab.ToLowerInvariant() switch
        {
            "console" => SupportPanel.Console,
            "problems" => SupportPanel.Problems,
            "more" => SupportPanel.More,
            "commands" => SupportPanel.Commands,
            "ai" => SupportPanel.Ai,
            "inspector" => SupportPanel.Inspector,
            "performance" or "profiler" => SupportPanel.Performance,
            "docs" => SupportPanel.Docs,
            "objectives" or "learn" => SupportPanel.Objectives,
            "explorer" => SupportPanel.Explorer,
            "debug" => SupportPanel.Debug,
            _ => SupportPanel.None,
        };
        return panel != SupportPanel.None || tab.Equals("none", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The game's file tree (drawer on a phone, side column on a wide screen).</summary>
    public ExplorerView Explorer => _explorer ??= new ExplorerView(_shell, () =>
    {
        if (_shell.State.Layout == ShellLayout.Compact && _shell.State.Panel == SupportPanel.Explorer) _shell.State.ShowPanel(SupportPanel.None);
    });

    public void BeginFileCreation()
    {
        if (_shell.State.Layout == ShellLayout.Compact) _shell.State.ShowPanel(SupportPanel.Explorer);
        else if (_explorerHidden) { _explorerHidden = false; Rebuild(); }
        Explorer.BeginCreate(false);
    }

    public bool CancelFileCreation() => _explorer?.CancelCreate() == true;

    /// <summary>
    /// Search in the whole game (Ctrl+Shift+F, the magnifier): the Explorer comes up in its search, with the selected
    /// word of the code already in the field, like VS Code.
    /// </summary>
    public void ShowSearch()
    {
        string? selected = null;
        if (_code.Surface is CodeSurface code && code.SelectionEnd > code.SelectionStart)
            selected = code.Text[code.SelectionStart..code.SelectionEnd];
        if (_shell.State.Layout == ShellLayout.Compact) { if (_shell.State.Panel != SupportPanel.Explorer) _shell.State.ShowPanel(SupportPanel.Explorer); }
        else if (_explorerHidden) { _explorerHidden = false; Rebuild(); }
        Explorer.ShowSearch(true, selected);
    }

    /// <summary>Shows the Explorer with this file in sight (its folders opened), like VS Code's "Reveal".</summary>
    public void RevealInExplorer(string path)
    {
        if (_shell.State.Layout == ShellLayout.Compact) { if (_shell.State.Panel != SupportPanel.Explorer) _shell.State.ShowPanel(SupportPanel.Explorer); }
        else if (_explorerHidden) { _explorerHidden = false; Rebuild(); }
        Explorer.ShowSearch(false);
        Explorer.Reveal(path);
    }

    /// <summary>True while the bottom panel (Jogo · Console · Problemas) is on screen (tests).</summary>
    public bool BottomPanelVisible => _bottomPanel is { IsVisible: true };

    /// <summary>
    /// Opens a file where it belongs: code and text as a tab of the editor, notes in Notas, mind maps, art, maps, sounds,
    /// music and data in their Studio (the Explorer's tap; the AI's and the problems' jumps go through the editor).
    /// </summary>
    public void OpenFile(string path)
    {
        if (PreviewFull) _shell.ClosePreview();
        var lower = path.ToLowerInvariant();
        if (lower.EndsWith(Lunet.Core.ProjectMindMap.Extension)) { OpenMindMap(path); return; }
        if (lower.EndsWith(".md") && lower.StartsWith(Lunet.Core.ProjectNotes.Folder.ToLowerInvariant() + "/"))
        {
            _shell.State.SelectTab(WorkspaceTab.Notes);
            _notes.Load(path);
            return;
        }
        if (lower.EndsWith(".wav")) { ResourcesTab.EditWave(path); return; }
        if (ResourcesPage.IsModule(path)) { OpenModule(path); return; }
        if (ResourcesPage.IsInterface(path)) { OpenInterface(path); return; }
        if (ResourcesPage.IsVector(path)) { OpenVector(path); return; }
        if (ResourcesPage.IsAtlas(path)) { OpenAtlas(path); return; }
        if (ResourcesPage.IsPhysics(path)) { OpenPhysics(path); return; }
        if (ResourcesPage.IsComposition(path)) { OpenComposition(path); return; }
        if (ResourcesPage.IsAnimation(path)) { OpenAnimation(path); return; }
        if (ResourcesPage.IsShader(path) || ResourcesPage.IsMaterial(path)) { OpenShader(path); return; }
        if (lower.EndsWith(GeometryStudioView.Extension)) { OpenGeometry(path); return; }
        var asset = lower.EndsWith(".sprite.json") || lower.EndsWith(".sfx.json") || lower.EndsWith(".song.json") || ProjectFiles.IsMap(path)
            || lower.EndsWith(".png") || lower.EndsWith(".jpg") || lower.EndsWith(".jpeg") || lower.EndsWith(".ogg") || lower.EndsWith(".mp3")
            || lower.EndsWith(".ttf") || lower.EndsWith(".otf") || lower.EndsWith(".particles.json") || lower.StartsWith("content/data/");
        if (asset)
        {
            _shell.State.SelectTab(WorkspaceTab.Art);
            ResourcesTab.Activate(path);
            return;
        }
        if (_shell.State.Tab is not (WorkspaceTab.Code or WorkspaceTab.Game)) _shell.State.SelectTab(WorkspaceTab.Code);
        _code.Load(path);
    }

    internal async Task<bool> OpenCreatedCodeAsync(LunetProject project, string path)
    {
        if (!await _code.LoadCreatedAsync(project, path)) return false;
        if (PreviewFull) _shell.ClosePreview();
        if (_shell.State.Tab is not (WorkspaceTab.Code or WorkspaceTab.Game)) _shell.State.SelectTab(WorkspaceTab.Code);
        return true;
    }

    /// <summary>
    /// After the AI changed files: the code shows the change in the file to keep or undo (Numa-like). On a phone the AI
    /// panel steps down so the code is seen; the IA button brings the conversation back.
    /// </summary>
    public bool ReviewAiChanges(Lunet.Ai.LunetAiCheckpoint checkpoint)
    {
        if (PreviewFull) _shell.ClosePreview();
        if (_shell.State.Tab is not (WorkspaceTab.Code or WorkspaceTab.Game)) _shell.State.SelectTab(WorkspaceTab.Code);
        if (!_code.Review(checkpoint)) return false;
        if (_shell.State.Layout == ShellLayout.Compact && _shell.State.Panel == SupportPanel.Ai) _shell.State.ShowPanel(SupportPanel.None);
        return true;
    }

    /// <summary>A file or folder was renamed (to) or deleted (null): the editors' tabs follow, and the Explorer redraws.</summary>
    public void FilesMoved(string from, string? to)
    {
        _code.FilesMoved(from, to);
        _notes.FilesMoved(from, to);
        _explorer?.Fill();
    }

    private Border BottomPanel(bool showSupport)
    {
        var state = _shell.State;
        var header = new DockPanel { Margin = new Thickness(LunetTokens.Space.Xs, 0) };
        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        var full = LunetUi.IconButton(_panelFull ? LunetIcons.ChevronDown : LunetIcons.Fit, _panelFull ? "Painel menor" : "Painel em tela cheia", () => { _panelFull = !_panelFull; Rebuild(); });
        full.Name = "PanelFull";
        var close = LunetUi.IconButton(LunetIcons.Close, "Fechar painel", () =>
        {
            _panelFull = false;
            if (!_shell.ClosePreview()) state.ShowPanel(SupportPanel.None);
        });
        close.Name = "PanelClose";
        actions.Children.Add(full);
        actions.Children.Add(close);
        DockPanel.SetDock(actions, Dock.Right);
        header.Children.Add(actions);
        var problems = _shell.Game.Problems.Count > 0 ? _shell.Game.Problems.Count : _shell.LiveProblems.Count;
        var tabs = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (name, label, selected, go) in new (string, string, bool, Action)[]
        {
            ("PanelGame", "Jogo", !showSupport, () =>
            {
                if (state.Tab == WorkspaceTab.Game) state.ShowPanel(SupportPanel.None);
                else OpenPreview();
            }),
            ("PanelConsole", "Console", state.Panel == SupportPanel.Console, () => state.ShowPanel(SupportPanel.Console)),
            ("PanelProblems", problems > 0 ? $"Problemas ({problems})" : "Problemas", state.Panel == SupportPanel.Problems, () => state.ShowPanel(SupportPanel.Problems)),
        })
        {
            var b = LunetUi.Button(label, selected ? ButtonKind.Selected : ButtonKind.Ghost, null, go);
            b.Name = name; b.MinHeight = 40;
            tabs.Children.Add(b);
        }
        header.Children.Add(new ScrollViewer { Content = tabs, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Hidden, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });
        DockPanel.SetDock(header, Dock.Top);
        if (showSupport) _support.HeaderInPanel = true;
        Place(_bottomBody, [header, showSupport ? _support : _game]);
        Host(_bottomHost, _bottomBody);
        return _bottomHost;
    }

    private Control StatusBar()
    {
        var errors = _shell.LiveProblems.Count(p => p.Severity == Lunet.Compiler.DiagnosticSeverity.Error) + _shell.Game.Problems.Count;
        var warnings = _shell.LiveProblems.Count(p => p.Severity == Lunet.Compiler.DiagnosticSeverity.Warning);
        var bar = new DockPanel { Height = LunetTokens.MinTouch, Margin = new Thickness(LunetTokens.Space.Xs, 0) }; // touched with a finger: 48, not a desktop 22
        var ai = LunetUi.Button("IA", _shell.State.Panel == SupportPanel.Ai ? ButtonKind.Selected : ButtonKind.Ghost, LunetIcons.Sparkle, () => _shell.State.TogglePanel(SupportPanel.Ai));
        ai.Name = "AiButton"; ai.MinHeight = LunetTokens.MinTouch; ai.Padding = new Thickness(LunetTokens.Space.S, 0);
        DockPanel.SetDock(ai, Dock.Right);
        bar.Children.Add(ai);
        _cursor.VerticalAlignment = VerticalAlignment.Center;
        _cursor.Margin = new Thickness(LunetTokens.Space.S, 0);
        Detach(_cursor);
        DockPanel.SetDock(_cursor, Dock.Right);
        bar.Children.Add(_cursor);
        UpdateCursor();
        var problems = LunetUi.Button($"⊗ {errors}   ⚠ {warnings}", ButtonKind.Ghost, null, () => _shell.State.ShowPanel(SupportPanel.Problems));
        problems.Name = "StatusProblems"; problems.MinHeight = LunetTokens.MinTouch; problems.Padding = new Thickness(LunetTokens.Space.S, 0);
        problems.Foreground = LunetTokens.Brush(errors > 0 ? LunetTokens.Color.Danger : LunetTokens.Color.TextSecondary);
        AutomationProperties.SetName(problems, $"{errors} erros e {warnings} avisos: abrir Problemas");
        DockPanel.SetDock(problems, Dock.Left);
        bar.Children.Add(problems);
        var running = LunetUi.Text(_shell.Game.State switch
        {
            GameState.Compiling => "Compilando…",
            GameState.Running => "▶ Rodando",
            GameState.Paused => "❚❚ Pausado",
            GameState.CompileErrors => "Não compilou",
            GameState.Faulted => "Parou com erro",
            _ => "",
        }, LunetTokens.Type.Caption, LunetTokens.Color.TextSecondary);
        running.VerticalAlignment = VerticalAlignment.Center;
        bar.Children.Add(running);
        return new Border
        {
            Child = bar, Background = LunetTokens.Brush(LunetTokens.Color.Surface),
            BorderBrush = LunetTokens.Brush(LunetTokens.Color.Border), BorderThickness = new Thickness(0, 1, 0, 0),
        };
    }

    private readonly TextBlock _cursor = LunetUi.Text("", LunetTokens.Type.Caption, LunetTokens.Color.TextSecondary);

    /// <summary>Line and column of the caret in the status bar ("Ln 12, Col 8"), like VS Code's right side.</summary>
    public void UpdateCursor()
    {
        var editor = _shell.State.Tab == WorkspaceTab.Notes ? _notes : _code;
        if (editor.Surface is CodeSurface code && editor.OpenPath is not null)
        {
            var caret = code.Editor.TextArea.Caret;
            _cursor.Text = $"Ln {caret.Line}, Col {caret.Column}";
        }
        else _cursor.Text = "";
    }

    /// <summary>The status bar's text of the caret (tests).</summary>
    public string CursorText => _cursor.Text ?? "";

    private bool IsSelected(WorkspaceTab tab) => _shell.State.CodeAndGameSideBySide
        ? tab is WorkspaceTab.Code or WorkspaceTab.Game
        : _shell.State.Tab == tab || (tab == WorkspaceTab.Art && _shell.State.Tab is WorkspaceTab.Map or WorkspaceTab.Sound);

    private Control Body()
    {
        var state = _shell.State;
        if (state.CodeAndGameSideBySide)
        {
            Grid.SetColumn(_code, 0); Grid.SetColumn(_sideDivider, 1); Grid.SetColumn(_game, 2);
            Place(_sideBySide, [_code, _sideDivider, _game]);
            return _sideBySide;
        }
        Grid.SetColumn(_code, 0); Grid.SetColumn(_game, 0);
        return state.Tab switch
        {
            WorkspaceTab.Code => _code,
            WorkspaceTab.Game => _game,
            WorkspaceTab.Notes => _notes,
            _ => AssetsView(state.Tab),
        };
    }

    /// <summary>Kept for the head and tests: Rodar now lives in the top bar on every screen.</summary>
    public void PlaceRunButton() { }

    /// <summary>The Rodar/Parar button (the top bar's primary action).</summary>
    public Button? RunButton => _runButton;

    private Button? _runButton;

    private Control TopBar()
    {
        var bar = new DockPanel { Height = 56, Margin = new Thickness(LunetTokens.Space.Xxs, 0, LunetTokens.Space.Xs, 0) };
        var back = LunetUi.IconButton(LunetIcons.Back, _shell.State.Tab == WorkspaceTab.Game ? "Voltar ao editor" : "Voltar", () => _shell.Back());
        back.Name = "IdeBack";
        DockPanel.SetDock(back, Dock.Left);
        bar.Children.Add(back);
        var expanded = _shell.State.Layout == ShellLayout.Expanded;
        var explorerOpen = expanded ? !_explorerHidden : _shell.State.Panel == SupportPanel.Explorer;
        var files = LunetUi.IconButton(LunetIcons.Folder, explorerOpen ? "Fechar arquivos" : "Arquivos do jogo", () =>
        {
            if (explorerOpen) CancelFileCreation();
            if (_shell.State.Layout == ShellLayout.Expanded) { _explorerHidden = !_explorerHidden; Rebuild(); SaveIdeLayout(); }
            else _shell.State.TogglePanel(SupportPanel.Explorer);
        }, explorerOpen ? LunetTokens.Color.Primary : LunetTokens.Color.Info);
        files.Name = "ExplorerButton";
        DockPanel.SetDock(files, Dock.Left);
        bar.Children.Add(files);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = LunetTokens.Space.Xxs, VerticalAlignment = VerticalAlignment.Center };
        var running = _shell.Game.State is GameState.Running or GameState.Paused;
        // A phone has room for the ▶ icon only (the name is for the screen reader); a wide screen shows the label.
        Button run = expanded
            ? (running ? LunetUi.Button("Parar", ButtonKind.Secondary, LunetIcons.Stop, () => _shell.StopGame())
                       : LunetUi.Button("Rodar", ButtonKind.Primary, LunetIcons.Play, () => _ = _shell.RunGame()))
            : LunetUi.IconButton(running ? LunetIcons.Stop : LunetIcons.Play, running ? "Parar" : "Rodar",
                () => { if (running) _shell.StopGame(); else _ = _shell.RunGame(); }, running ? LunetTokens.Color.Danger : LunetTokens.Color.Primary);
        run.Name = "RunButton";
        run.IsEnabled = _shell.Game.State != GameState.Compiling;
        _runButton = run;
        // The magnifier on a wide screen: go to a file by name (Quick Open, Ctrl+P).
        // A phone keeps four buttons (owner, 27/11); there the Explorer's search finds files by name too.
        if (expanded)
        {
            var find = LunetUi.IconButton(LunetIcons.Search, "Ir para arquivo", () => _shell.QuickOpen());
            find.Name = "QuickOpenButton";
            actions.Children.Add(find);
        }
        actions.Children.Add(run);
        var more = LunetUi.IconButton(LunetIcons.More, "Mais: comandos, painéis, Git, APK", () => _shell.State.TogglePanel(SupportPanel.More),
            _shell.State.Panel == SupportPanel.More ? LunetTokens.Color.Primary : LunetTokens.Color.TextPrimary);
        more.Name = "PanelsButton";
        actions.Children.Add(more);
        DockPanel.SetDock(actions, Dock.Right);
        bar.Children.Add(actions);
        _title.Margin = new Thickness(0);
        Detach(_title);
        bar.Children.Add(new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(LunetTokens.Space.Xxs, 0), Children = { _title } });
        return new Border
        {
            Child = bar, Background = LunetTokens.Brush(LunetTokens.Color.Surface),
            BorderBrush = LunetTokens.Brush(LunetTokens.Color.Border), BorderThickness = new Thickness(0, 0, 0, 1),
        };
    }

    private ResourcesPage? _resources;
    private Control? _entered;

    /// <summary>Recursos: the game's art, maps, sounds, effects, data and fonts in one place (see <see cref="ResourcesPage"/>).</summary>
    public ResourcesPage ResourcesTab => _resources ??= new ResourcesPage(_shell, this);

    /// <summary>Opens Recursos even when the project has no assets yet (empty create/import state).</summary>
    public void OpenResources()
    {
        if (_studio is not null) CloseStudio();
        LeaveExplorerDrawer();
        if (_shell.State.Tab != WorkspaceTab.Art) _shell.State.SelectTab(WorkspaceTab.Art);
        else Rebuild();
    }

    /// <summary>Opens Notas even when Notes/ is empty (empty state with Nova nota).</summary>
    public void OpenNotes()
    {
        if (_studio is not null) CloseStudio();
        LeaveExplorerDrawer();
        if (_shell.State.Tab != WorkspaceTab.Notes) _shell.State.SelectTab(WorkspaceTab.Notes);
        else Rebuild();
    }

    /// <summary>Creates the first (or next) note and opens it in Notas.</summary>
    public void NewNote()
    {
        OpenNotes();
        _notes.NewNote();
    }

    /// <summary>Opens Recursos and starts the existing import picker.</summary>
    public void BeginResourceImport()
    {
        OpenResources();
        // Rebuild from SelectTab attaches the page; post so TopLevel is available for the picker.
        Avalonia.Threading.Dispatcher.UIThread.Post(() => ResourcesTab.BeginImport(), Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void LeaveExplorerDrawer()
    {
        if (_shell.State.Layout == ShellLayout.Compact && _shell.State.Panel == SupportPanel.Explorer)
            _shell.State.ShowPanel(SupportPanel.None);
    }

    private void GoToWorkspaceTab(WorkspaceTab tab)
    {
        if (_studio is not null) CloseStudio();
        LeaveExplorerDrawer();
        if (tab == WorkspaceTab.Game)
        {
            if (_shell.State.Tab != WorkspaceTab.Game || !_panelFull) OpenPreview();
            return;
        }
        if (_shell.State.Tab == WorkspaceTab.Game && tab == WorkspaceTab.Code)
        {
            _shell.State.ClosePreview();
            return;
        }
        _shell.State.SelectTab(tab);
    }

    private Control WorkspaceTabBar()
    {
        var bar = new Avalonia.Controls.Primitives.UniformGrid { Rows = 1, Columns = Tabs.Length, Name = "WorkspaceTabs" };
        foreach (var (tab, icon, label) in Tabs)
        {
            var destination = tab;
            var b = LunetUi.Tab(icon, label, IsSelected(destination), () => GoToWorkspaceTab(destination));
            b.Name = "WorkspaceTab" + destination;
            b.MinHeight = LunetTokens.MinTouch;
            bar.Children.Add(b);
        }
        return new Border
        {
            Child = bar, Name = "WorkspaceTabBar",
            Background = LunetTokens.Brush(LunetTokens.Color.Surface),
            BorderBrush = LunetTokens.Brush(LunetTokens.Color.Border), BorderThickness = new Thickness(0, 1, 0, 0),
        };
    }

    private Control AssetsView(WorkspaceTab tab)
    {
        // Rebuild when the project's files change (a Studio may have added one). Same files → keep the page even if a
        // panel opened over it or a Studio temporarily replaced Content (LUNET-549: Parent alone is not enough).
        var key = _shell.Workspace.Project is { } project
            ? project.Name + "\n" + string.Join("\n", _shell.Workspace.Files()) : null;
        if (_resources is not null && key is not null && key == _resourcesKey) return _resources;
        if (_resources is not null) Detach(_resources);
        _resources = new ResourcesPage(_shell, this);
        _resourcesKey = key;
        return _resources;
    }

    private string? _resourcesKey;

    private static void Detach(Control c)
    {
        switch (c.Parent)
        {
            case Panel p: p.Children.Remove(c); break;
            case Decorator d: d.Child = null; break;
            case ContentControl cc: cc.Content = null; break;
        }
    }
}
