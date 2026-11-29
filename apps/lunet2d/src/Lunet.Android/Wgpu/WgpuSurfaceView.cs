using System.Diagnostics;
using System.Runtime.InteropServices;
using Android.OS;
using Android.Views;
using Lunet.Graphics;
using Lunet.Runtime.Graphics;

namespace Lunet.Android.Wgpu;

/// <summary>Android window callbacks stay on the UI thread. Device and game callbacks run on the renderer thread.</summary>
internal sealed class WgpuSurfaceView : SurfaceView, ISurfaceHolderCallback
{
    private readonly PreviewRenderer _renderer;
    private readonly HandlerThread _thread;
    private readonly Handler _handler;
    private nint _window;
    private WgpuPreviewBackend? _backend;
    private int _generation, _currentGeneration;
    private int _width, _height;
    private bool _reportFrame;
    private bool _paused, _stopped;

    public WgpuSurfaceView(global::Android.Content.Context context, PreviewRenderer renderer) : base(context)
    {
        _renderer = renderer;
        _thread = new HandlerThread("Lunet Vulkan");
        _thread.Start();
        _handler = new Handler(_thread.Looper!);
        Holder!.AddCallback(this);
    }

    public void SurfaceCreated(ISurfaceHolder holder) { }

    public void SurfaceChanged(ISurfaceHolder holder, global::Android.Graphics.Format format, int width, int height)
    {
        if (holder.Surface is not { } surface) return;
        int generation = Volatile.Read(ref _generation);
        nint window = NativeWindowFromSurface(global::Android.Runtime.JNIEnv.Handle, surface.Handle);
        if (window == 0) return;
        if (!_handler.Post(() => ChangeSurface(generation, window, width, height)))
            NativeWindowRelease(window);
    }

    private void ChangeSurface(int generation, nint window, int width, int height)
    {
        if (_stopped || generation != Volatile.Read(ref _generation))
        {
            NativeWindowRelease(window);
            return;
        }
        if (window == _window)
        {
            NativeWindowRelease(window);
        }
        else
        {
            ReleaseWindow();
            _currentGeneration = generation;
            _window = window;
            _reportFrame = true;
            _renderer.OpenGraphics(() => _backend = new WgpuPreviewBackend(window), "wgpu/Vulkan");
        }
        _reportFrame |= width != _width || height != _height;
        _width = width;
        _height = height;
        if (width > 0 && height > 0)
        {
            try { _backend?.Resize(width, height); }
            catch (Exception ex) { _renderer.ReportSurfaceFault("redimensionar a superfície wgpu", ex); }
            _renderer.Resize(width, height);
        }
        DrawAndSchedule(generation);
    }

    public void SurfaceDestroyed(ISurfaceHolder holder)
    {
        Interlocked.Increment(ref _generation);
        _handler.Post(ReleaseWindow);
    }

    private void DrawAndSchedule(int generation)
    {
        if (_stopped || _paused || generation != Volatile.Read(ref _generation) ||
            _backend is not { } backend || _width <= 0 || _height <= 0) return;
        long start = Stopwatch.GetTimestamp();
        try
        {
            if (backend.BeginFrame())
            {
                var frames = _renderer.FramesDrawn;
                try { _renderer.RenderFrame(); }
                finally { backend.EndFrame(generation == Volatile.Read(ref _generation)); }
                if (_reportFrame && _renderer.FramesDrawn > frames)
                {
                    _reportFrame = false;
                    global::Android.Util.Log.Info("LunetGraphics", $"runtime_presented size={_width}x{_height}");
                }
            }
        }
        catch (Exception ex)
        {
            _renderer.ReportSurfaceFault("apresentar o quadro wgpu", ex);
            ReleaseWindow();
            return;
        }
        Schedule(generation, Math.Max(1, 16 - (long)Stopwatch.GetElapsedTime(start).TotalMilliseconds));
    }

    private bool _scheduled;
    private void Schedule(int generation, long delay)
    {
        if (_scheduled) return;
        _scheduled = _handler.PostDelayed(() =>
        {
            _scheduled = false;
            if (generation == _currentGeneration) DrawAndSchedule(generation);
            else if (_window != 0) DrawAndSchedule(_currentGeneration);
        }, delay);
    }

    public void Pause()
    {
        _renderer.SetAppPaused(true);
        _handler.Post(() =>
        {
            _paused = true;
            _renderer.PauseForBackground();
        });
    }

    public void Resume()
    {
        _renderer.SetAppPaused(false);
        _handler.Post(() =>
        {
            _paused = false;
            Schedule(_currentGeneration, 0);
        });
    }

    public void Shutdown()
    {
        Holder?.RemoveCallback(this);
        Interlocked.Increment(ref _generation);
        _handler.Post(() =>
        {
            _stopped = true;
            ReleaseWindow();
            _thread.QuitSafely();
        });
    }

    private void ReleaseWindow()
    {
        if (_window == 0) return;
        _renderer.Shutdown();
        _backend = null;
        NativeWindowRelease(_window);
        _window = 0;
    }

    [DllImport("android", EntryPoint = "ANativeWindow_fromSurface")]
    private static extern nint NativeWindowFromSurface(nint environment, nint surface);
    [DllImport("android", EntryPoint = "ANativeWindow_release")]
    private static extern void NativeWindowRelease(nint window);
}

internal sealed class WgpuPreviewBackend(nint window) : WgpuGraphicsBackend(window), IPreviewGraphicsBackend, IContextGraphicsAuthority
{
    private readonly int _thread = System.Environment.CurrentManagedThreadId;
    bool IContextGraphicsAuthority.ContextGraphicsAllowed => System.Environment.CurrentManagedThreadId == _thread;
    public void BeginProfileFrame() { }
    public void EndProfileFrame() { }
}
