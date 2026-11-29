using Android.App;
using Android.Graphics;
using Android.Hardware;
using Android.Opengl;
using Android.OS;
using Android.Views;
using Android.Widget;
using Lunet.Android.Gles;
using Lunet.Android.Wgpu;
using Lunet.Input;
using Lunet.Runtime.Profiling;
using AndroidColor = Android.Graphics.Color;

namespace Lunet.Android;

/// <summary>
/// Tela do Preview: superfície OpenGL, controles (Stop, Restart, Pause, Step), Inspector, console sobreposto, sensores, toque,
/// teclado e controle. Usada pelo Preview rápido (no processo do IDE) e pelo Preview isolado (processo separado).
/// </summary>
internal sealed class PreviewHost : FrameLayout, ISensorEventListener
{
    private readonly Activity _activity;
    private readonly PreviewRenderer _renderer;
    private readonly SurfaceView _surface;
    private readonly GLSurfaceView? _glView;
    private readonly WgpuSurfaceView? _wgpuView;
    private readonly InspectorPanel _inspector;
    private readonly TextView _console;
    private readonly TextView _profiler;
    private readonly ScrollView _profilerScroll;
    private readonly Handler _profilerHandler = new(Looper.MainLooper!);
    private bool _profilerVisible;
    private string? _lastProfilerReport;
    private int _gc0, _gc1, _gc2;
    private readonly bool _highRefresh;
    private SensorManager? _sensors;
    private bool _paused;
    private bool _disposed;
    private GamepadButtons _padButtons;
    private System.Numerics.Vector2 _padLeft, _padRight;
    private float _padLeftTrigger, _padRightTrigger;
    private bool _padSeen;

    public PreviewHost(Activity activity, PreviewRenderer renderer, Func<IReadOnlyList<string>> projectFiles, Action onStop, bool highRefresh, bool gameplay = false, bool useWgpu = false) : base(activity)
    {
        _activity = activity;
        _renderer = renderer;
        _highRefresh = highRefresh;
        var density = activity.Resources!.DisplayMetrics!.Density;

        if (useWgpu) _surface = _wgpuView = new WgpuSurfaceView(activity, renderer);
        else
        {
            _surface = _glView = new GLSurfaceView(activity);
            _glView.SetEGLContextClientVersion(3);
            _glView.PreserveEGLContextOnPause = true;
            _glView.SetRenderer(new GlesSurfaceRenderer(renderer));
            _glView.RenderMode = Rendermode.Continuously;
        }
        _surface.Touch += OnTouch;
        AddView(_surface, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.MatchParent));

