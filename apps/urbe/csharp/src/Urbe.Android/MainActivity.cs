using Android.App;
using Android.Content;
using AndroidUri = Android.Net.Uri;
using Android.Content.PM;
using Android.Runtime;
using Android.Speech;
using Android.Views;
using Avalonia.Android;
using Urbe.Client;

// the Assistente talks to the model provider the person connects (OpenRouter, Anthropic, OpenAI, Gemini, Ollama…)
[assembly: UsesPermission(Android.Manifest.Permission.Internet)]
// UC-56 (NN-016): the in-app "Nota rápida" asks the system recognizer (RecognizerIntent) by intent; that app holds the
// microphone and only the text comes back. The home-screen widget records by itself (UC-66): its permissions
// (RECORD_AUDIO, foreground service of type microphone, notifications) are declared in VoiceNoteService.cs.

namespace Urbe.AndroidHost;

/// <summary>The name on the launcher: the beta channel (DEC-0048) or the preview built for each PR.</summary>
internal static class AppInfo
{
#if URBE_BETA
    public const string Name = "Numa";
#else
    public const string Name = "Numa (prévia)";
#endif
}

// http:// is allowed only for a development server on the device itself or the emulator host (Resources/xml/network_security_config.xml);
// every other address needs https (the client refuses plain http for non-loopback addresses too)
[Application(Label = AppInfo.Name, Icon = "@drawable/icon", NetworkSecurityConfig = "@xml/network_security_config")]
public sealed class UrbeAndroidApplication : AvaloniaAndroidApplication<UrbeApp>
{
    public UrbeAndroidApplication(IntPtr javaReference, JniHandleOwnership transfer) : base(javaReference, transfer)
    {
        UrbeApp.VaultStorageFactory = () => new AndroidVaultStorage();
#if URBE_EMULATOR
        // CI emulator only (never the beta): the example vault adb copies (run-as) into the app's files opens without the picker
        var e2e = System.IO.Path.Combine(Android.App.Application.Context.FilesDir?.AbsolutePath ?? "", "e2e-vault");
        Android.Util.Log.Info("urbe-e2e", System.IO.Directory.Exists(e2e) ? "vault de exemplo: " + System.IO.Directory.GetFiles(e2e, "*", System.IO.SearchOption.AllDirectories).Length + " arquivos" : "sem vault de exemplo");
        if (System.IO.Directory.Exists(e2e))
        {
            var selection = System.IO.Path.Combine(Android.App.Application.Context.FilesDir?.AbsolutePath ?? System.IO.Path.GetTempPath(), "e2e-vault.json");
            System.IO.File.WriteAllText(selection, System.Text.Json.JsonSerializer.Serialize(new { Folder = e2e }));
            UrbeApp.VaultStorageFactory = () => new FolderVaultStorage(_ => Task.FromResult<string?>(e2e), selection);
        }
#endif
        // HTML, PDF, audio and video seen inside the Urbe (ADD-0023)
        AndroidContentViewers.Register();
        // the Assistente's alarm clock, calendar and e-mail (each off until the person allows it)
        AndroidDevice.Register();
        // the Notas state kept on the device (favourites, recents), in the app's private files
        UrbeApp.LocalStatePath = System.IO.Path.Combine(Android.App.Application.Context.FilesDir?.AbsolutePath ?? System.IO.Path.GetTempPath(), "notes-state.json");
        UrbeApp.OpeningNamesPath = System.IO.Path.Combine(Android.App.Application.Context.FilesDir?.AbsolutePath ?? System.IO.Path.GetTempPath(), "opening-names.json");
        // the Assistente's conversations, providers and keys: only in the app's private files, never in the vault
        // the errors nobody caught: written to the app's files and kept from closing the app (Configurações → Relatório de erros)
        CrashLog.FilePath = System.IO.Path.Combine(Android.App.Application.Context.FilesDir?.AbsolutePath ?? System.IO.Path.GetTempPath(), "erros.log");
        AndroidEnvironment.UnhandledExceptionRaiser += (_, e) => { CrashLog.Write(e.Exception, "android"); e.Handled = true; };
        UrbeApp.AssistantFolder = System.IO.Path.Combine(Android.App.Application.Context.FilesDir?.AbsolutePath ?? System.IO.Path.GetTempPath(), "assistant");
        // the offline AI was removed (16/11/2026): the models it downloaded into the app's private files go, to free the space
        try { System.IO.Directory.Delete(System.IO.Path.Combine(Android.App.Application.Context.FilesDir?.AbsolutePath ?? "", "local-ai"), true); }
        catch (System.IO.IOException) { } catch (UnauthorizedAccessException) { }
        // Configurações → Verificar atualização: the APK of the newest direct release, over the installed one
        UrbeApp.UpdateAsset = Urbe.Core.AppUpdate.AndroidAsset;
        try
        {
            var context = Android.App.Application.Context;
#pragma warning disable CA1422, CS0618 // the flags overload is the one every supported Android has
            UrbeApp.InstalledVersion = context.PackageManager?.GetPackageInfo(context.PackageName ?? "", (Android.Content.PM.PackageInfoFlags)0)?.VersionName;
#pragma warning restore CA1422, CS0618
        }
        catch (Exception) { /* the check still shows the newest release */ }
    }
}

