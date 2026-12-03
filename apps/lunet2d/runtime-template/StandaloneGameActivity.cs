using System.Numerics;
using System.Text.Json;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Opengl;
using Android.OS;
using Android.Views;
using Android.Widget;
using Lunet.Android.Gles;
using Lunet.Android.Wgpu;
using Lunet.Input;
using Lunet.Storage;

namespace Lunet.Android;

/// <summary>Minimal standalone game host for the F9 packaging experiment; no editor UI.</summary>
// A game owns the whole screen: no title bar, no status bar (the default theme drew a "Lunet Game" action bar over
// every exported game and shifted its surface down, so touches landed above what they aimed at).
[Activity(Label = "Lunet Game", MainLauncher = true, Exported = true,
    Theme = "@android:style/Theme.DeviceDefault.NoActionBar.Fullscreen",
    ScreenOrientation = ScreenOrientation.Portrait,
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.ScreenSize)]
public sealed class StandaloneGameActivity : Activity
{
    private SurfaceView? _surface;
    private GLSurfaceView? _glSurface;
    private WgpuSurfaceView? _wgpuSurface;
    private PreviewRenderer? _renderer;
    private AndroidGameImagePicker? _imagePicker;

    /// <summary>Immersive: the system bars come back with a swipe from the edge and hide again (games, not apps).</summary>
    private void HideSystemBars()
    {
        try { HideSystemBarsCore(); }
        catch (Java.Lang.Exception ex) { global::Android.Util.Log.Warn("LunetGame", "Barras do sistema mantidas: " + ex.Message); }
    }

    private void HideSystemBarsCore()
    {
        if (Window is not { } window) return;
        if (OperatingSystem.IsAndroidVersionAtLeast(30) && window.InsetsController is { } insets)
        {
            window.SetDecorFitsSystemWindows(false);
            insets.Hide(WindowInsets.Type.SystemBars());
            insets.SystemBarsBehavior = (int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
        }
        else
        {
#pragma warning disable CA1422 // the pre-30 path
            window.DecorView.SystemUiVisibility = (StatusBarVisibility)(SystemUiFlags.Fullscreen | SystemUiFlags.HideNavigation
                | SystemUiFlags.ImmersiveSticky | SystemUiFlags.LayoutStable | SystemUiFlags.LayoutFullscreen | SystemUiFlags.LayoutHideNavigation);
#pragma warning restore CA1422
        }
    }

    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (hasFocus) HideSystemBars();
    }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        try
        {
            using var assemblyStream = Assets!.Open("game/Game.dll");
            using var buffer = new MemoryStream();
            assemblyStream.CopyTo(buffer);

            var (useWgpu, defaults) = ReadManifest();
            _imagePicker = new AndroidGameImagePicker(this);
            _renderer = new PreviewRenderer(
                buffer.ToArray(), null, new PackagedContentSource(Assets),
                () => new AndroidAudioBackend(Path.Combine(CacheDir!.AbsolutePath, "audio"),
                    message => global::Android.Util.Log.Error("LunetGame", message)),
                new DirectorySaveStore(Path.Combine(FilesDir!.AbsolutePath, "saves")),
                new AndroidHaptics(this),
                (level, message) => global::Android.Util.Log.Info("LunetGame", level + ": " + message),
                _imagePicker, onFatal: message => RunOnUiThread(() =>
                {
                    Toast.MakeText(this, message, ToastLength.Long)?.Show();
                    Finish();
                }), defaults: defaults);

            if (useWgpu) _surface = _wgpuSurface = new WgpuSurfaceView(this, _renderer);
            else
            {
                _surface = _glSurface = new GLSurfaceView(this);
                _glSurface.SetEGLContextClientVersion(3);
                _glSurface.PreserveEGLContextOnPause = true;
                _glSurface.SetRenderer(new GlesSurfaceRenderer(_renderer));
                _glSurface.RenderMode = Rendermode.Continuously;
            }
            _surface.Touch += OnTouch;
            _renderer.SetDisplay(Resources!.DisplayMetrics!.Density, 0, 0, 0, 0);
            SetContentView(_surface);
            HideSystemBars(); // after the content: the insets controller needs the window's decor
        }
        catch (Exception ex)
        {
            global::Android.Util.Log.Error("LunetGame", ex.ToString());
            Toast.MakeText(this, "Falha ao iniciar jogo: " + ex.Message, ToastLength.Long)?.Show();
            Finish();
        }
    }

    private (bool Wgpu, Lunet.Runtime.ProjectGameDefaults? Defaults) ReadManifest()
    {
        if (Assets?.List("game")?.Contains("lunet.json", StringComparer.Ordinal) != true) return (false, null);
        using var source = Assets.Open("game/lunet.json");
        using var manifest = JsonDocument.Parse(source);
        return (manifest.RootElement.TryGetProperty("graphicsBackend", out var backend) && backend.GetString() == "wgpu",
            Lunet.Runtime.ProjectGameDefaults.FromManifest(manifest.RootElement));
    }

    private void OnTouch(object? sender, View.TouchEventArgs args)
    {
        if (args.Event is not { } e || _renderer is null) return;
        var touches = new TouchPoint[e.PointerCount];
        var action = e.ActionMasked;
        var changed = e.ActionIndex;
        for (int i = 0; i < touches.Length; i++)
        {
            var phase = TouchPhase.Moved;
            if (action is MotionEventActions.Down or MotionEventActions.PointerDown && i == changed)
                phase = TouchPhase.Pressed;
            else if (action is MotionEventActions.Up or MotionEventActions.PointerUp && i == changed)
                phase = TouchPhase.Released;
            else if (action == MotionEventActions.Cancel)
                phase = TouchPhase.Cancelled;
            touches[i] = new TouchPoint(e.GetPointerId(i), phase, new Vector2(e.GetX(i), e.GetY(i)));
        }
        _renderer.SetTouches(touches);
        args.Handled = true;
    }

    protected override void OnActivityResult(int requestCode, Result resultCode, Intent? data)
    {
        base.OnActivityResult(requestCode, resultCode, data);
        if (requestCode == AndroidGameImagePicker.RequestCode)
            _imagePicker?.Complete(resultCode == Result.Ok ? data?.Data : null);
    }

    protected override void OnPause()
    {
        _renderer?.SetAppPaused(true);
        // Match PreviewHost: deliver Game.OnPause on GL before GLSurfaceView suspends it.
        if (_glSurface is not null && _renderer is { } renderer)
            _glSurface.QueueEvent(renderer.PauseForBackground);
        _glSurface?.OnPause();
        _wgpuSurface?.Pause();
        base.OnPause();
    }

    protected override void OnResume()
    {
        base.OnResume();
        _glSurface?.OnResume();
        _wgpuSurface?.Resume();
        _renderer?.SetAppPaused(false);
    }

    protected override void OnDestroy()
    {
        if (_surface is not null) _surface.Touch -= OnTouch;
        if (_wgpuSurface is not null) _wgpuSurface.Shutdown();
        else if (_glSurface is not null && _renderer is { } renderer)
        {
            _glSurface.QueueEvent(renderer.Shutdown);
            _glSurface.OnPause();
        }
        base.OnDestroy();
    }
}