        var controls = new LinearLayout(activity) { Orientation = Orientation.Horizontal, Elevation = 8 * density };
        controls.Background = LunetUi.Shape(activity, AndroidColor.Argb(214, 21, 26, 35), 99, LunetUi.Border);
        controls.SetPadding((int)(4 * density), (int)(2 * density), (int)(4 * density), (int)(2 * density));
        controls.AddView(MakeButton("■", onStop, "Parar e voltar ao código"));
        controls.AddView(MakeButton("↻", renderer.RequestRestart, "Reiniciar o jogo"));
        Button? pause = null;
        pause = MakeButton("⏸", () =>
        {
            _paused = !_paused;
            renderer.SetPaused(_paused);
            LunetUi.SetLabel(pause!, _paused ? "▶" : "⏸");
            pause.ContentDescription = _paused ? "Continuar" : "Pausar";
        }, "Pausar");
        controls.AddView(pause);
        controls.AddView(MakeButton("⏭", renderer.RequestStep, "Avançar um quadro"));
        controls.AddView(MakeButton("🔍", ToggleInspector, "Inspecionar objetos do jogo"));
        controls.AddView(MakeButton("▥", ToggleProfiler, "Desempenho"));
        AddView(controls, new LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Top | GravityFlags.CenterHorizontal)
        { TopMargin = (int)(10 * density) });

        _inspector = new InspectorPanel(activity, () => renderer.CurrentGame, projectFiles) { Visibility = ViewStates.Gone };
        AddView(_inspector, new LayoutParams((int)(320 * density), ViewGroup.LayoutParams.MatchParent, GravityFlags.Right));

        _profiler = new TextView(activity) { TextSize = 12, Clickable = false, Focusable = false };
        _profiler.SetTextColor(AndroidColor.White);
        _profiler.SetBackgroundColor(AndroidColor.Argb(228, 15, 22, 33));
        _profiler.SetPadding((int)(10 * density), (int)(10 * density), (int)(10 * density), (int)(10 * density));
        _profilerScroll = new ScrollView(activity) { Visibility = ViewStates.Gone };
        _profilerScroll.AddView(_profiler);
        AddView(_profilerScroll, new LayoutParams((int)(238 * density),
            ViewGroup.LayoutParams.MatchParent, GravityFlags.Top | GravityFlags.Right)
        {
            TopMargin = (int)(56 * density),
            BottomMargin = (int)(48 * density),
            RightMargin = (int)(8 * density)
        });

        _console = new TextView(activity) { TextSize = 11, Clickable = false, Focusable = false };
        _console.SetTextColor(AndroidColor.White);
        _console.SetBackgroundColor(AndroidColor.Argb(110, 0, 0, 0));
        AddView(_console, new LayoutParams(ViewGroup.LayoutParams.MatchParent, ViewGroup.LayoutParams.WrapContent, GravityFlags.Bottom));

        if (gameplay)
        {
            controls.Visibility = ViewStates.Gone;
            _console.Visibility = ViewStates.Gone;
        }
        RequestHighRefreshRate(highRefresh);
        _surface.LayoutChange += (_, _) => UpdateDisplayInfo();
        _surface.Post(UpdateDisplayInfo);
        StartSensors();
    }

    private Button MakeButton(string label, Action action, string description)
    {
        var button = LunetUi.Icon(_activity, label, description, action);
        button.SetTextColor(LunetUi.Text);
        (button as IconButton)?.SyncIconColor();
        button.LayoutParameters = new LinearLayout.LayoutParams(LunetUi.Dp(_activity, 46), LunetUi.Dp(_activity, 44));
        return button;
    }

    public void ToggleInspector()
    {
        if (_inspector.Visibility != ViewStates.Visible) HideProfiler();
        _inspector.Visibility = _inspector.Visibility == ViewStates.Visible ? ViewStates.Gone : ViewStates.Visible;
    }

    public void ToggleProfiler()
    {
        if (_profilerVisible)
        {
            HideProfiler();
            return;
        }
        _inspector.Visibility = ViewStates.Gone;
        _lastProfilerReport = null;
        _profilerVisible = true;
        _profilerScroll.Visibility = ViewStates.Visible;
        _gc0 = GC.CollectionCount(0);
        _gc1 = GC.CollectionCount(1);
        _gc2 = GC.CollectionCount(2);
        _renderer.SetProfilingEnabled(true);
        _profilerHandler.RemoveCallbacksAndMessages(null);
        RefreshProfiler();
    }

    private void HideProfiler()
    {
        CaptureProfilerReport();
        _profilerVisible = false;
        _profilerScroll.Visibility = ViewStates.Gone;
        _renderer.SetProfilingEnabled(false);
        _profilerHandler.RemoveCallbacksAndMessages(null);
    }

    private void RefreshProfiler()
    {
        if (_disposed || !_profilerVisible) return;
        _profiler.Text = CaptureProfilerReport() ?? "PROFILER  |  coletando...";
        _profilerHandler.PostDelayed(RefreshProfiler, 300);
    }

    /// <summary>Última janela efetivamente medida, preservada ao ocultar Perf e antes de destruir o renderer.</summary>
    public string? CaptureProfilerReport()
    {
        if (_profilerVisible)
        {
            var frame = _renderer.Performance;
            if (frame.Samples > 0)
                _lastProfilerReport = PreviewProfilerReport.Format(frame, DateTimeOffset.Now, _renderer.ProfilerIsPaused,
                    GC.GetTotalMemory(false), _renderer.EstimatedTextureBytes, _renderer.PeakTextureBytes,
                    _renderer.LiveTextureCount, GC.CollectionCount(0) - _gc0,
                    GC.CollectionCount(1) - _gc1, GC.CollectionCount(2) - _gc2, _renderer.MusicUnderruns);
        }
        return _lastProfilerReport;
    }

    /// <summary>Mostra as últimas linhas do console sobre o jogo.</summary>
    public void SetConsole(string text) => _console.Text = text;

    public void Pause()
    {
        if (_disposed) return;
        _profilerHandler.RemoveCallbacksAndMessages(null);
        _renderer.SetAppPaused(true);
        if (_glView is not null)
        {
            _glView.QueueEvent(_renderer.PauseForBackground);
            _glView.OnPause();
        }
        else _wgpuView!.Pause();
        StopSensors();
    }

    public void Resume()
    {
        if (_disposed) return;
        if (_profilerVisible) _profilerHandler.Post(RefreshProfiler);
        _glView?.OnResume();
        _wgpuView?.Resume();
        _renderer.SetAppPaused(false);
        StartSensors();
    }

    /// <summary>Encerra o jogo e libera os recursos gráficos.</summary>
    public void Shutdown()
    {
        if (_disposed) return;
        _disposed = true;
        HideProfiler();
        StopSensors();
        RequestHighRefreshRate(false);
        _surface.Touch -= OnTouch;
        var renderer = _renderer;
        if (_glView is not null)
        {
            _glView.QueueEvent(renderer.Shutdown);
            _glView.OnPause();
        }
        else _wgpuView!.Shutdown();
    }

    // ---------- Tela ----------

    /// <summary>Pede ao sistema o modo de tela de maior taxa de atualização (mesma resolução), para 90/120 Hz onde houver.</summary>
    private void RequestHighRefreshRate(bool enable)
    {
        if (enable && !_highRefresh) return;
        try
        {
            var window = _activity.Window;
            var attributes = window?.Attributes;
            var display = _activity.WindowManager?.DefaultDisplay;
            if (window is null || attributes is null || display is null) return;
            if (!enable)
            {
                attributes.PreferredDisplayModeId = 0;
            }
            else
            {
                var current = display.GetMode();
                var best = display.GetSupportedModes()?
                    .Where(m => m.PhysicalWidth == current.PhysicalWidth && m.PhysicalHeight == current.PhysicalHeight)
                    .OrderByDescending(m => m.RefreshRate)
                    .FirstOrDefault();
                if (best is null) return;
                attributes.PreferredDisplayModeId = best.ModeId;
            }
            window.Attributes = attributes;
        }
        catch (Exception ex) when (ex is Java.Lang.Exception or InvalidOperationException)
        {
            // Não é essencial: sem alta taxa, o jogo roda em 60 Hz.
        }
    }

    /// <summary>Envia ao jogo a densidade da tela e os recuos seguros (recorte de câmera, cantos arredondados).</summary>
    private void UpdateDisplayInfo()
    {
        int left = 0, top = 0, right = 0, bottom = 0;
        var cutout = _surface.RootWindowInsets?.DisplayCutout;
        if (cutout is not null)
        {
            var location = new int[2];
            _surface.GetLocationInWindow(location);
            left = Math.Max(0, cutout.SafeInsetLeft - location[0]);
            top = Math.Max(0, cutout.SafeInsetTop - location[1]);
            right = cutout.SafeInsetRight;
            bottom = cutout.SafeInsetBottom;
        }
        _renderer.SetDisplay(Resources!.DisplayMetrics!.Density, left, top, right, bottom);
    }

    // ---------- Sensores ----------

    private void StartSensors()
    {
        if (_sensors is not null || _disposed) return;
        _sensors = _activity.GetSystemService(global::Android.Content.Context.SensorService) as SensorManager;
        var accelerometer = _sensors?.GetDefaultSensor(SensorType.Accelerometer);
        if (accelerometer is not null) _sensors!.RegisterListener(this, accelerometer, SensorDelay.Game);
        var gyroscope = _sensors?.GetDefaultSensor(SensorType.Gyroscope);
        if (gyroscope is not null) _sensors!.RegisterListener(this, gyroscope, SensorDelay.Game);
    }

    private void StopSensors()
    {
        _sensors?.UnregisterListener(this);
        _sensors = null;
    }

    public void OnAccuracyChanged(Sensor? sensor, SensorStatus accuracy) { }

    public void OnSensorChanged(SensorEvent? e)
    {
        if (e?.Values is not { Count: >= 3 } v) return;
        var value = new System.Numerics.Vector3(v[0], v[1], v[2]);
        if (e.Sensor?.Type == SensorType.Gyroscope) _renderer.SetGyroscope(value);
        else _renderer.SetAccelerometer(value);
    }

    // ---------- Entrada ----------

    public bool OnGenericMotion(MotionEvent? e)
    {
        if (e is null || (e.Source & InputSourceType.Joystick) != InputSourceType.Joystick || e.Action != MotionEventActions.Move) return false;
        _padSeen = true;
        _padLeft = new System.Numerics.Vector2(e.GetAxisValue(global::Android.Views.Axis.X), e.GetAxisValue(global::Android.Views.Axis.Y));
        _padRight = new System.Numerics.Vector2(e.GetAxisValue(global::Android.Views.Axis.Z), e.GetAxisValue(global::Android.Views.Axis.Rz));
        _padLeftTrigger = Math.Max(e.GetAxisValue(global::Android.Views.Axis.Ltrigger), e.GetAxisValue(global::Android.Views.Axis.Brake));
        _padRightTrigger = Math.Max(e.GetAxisValue(global::Android.Views.Axis.Rtrigger), e.GetAxisValue(global::Android.Views.Axis.Gas));
        var hatX = e.GetAxisValue(global::Android.Views.Axis.HatX);
        var hatY = e.GetAxisValue(global::Android.Views.Axis.HatY);
        SetPadButton(GamepadButtons.DPadLeft, hatX < -0.5f);
        SetPadButton(GamepadButtons.DPadRight, hatX > 0.5f);
        SetPadButton(GamepadButtons.DPadUp, hatY < -0.5f);
        SetPadButton(GamepadButtons.DPadDown, hatY > 0.5f);
        PushGamepad();
        return true;
    }

    private void SetPadButton(GamepadButtons button, bool down) =>
        _padButtons = down ? _padButtons | button : _padButtons & ~button;

    private void PushGamepad() =>
        _renderer.SetGamepad(new GamepadState(_padSeen, _padButtons, _padLeft, _padRight, _padLeftTrigger, _padRightTrigger));

    public bool OnKey(Keycode code, bool down, KeyEvent? e)
    {
        var fromGamepad = e is not null && (e.Source & InputSourceType.Gamepad) == InputSourceType.Gamepad;
        var button = code switch
        {
            Keycode.ButtonA => GamepadButtons.A,
            Keycode.ButtonB => GamepadButtons.B,
            Keycode.ButtonX => GamepadButtons.X,
            Keycode.ButtonY => GamepadButtons.Y,
            Keycode.ButtonL1 => GamepadButtons.LeftShoulder,
            Keycode.ButtonR1 => GamepadButtons.RightShoulder,
            Keycode.ButtonStart => GamepadButtons.Start,
            Keycode.ButtonSelect => GamepadButtons.Back,
            Keycode.ButtonThumbl => GamepadButtons.LeftStick,
            Keycode.ButtonThumbr => GamepadButtons.RightStick,
            Keycode.DpadLeft when fromGamepad => GamepadButtons.DPadLeft,
            Keycode.DpadRight when fromGamepad => GamepadButtons.DPadRight,
            Keycode.DpadUp when fromGamepad => GamepadButtons.DPadUp,
            Keycode.DpadDown when fromGamepad => GamepadButtons.DPadDown,
            _ => GamepadButtons.None,
        };
        if (button != GamepadButtons.None)
        {
            _padSeen = true;
            SetPadButton(button, down);
            PushGamepad();
            if (code is not (Keycode.DpadLeft or Keycode.DpadRight or Keycode.DpadUp or Keycode.DpadDown)) return true;
        }
        var key = code switch
        {
            >= Keycode.A and <= Keycode.Z => (Keys)((int)Keys.A + (code - Keycode.A)),
            >= Keycode.Num0 and <= Keycode.Num9 => (Keys)((int)Keys.D0 + (code - Keycode.Num0)),
            Keycode.Space => Keys.Space,
            Keycode.Enter => Keys.Enter,
            Keycode.Escape => Keys.Escape,
            Keycode.Tab => Keys.Tab,
            Keycode.ShiftLeft or Keycode.ShiftRight => Keys.Shift,
            Keycode.DpadLeft => Keys.Left,
            Keycode.DpadRight => Keys.Right,
            Keycode.DpadUp => Keys.Up,
            Keycode.DpadDown => Keys.Down,
            _ => Keys.None,
        };
        if (key == Keys.None) return false;
        _renderer.SetKey(key, down);
        return true;
    }

    private void OnTouch(object? sender, View.TouchEventArgs args)
    {
        var e = args.Event;
        if (e is null) return;
        var touches = new List<TouchPoint>(e.PointerCount);
        var action = e.ActionMasked;
        var index = e.ActionIndex;
        for (var i = 0; i < e.PointerCount; i++)
        {
            var phase = TouchPhase.Moved;
            if (action is MotionEventActions.Down or MotionEventActions.PointerDown && i == index) phase = TouchPhase.Pressed;
            else if (action is MotionEventActions.Up or MotionEventActions.PointerUp && i == index) phase = TouchPhase.Released;
            else if (action == MotionEventActions.Cancel) phase = TouchPhase.Cancelled;
            touches.Add(new TouchPoint(e.GetPointerId(i), phase, new System.Numerics.Vector2(e.GetX(i), e.GetY(i))));
        }
        _renderer.SetTouches(touches.ToArray());
        args.Handled = true;
    }
}