[Activity(
    Label = AppInfo.Name,
    Theme = "@style/UrbeTheme",
    Icon = "@drawable/icon",
    MainLauncher = true,
    // Soft keyboard resizes the view so the editor caret stays visible (1.8.4 REQ-107 behaviour).
    WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize | ConfigChanges.UiMode |
        ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Keyboard |
        ConfigChanges.KeyboardHidden | ConfigChanges.Density)]
public sealed class MainActivity : AvaloniaMainActivity
{
    private const int OpenVaultTreeRequest = 8416;
    private const int SpeechRequest = 8417;
    private const int AiNotificationPermissionRequest = 8418;
    private bool _openAssistantRequested;
    public static bool IsVisibleToUser { get; private set; }
    /// <summary>The intent extra the home-screen widget sets to start a quick voice note (UC-56).</summary>
    public const string VoiceExtra = "urbe.voice";
    private TaskCompletionSource<AndroidUri?>? _folderPicker;
    private TaskCompletionSource<string?>? _speech;
    public static MainActivity? Current { get; private set; }

    protected override void OnCreate(Android.OS.Bundle? savedInstanceState)
    {
        Current = this;
        base.OnCreate(savedInstanceState);
        // Avalonia owns both physical Back and predictive gestures; consume only when Urbe navigates.
        BackRequested += (_, e) => { if (UrbeApp.ActiveView?.HandleSystemBack() == true) e.Handled = true; };
        PlatformAssistantActivity.Publish = AssistantRunService.Publish;
        PlatformAssistantActivity.RequestNotificationPermission = RequestAiNotificationPermission;
        // the editor asks for the keyboard when a block becomes an edit box: Android does not always open it by itself (UC-48)
        PlatformInput.ShowKeyboard = () => Window?.DecorView is { } root && GetSystemService(InputMethodService) is Android.Views.InputMethods.InputMethodManager ime
            ? ShowKeyboard(root, ime) : false;
        // UC-56: the system recognizer listens and records (its own app and permission); this app gets only the text
        PlatformVoice.Transcribe = () => Current is { } activity ? activity.RecognizeSpeechAsync() : Task.FromResult<string?>(null);
        // UC-66: the widget's voice notes not yet in the vault are offered again ("Tentar") once the vault is shown
        PlatformVoice.Backlog = VoiceNotes.Backlog(ApplicationContext ?? this);
        // CST-058: an audio file of the vault into a note (decoded and transcribed on the device, Android 13+)
        AudioDecoder.Install(ApplicationContext ?? this);
        SpeechSynth.Install();
        // CST-209: a video publication exported as an H.264 MP4 (MediaCodec + MediaMuxer)
        AndroidVideoEncoder.Install();
        VoiceNoteWidget.Refresh(this, VoiceNoteService.IsRecording);
        // UC-69 (UX.md P7): haptics through the view, which follows the system touch-feedback setting and needs no VIBRATE permission
        Urbe.Client.Ui.PlatformHaptics.Perform = kind => Current?.Window?.DecorView?.PerformHapticFeedback(Haptic(kind));
        // "Remover animações" (animator duration scale 0) turns the interface's motion off (P6, P12)
        UrbeTokens.Motion.Reduced = Android.Provider.Settings.Global.GetFloat(ContentResolver, Android.Provider.Settings.Global.AnimatorDurationScale, 1f) == 0f;
        HandleVoiceIntent(Intent);
        HandleAssistantIntent(Intent);
        HandleTestIntent(Intent);
    }

    private static FeedbackConstants Haptic(Urbe.Client.Ui.HapticKind kind) => kind switch
    {
        Urbe.Client.Ui.HapticKind.Hold => FeedbackConstants.LongPress,
        Urbe.Client.Ui.HapticKind.Confirm => OperatingSystem.IsAndroidVersionAtLeast(30) ? FeedbackConstants.Confirm : FeedbackConstants.ContextClick,
        Urbe.Client.Ui.HapticKind.Error => OperatingSystem.IsAndroidVersionAtLeast(30) ? FeedbackConstants.Reject : FeedbackConstants.LongPress,
        _ => FeedbackConstants.KeyboardTap
    };

