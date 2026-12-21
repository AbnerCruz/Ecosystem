using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using NativeAudio = Android.Media;
using Avalonia;
using Avalonia.Android;
using Lunet.Client;
using Lunet.Compiler;
using Lunet.Core;
using Lunet.Runtime;
using Game = global::Lunet.Game;

namespace Lunet.Android;

/// <summary>
/// The entry of Lunet (ADR 0013 / ADD-0036, one app): the Avalonia shell. It is an <see cref="AvaloniaActivity"/>,
/// the base Avalonia documents for embedding into an existing Android app, so Avalonia starts only when this screen
/// opens — never in the <c>:gameplay</c> and <c>:preview</c> processes. It works on the same projects as the screens
/// still served by <see cref="MainActivity"/>, which it opens by route for what has not moved yet.
/// </summary>
[Activity(
    Label = "Lunet",
    Theme = "@style/LunetTheme",
    Icon = "@mipmap/icon",
    MainLauncher = true,
    Exported = true,
    LaunchMode = LaunchMode.SingleTop,
    WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode |
        ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Keyboard |
        ConfigChanges.KeyboardHidden | ConfigChanges.Density)]
public sealed class ShellActivity : AvaloniaActivity
{
    private LunetShell? _shell;

    /// <summary>The shell's Avalonia app (the shared Lunet look) for this Android app.</summary>
    private sealed class AndroidLunetApp : LunetApp;

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        // AvaloniaActivity.OnCreate requires a running Avalonia app, even when this screen only forwards a request.
        if (Avalonia.Application.Current is null)
            AppBuilder.Configure<AndroidLunetApp>().UseAndroid().SetupWithoutStarting();
#if LUNET_UI_DEMO
        // tools/ci-ui-screens.sh captures the screens still served by MainActivity: forward its demo requests there.
        if (Intent?.GetStringExtra("lunet.demo") is { Length: > 0 })
        {
            base.OnCreate(savedInstanceState);
            var demo = new Intent(this, typeof(MainActivity));
            demo.PutExtras(Intent!);
            StartActivity(demo);
            Finish();
            return;
        }
#endif
        base.OnCreate(savedInstanceState);
        CreateShell();
        // In an embedded AvaloniaActivity the system Back arrives here, not on the shell's TopLevel: route it, so
        // Back closes the keyboard, then the open panel or sheet, then the page, and only then leaves the app.
        BackRequested += (_, e) => { if (_shell?.Back() == true) e.Handled = true; };
        ApplyDevice(Resources?.Configuration);
        // UX P7 (LUNET-537 D7): keys and confirmations are felt, with the system's own haptic constants.
        Lunet.Client.Ui.Haptics.KeyTap = () => Window?.DecorView?.PerformHapticFeedback(FeedbackConstants.KeyboardTap);
        Lunet.Client.Ui.Haptics.Confirm = () => Window?.DecorView?.PerformHapticFeedback(
            OperatingSystem.IsAndroidVersionAtLeast(30) ? FeedbackConstants.Confirm : FeedbackConstants.ContextClick);
        _ = UpgradeLegacyFolder();
    }

    private async Task UpgradeLegacyFolder()
    {
        var files = FilesDir!.AbsolutePath;
        var settingsStore = new SettingsStore(Path.Combine(files, "settings.json"));
        var settings = settingsStore.Load();
        if (settings.DirectProjectTree is not null || !settings.UseSharedProjectFolder ||
            settings.ProjectTree is not { } key || _shell is not { } shell) return;
        var sync = new ProjectFolderSync(files, CacheDir!.AbsolutePath);
        if (settings.ProjectWorkingCopy is not { } copy || !Directory.Exists(sync.WorkingCopy(copy))) return;
        using var dialog = new AlertDialog.Builder(this)!
            .SetTitle("Migrando os projetos")!
            .SetMessage("Conferindo os arquivos na pasta escolhida…")!
            .SetCancelable(false)!.Show();
        try
        {
            var next = await Task.Run(() => sync.ConnectDirect(settings, key, OpenDirect(this, key),
                shell.Workspace.Store.Root, legacy: null));
            if (IsFinishing || IsDestroyed) return;
            settingsStore.Save(next);
            ReopenOverNewRoot();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ProjectException or ArgumentException)
        {
            if (!IsFinishing && !IsDestroyed)
                global::Android.Widget.Toast.MakeText(this, "Pasta anterior preservada. Reconecte em Ajustes. " + ex.Message,
                    global::Android.Widget.ToastLength.Long)?.Show();
        }
        finally { if (!IsDestroyed) dialog?.Dismiss(); }
    }

    private string? _projectsRoot;

    /// <summary>Builds the shell over the current projects folder (again when Ajustes → Pasta de projetos changed it).</summary>
    private void CreateShell()
    {
        // M7: the AI uses the same settings file, Keystore vault and conversations as the previous screens: one key for all of Lunet.
        var ai = Path.Combine(FilesDir!.AbsolutePath, "ai");
        var settings = LoadEditorSettings(this);
        var files = FilesDir!.AbsolutePath;
        _projectsRoot = settings.DirectProjectTree ?? ProjectsRoot(this);
        ProjectStore store;
        string? folderError = null;
        try { store = ProjectStoreFor(this, settings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            store = new ProjectStore(Path.Combine(files, "Projects"));
            folderError = "Pasta escolhida indisponível. Reconecte em Ajustes para acessar os jogos dela. " + ex.Message;
        }
        _shell = new LunetShell(store, Path.Combine(files, "Projects"))
        {
            OpenRoute = OpenRoute,
            // P3: the same declared progress as the previous Aprender screen (MainActivity.Learn).
            LearningProgressPath = Path.Combine(FilesDir!.AbsolutePath, "learning", "progress.json"),
            LauncherPreferencesPath = Path.Combine(FilesDir!.AbsolutePath, "launcher-preferences.json"), // same file as the previous Home
            // A6: the same Biblioteca as the previous screen (MainActivity.AssetLibrary).
            LibraryPath = Path.Combine(FilesDir!.AbsolutePath, "Library"),
            GitAccountPath = Path.Combine(FilesDir!.AbsolutePath, "git-account.json"),
            StudioWorkspacePath = Path.Combine(FilesDir!.AbsolutePath, "StudioWorkspace"),
            // P4: the game runs full screen in the :gameplay process, prepared by the existing pipeline.
            PlayGame = game => OpenRoute("play-game", game),
            RecoveryPath = Path.Combine(files, "editor-drafts"),
            // A4: the sound Studio plays its WAV through MediaPlayer (a temp file in the cache).
            PlaySound = wav => _ = PlayWav(wav),
            TryPlayPreparedWav = TryPlayPreparedWav,
            StopSound = StopWav,
            IsSoundPlaying = () => _player is not null || _wavWrite is not null,
            // P7: the same settings.json as the previous screens.
            SettingsPath = Path.Combine(FilesDir!.AbsolutePath, "settings.json"),
            // P5: Gerar APK packs with the same runtime template and per-game Keystore key as the previous screen.
            PackageGameApk = PackageGameApk,
            KeepScreenOn = on => { if (on) Window?.AddFlags(WindowManagerFlags.KeepScreenOn); else Window?.ClearFlags(WindowManagerFlags.KeepScreenOn); },
            // P8: the paired IPC client of the previous screen, now offered by the shell's Conexões (optional, NN-003).
            EcosystemConnection = new Lunet.Client.Views.EcosystemConnection(
                async (text, token) => { var r = await (_ecosystem ??= new EcosystemHostClient(this)).ConnectAndInspectAsync(text, token); return (r.Success, r.Message); },
                () => (_ecosystem ??= new EcosystemHostClient(this)).ResetTrust()),
            ProjectFolder = new Lunet.Client.Views.ProjectFolderHost(
                new ProjectFolderSync(FilesDir!.AbsolutePath, CacheDir!.AbsolutePath),
                PickProjectFolder,
                key => new AndroidProjectFolder(ContentResolver!, global::Android.Net.Uri.Parse(key)!),
                key => ReleaseProjectFolder(key),
                () => Window?.DecorView?.Post(ReopenOverNewRoot),
                key => OpenDirect(this, key)),
            AiHost = new Lunet.Client.Views.AiHost(new Lunet.Ai.LunetAiSettingsStore(Path.Combine(ai, "settings.json"),
                new AndroidKeystoreVault(Path.Combine(NoBackupFilesDir!.AbsolutePath, "secure"))), ai,
                Knowledge: () => AndroidAiKnowledge.Load(Assets!), Web: new Lunet.Ai.LunetAiWebSession(),
                KeepAlive: HoldForAi, Diagnostics: message => global::Android.Util.Log.Info("Lunet.Ai", message)),
        };
        // §8 of the visual language: the system's "remove animations" turns the entries into an instant appearance.
        try { Lunet.Client.Ui.LunetUi.ReduceMotion = global::Android.Provider.Settings.Global.GetFloat(ContentResolver, global::Android.Provider.Settings.Global.AnimatorDurationScale, 1f) == 0f; }
        catch (Java.Lang.Exception) { }
        _textScale = new Lunet.Client.TextScaleHost(_shell) { Requested = Resources?.Configuration?.FontScale ?? 1f };
        Content = _textScale;
        if (folderError is not null)
        {
            _shell.Report(folderError);
            global::Android.Widget.Toast.MakeText(this, folderError, global::Android.Widget.ToastLength.Long)?.Show();
        }
        _shell.Game.GpuFactory = (compiled, project, _) =>
        {
            try
            {
                return new IsolatedGpuPreview(this, compiled, project, _shell.Settings.HighRefreshRate);
            }
            catch (Java.Lang.Exception ex)
            {
                throw new InvalidOperationException("O Android não conseguiu iniciar a superfície do preview: " + ex.Message, ex);
            }
        };
        // Shows and hides the system keyboard (Avalonia exposes no call for it). Showing is an explicit request, as a
        // tap on Android's own EditText makes it: Avalonia only asks with SHOW_IMPLICIT, which Android ignores after
        // the person closed the keyboard with Back — the "teclado que não abre" of the editor and the AI (estudo do
        // editor, 26/11/2026). Posted, so it runs after Avalonia handed the field to the keyboard (RestartInput).
        _shell.SystemKeyboard = show =>
        {
            var view = Window?.DecorView?.FindFocus() ?? Window?.DecorView;
            if (view is null || GetSystemService(InputMethodService) is not global::Android.Views.InputMethods.InputMethodManager ime) return;
            if (show) view.Post(() => ime.ShowSoftInput(view, 0));
            else ime.HideSoftInputFromWindow(view.WindowToken, global::Android.Views.InputMethods.HideSoftInputFlags.None);
        };
    }

    // ---------------- Pasta de projetos (LUNET-536 P1: the shell's page over the system folder picker) ----------------

    private EcosystemHostClient? _ecosystem;
    private const int ProjectFolderRequest = 4139;
    private TaskCompletionSource<(string, IProjectFolderTree)?>? _folderPick;

    private Task<(string Key, IProjectFolderTree Tree)?> PickProjectFolder()
    {
        _folderPick?.TrySetResult(null);
        var pick = _folderPick = new TaskCompletionSource<(string, IProjectFolderTree)?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var intent = new Intent(Intent.ActionOpenDocumentTree);
#if LUNET_EMULATOR
        if (_safJourneyPicking)
            intent.PutExtra(global::Android.Provider.DocumentsContract.ExtraInitialUri,
                global::Android.Provider.DocumentsContract.BuildDocumentUri("com.android.externalstorage.documents", "primary:Documents/LunetCi"));
#endif
        intent.AddFlags(ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission |
            ActivityFlags.GrantPersistableUriPermission | ActivityFlags.GrantPrefixUriPermission);
        try { StartActivityForResult(intent, ProjectFolderRequest); }
        catch (ActivityNotFoundException) { _folderPick = null; _shell?.Report("O seletor de pastas está indisponível."); return Task.FromResult<(string, IProjectFolderTree)?>(null); }
        return pick.Task!;
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        if (requestCode == IsolatedGpuPreview.RequestCode)
        {
            if (_shell?.Game.Gpu is IsolatedGpuPreview preview)
            {
#if LUNET_EMULATOR
                var full = _shell.WorkspaceView.PreviewFull;
#endif
                var failure = preview.Collect(resultCode, data, _shell.Game.Write);
                if (failure is not null) _shell.Game.ReportFault(failure);
                _shell.ClosePreview();
                if (failure is not null) _shell.State.ShowPanel(Lunet.Client.Shell.SupportPanel.Problems);
#if LUNET_EMULATOR
                TracePreviewReturn(full, failure);
#endif
            }
            return;
        }
        if (requestCode != ProjectFolderRequest) { base.OnActivityResult(requestCode, resultCode, data); return; }
        var pick = _folderPick;
        _folderPick = null;
        if (pick is null) return;
        if (resultCode != Result.Ok || data?.Data is not global::Android.Net.Uri tree) { pick.TrySetResult(null); return; }
        try
        {
            ContentResolver!.TakePersistableUriPermission(tree, data.Flags & (ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission));
            pick.TrySetResult((tree.ToString()!, new AndroidProjectFolder(ContentResolver!, tree)));
        }
        catch (Java.Lang.SecurityException ex) { _shell?.Report("A pasta não autorizou escrita: " + ex.Message); pick.TrySetResult(null); }
    }

    private void ReleaseProjectFolder(string key)
    {
        try
        {
            using var tree = global::Android.Net.Uri.Parse(key)!;
            ContentResolver!.ReleasePersistableUriPermission(tree, ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
        }
        catch (Java.Lang.SecurityException) { }
    }

    /// <summary>The projects folder changed: the shell reopens over it (what OnResume does after the previous screen).</summary>
    private void ReopenOverNewRoot()
    {
        if (_shell is null) return;
        _shell.SaveAll();
        _shell.Shutdown();
        CreateShell();
        ApplyDevice(Resources?.Configuration);
    }

    private global::Android.Media.MediaPlayer? _player;
    private CancellationTokenSource? _wavWrite;
    private string? _wavFile;
    private (NativeAudio.AudioManager Manager, NativeAudio.AudioFocusRequestClass Request, WavFocusListener Listener)? _wavFocus;
    private bool _paused;

    /// <summary>The previous screen's packing (MainActivity.GameBuild): runtime template from the app's assets, the
    /// game's own signing key from the Android Keystore, so a new APK installs over the previous one.
    /// Also returns the public signer fingerprint and persists a BuildRecord (LUN-R16).</summary>
    private GameApkBuildResult PackageGameApk(LunetProject project, IReadOnlyDictionary<string, byte[]> files)
    {
        if (!Guid.TryParse(project.Manifest.GameId, out var gameId)) throw new InvalidDataException("GameId inválido em lunet.json.");
        using var template = Assets!.Open("templates/game-runtime.apk");
        using var buffer = new MemoryStream();
        template.CopyTo(buffer);
        if (buffer.Length < 1024) throw new InvalidDataException("Runtime Android do Lunet ausente no pacote.");
        try
        {
            var signer = new AndroidGameApkSigner(gameId);
            var apk = OfflineGameApkBuilder.Build(buffer.ToArray(), files, project.Manifest.PackageId, project.Name,
                signer, project.Manifest.Orientation);
            var fingerprint = GameBuildPipeline.CertificateFingerprint(signer);
            var toolchain = GameBuildPipeline.DefaultToolchainIdentity(
                typeof(GameCompiler).Assembly,
                typeof(Game).Assembly,
                typeof(ShellActivity).Assembly,
                typeof(GameLoader).Assembly);
            var staging = Path.Combine(CacheDir!.AbsolutePath, "lunet-apk-rev-" + Guid.NewGuid().ToString("N"));
            try
            {
                var sourceRevision = GameBuildPipeline.CaptureSourceRevision(project, toolchain, staging);
                GameBuildPipeline.CompleteBuild(project, apk, sourceRevision, toolchain, fingerprint);
            }
            finally
            {
                try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
            return new GameApkBuildResult(apk, fingerprint);
        }
        catch (Java.Lang.Exception e) { throw new InvalidOperationException("Assinatura no aparelho falhou: " + e.Message, e); }
    }

    private async Task PlayWav(byte[] wav)
    {
        if (_paused) return;
        StopWav();
        var write = new CancellationTokenSource();
        _wavWrite = write;
        var file = Path.Combine(CacheDir!.AbsolutePath, "lunet-preview-" + Guid.NewGuid().ToString("N") + ".wav");
        try
        {
            await File.WriteAllBytesAsync(file, wav, write.Token);
            if (write.IsCancellationRequested) return;
            BeginWav(file);
        }
        catch (System.OperationCanceledException) when (write.IsCancellationRequested) { }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or Java.Lang.Exception or InvalidOperationException)
        {
            if (!write.IsCancellationRequested) WavFailed(e.Message);
        }
        finally
        {
            if (ReferenceEquals(_wavWrite, write)) _wavWrite = null;
            if (_wavFile != file) DeleteWav(file);
            write.Dispose();
        }
    }

    private bool TryPlayPreparedWav(string file)
    {
        if (_paused) return false;
        StopWav();
        try
        {
            BeginWav(file);
            return true;
        }
        catch (Exception e) when (e is Java.Lang.Exception or InvalidOperationException)
        {
            WavFailed(e.Message);
            return false;
        }
    }

    private void BeginWav(string file)
    {
        _wavFile = file;
        var player = new global::Android.Media.MediaPlayer();
        _player = player;
        player.Prepared += (_, _) =>
        {
            if (!ReferenceEquals(_player, player)) return;
            try
            {
                if (!RequestWavFocus(player))
                {
                    WavFailed("O Android recusou o foco de áudio.");
                    return;
                }
                player.Start();
#if LUNET_EMULATOR
                if (_observeMusicJourney) _ = ObserveMusicPlayback(player);
#endif
            }
            catch (Exception e) when (e is Java.Lang.Exception or InvalidOperationException) { WavFailed(e.Message); }
        };
        player.Completion += (_, _) => { if (ReferenceEquals(_player, player)) StopWav(); };
        player.Error += (_, e) =>
        {
            e.Handled = true;
            if (ReferenceEquals(_player, player)) WavFailed($"{e.What}/{e.Extra}");
        };
        using (var attributes = CreateWavAttributes()) player.SetAudioAttributes(attributes);
        player.SetDataSource(file);
        player.PrepareAsync();
    }

    private static NativeAudio.AudioAttributes CreateWavAttributes()
    {
        using var builder = new NativeAudio.AudioAttributes.Builder();
        builder.SetUsage(NativeAudio.AudioUsageKind.Media);
        builder.SetContentType(NativeAudio.AudioContentType.Music);
        return builder.Build() ?? throw new InvalidOperationException("Atributos de áudio não disponíveis.");
    }

    private bool RequestWavFocus(NativeAudio.MediaPlayer player)
    {
        if (GetSystemService(AudioService) is not NativeAudio.AudioManager manager) return false;
        using var attributes = CreateWavAttributes();
        using var builder = new NativeAudio.AudioFocusRequestClass.Builder(NativeAudio.AudioFocus.GainTransient);
        var listener = new WavFocusListener(() =>
        {
            if (ReferenceEquals(_player, player)) StopWav();
        });
        NativeAudio.AudioFocusRequestClass? request = null;
        try
        {
            builder.SetAudioAttributes(attributes);
            builder.SetOnAudioFocusChangeListener(listener);
            builder.SetWillPauseWhenDucked(true);
            request = builder.Build();
            if (request is null || manager.RequestAudioFocus(request) != NativeAudio.AudioFocusRequest.Granted)
                return false;
            _wavFocus = (manager, request, listener);
            return true;
        }
        finally
        {
            if (_wavFocus is null)
            {
                request?.Dispose();
                listener.Dispose();
            }
        }
    }

    private sealed class WavFocusListener(Action lost) : Java.Lang.Object, NativeAudio.AudioManager.IOnAudioFocusChangeListener
    {
        public void OnAudioFocusChange(NativeAudio.AudioFocus focusChange)
        {
            if (focusChange is NativeAudio.AudioFocus.Loss or NativeAudio.AudioFocus.LossTransient
                or NativeAudio.AudioFocus.LossTransientCanDuck)
                Avalonia.Threading.Dispatcher.UIThread.Post(lost);
        }
    }

    private void WavFailed(string message)
    {
        StopWav();
        global::Android.Util.Log.Warn("Lunet.Sound", message);
        global::Android.Widget.Toast.MakeText(this, "Não foi possível tocar o áudio.", global::Android.Widget.ToastLength.Short)?.Show();
    }

    private void StopWav()
    {
        _wavWrite?.Cancel();
        _wavWrite = null;
        var player = _player;
        _player = null;
        if (player is not null)
        {
            try { player.Release(); }
            catch (Java.Lang.Exception e) { global::Android.Util.Log.Warn("Lunet.Sound", e.Message); }
            finally { player.Dispose(); }
        }

        if (_wavFocus is { } focus)
        {
            _wavFocus = null;
            try { focus.Manager.AbandonAudioFocusRequest(focus.Request); }
            catch (Java.Lang.Exception e) { global::Android.Util.Log.Warn("Lunet.Sound", e.Message); }
            finally { focus.Request.Dispose(); focus.Listener.Dispose(); }
        }

        if (_wavFile is { } file)
        {
            _wavFile = null;
            DeleteWav(file);
        }
    }

    private static void DeleteWav(string file)
    {
        try { File.Delete(file); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            global::Android.Util.Log.Warn("Lunet.Sound", e.Message);
        }
    }

    /// <summary>
    /// The projects folder the current Lunet uses (MainActivity.ProjectFolder): the shared working copy when the
    /// person chose one and it exists, else the app's private <c>Projects</c>. Same games in both screens.
    /// </summary>
    internal static string ProjectsRoot(global::Android.Content.Context context)
    {
        var files = context.FilesDir!.AbsolutePath;
        try
        {
            var settings = new SettingsStore(Path.Combine(files, "settings.json")).Load();
            if (settings.UseSharedProjectFolder && settings.ProjectWorkingCopy is { } copy
                && Directory.Exists(Path.Combine(files, "ProjectWorkingCopies", copy)))
                return Path.Combine(files, "ProjectWorkingCopies", copy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
        return Path.Combine(files, "Projects");
    }

    private static EditorSettings LoadEditorSettings(global::Android.Content.Context context) =>
        new SettingsStore(Path.Combine(context.FilesDir!.AbsolutePath, "settings.json")).Load();

    internal static ProjectStore ProjectStoreFor(global::Android.Content.Context context, EditorSettings settings)
    {
        if (settings.DirectProjectTree is not { } key) return new ProjectStore(ProjectsRoot(context));
        var backend = OpenDirect(context, key);
        _ = backend.List(""); // permission and provider must still be available
        return new ProjectStore(backend);
    }

    private static IProjectFiles OpenDirect(global::Android.Content.Context context, string key)
    {
        var resolver = context.ContentResolver!;
        var uri = global::Android.Net.Uri.Parse(key) ?? throw new IOException("Pasta inválida.");
        new AndroidProjectFolder(resolver, uri).CheckPermission();
        return new AndroidSafProjectFiles(resolver, uri);
    }

    private bool _returningFromRoute;

    /// <summary>Opens a screen still served by MainActivity, after saving what the shell has open.</summary>
    private void OpenRoute(string route, string? project)
    {
        if (_shell is not null && !_shell.TrySaveAll()) return;
        _shell?.StopGame();
        StartActivity(MainActivity.RouteIntent(this, route, project));
        _returningFromRoute = true;
    }

    private Lunet.Client.TextScaleHost? _textScale;
    private bool _askedNotifications;

    /// <summary>
    /// An AI run keeps the process in the foreground with a notification (H4/M7). Android 13+ asks once for the
    /// permission to show it; refused, the run still works while the app is open.
    /// </summary>
    private IDisposable? HoldForAi(string game)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33) && !_askedNotifications &&
            CheckSelfPermission(global::Android.Manifest.Permission.PostNotifications) != global::Android.Content.PM.Permission.Granted)
        {
            _askedNotifications = true;
            RequestPermissions([global::Android.Manifest.Permission.PostNotifications], 4140);
        }
        return LunetAiForegroundService.Hold(this, game, () => !_paused);
    }

    protected override void OnResume()
    {
        base.OnResume();
        _paused = false;
        // Ajustes → Pasta de projetos may have switched the folder: the shell reopens over the new one.
        if (_shell is not null && (LoadEditorSettings(this).DirectProjectTree ?? ProjectsRoot(this)) != _projectsRoot)
        {
            _shell.SaveAll();
            _shell.Shutdown();
            CreateShell();
            ApplyDevice(Resources?.Configuration);
            return;
        }
        if (_returningFromRoute)
        {
            _returningFromRoute = false;
            _shell?.ReturnedFromRoute();
        }

    }

    protected override void OnDestroy()
    {
        _shell?.Shutdown();
        StopWav();
        _ecosystem?.Dispose();
        _ecosystem = null;
        base.OnDestroy();
    }

    protected override void OnPause()
    {
        if (_shell?.Game.State == Lunet.Client.Shell.GameState.Compiling) _shell.StopGame();
        _shell?.Game.Gpu?.SetAppVisible(false);
        _paused = true;
        if (_shell is { } shell) shell.CancelStudioAudio();
        else StopWav();
        _shell?.SaveAll(); // Android may kill the process after this
        base.OnPause();
    }

    public override void OnConfigurationChanged(global::Android.Content.Res.Configuration newConfig)
    {
        base.OnConfigurationChanged(newConfig);
        if (_textScale is not null) _textScale.Requested = newConfig.FontScale; // UX12: the system font size
        ApplyDevice(newConfig);
    }

    /// <summary>A physical keyboard has its own symbols: the code bar steps aside.</summary>
    private void ApplyDevice(global::Android.Content.Res.Configuration? config)
    {
        if (_shell is null || config is null) return;
        _shell.HardwareKeyboard = config.Keyboard == global::Android.Content.Res.KeyboardType.Qwerty
            && config.HardKeyboardHidden == global::Android.Content.Res.HardKeyboardHidden.No;
    }

#if LUNET_EMULATOR
    private bool _safJourneyPicking;
    private bool _observeMusicJourney;
    private bool _previewJourney;
    private string? _journeyFile;
    private string? _journeyHealthyCode;

    protected override void OnPostResume()
    {
        base.OnPostResume();
        if (_shell is not { } shell) return;
        if (Intent?.GetBooleanExtra("lunet.studio.touch", false) == true)
        {
            Intent.RemoveExtra("lunet.studio.touch");
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = RunStudioTouchJourney(shell));
            return;
        }
        if (Intent?.GetBooleanExtra("lunet.studio.shader", false) == true)
        {
            Intent.RemoveExtra("lunet.studio.shader");
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = RunShaderJourney(shell));
            return;
        }
        if (Intent?.GetBooleanExtra("lunet.studio.geometry", false) == true)
        {
            Intent.RemoveExtra("lunet.studio.geometry");
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = RunGeometryJourney(shell));
            return;
        }
        if (Intent?.GetBooleanExtra("lunet.studio.music", false) == true)
        {
            Intent.RemoveExtra("lunet.studio.music");
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = RunMusicExportJourney(shell));
            return;
        }
        if (Intent?.GetBooleanExtra("lunet.files.ux", false) == true)
        {
            Intent.RemoveExtra("lunet.files.ux");
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                try
                {
                    shell.OpenProject("ProjetoSaf");
                    var project = shell.Workspace.Project ?? throw new InvalidOperationException("Projeto SAF não reabriu.");
                    if (project.Name != "ProjetoSaf") throw new InvalidOperationException("Projeto incorreto.");
                    if (!project.Exists("ExistingTab.cs")) project.CreateFile("ExistingTab.cs", "class ExistingTab {}");
                    shell.WorkspaceView.OpenFile("ExistingTab.cs");
                    shell.WorkspaceView.Code.Surface.Text = "class ExistingTab { } // edição do emulador";
                    shell.State.ShowPanel(Lunet.Client.Shell.SupportPanel.Explorer);
                    global::Android.Util.Log.Info("lunet-e2e", "filesux=pronto");
                }
                catch (Exception ex) { global::Android.Util.Log.Error("lunet-e2e", "falhou: " + ex); }
            });
            return;
        }
        if (Intent?.GetBooleanExtra("lunet.ai.stability", false) == true)
        {
            Intent.RemoveExtra("lunet.ai.stability");
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = RunAiStabilityJourney(shell));
            return;
        }
        if (Intent?.GetBooleanExtra("lunet.saf", false) == true)
        {
            Intent.RemoveExtra("lunet.saf");
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = RunSafJourney(shell));
            return;
        }
        if (Intent?.GetBooleanExtra("lunet.saf.verify", false) == true)
        {
            Intent.RemoveExtra("lunet.saf.verify");
            Avalonia.Threading.Dispatcher.UIThread.Post(() => _ = VerifySafJourney(shell));
            return;
        }
        if (Intent?.GetBooleanExtra("lunet.wgpu.runtime", false) == true)
        {
            Intent.RemoveExtra("lunet.wgpu.runtime");
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                try
                {
                    shell.CreateProject();
                    var project = shell.Workspace.Project!;
                    project.Manifest.GraphicsBackend = "wgpu";
                    project.Manifest.VirtualWidth = 960;
                    project.Manifest.VirtualHeight = 540;
                    project.Manifest.UpdatesPerSecond = 75;
                    project.WriteText("lunet.json", project.Manifest.ToJson());
                    var code = shell.WorkspaceView.Code;
                    code.Surface.Text = """
                        using System.Numerics;
                        using Lunet;
                        using Lunet.Graphics;

                        public sealed class VulkanPreview : Game
                        {
                            SpriteBatch batch = null!;
                            RenderTarget2D target = null!;
                            Shader shader = null!;
                            Mesh3D near = null!, far = null!;
                            Camera3D camera = null!;
                            StorageBuffer storage = null!;
                            ComputePipeline compute = null!;
                            System.Threading.Tasks.Task<byte[]>? readback;
                            bool computeVerified;

                            protected override void LoadContent()
                            {
                                if (GraphicsDevice.VirtualWidth != 960 || GraphicsDevice.VirtualHeight != 540 || Configuration.UpdatesPerSecond != 75)
                                    throw new System.InvalidOperationException("O preview não aplicou o manifesto.");
                                Log.Info("runtime_manifest 960x540 75Hz");
                                batch = new SpriteBatch(GraphicsDevice);
                                target = new RenderTarget2D(GraphicsDevice, 32, 32, TextureFilter.Point);
                                shader = Shader.FromFragmentSource(GraphicsDevice,
                                    "uniform float uBlue; void main() { vec4 color = texture(uTex, vUv) * vColor; outColor = vec4(color.rg, uBlue, color.a); }");
                                shader.SetFloat("uBlue", 0.5f);
                                storage = GraphicsDevice.CreateStorageBuffer(16);
                                storage.Write<uint>([3u, 1u, 5u, 9u]);
                                compute = GraphicsDevice.CreateComputePipeline(
                                    "@group(0) @binding(0) var<storage, read_write> values: array<u32>;" +
                                    "@compute @workgroup_size(1) fn main(@builtin(global_invocation_id) p: vec3u) { values[p.x] *= 2u; }",
                                    [StorageAccess.ReadWrite]);
                                near = Triangle(new Color(48, 240, 110));
                                far = Triangle(new Color(250, 180, 24));
                                camera = new(Matrix4x4.Identity, Matrix4x4.CreatePerspectiveFieldOfView(1, GraphicsDevice.VirtualWidth / (float)GraphicsDevice.VirtualHeight, 0.1f, 30));
                            }

                            private Mesh3D Triangle(Color color)
                            {
                                return GraphicsDevice.CreateMesh(
                                    [new(new(-0.65f, -0.43f, 0), Vector2.Zero, color.PackedRgba),
                                     new(new(0.65f, -0.43f, 0), Vector2.Zero, color.PackedRgba),
                                     new(new(0, 0.7f, 0), Vector2.Zero, color.PackedRgba)],
                                    [0u, 1u, 2u]);
                            }

                            protected override void Draw(GameTime time)
                            {
                                if (readback is null)
                                {
                                    GraphicsDevice.Dispatch(compute, [storage], 4);
                                    readback = storage.ReadAsync(0, 16);
                                }
                                else if (!computeVerified && readback.IsCompleted)
                                {
                                    byte[] result = readback.GetAwaiter().GetResult();
                                    for (int i = 0; i < 4; i++)
                                        if (System.BitConverter.ToUInt32(result, i * 4) != new uint[] { 6, 2, 10, 18 }[i])
                                            throw new System.InvalidOperationException("Resultado de compute divergente.");
                                    computeVerified = true;
                                    Log.Info("runtime_compute values=6,2,10,18");
                                }
                                GraphicsDevice.SetRenderTarget(target);
                                GraphicsDevice.Clear(new Color(255, 32, 32));
                                GraphicsDevice.SetRenderTarget(null);
                                GraphicsDevice.Clear(new Color(20, 60, 200));
                                batch.Begin(BlendState.Opaque, shader: shader);
                                var size = GraphicsDevice.ViewSize;
                                batch.Draw(target.Texture, new RectangleF(size.X / 4, size.Y / 4, size.X / 2, size.Y / 2), Color.White);
                                batch.End();
                                GraphicsDevice.ClearDepth();
                                GraphicsDevice.DrawMesh(near, camera, Matrix4x4.CreateTranslation(0, 0, -2));
                                GraphicsDevice.DrawMesh(far, camera, Matrix4x4.CreateScale(2) * Matrix4x4.CreateTranslation(0, 0, -4));
                            }

                            protected override void UnloadContent()
                            {
                                compute?.Dispose();
                                storage?.Dispose();
                                near?.Dispose();
                                far?.Dispose();
                                shader?.Dispose();
                                target?.Dispose();
                            }
                        }
                        """;
                    global::Android.Util.Log.Info("lunet-e2e", "vulkan=editor-pronto");
                }
                catch (Exception ex) { global::Android.Util.Log.Error("lunet-e2e", "falhou: " + ex); }
            });
            return;
        }
        if (Intent?.GetBooleanExtra("lunet.e2e", false) != true) return;
        Intent.RemoveExtra("lunet.e2e");
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            try
            {
                shell.CreateProject();
                _previewJourney = true;
                var code = shell.WorkspaceView.Code;
                _journeyFile = code.OpenPath;
                _journeyHealthyCode = code.Surface.Text;
                code.Surface.Text = """
                    using Lunet;
                    using Lunet.Graphics;

                    public sealed class PreviewG6 : Game
                    {
                        private bool rendered;

                        protected override void Update(GameTime time)
                        {
                            if (!rendered) return;
                            Log.Info("LUNET_G6_UPDATE_BLOQUEADO");
                            while (true) { }
                        }

                        protected override void Draw(GameTime time)
                        {
                            GraphicsDevice.Clear(Color.CornflowerBlue);
                            rendered = true;
                        }
                    }
                    """;
                shell.HardwareKeyboard = false;
                shell.WorkspaceView.Code.Surface.Focus();
                shell.WorkspaceView.Code.ShowKeyboard();
                global::Android.Util.Log.Info("lunet-e2e", $"editor=pronto idePid={Process.MyPid()}");
            }
            catch (Exception ex) { global::Android.Util.Log.Error("lunet-e2e", "falhou: " + ex); }
        }, Avalonia.Threading.DispatcherPriority.Background);
    }

    private async Task ObserveMusicPlayback(global::Android.Media.MediaPlayer player)
    {
        try
        {
            for (int attempt = 0; attempt < 20 && ReferenceEquals(_player, player); attempt++)
            {
                if (player.IsPlaying && player.CurrentPosition > 0)
                {
                    global::Android.Util.Log.Info("lunet-e2e", $"music=tocando duration={player.Duration} position={player.CurrentPosition}");
                    return;
                }
                await Task.Delay(100);
            }
        }
        catch (Java.Lang.Exception e)
        {
            if (ReferenceEquals(_player, player)) WavFailed(e.Message);
        }
    }

    private static async Task RunShaderJourney(LunetShell shell)
    {
        try
        {
            var studios = shell.Home.ShowStudios();
            string path = Lunet.Client.Views.ShaderStudioView.NewPath(studios.Storage);
            var view = studios.OpenShader(path);
            global::Android.Util.Log.Info("lunet-e2e", "shader=aberto");
            for (int attempt = 0; attempt < 150 && !view.HasPreviewFrame; attempt++) await Task.Delay(200);
            if (!view.HasPreviewFrame) throw new InvalidOperationException("A prévia WGSL não apresentou pixels.");
            global::Android.Util.Log.Info("lunet-e2e", "shader=vulkan");
            for (int attempt = 0; attempt < 150 && !studios.Storage.Exists(path); attempt++) await Task.Delay(200);
            if (!studios.Storage.Exists(path) || !studios.Storage.ReadText(path).Contains("@fragment", StringComparison.Ordinal))
                throw new InvalidOperationException("A fonte WGSL não foi salva.");
            global::Android.Util.Log.Info("lunet-e2e", "shader=salvo");
        }
        catch (Exception ex) { global::Android.Util.Log.Error("lunet-e2e", "falhou: " + ex); }
    }

    private async Task RunGeometryJourney(LunetShell shell)
    {
        try
        {
            var studios = shell.Home.ShowStudios();
            string path = Lunet.Client.Views.GeometryStudioView.NewPath(studios.Storage);
            string glb = path[..^Lunet.Client.Views.GeometryStudioView.Extension.Length] + ".glb";
            var view = studios.OpenGeometry(path);
            global::Android.Util.Log.Info("lunet-e2e", "geometria=aberta");
            for (int attempt = 0; attempt < 150 && (view.Document.Objects.Length == 0 || !view.HasPreviewFrame); attempt++)
                await Task.Delay(100);
            if (view.Document.Objects.Length != 1 || !view.HasPreviewFrame)
                throw new InvalidOperationException("O Studio não apresentou uma prévia de geometria.");

            var content = FindViewById<global::Android.Views.ViewGroup>(global::Android.Resource.Id.Content);
            if (content?.GetChildAt(0) is not AvaloniaView host) throw new InvalidOperationException("Host Android ausente.");
            int[] origin = [0, 0];
            host.GetLocationOnScreen(origin);
            var tab = view.FaceTab.PointToScreen(new Avalonia.Point(view.FaceTab.Bounds.Width / 2, view.FaceTab.Bounds.Height / 2));
            global::Android.Util.Log.Info("lunet-e2e", $"geometria=plano tabX={tab.X + origin[0]} tabY={tab.Y + origin[1]}");

            // The face point is taken only after Faces opened and the layout settled: the tools sheet can move the view.
            for (int attempt = 0; attempt < 150 && !view.FaceMode; attempt++) await Task.Delay(100);
            if (!view.FaceMode) throw new InvalidOperationException("As ferramentas de Faces não abriram.");
            await Task.Delay(500);
            var point = view.PreviewViewport.PointToScreen(view.FacePoint());
            global::Android.Util.Log.Info("lunet-e2e", $"geometria=faces x={point.X + origin[0]} y={point.Y + origin[1]}");
            for (int attempt = 0; attempt < 150 && view.SelectedFaces == 0; attempt++) await Task.Delay(100);
            global::Android.Util.Log.Info("lunet-e2e", $"geometria=face selecionadas={view.SelectedFaces}");
            if (view.SelectedFaces != 1) throw new InvalidOperationException($"O toque selecionou {view.SelectedFaces} faces.");

            for (int attempt = 0; attempt < 250 && !studios.Storage.Exists(glb); attempt++) await Task.Delay(200);
            if (!studios.Storage.Exists(glb)) throw new InvalidOperationException("O Studio não exportou a geometria.");
            var saved = Lunet.Studio.Geometry.GeometryDocument.Parse(studios.Storage.ReadText(path));
            if (saved.Meshes.Length != 1 || saved.Meshes[0].Faces.Length != 8)
                throw new InvalidOperationException("O plano e a extrusão não foram gravados.");
            using var stream = new MemoryStream(studios.Storage.ReadBytes(glb));
            var reopened = Lunet.Studio.Geometry.GeometryDocument.Import(stream, _ => throw new InvalidOperationException("GLB externo."));
            if (reopened.Meshes[0].Faces.Length != 8) throw new InvalidOperationException("A malha GLB não corresponde à fonte.");
            global::Android.Util.Log.Info("lunet-e2e", "geometria=exportada faces=8");
        }
        catch (Exception ex) { global::Android.Util.Log.Error("lunet-e2e", "falhou: " + ex); }
    }

    private async Task RunMusicExportJourney(LunetShell shell)
    {
        try
        {
            const string source = "Content/Audio/ci-musica-longa.song.json";
            const string output = "Content/Audio/ci-musica-longa.wav";
            var studios = shell.Home.ShowStudios();
            var song = Lunet.Studio.Music.MusicSong.Empty("Música longa do CI");
            song.Bpm = 120;
            song.Loop = false;
            song.Order = Enumerable.Repeat(0, 100).ToList();
            song.Patterns[0].Notes.Add(new(0, 0, 36, 16, 1));
            studios.Storage.WriteText(source, song.ToJson());
            var view = studios.OpenMusic(source);
            view.Toggle(8, 0, first: true);
            _observeMusicJourney = true;
            global::Android.Util.Log.Info("lunet-e2e", "music=pronto");

            for (int attempt = 0; attempt < 200; attempt++)
            {
                if (studios.Storage.Exists(output))
                {
                    using var wav = File.OpenRead(Path.Combine(studios.Storage.RootDirectory, output));
                    using var reader = new BinaryReader(wav);
                    bool header = reader.ReadUInt32() == 0x46464952 && reader.ReadUInt32() == wav.Length - 8
                        && reader.ReadUInt32() == 0x45564157;
                    if (!header || wav.Length < 180L * 44_100 * 4)
                        throw new InvalidOperationException("Cabeçalho ou duração WAV inválidos.");
                    var saved = Lunet.Studio.Music.MusicSong.Parse(studios.Storage.ReadText(source));
                    if (saved.Patterns[0].Notes.Count != 2)
                        throw new InvalidOperationException("A edição da música não foi gravada.");
                    global::Android.Util.Log.Info("lunet-e2e", $"music=exportado bytes={wav.Length}");
                    return;
                }
                await Task.Delay(250);
            }
            throw new InvalidOperationException("O Music Studio não gravou o WAV.");
        }
        catch (Exception ex) { global::Android.Util.Log.Error("lunet-e2e", "falhou: " + ex); }
    }

    private async Task RunStudioTouchJourney(LunetShell shell)
    {
        try
        {
            const string source = "Content/Textures/ci-touch.sprite.json";
            var studios = shell.Home.ShowStudios();
            var sprite = studios.OpenSprite(source);
            var canvas = sprite.Canvas;
            for (int attempt = 0; attempt < 30 && canvas.Area.Width < 16; attempt++)
                await Task.Delay(100);
            var area = canvas.Area;
            if (area.Width < 16 || area.Height < 16) throw new InvalidOperationException("Canvas Sprite sem área útil.");

            const uint color = 0xffffa300;
            sprite.SelectColor(color);
            int width = sprite.Document.Width;
            int height = sprite.Document.Height;
            int x = width / 2;
            int y = height / 2;
            var tap = canvas.PointToScreen(new Avalonia.Point(
                area.X + (x + 0.5) * area.Width / width,
                area.Y + (y + 0.5) * area.Height / height));
            // Avalonia 12.1.3's Android PointToScreen returns pixels relative to the native host.
            // ADB input uses physical screen coordinates, including the host's inset.
            var content = FindViewById<global::Android.Views.ViewGroup>(global::Android.Resource.Id.Content);
            if (content?.GetChildAt(0) is not AvaloniaView host)
                throw new InvalidOperationException("Host Android do canvas não encontrado.");
            var hostOrigin = new int[2];
            host.GetLocationOnScreen(hostOrigin);
            void VerifySavedStroke()
            {
                canvas.StrokeEnded -= VerifySavedStroke;
                try
                {
                    if (sprite.Document.Frames[0][y * width + x] != color)
                        throw new InvalidOperationException("O toque não pintou a célula prevista.");
                    sprite.Save();
                    var saved = Lunet.Studio.SpriteDocument.Parse(studios.Storage.ReadText(source));
                    if (saved.Frames[0][y * width + x] != color || !studios.Storage.Exists("Content/Textures/ci-touch.png"))
                        throw new InvalidOperationException("A fonte reaberta ou o PNG não correspondem à edição.");
                    global::Android.Util.Log.Info("lunet-e2e", "studio=toque-salvo");
                }
                catch (Exception ex) { global::Android.Util.Log.Error("lunet-e2e", "falhou: " + ex); }
            }

            canvas.StrokeEnded += VerifySavedStroke;
            global::Android.Util.Log.Info("lunet-e2e", $"studio=pronto x={tap.X + hostOrigin[0]} y={tap.Y + hostOrigin[1]}");
        }
        catch (Exception ex) { global::Android.Util.Log.Error("lunet-e2e", "falhou: " + ex); }
    }

    private static async Task RunAiStabilityJourney(Lunet.Client.LunetShell shell)
    {
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            var host = shell.AiHost!;
            var model = new JourneyModel();
            shell.AiHost = host with { Provider = model };
            shell.CreateProject();
            var project = shell.Workspace.Project!;
            var next = shell.Workspace.Store.Create(shell.NextProjectName());
            var projectId = System.Text.Encoding.UTF8.GetBytes(project.Manifest.GameId);
            var id = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(projectId)).ToLowerInvariant();
            var historyPath = Path.Combine(host.HistoryDirectory, id + ".json");
            await Task.Run(() =>
            {
                // Stage the exact documented sample in the second workspace before switching to it.
                foreach (var path in new[] { "Game.cs", ProjectImports.Path })
                {
                    using var source = typeof(ShellActivity).Assembly.GetManifestResourceStream("lunet.ci.random-coins/" + path)
                        ?? throw new InvalidOperationException("Arquivo do exemplo ausente: " + path);
                    using var reader = new StreamReader(source);
                    next.WriteText(path, reader.ReadToEnd());
                }
                Directory.CreateDirectory(host.HistoryDirectory);
                var history = Enumerable.Range(0, 200).Select(i => new Lunet.Ai.LunetAiTurn("Lunet", $"Histórico {i}")).ToArray();
                File.WriteAllText(historyPath, System.Text.Json.JsonSerializer.Serialize(history));
            }, timeout.Token);
            shell.State.ShowPanel(Lunet.Client.Shell.SupportPanel.Ai);
            shell.State.ToggleAiSize();
            var ai = shell.WorkspaceView.Support.Ai;
            for (int turn = 0; turn < 8; turn++)
            {
                ai.Input.Text = $"Revise o Game.cs, rodada {turn}";
                await ai.SendAsync().WaitAsync(timeout.Token);
                if (ai.LastReply?.Text != "Resposta local") throw new InvalidOperationException("Resposta do teste não apareceu.");
            }
            model.WaitForStop = true;
            ai.Input.Text = "Revise o Game.cs durante a troca de jogo";
            var run = ai.SendAsync();
            await model.Waiting.Task.WaitAsync(timeout.Token);
            shell.OpenProject(next.Name);
            ai.Stop();
            await run.WaitAsync(timeout.Token);
            if (ai.Running || shell.Workspace.Project?.Manifest.GameId != next.Manifest.GameId)
                throw new InvalidOperationException("O cancelamento alterou o projeto aberto.");
            var restored = await Task.Run(() => new Lunet.Ai.LunetAiSession(project, historyPath).History, timeout.Token);
            if (restored.Count != 218 || restored[^1].Pending || !restored[^1].Text.Contains("cancelada", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Histórico incompleto depois do cancelamento.");
            global::Android.Util.Log.Info("lunet-e2e", $"ai=preservada turnos={restored.Count} idePid={Process.MyPid()}");
            // Exercise the same command as Rodar after returning from the chat and switching projects.
            await shell.RunGame();
            if (shell.State.Tab != Lunet.Client.Shell.WorkspaceTab.Game)
                throw new InvalidOperationException("O Preview do exemplo Random não abriu.");

        }
        catch (Exception ex) { global::Android.Util.Log.Error("lunet-e2e", "falhou: " + ex); }
    }

    private sealed class JourneyModel : AgentRuntime.IModelProvider
    {
        public string ProviderId => "chat-completions";
        public bool WaitForStop { get; set; }
        public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async ValueTask<AgentRuntime.ModelResponse> CompleteAsync(AgentRuntime.ModelRequest request, CancellationToken cancellationToken)
        {
            if (WaitForStop)
            {
                Waiting.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            await Task.Delay(80, cancellationToken);
            return new([new AgentRuntime.TextBlock("Resposta local")], AgentRuntime.StopReason.EndTurn,
                new AgentRuntime.Usage(1, 1, AgentRuntime.Money.Zero("USD")));
        }
    }

    private async Task RunSafJourney(LunetShell shell)
    {
        try
        {
            shell.CreateProject("ProjetoSaf", ProjectTemplate.Blank, "portrait");
            var folder = new Lunet.Client.Views.ProjectFolderView(shell, shell.ProjectFolder!);
            _safJourneyPicking = true;
            try { await folder.Connect(); }
            finally { _safJourneyPicking = false; }
            for (var i = 0; i < 40 && ReferenceEquals(shell, _shell); i++) await Task.Delay(250);
            var directShell = _shell ?? throw new IOException("Casca indisponível.");
            if (directShell.Workspace.Store.Root is not AndroidSafProjectFiles)
                throw new IOException("O jogo não migrou à pasta escolhida: " + folder.Status);
            directShell.OpenProject("ProjetoSaf");
            var editor = directShell.WorkspaceView.Code;
            var source = editor.Surface.Text;
            const string mark = "// lunet-e2e salvamento direto";
            editor.Surface.Text += "\n" + mark;
            for (var i = 0; i < 40 && editor.IsDirty; i++) await Task.Delay(250);
            var project = directShell.Workspace.Project!;
            var path = project.Manifest.EntryPoint;
            var persisted = project.ReadText(path);
            if (persisted != source + "\n" + mark || editor.IsDirty)
                throw new IOException("O salvamento no SAF não foi confirmado.");
            new AutosaveJournal(project, directShell.RecoveryPath).WriteBuffer(path, persisted + "\n// lunet-e2e rascunho", persisted);
            global::Android.Util.Log.Info("lunet-e2e", "saf=gravado rascunho=preparado");
        }
        catch (Exception ex) { global::Android.Util.Log.Error("lunet-e2e", "falhou: " + ex); }
    }

    private async Task VerifySafJourney(LunetShell shell)
    {
        try
        {
            if (shell.Workspace.Store.Root is not AndroidSafProjectFiles)
                throw new IOException("A permissão SAF não persistiu após reiniciar.");
            shell.OpenProject("ProjetoSaf");
            var editor = shell.WorkspaceView.Code;
            if (!editor.Surface.Text.EndsWith("// lunet-e2e rascunho", StringComparison.Ordinal))
                throw new IOException("O texto do rascunho não voltou ao editor.");
            for (var i = 0; i < 40 && editor.IsDirty; i++) await Task.Delay(250);
            if (editor.IsDirty || !shell.Workspace.Project!.ReadText(editor.OpenPath!).EndsWith("// lunet-e2e rascunho", StringComparison.Ordinal))
                throw new IOException("O rascunho recuperado não foi salvo.");
            global::Android.Util.Log.Info("lunet-e2e", "saf=permissao-persistida rascunho=recuperado");
        }
        catch (Exception ex) { global::Android.Util.Log.Error("lunet-e2e", "falhou: " + ex); }
    }

    private void TracePreviewReturn(bool full, string? failure)
    {
        if (!_previewJourney || _shell is not { } shell) return;
        if (!full || shell.State.Tab != Lunet.Client.Shell.WorkspaceTab.Code
            || shell.State.Level != Lunet.Client.Shell.ShellLevel.Workspace
            || shell.WorkspaceView.Code.OpenPath != _journeyFile)
        {
            global::Android.Util.Log.Error("lunet-e2e", "falhou: o preview não retornou ao arquivo aberto.");
            return;
        }
        if (failure is not null)
        {
            if (_journeyHealthyCode is not null)
            {
                shell.WorkspaceView.Code.Surface.Text = _journeyHealthyCode;
                _journeyHealthyCode = null;
            }
            global::Android.Util.Log.Info("lunet-e2e", $"preview=recuperado idePid={Process.MyPid()} motivo={failure}");
            return;
        }

        global::Android.Util.Log.Info("lunet-e2e", $"preview=cheio retorno=editor idePid={Process.MyPid()}");
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            var editor = shell.WorkspaceView.Code;
            editor.Surface.Focus();
            editor.ShowKeyboard();
            editor.Surface.Caret = 0;
            editor.Keyboard?.Shortcut("{");
            global::Android.Util.Log.Info("lunet-e2e", $"barra={(editor.KeyboardVisible ? "visivel" : "oculta")} ime={(Avalonia.Input.InputMethod.GetIsInputMethodEnabled(editor.Surface.InputTarget) ? "on" : "off")} texto={(editor.Surface.Text).Split('\n')[0]}");
        }, Avalonia.Threading.DispatcherPriority.Background);
    }
#endif
}
