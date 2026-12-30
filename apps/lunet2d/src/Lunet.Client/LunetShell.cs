using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Lunet.Client.Shell;
using Lunet.Client.Ui;
using Lunet.Client.Views;
using Lunet.Host;

namespace Lunet.Client;

/// <summary>
/// The Lunet shell (ADR 0013): one Avalonia control that is the whole app on every head (desktop now, Android next).
/// Three fixed levels — Home, the workspace of a game, and support panels — driven by <see cref="ShellState"/>.
/// </summary>
public sealed class LunetShell : UserControl
{
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(16) };
    private readonly System.Diagnostics.Stopwatch _clock = new();
    private readonly HomeView _home;
    private readonly DockPanel _shellRoot = new() { Name = "ShellRoot" };
    private readonly ErrorBannerView _errorBanner;
    private Control? _page;
    // Latency (LUNET-549): the Workspace (editor, panels, Explorer) is built on first use, not at start;
    // it was about two thirds of the shell constructor, paid even when the person stays on Home.
    private WorkspaceView? _workspaceViewOrNull;
    private WorkspaceView _workspaceView => _workspaceViewOrNull ??= new WorkspaceView(this);
    private double _lastTick;
    private WorkspaceTab _visibleWorkspaceTab;

    public LunetShell(string projectsRoot) : this(new Lunet.Core.ProjectStore(projectsRoot), projectsRoot) { }

    public LunetShell(Lunet.Core.ProjectStore store, string projectsRoot)
    {
        Workspace = new WorkspaceSession(store, projectsRoot);
        Debug = new DebugController(Workspace);
        Breakpoints = new BreakpointStore();
        // Always a real disk folder (Android: FilesDir/Projects even when Store is SAF) — Git clone staging.
        DiskAppRoot = Path.GetFullPath(projectsRoot);
        RecoveryPath = Path.Combine(projectsRoot, ".lunet", "drafts");
        SafetyCopiesPath = Path.Combine(projectsRoot, ".lunet", "safety-copies");
        LearningProgressPath = Path.Combine(projectsRoot, ".lunet", "learning", "progress.json");
        LauncherPreferencesPath = Path.Combine(projectsRoot, ".lunet", "launcher-preferences.json");
        LibraryPath = Path.Combine(projectsRoot, ".lunet", "library");
        GitAccountPath = Path.Combine(projectsRoot, ".lunet", "git-account.json");
        StudioWorkspacePath = Path.Combine(projectsRoot, ".lunet", "studio");
        _settingsPath = Path.Combine(projectsRoot, ".lunet", "settings.json");
        Methods = new MethodCatalog(Path.Combine(projectsRoot, ".lunet", "metodos.json"));
        Game = new GameSession(Workspace);
        Notifications = new ShellNotifications();
        _errorBanner = new ErrorBannerView(Notifications);
        _home = new HomeView(this);
        Background = LunetTokens.Brush(LunetTokens.Color.Background);
        FontFamily = LunetTokens.UiFont;

        State.Changed += Render;
        Game.StateChanged += () =>
        {
            if (State.Level != ShellLevel.Workspace) return;
            _workspaceView.RefreshTopBar();
            if (State.Panel != SupportPanel.None) _workspaceView.Support.Refresh();
        };
        Game.Log += line => Avalonia.Threading.Dispatcher.UIThread.Post(() => (_workspaceViewOrNull ?? _workspaceView).Support.Append(line));
        _timer.Tick += (_, _) => TickGame();
        // A finger lifted on a text field asks for the keyboard explicitly (after focus has settled on it).
        // Only a tap on the field itself: a key of the code bar or its ⌄ (which closes the keyboard) keep their meaning.
        // A finger that dragged was scrolling: it never asks for the keyboard (owner, 27/11: scrolling the code kept
        // opening it). The press is recorded first, before any control can handle it.
        AddHandler(PointerPressedEvent, (_, e) => TouchTap.Press(e), Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, (_, e) => TouchTap.Release(e), Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerCaptureLostEvent, (_, e) => { if (e.Pointer.Captured is null) TouchTap.Cancel(e.Pointer); }, Avalonia.Interactivity.RoutingStrategies.Bubble, handledEventsToo: true);
        AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (e.Pointer.Type == PointerType.Mouse || e.Source is not Visual tapped ) return;
            if (_workspaceViewOrNull?.Code.Surface is CodeSurface { } code && code.BreakpointMargin.Contains(e)) return;
            if (TouchTap.Moved(e)) return;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => RequestKeyboardForFocus(tapped));
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        DockPanel.SetDock(_errorBanner, Dock.Top);
        _shellRoot.Children.Add(_errorBanner);
        ShowPage(_home);
        Content = _shellRoot;
    }

    /// <summary>
    /// Asks the system keyboard for the focused text field, if any (a TextBox that can be written, or the code editor
    /// with the system keyboard on). Called after a tap; the head turns it into an explicit request, which Android
    /// honours even after Back closed the keyboard.
    /// </summary>
    public bool RequestKeyboardForFocus(Visual? tapped = null)
    {
        if (TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() is not InputElement focused) return false;
        if (tapped is not null && !ReferenceEquals(tapped, focused) && !(focused is Visual f && f.IsVisualAncestorOf(tapped))) return false;
        var field = focused is TextBox { IsReadOnly: false } || focused is AvaloniaEdit.Editing.TextArea { IsReadOnly: false };
        if (!field || !InputMethod.GetIsInputMethodEnabled(focused)) return false;
        KeyboardRequests++;
        SystemKeyboard?.Invoke(true);
        return true;
    }

    /// <summary>How many times a tap asked for the keyboard (tests).</summary>
    public int KeyboardRequests { get; private set; }

    public WorkspaceSession Workspace { get; }

    /// <summary>Depurador embutido da casca (L3c-2 / LUN-R05) — sessão em thread dedicada.</summary>
    public DebugController Debug { get; }

    /// <summary>Breakpoints da margem do editor (autoridade por arquivo; persistem em <c>.lunet/breakpoints.json</c>).</summary>
    public BreakpointStore Breakpoints { get; }

    /// <summary>
    /// Pasta interna em disco do app (ctor <c>projectsRoot</c>). No Android continua sendo
    /// <c>FilesDir/Projects</c> mesmo quando a lista de jogos vem de SAF — staging do clone Git.
    /// </summary>
    public string DiskAppRoot { get; }

    public string RecoveryPath { get; set; }

    /// <summary>
    /// Local folder for "Salvar cópia…" after a failed save: verified writes of the in-memory buffer that never
    /// replace the open document path.
    /// </summary>
    public string SafetyCopiesPath { get; set; }

    /// <summary>Global error banner (open/save/draft failures). Persistent until Fechar or an action clears it.</summary>
    public ShellNotifications Notifications { get; }

    /// <summary>The banner control hosted above Home and the workspace (tests).</summary>
    public ErrorBannerView ErrorBanner => _errorBanner;

    /// <summary>
    /// Pinned and recent games (by GameId) — the single authority shared with the previous screens
    /// (<see cref="Lunet.Core.LauncherPreferences"/>); the Android head points it at FilesDir/launcher-preferences.json.
    /// </summary>
    public string LauncherPreferencesPath { get; set; }

    /// <summary>The launcher preferences, or null when the file is damaged (it is never overwritten then).</summary>
    public Lunet.Core.LauncherPreferences? LauncherPreferences()
    {
        try
        {
            var prefs = new Lunet.Core.LauncherPreferences(LauncherPreferencesPath);
            // G14: a file from an earlier Home keeps pins and the last game by name; the first read in this shell
            // moves them to GameIds (names matching no game are kept), as the previous screens did on start.
            if (_preferencesUpgradedFor != LauncherPreferencesPath)
            {
                prefs.UpgradeProjectReferences(Lunet.Core.LauncherProjectCatalog.Scan(Workspace.Store));
                _preferencesUpgradedFor = LauncherPreferencesPath;
            }
            return prefs;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException) { return null; }
    }

    private string? _preferencesUpgradedFor;

    /// <summary>
    /// Where Aprender keeps the student's declared progress. The Android head points it at the file the previous screens
    /// use (FilesDir/learning/progress.json), so progress carries over; elsewhere it lives beside the games.
    /// </summary>
    public string LearningProgressPath { get; set; }

    /// <summary>The settings file (Ajustes); the Android head points it at the previous screens' settings.json.</summary>
    public string SettingsPath
    {
        get => _settingsPath;
        set { _settingsPath = value; _settings = null; ApplySettings(); }
    }
    private string _settingsPath;
    private Lunet.Core.EditorSettings? _settings;

    /// <summary>The current settings (read once from <see cref="SettingsPath"/>; defaults when the file is missing or broken).</summary>
    public Lunet.Core.EditorSettings Settings
    {
        get
        {
            if (_settings is not null) return _settings;
            try { _settings = new Lunet.Core.SettingsStore(_settingsPath).Load(); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { _settings = new Lunet.Core.EditorSettings(); }
            return _settings;
        }
    }

    /// <summary>Saves the settings (verified write) and applies them now. Throws when the file cannot be written.</summary>
    public void SaveSettings(Lunet.Core.EditorSettings settings)
    {
        new Lunet.Core.SettingsStore(_settingsPath).Save(settings);
        _settings = settings;
        ApplySettings();
    }

    /// <summary>Keeps the screen on (true) or lets it sleep; set by the Android head, null elsewhere.</summary>
    public Action<bool>? KeepScreenOn { get; set; }

    /// <summary>Applies the settings to what is open: the code editor and the screen.</summary>
    public void ApplySettings()
    {
        if (_workspaceViewOrNull?.Code.Surface is CodeSurface code) code.Apply(Settings);
        KeepScreenOn?.Invoke(Settings.KeepScreenOn);
    }

    /// <summary>Plays a WAV (the sound Studio); set by the Android head, null (silent) elsewhere.</summary>
    public Action<byte[]>? PlaySound { get; set; }

    /// <summary>Plays a staged WAV file. Returning true transfers deletion of the file to the host.</summary>
    public Func<string, bool>? TryPlayPreparedWav { get; set; }
    public Action? StopSound { get; set; }
    public Func<bool>? IsSoundPlaying { get; set; }

    /// <summary>Plays a game full screen (P4); the Android head runs it in its own process. Null: it runs in the workspace.</summary>
    public Action<string>? PlayGame { get; set; }

    /// <summary>The Biblioteca's folder; the Android head points it at the previous screen's (FilesDir/Library).</summary>
    public string LibraryPath { get; set; }

    /// <summary>The standalone Studios' folder (Home → Studios: creations without a game); the Android head points it
    /// at the previous screens' FilesDir/StudioWorkspace, so drafts carry over.</summary>
    public string StudioWorkspacePath { get; set; }

    /// <summary>Who signs versions and the token for sending/receiving (the app's private storage; the Android head
    /// points it at the previous screens' FilesDir/git-account.json, so the account carries over).</summary>
    public string GitAccountPath { get; set; } = "";

    /// <summary>
    /// Optional platform secret vault (LUN-R39). Desktop wires DPAPI/Keychain/libsecret or a session vault;
    /// Android leaves this null for Git (token still in the private account file) and uses Keystore only for AI.
    /// </summary>
    public Lunet.Core.ISecretVault? SecretVault { get; set; }

    /// <summary>True when the head keeps secrets in the OS vault (DPAPI, Keychain, Secret Service or Android Keystore).</summary>
    public bool SecretsPersistInOsVault { get; set; }

    /// <summary>True when secrets live only in memory for this session.</summary>
    public bool SecretsAreSessionOnly => SecretVault is not null && !SecretsPersistInOsVault;

    /// <summary>True when the AI key is kept in a persistent vault (OS vault or Android Keystore).</summary>
    public bool AiKeyPersistsSecurely => AiHost is { } host && !host.Store.SecretsAreSessionOnly;

    private (string Path, Lunet.Core.ISecretVault? Vault, bool Persist, Lunet.Core.GitAccountStore Store)? _gitAccounts;

    /// <summary>The Git account store wired to the shell's vault (LUN-R39).</summary>
    public Lunet.Core.GitAccountStore GitAccounts()
    {
        if (_gitAccounts is { } c && c.Path == GitAccountPath && ReferenceEquals(c.Vault, SecretVault) && c.Persist == SecretsPersistInOsVault)
            return c.Store;
        var store = new Lunet.Core.GitAccountStore(GitAccountPath, SecretVault, SecretsPersistInOsVault);
        _gitAccounts = (GitAccountPath, SecretVault, SecretsPersistInOsVault, store);
        return store;
    }

    /// <summary>Loads the Git account; throws when the vault cannot be read.</summary>
    public Lunet.Core.GitAccount LoadGitAccount() => GitAccounts().Load();

    /// <summary>Saves the Git account; the token goes to <see cref="SecretVault"/> when wired.</summary>
    public void SaveGitAccount(Lunet.Core.GitAccount account) => GitAccounts().Save(account);

    /// <summary>Packs and signs a game's APK on the device (P5): the Android head gives the runtime template and the
    /// device key (Android Keystore). Input: the project and its files (game/Game.dll, game/Content/…, game/Assets/…).
    /// Returns the APK plus the public signer fingerprint (LUN-R16). Null where an APK cannot be made (desktop).</summary>
    public Func<Lunet.Core.LunetProject, IReadOnlyDictionary<string, byte[]>, Lunet.Core.GameApkBuildResult>? PackageGameApk { get; set; }

    /// <summary>
    /// Optional opener for packaged Android assets (e.g. <c>licenses/SharpGLTF/LICENSE.txt</c>) used when
    /// collecting <c>game/THIRD-PARTY.txt</c> (LUN-R15). Null on desktop/headless.
    /// </summary>
    public Lunet.Core.AndroidAssetOpener? AndroidAssets { get; set; }

    /// <summary>How Versões talks to a remote (HTTP by default; tests use a local git).</summary>
    public Func<string, Lunet.Core.GitAccount, Lunet.Git.IGitTransport> GitTransport { get; set; } =
        (url, account) => new Lunet.Git.HttpGitTransport(url, account.Username.Length > 0 ? account.Username : null, account.Token.Length > 0 ? account.Token : null);
    public ShellState State { get; } = new();
    public GameSession Game { get; }
    public HomeView Home => _home;
    public WorkspaceView WorkspaceView => _workspaceView;

    /// <summary>The "Métodos" catalog of the Lunet keyboard (API + the game's members + usage history).</summary>
    public MethodCatalog Methods { get; }

    private bool _hardwareKeyboard;

    /// <summary>A physical keyboard is attached: it has its own symbols, so the code bar steps aside (the head sets it).</summary>
    public bool HardwareKeyboard
    {
        get => _hardwareKeyboard;
        set { if (_hardwareKeyboard == value) return; _hardwareKeyboard = value; if (Workspace.Project is not null) _workspaceView.Code.UpdateKeyboard(); }
    }

    /// <summary>The last message the shell had to tell you (a failed save, a failed open); also in the Console.</summary>
    public string? LastReport { get; private set; }

    /// <summary>
    /// Opens a screen the shell does not serve yet (the Android head routes it to the current screens, over the same
    /// projects). Null on heads that have no such screens: the shell then hides those destinations.
    /// </summary>
    public Action<string, string?>? OpenRoute
    {
        get => _openRoute;
        set { _openRoute = value; _home.Build(); }
    }
    private Action<string, string?>? _openRoute;

    /// <summary>Destinations of the Home served by <see cref="OpenRoute"/> (route, label, icon).</summary>
    public static readonly IReadOnlyList<(string Route, string Label, string Icon)> HomeRoutes =
    [
        ("play", "Jogar", Ui.LunetIcons.Play), ("studios", "Studios", Ui.LunetIcons.Art), ("learn", "Aprender", Ui.LunetIcons.Notes),
        ("library", "Biblioteca", Ui.LunetIcons.Folder), ("explore", "Explorar", Ui.LunetIcons.Map), ("settings", "Ajustes", Ui.LunetIcons.Speed),
    ];

    /// <summary>Back from a routed screen: re-read the games (and the open documents, when not edited here).</summary>
    public void ReturnedFromRoute()
    {
        _settings = null; // the previous screens write the same settings.json
        ApplySettings();
        _home.Refresh();
        if (State.Level == ShellLevel.Workspace && Workspace.Project is not null && State.Project is { } name)
        {
            if (!Workspace.Projects().Contains(name)) { State.GoHome(); return; }
            Workspace.Open(name);
            _workspaceView.ReloadFromDisk();
        }
    }

    /// <summary>The optional paired connection to the Ecosystem on this device (Android); null hides it (NN-003).</summary>
    public Views.EcosystemConnection? EcosystemConnection { get; set; }

    /// <summary>The chosen projects folder (Android: SAF); null hides Ajustes → Pasta de projetos.</summary>
    public Views.ProjectFolderHost? ProjectFolder { get; set; }

    /// <summary>The AI settings, key vault and history the head provides (M7); null hides the AI.</summary>
    public AiHost? AiHost { get; set; }

    /// <summary>Opens the command palette (M3) with an optional prefix ("@", ":", "#", "/").</summary>
    /// <summary>Quick Open: go to any file of the game by name (Ctrl+P, the magnifier in the top bar).</summary>
    public void QuickOpen()
    {
        if (State.Level != ShellLevel.Workspace) return;
        State.ShowPanel(SupportPanel.Commands);
        _workspaceView.Support.Palette.OpenFiles();
    }

    public void OpenPalette(string query = "")
    {
        if (State.Level != ShellLevel.Workspace) return;
        State.ShowPanel(SupportPanel.Commands);
        _workspaceView.Support.Palette.Open(query);
    }

    public void Report(string message)
    {
        LastReport = message;
        _workspaceView.Support.Append(message);
    }

    /// <summary>Reports to the Console and keeps the failure visible on the global error banner.</summary>
    public void ReportError(string kind, string title, string detail, params ShellNotificationAction[] actions)
    {
        Report(title + (detail.Length > 0 ? ": " + detail : ""));
        Notifications.Publish(kind, title, detail, actions);
    }

    /// <summary>Swaps the page under the persistent error banner (Home ↔ workspace).</summary>
    private void ShowPage(Control page)
    {
        if (ReferenceEquals(_page, page)) return;
        if (_page is not null) _shellRoot.Children.Remove(_page);
        _page = page;
        _shellRoot.Children.Add(page);
    }

    /// <summary>
    /// The Roslyn analyzer of the open game (errors while typing, completions, signatures — LUNET-536 M1), loaded
    /// with all its .cs files when the game opens. Runs off the UI thread.
    /// </summary>
    public Lunet.Editor.EditorAssistant? Assistant { get; private set; }

    /// <summary>The analyzer's errors and warnings for the open code file (empty while none).</summary>
    public IReadOnlyList<Lunet.Compiler.LunetDiagnostic> LiveProblems { get; private set; } = [];

    /// <summary>Called by the code editor after each analysis; refreshes the top bar and an open Problemas panel.</summary>
    public void SetLiveProblems(IReadOnlyList<Lunet.Compiler.LunetDiagnostic> problems)
    {
        if (LiveProblems.SequenceEqual(problems)) return;
        var previous = LiveProblems;
        LiveProblems = problems.Where(p => p.Severity != Lunet.Compiler.DiagnosticSeverity.Info).ToArray();
        if (State.Panel == SupportPanel.Problems) _workspaceView.Support.Refresh();
        if (previous.Count != LiveProblems.Count
            || previous.Count(p => p.Severity == Lunet.Compiler.DiagnosticSeverity.Error)
                != LiveProblems.Count(p => p.Severity == Lunet.Compiler.DiagnosticSeverity.Error))
            _workspaceView.RefreshTopBar();
    }

    public void OpenProject(string name)
    {
        if (!_workspaceView.SaveAll()) return;
        StopGame();
        Debug.Reset();
        Breakpoints.Clear();
        _home.Forget(name); // it may change while open: the Home re-reads its edit time on return
        try { Workspace.Open(name); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Lunet.Core.ProjectException)
        {
            ReportError(
                ShellNotifications.KindOpen,
                "Não foi possível abrir o jogo",
                ex.Message,
                new ShellNotificationAction("Tentar de novo", () => OpenProject(name), "ErrorBannerRetry"));
            return;
        }
        Notifications.Dismiss();
        try { LauncherPreferences()?.MarkOpenedProject(name, Workspace.Project!.Manifest.GameId); } // recents, as the previous screens
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException) { }
        Assistant = new Lunet.Editor.EditorAssistant(new Lunet.Compiler.LoadedAssembliesReferenceProvider(
            typeof(Lunet.Game).Assembly, typeof(Lunet.Networking.NetworkSession).Assembly));
        LiveProblems = [];
        var project = Workspace.Project!;
        Breakpoints.Bind(project);
        _workspaceView.Code.SyncBreakpointsToDebugger();
        _ = Assistant.LoadProjectAsync(ReadEditorSources(project));
        State.OpenProject(name);
        _ = DocsLibrary.WarmUpAsync(); // after the game opens, never on the cold start path
        _workspaceView.Load();
        ApplySettings();
        CompileWarmUp = WarmUpCompiler(project);
    }

    /// <summary>
    /// Latency (LUNET-549): the first ▶ of a game paid for loading and JIT-compiling Roslyn (about 1 s on a desktop,
    /// several on a phone). Shortly after the game opens, it is compiled once in the background; ▶ then finds the
    /// result cached, or recompiles only what changed. Errors here are ignored: ▶ reports them as usual.
    /// </summary>
    public Task CompileWarmUp { get; private set; } = Task.CompletedTask;

    /// <summary>Delay before the background compile, so it never competes with the game's first frames.</summary>
    public static TimeSpan CompileWarmUpDelay { get; set; } = TimeSpan.FromSeconds(1.5);

    private Task WarmUpCompiler(Lunet.Core.LunetProject project) => Task.Run(async () =>
    {
        await Task.Delay(CompileWarmUpDelay);
        if (!ReferenceEquals(Workspace.Project, project) || Game.State == GameState.Compiling) return;
        try { Workspace.Compile(project); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Lunet.Core.ProjectException or InvalidOperationException) { }
    });

    private static IEnumerable<(string Path, string Text)> ReadEditorSources(Lunet.Core.LunetProject project)
    {
        foreach (var file in project.ListFiles())
            if (file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
                yield return (file, project.ReadText(file));
    }

    /// <summary>Creates "Jogo-N" (the first free number) from the blank template and opens it.</summary>
    public void CreateProject() => CreateProject(NextProjectName(), Lunet.Core.ProjectTemplate.Blank, "landscape");

    /// <summary>The first free "Jogo-N", the name a new game gets unless the person types another.</summary>
    public string NextProjectName()
    {
        var existing = Workspace.Projects().ToHashSet(StringComparer.CurrentCultureIgnoreCase);
        var n = existing.Count + 1;
        while (existing.Contains($"Jogo-{n}")) n++;
        return $"Jogo-{n}";
    }

    /// <summary>Creates a game with a name, a starting template and an orientation, and opens it.</summary>
    public void CreateProject(string name, Lunet.Core.ProjectTemplate template, string orientation)
    {
        if (!_workspaceView.SaveAll()) return;
        var project = Workspace.Create(name, template, orientation);
        _home.Refresh();
        OpenProject(project.Name);
    }

    /// <summary>Renames a game (its APK identity stays, so an installed copy keeps updating).</summary>
    public string RenameProject(string name, string newName)
    {
        var project = Workspace.Store.Rename(name, newName);
        _home.Refresh();
        return project.Name;
    }

    /// <summary>Copies a game into a new one with its own identity; returns the copy's name.</summary>
    public string DuplicateProject(string name)
    {
        var project = Workspace.Store.Duplicate(name);
        _home.Refresh();
        return project.Name;
    }

    /// <summary>Moves a game to the trash (undoable); returns the trash entry.</summary>
    public Lunet.Core.TrashedProject DeleteProject(string name)
    {
        var trashed = Workspace.Store.MoveToTrash(name);
        _home.Refresh();
        return trashed;
    }

    /// <summary>Brings a game back from the trash; returns its name (a free variant when the name was taken meanwhile).</summary>
    public string RestoreProject(string trashId)
    {
        var project = Workspace.Store.Restore(trashId);
        _home.Refresh();
        return project.Name;
    }

    /// <summary>
    /// Writes a game as a ZIP (the same format as the previous screens and the importer).
    /// The open game (documents + Studios via <see cref="ISaveable"/>) is saved first; a failed save blocks the
    /// export (nothing is written), shows the global error banner, and throws a clear pt-BR message.
    /// </summary>
    public void ExportProjectZip(string name, Stream destination)
    {
        if (SaveBeforeExportingZip(name) is { } blocked) throw new Lunet.Core.ProjectException(blocked);
        WriteProjectZip(name, destination);
    }

    /// <summary>Saves the open game before its ZIP is written (UI thread). Returns the block message, or null.</summary>
    internal string? SaveBeforeExportingZip(string name) => State.Project == name ? SaveBeforeExport() : null;

    /// <summary>Writes the ZIP of what is on disk; call <see cref="SaveBeforeExportingZip"/> first.</summary>
    internal void WriteProjectZip(string name, Stream destination) => Workspace.Store.Open(name).ExportZip(destination);

    /// <summary>
    /// Saves documents and Studios (<see cref="ISaveable"/>) before anything is generated. On failure the global
    /// banner shows why, keeping the save actions already offered, and the block message is returned.
    /// </summary>
    internal string? SaveBeforeExport(Control? displacedStudio = null)
    {
        var before = Notifications.Current;
        var saved = TrySaveAll();
        var failed = LastSaveFailurePath;
        if (displacedStudio is ISaveable studio && !SaveStudio(displacedStudio))
        {
            saved = false;
            failed ??= studio.DocumentPath;
        }
        if (saved) return null;

        var message = ExportSaveGuard.BlockedMessage(failed);
        var current = Notifications.Current;
        var saveError = current is { Kind: ShellNotifications.KindSave } && !ReferenceEquals(current, before) ? current : null;
        var detail = saveError is null ? message : message + " " + saveError.Detail;
        var editor = _workspaceViewOrNull is { } workspace && failed is not null
            ? new[] { workspace.Code, workspace.Notes }.FirstOrDefault(e => e.OpenPath == failed)
            : null;
        ShellNotificationAction[] actions = editor is null
            ? []
            : [new ShellNotificationAction("Salvar cópia…", () => editor.SaveSafetyCopy(), "ErrorBannerSaveCopy")];
        ReportError(ShellNotifications.KindSave, "Não foi possível salvar", detail, actions);
        return message;
    }

    /// <summary>Imports a game from a ZIP; a name already used gets a suffix. Returns the new game's name.</summary>
    public string ImportProjectZip(Stream source)
    {
        var project = Workspace.Store.ImportZip(source);
        Avalonia.Threading.Dispatcher.UIThread.Post(_home.Refresh);
        return Path.GetFileName(project.Files.Location.TrimEnd('/', Path.DirectorySeparatorChar));
    }

    /// <summary>
    /// Clones a Lunet Git repository into the projects folder (Home → Clonar do Git…). Uses the saved
    /// <see cref="Lunet.Core.GitAccount"/> unless <paramref name="account"/> is given; does not change how secrets are stored.
    /// On SAF (no disk path), stages under <see cref="DiskAppRoot"/> and installs into the chosen folder.
    /// On success opens the project. Failures are published on <see cref="Notifications"/> (never silent).
    /// </summary>
    public async Task<Shell.ProjectCloneService.Result> CloneProjectAsync(
        string url,
        string? folderName = null,
        Lunet.Core.GitAccount? account = null,
        IProgress<string>? progress = null,
        CancellationToken cancellation = default)
    {
        Shell.ProjectCloneService.Result result;
        try
        {
            var credentials = account ?? LoadGitAccount();
            var store = Workspace.Store;
            var transport = GitTransport;
            // Off the UI thread: unpacking and the verified copy into a SAF folder can take long.
            result = await Task.Run(() => Shell.ProjectCloneService.CloneAsync(
                url,
                store,
                DiskAppRoot,
                folderName,
                credentials,
                transport,
                progress,
                cancellation), cancellation).ConfigureAwait(true);
        }
        catch (Exception ex) when (!cancellation.IsCancellationRequested)
        {
            // Cancelar is the person's own choice: only the form says so.
            ReportCloneError(ex);
            throw;
        }
        if (Notifications.Current?.Kind == ShellNotifications.KindClone) Notifications.Dismiss();
        _home.Refresh();
        OpenProject(result.ProjectName);
        if (result.InstalledIntoChosenFolder)
            Report($"Projeto \"{result.ProjectName}\" clonado na pasta de projetos escolhida.");
        return result;
    }

    /// <summary>Keeps a clone failure visible on the global error banner.</summary>
    public void ReportCloneError(Exception error) =>
        ReportError(ShellNotifications.KindClone, "Não foi possível clonar", Shell.ProjectCloneService.DescribeError(error));

    /// <summary>Erases a game from the trash for good.</summary>
    public void PurgeProject(string trashId)
    {
        Workspace.Store.Purge(trashId);
        _home.Refresh();
    }

    /// <summary>Back to the Home. Saving and stopping happen in <see cref="Render"/>, so every way back (button, Back, Esc) does it.</summary>
    public void GoHome() { if (TrySaveAll()) State.GoHome(); }

    /// <summary>Abre o painel Depurador e inicia a sessão se nenhuma estiver ativa.</summary>
    public void OpenDebug()
    {
        if (State.Level != ShellLevel.Workspace) return;
        State.ShowPanel(SupportPanel.Debug);
        if (!Debug.IsActive) _ = StartDebug();
    }

    /// <summary>Salva o código aberto e inicia a depuração sem bloquear a UI.</summary>
    public Task<bool> StartDebug()
    {
        if (State.Level != ShellLevel.Workspace || !TrySaveAll()) return Task.FromResult(false);
        _workspaceView.Code.SyncBreakpointsToDebugger();
        return Debug.StartAsync();
    }

    /// <summary>
    /// Plays a game: full screen on its own (Android: the head's <see cref="PlayGame"/>), else running in the
    /// workspace. The one path for the Jogar grid and the Home's menu.
    /// </summary>
    public void Play(string name)
    {
        if (PlayGame is { } play) { play(name); return; }
        OpenProject(name);
        _ = RunGame();
    }

    public async Task RunGame()
    {
        if (State.Level != ShellLevel.Workspace || Workspace.Project is not { } project || Game.State == GameState.Compiling) return;
        // Ajustes: "Formatar o código ao rodar" (the same option as the previous screens).
        if (Settings.FormatOnRun && _workspaceView.Code.Surface is CodeSurface code && _workspaceView.Code.OpenPath?.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) == true)
        {
            var formatted = Lunet.Editor.CodeFormatter.Format(code.Text);
            if (formatted != code.Text) code.Replace(0, code.Text.Length, formatted, Math.Min(code.Caret, formatted.Length));
        }
        if (!_workspaceView.SaveAll()) return;
        _workspaceView.Code.HideKeyboard();
        SystemKeyboard?.Invoke(false);
        _timer.Stop();
        var (w, h) = project.Manifest.Orientation == "landscape" ? (640, 360) : (360, 640);
        var selectedFactory = Game.GpuFactory ?? (project.Manifest.GraphicsBackend == "wgpu" ? Game.WgpuFactory : null);
        bool ran = selectedFactory is { } factory
            ? await Game.RunOnGpuAsync(factory, project, _workspaceView.OpenPreview)
            : Game.Run(w, h);
        if (State.Level != ShellLevel.Workspace || !ReferenceEquals(Workspace.Project, project)) return;
        if (!ran)
        {
            if (Game.State is GameState.CompileErrors or GameState.Faulted) State.ShowPanel(SupportPanel.Problems);
            return;
        }
        if (Game.Gpu is not null) return;
        _workspaceView.OpenPreview();
        _lastTick = 0;
        _clock.Restart();
        _timer.Start();
        TickGame(1 / 60.0);
    }

    public bool ClosePreview()
    {
        if (State.Level != ShellLevel.Workspace || State.Tab != WorkspaceTab.Game) return false;
        if (Game.State != GameState.Faulted) StopGame();
        return State.ClosePreview();
    }

    public void StopGame()
    {
        _timer.Stop();
        Game.Stop();
    }

    /// <summary>One display tick (the timer calls it; tests call it with a fixed step).</summary>
    public void TickGame(double? seconds = null)
    {
        var now = _clock.Elapsed.TotalSeconds;
        var dt = seconds ?? now - _lastTick;
        _lastTick = now;
        if (Game.Tick(dt)) _workspaceView.Game.Blit();
        else if (Game.State is GameState.Faulted or GameState.Stopped) _timer.Stop();
    }

    private TopLevel? _top;
    private Avalonia.Controls.Platform.IInputPane? _inputPane;
    private Avalonia.Controls.Platform.IInsetsManager? _insets;
    private bool _keyboardShown;
    private readonly DispatcherTimer _keyboardClosed = new() { Interval = KeyboardFit.CloseGrace };

    /// <summary>Shows (true) or hides (false) the system keyboard; set by the Android head, null elsewhere.</summary>
    public Action<bool>? SystemKeyboard { get; set; }

    /// <summary>True while the phone's keyboard is open (after the close grace).</summary>
    public bool KeyboardOpen => _keyboardShown;

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _top = TopLevel.GetTopLevel(this);
        if (_top is null) return;
        _top.BackRequested += OnBackRequested;
        _top.KeyDown += OnKeyDown; // on the window: Esc and the shortcuts also work with nothing focused (a sheet just opened)
        _inputPane = _top.InputPane;
        _insets = _top.InsetsManager;
        if (_inputPane is not null) _inputPane.StateChanged += OnInputPane;
        if (_insets is not null) _insets.SafeAreaChanged += OnSafeArea;
        _keyboardClosed.Tick += OnKeyboardClosed;
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException += OnUnhandled;
        TaskScheduler.UnobservedTaskException += OnUnobservedTask;
    }

    /// <summary>The failures the safety net caught (tests, Console).</summary>
    public int CaughtFailures { get; private set; }

    /// <summary>
    /// The safety net of the IDE ("sem crash"): an exception in a UI handler no longer closes the app. The open text
    /// is saved (verified write; the autosave journal keeps the draft if the disk refuses), and the error goes to the
    /// Console with its stack, so it can be fixed instead of lost.
    /// </summary>
    public void RecoverFrom(Exception error)
    {
        CaughtFailures++;
        try { TrySaveAll(); }
        catch (Exception saveError) { error = new AggregateException(error, saveError); }
        try { Report("Erro interno recuperado (o trabalho foi salvo): " + error.GetType().Name + ": " + error.Message + "\n" + error.StackTrace); }
        catch { LastReport = error.Message; }
    }

    private void OnUnhandled(object? sender, Avalonia.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        // A fault of the machine itself is not ours to hide.
        if (e.Exception is OutOfMemoryException or StackOverflowException or AccessViolationException) return;
        e.Handled = true;
        RecoverFrom(e.Exception);
    }

    private void OnUnobservedTask(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();
        Avalonia.Threading.Dispatcher.UIThread.Post(() => RecoverFrom(e.Exception.Flatten().InnerException ?? e.Exception));
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_top is not null) { _top.BackRequested -= OnBackRequested; _top.KeyDown -= OnKeyDown; }
        if (_inputPane is not null) _inputPane.StateChanged -= OnInputPane;
        if (_insets is not null) _insets.SafeAreaChanged -= OnSafeArea;
        _keyboardClosed.Tick -= OnKeyboardClosed;
        _keyboardClosed.Stop();
        Avalonia.Threading.Dispatcher.UIThread.UnhandledException -= OnUnhandled;
        TaskScheduler.UnobservedTaskException -= OnUnobservedTask;
        _top = null; _inputPane = null; _insets = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnInputPane(object? sender, Avalonia.Controls.Platform.InputPaneStateEventArgs e)
    {
        if (e.NewState == Avalonia.Controls.Platform.InputPaneState.Open) { _keyboardClosed.Stop(); SetKeyboard(true); }
        else if (!_keyboardClosed.IsEnabled) _keyboardClosed.Start();
    }

    private void OnKeyboardClosed(object? sender, EventArgs e) { _keyboardClosed.Stop(); SetKeyboard(false); }

    private void OnSafeArea(object? sender, Avalonia.Controls.Platform.SafeAreaChangedArgs e) => FitKeyboard();

    /// <summary>The keyboard opened or closed (the platform calls it through the input pane; tests call it directly).</summary>
    public void SetKeyboard(bool open)
    {
        var closed = _keyboardShown && !open;
        _keyboardShown = open;
        if (closed) _workspaceView.Code.SystemKeyboardClosed(); // closed by its own Back/hide key: the code bar goes too
        _workspaceView.SetKeyboardOpen(open || (_workspaceView.CodeVisible && _workspaceView.Code.KeyboardVisible));
        FitKeyboard();
    }

    private void FitKeyboard()
    {
        var height = _top?.ClientSize.Height ?? 0;
        var top = _keyboardShown && _inputPane is { } pane && pane.OccludedRect.Height > 0 ? pane.OccludedRect.Top : double.NaN;
        var covered = KeyboardFit.Cover(height, top, windowShrinks: _insets is { DisplaysEdgeToEdge: false });
        if (Math.Abs(Margin.Bottom - covered) > .5) Margin = new Thickness(0, 0, 0, covered);
    }

    /// <summary>
    /// Relative path of the last document or Studio that failed inside <see cref="TrySaveAll"/>,
    /// or null when the last call succeeded. Named in Gerar APK / Exportar ZIP blocks.
    /// </summary>
    public string? LastSaveFailurePath { get; private set; }

    /// <summary>Saves the open documents and the open Studio now (the Android head calls it when the app leaves the screen).</summary>
    public void SaveAll() => TrySaveAll();

    /// <summary>Saves the workspace (documents and its Studio) and a Studio open on Home. False when any write failed.</summary>
    public bool TrySaveAll()
    {
        LastSaveFailurePath = null;
        var workspaceSaved = _workspaceViewOrNull?.SaveAll() ?? true;
        if (!workspaceSaved) LastSaveFailurePath = _workspaceViewOrNull?.LastSaveFailurePath;
        var homeStudio = (_home.Sheet as StudiosView)?.Studio;
        var homeSaved = SaveStudio(homeStudio);
        if (!homeSaved && LastSaveFailurePath is null && homeStudio is ISaveable saveable)
            LastSaveFailurePath = saveable.DocumentPath;
        return workspaceSaved && homeSaved;
    }

    /// <summary>Writes an open Studio that has pending edits; a failure is reported like a failed document save.</summary>
    internal bool SaveStudio(Control? studio)
    {
        if (studio is not ISaveable saveable) return true;
        string? error;
        try
        {
            if (!saveable.IsDirty || saveable.TrySave(out error)) return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or InvalidOperationException)
        {
            error = e.Message;
        }
        Report($"Não foi possível salvar {saveable.DocumentPath}: {(string.IsNullOrWhiteSpace(error) ? "erro desconhecido." : error)} As alterações continuam abertas no Studio.");
        return false;
    }

    public void CancelStudioAudio()
    {
        var studio = (_home.Sheet as StudiosView)?.Studio ?? _workspaceView.Studio;
        if (studio is MusicStudioView music) music.StopPreview();
        else StopSound?.Invoke();
    }

    /// <summary>Saves open documents and the open Studio, and stops the game (the head calls it when the app goes away).</summary>
    public void Shutdown()
    {
        _workspaceView.SaveAll();
        SaveStudio((_home.Sheet as StudiosView)?.Studio);
        StopGame();
        Debug.Reset();
        Breakpoints.Clear();
        Game.Dispose();
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        State.Resize(e.NewSize.Width, e.NewSize.Height);
    }

    private void OnBackRequested(object? sender, RoutedEventArgs e)
    {
        if (BeforeBack()) e.Handled = true;
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled) return;
        if (e.Key == Key.Escape && BeforeBack()) e.Handled = true;
        else if (e.Key == Key.F5 || (e.Key == Key.R && e.KeyModifiers.HasFlag(KeyModifiers.Control))) { _ = RunGame(); e.Handled = true; }
        else if (e.Key == Key.S && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { SaveAll(); e.Handled = true; }
        else if (e.Key == Key.D && e.KeyModifiers == KeyModifiers.Control && State.Level == ShellLevel.Workspace && State.Tab == WorkspaceTab.Code)
        {
            _workspaceView.Code.SelectNextOccurrence();
            e.Handled = true;
        }
        else if (e.Key == Key.F1 || (e.Key == Key.P && e.KeyModifiers.HasFlag(KeyModifiers.Control | KeyModifiers.Shift))) { OpenPalette(); e.Handled = true; }
        else if (e.Key == Key.P && e.KeyModifiers == KeyModifiers.Control) { QuickOpen(); e.Handled = true; }
        else if (State.Level == ShellLevel.Workspace && State.Tab is WorkspaceTab.Code or WorkspaceTab.Game
            && ((e.Key == Key.Tab && e.KeyModifiers.HasFlag(KeyModifiers.Control)) || (e.Key is Key.PageDown or Key.PageUp && e.KeyModifiers == KeyModifiers.Control)))
        {
            var back = e.Key == Key.PageUp || e.KeyModifiers.HasFlag(KeyModifiers.Shift);
            _workspaceView.Code.NextTab(back ? -1 : +1);
            e.Handled = true;
        }
        else if (e.Key == Key.W && e.KeyModifiers == KeyModifiers.Control && State.Level == ShellLevel.Workspace && State.Tab is WorkspaceTab.Code or WorkspaceTab.Game
            && _workspaceView.Code.OpenPath is { } closing)
        {
            _workspaceView.Code.CloseTab(closing);
            e.Handled = true;
        }
        else if (e.Key == Key.G && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { OpenPalette(":"); e.Handled = true; }
        else if (e.Key == Key.Left && e.KeyModifiers == KeyModifiers.Alt && State.Level == ShellLevel.Workspace && State.Tab == WorkspaceTab.Code)
        {
            e.Handled = _workspaceView.Code.BackToPosition();
        }
        else if (e.Key == Key.Right && e.KeyModifiers == KeyModifiers.Alt && State.Level == ShellLevel.Workspace && State.Tab == WorkspaceTab.Code)
        {
            e.Handled = _workspaceView.Code.ForwardToPosition();
        }
        else if (e.Key == Key.B && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && State.Level == ShellLevel.Workspace && State.Tab == WorkspaceTab.Code
            && _workspaceView.Code.Surface is Views.CodeSurface block
            && Lunet.Editor.IndentationService.InsertBlock(block.Text, block.SelectionStart, block.SelectionEnd) is var r)
        {
            block.ClearExtraCursors();
            block.Replace(r.Start, r.Start + r.DeleteLength, r.Insert, r.SelectionEnd);
            block.Select(r.SelectionStart, r.SelectionEnd);
            e.Handled = true;
        }
        else if (e.Key == Key.F && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && State.Level == ShellLevel.Workspace)
        {
            _workspaceView.ShowSearch();
            e.Handled = true;
        }
        else if (e.Key == Key.F && e.KeyModifiers.HasFlag(KeyModifiers.Control) && State.Level == ShellLevel.Workspace && State.Tab is WorkspaceTab.Code or WorkspaceTab.Notes)
        {
            (State.Tab == WorkspaceTab.Code ? _workspaceView.Code : _workspaceView.Notes).ShowFind();
            e.Handled = true;
        }
        else if (e.Key == Key.Space && e.KeyModifiers == KeyModifiers.Control
            && State.Level == ShellLevel.Workspace && State.Tab == WorkspaceTab.Code)
        {
            _ = _workspaceView.Code.SuggestCodeAsync();
            e.Handled = true;
        }
        else if (e.Key == Key.I && e.KeyModifiers == KeyModifiers.Control
            && State.Level == ShellLevel.Workspace && State.Tab == WorkspaceTab.Code)
        {
            _ = _workspaceView.Code.ShowSymbolInfoAsync();
            e.Handled = true;
        }
        else if (e.Key == Key.F9 && e.KeyModifiers == KeyModifiers.None && State.Level == ShellLevel.Workspace
            && _workspaceView.CodeVisible && _workspaceView.Code.CanToggleBreakpoint)
        {
            _workspaceView.Code.ToggleBreakpointAtCaret();
            e.Handled = true;
        }
    }

    /// <summary>Back closes hover, then completions, then the Lunet keyboard (like the system keyboard), then panels, then the workspace.</summary>
    private bool BeforeBack() => (State.Level == ShellLevel.Home && _home.CloseSheet())
        || (State.Level == ShellLevel.Workspace && _workspaceView.CloseStudio())
        || State.ReduceAi() || ClosePreview() || _workspaceView.CancelFileCreation()
        || _workspaceView.Code.CloseHover() || _workspaceView.Code.CloseCompletion() || _workspaceView.Code.HideKeyboard()
        || CancelCompilation() || State.Back(TrySaveAll);

    private bool CancelCompilation()
    {
        if (Game.State != GameState.Compiling) return false;
        StopGame();
        return true;
    }

    /// <summary>The system Back, as the heads route it (public for tests).</summary>
    public bool Back() => BeforeBack();

    private void Render()
    {
        if (State.Level == ShellLevel.Home)
        {
            if (ReferenceEquals(_page, _home)) return;
            _workspaceViewOrNull?.SaveAll();
            StopGame();
            Debug.Reset();
            Breakpoints.Clear();
            _home.Forget(Workspace.Project?.Name);
            _home.Refresh();
            ShowPage(_home);
            return;
        }
        bool leavingPreview = _visibleWorkspaceTab == WorkspaceTab.Game && State.Tab != WorkspaceTab.Game;
        _visibleWorkspaceTab = State.Tab;
        if (leavingPreview && Game.State is GameState.Running or GameState.Paused or GameState.Compiling) StopGame();
        if (!ReferenceEquals(_page, _workspaceView)) ShowPage(_workspaceView);
        // A panel the person opens takes the place of the keyboard (they are never stacked over the code).
        if (State.Panel != SupportPanel.None) _workspaceView.Code.HideKeyboard();
        _workspaceView.Rebuild();
    }
}