    protected override void OnNewIntent(Intent? intent)
    {
        base.OnNewIntent(intent);
        HandleVoiceIntent(intent);
        HandleAssistantIntent(intent);
        HandleTestIntent(intent);
    }

    /// <summary>CI emulator only: <c>am start --es urbe.open Pasta/Arquivo</c> opens it; <c>--ez urbe.play true</c> then plays the video preview.</summary>
    private static void HandleTestIntent(Intent? intent)
    {
#if URBE_EMULATOR
        HandleTablesTestIntent(intent);
        if (intent?.GetStringExtra("urbe.open") is not { Length: > 0 } path) return;
        bool play = intent.GetBooleanExtra("urbe.play", false);
        Android.Util.Log.Info("urbe-e2e", "abrir " + path + (play ? " e tocar" : ""));
        intent.RemoveExtra("urbe.open");
        Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
        {
            if (UrbeApp.ActiveView is not { } view) return;
            view.OpenNoteByPath(path);
            if (!play) return;
            await Task.Delay(1500);
            view.PlayVideoPreview();
        }, Avalonia.Threading.DispatcherPriority.Background);
#endif
    }

    /// <summary>
    /// CI emulator only (the tables laboratory, #1107): <c>--es urbe.sync "url,espaço,token"</c> turns sync on as Sincronização would, for a
    /// disposable eco-sync reached through <c>adb reverse</c> (loopback); <c>--ez urbe.table true</c> opens "Tabela de dados". What happens is
    /// logged under urbe-e2e; rows are created and read on the screen.
    /// </summary>
    private static void HandleTablesTestIntent(Intent? intent)
    {
#if URBE_EMULATOR
        var sync = intent?.GetStringExtra("urbe.sync");
        bool table = intent?.GetBooleanExtra("urbe.table", false) ?? false;
        if (sync is not { Length: > 0 } && !table) return;
        intent!.RemoveExtra("urbe.sync");
        intent.RemoveExtra("urbe.table");
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (UrbeApp.ActiveView is not { } view) { Android.Util.Log.Info("urbe-e2e", "tabelas: sem tela ativa"); return; }
            if (sync is { Length: > 0 } && sync.Split(',') is [var url, var space, var token])
                Android.Util.Log.Info("urbe-e2e", "sincronização: " + (view.ApplySyncSettings(true, url, space, token) ?? "ligada"));
            if (table)
            {
                view.ShowTypedData();
                Android.Util.Log.Info("urbe-e2e", "tabela aberta: " + (view.TypedDataPanel?.Table.Selected ?? "nenhuma"));
            }
            var st = view.SyncStatus;   // what Sincronização would say: the laboratory reads it when a row does not leave
            Android.Util.Log.Info("urbe-e2e", "sincronização agora: " + st.Phase + ", pendentes " + st.Pending + ", sem conexão " + st.Offline + (st.Detail is { } d ? ", " + d : ""));
            const System.Reflection.BindingFlags Any = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
            if (typeof(Urbe.Client.MainView).GetField("_syncCoordinator", Any)?.GetValue(view) is Urbe.Client.NoteSyncCoordinator c)
            {
                var failures = typeof(Urbe.Client.NoteSyncCoordinator).GetField("_failures", Any)?.GetValue(c);
                var last = typeof(Urbe.Client.NoteSyncCoordinator).GetField("_lastException", Any)?.GetValue(c) as Exception;
                Android.Util.Log.Info("urbe-e2e", "trabalhador: parado " + c.Stopped.IsCompleted + ", falhas " + failures
                    + (last is null ? "" : ", última: " + last.ToString().Replace('\n', ' ')[..Math.Min(1500, last.ToString().Length)]));
            }
            else Android.Util.Log.Info("urbe-e2e", "trabalhador: nenhum");
        }, Avalonia.Threading.DispatcherPriority.Background);
#endif
    }

    private void HandleAssistantIntent(Intent? intent)
    {
        if (intent?.Action != "app.urbe.ai.OPEN") return;
        _openAssistantRequested = true;
        intent.SetAction(null);
        if (IsVisibleToUser) ShowRequestedAssistant();
    }

    private void ShowRequestedAssistant()
    {
        if (!_openAssistantRequested) return;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (UrbeApp.ActiveView is not { } view) return;
            _openAssistantRequested = false;
            view.Assistant.Open();
        }, Avalonia.Threading.DispatcherPriority.Background);
    }

    private void RequestAiNotificationPermission()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(33) ||
            CheckSelfPermission("android.permission.POST_NOTIFICATIONS") == Permission.Granted) return;
        RequestPermissions(["android.permission.POST_NOTIFICATIONS"], AiNotificationPermissionRequest);
    }

    /// <summary>
    /// An intent with <see cref="VoiceExtra"/> (the UC-56 widget's old tap; the widget now records by itself, UC-66):
    /// the quick note starts once the vault is shown; the extra is consumed so it runs once.
    /// </summary>
    private static void HandleVoiceIntent(Intent? intent)
    {
        if (intent is null || !intent.GetBooleanExtra(VoiceExtra, false)) return;
        intent.RemoveExtra(VoiceExtra);
        PlatformVoice.RequestQuickNote();
    }

    /// <summary>RecognizerIntent.ACTION_RECOGNIZE_SPEECH in pt-BR: the best result, or null when cancelled.</summary>
    public Task<string?> RecognizeSpeechAsync()
    {
        if (_speech is not null) return Task.FromResult<string?>(null);
        var intent = new Intent(RecognizerIntent.ActionRecognizeSpeech);
        intent.PutExtra(RecognizerIntent.ExtraLanguageModel, RecognizerIntent.LanguageModelFreeForm);
        intent.PutExtra(RecognizerIntent.ExtraLanguage, "pt-BR");
        intent.PutExtra(RecognizerIntent.ExtraPrompt, "Fale sua nota rápida");
        intent.PutExtra(RecognizerIntent.ExtraMaxResults, 1);
        var pending = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _speech = pending;
        try { StartActivityForResult(intent, SpeechRequest); }
        catch (ActivityNotFoundException)
        {
            _speech = null;
            throw new InvalidOperationException("Este aparelho não tem um reconhecedor de voz. Instale ou ative o app de digitação por voz do Google (ou outro) e tente de novo.");
        }
        return pending.Task;
    }

    private static bool ShowKeyboard(View root, Android.Views.InputMethods.InputMethodManager ime)
    {
        var target = root.FindFocus() ?? root;
        // a direct tap on the text is an explicit request (what EditText does on a tap): Implicit is ignored by Android
        // once the person has closed the keyboard (Back), and then a tap on the line did not bring it back
        return ime.ShowSoftInput(target, (Android.Views.InputMethods.ShowFlags)0);
    }

    /// <summary>workspace.js flushPending on visibilitychange hidden: write a pending map now.</summary>
    protected override void OnResume()
    {
        base.OnResume();
        IsVisibleToUser = true;
        UiStallWatch.Resume();
        ShowRequestedAssistant();
        // what was deleted or created in the folder while the app was away shows now (1:1 with the device)
        UrbeApp.RefreshOnForeground();
    }

    protected override void OnPause()
    {
        IsVisibleToUser = false;
        UiStallWatch.Pause();
        UrbeApp.FlushPendingOnBackground();
        base.OnPause();
    }

    protected override void OnDestroy()
    {
        if (ReferenceEquals(Current, this))
        {
            Current = null;
            IsVisibleToUser = false;
        }
        _speech?.TrySetResult(null);
        _speech = null;
        base.OnDestroy();
    }

    public Task<AndroidUri?> PickVaultFolderAsync()
    {
        if (_folderPicker is not null)
            throw new InvalidOperationException("Já existe uma seleção de pasta em andamento.");
        _folderPicker = new TaskCompletionSource<AndroidUri?>(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            var intent = new Intent(Intent.ActionOpenDocumentTree);
            intent.AddFlags(ActivityFlags.GrantReadUriPermission |
                            ActivityFlags.GrantWriteUriPermission |
                            ActivityFlags.GrantPersistableUriPermission |
                            ActivityFlags.GrantPrefixUriPermission);
            StartActivityForResult(intent, OpenVaultTreeRequest);
        }
        catch (Exception exception)
        {
            _folderPicker.TrySetException(exception);
            _folderPicker = null;
            throw;
        }
        return _folderPicker.Task;
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == SpeechRequest)
        {
            var speech = _speech;
            _speech = null;
            speech?.TrySetResult(resultCode == Result.Ok
                ? data?.GetStringArrayListExtra(RecognizerIntent.ExtraResults)?.FirstOrDefault()
                : null);
            return;
        }
        if (requestCode != OpenVaultTreeRequest) return;
        var pending = _folderPicker;
        _folderPicker = null;
        if (pending is null) return;
        if (resultCode != Result.Ok || data?.Data is null)
        {
            pending.TrySetResult(null);
            return;
        }
        try
        {
            var allowed = data.Flags &
                (ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
            if (!allowed.HasFlag(ActivityFlags.GrantReadUriPermission) ||
                !allowed.HasFlag(ActivityFlags.GrantWriteUriPermission))
                throw new UnauthorizedAccessException("A pasta precisa autorizar leitura e gravação.");
            ContentResolver!.TakePersistableUriPermission(data.Data, allowed);
            pending.TrySetResult(data.Data);
        }
        catch (Exception exception) { pending.TrySetException(exception); }
    }
}
