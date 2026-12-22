using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Lunet.Client.Shell;
using Lunet.Compiler;
using Lunet.Core;
using Lunet.Host;
using Lunet.Input;
using Lunet.Runtime;
using Lunet.Runtime.Graphics;
using Lunet.Storage;
using UiDispatcher = Avalonia.Threading.Dispatcher;

namespace Lunet.Desktop;

internal sealed class DesktopWgpuPreview : IGpuGamePreview
{
    private readonly Image _image = new() { Stretch = Stretch.Uniform, Focusable = true };
    private readonly TextBlock _profile = new() { IsVisible = false, Margin = new Thickness(8),
        VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left, IsHitTestVisible = false };
    private readonly ConcurrentQueue<(Keys Key, bool Down)> _keys = new();
    private readonly object _touchGate = new();
    private readonly Queue<TouchPoint> _edges = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Action<FrameSample>? _recordFrame;
    private readonly int _width, _height;
    private readonly Thread _renderer;
    private WriteableBitmap? _bitmap;
    private TouchPoint? _pointer;
    private volatile bool _stopped, _paused, _hidden;
    private int _step, _restart, _pendingImage;
    private long _frames;
    private string _backend = "GPU · wgpu";

    public DesktopWgpuPreview(CompileResult compiled, LunetProject project, Action<string> fault, Action<string> log,
        Action<FrameSample>? recordFrame = null)
    {
        _recordFrame = recordFrame;
        (_width, _height) = project.Manifest.Orientation == "landscape" ? (640, 360) : (360, 640);
        View = new Grid { Children = { _image, _profile } };
        _image.PointerPressed += (_, e) =>
        {
            _image.Focus();
            e.Pointer.Capture(_image);
            SubmitPointer(e, TouchPhase.Pressed);
        };
        _image.PointerMoved += (_, e) =>
        {
            if (e.Pointer.Captured == _image) SubmitPointer(e, TouchPhase.Moved);
        };
        _image.PointerReleased += (_, e) =>
        {
            SubmitPointer(e, TouchPhase.Released);
            e.Pointer.Capture(null);
        };
        _image.PointerCaptureLost += (_, _) =>
        {
            lock (_touchGate)
            {
                if (_pointer is not { IsDown: true } touch) return;
                var cancelled = new TouchPoint(touch.Id, TouchPhase.Cancelled, touch.Position);
                _edges.Enqueue(cancelled);
                _pointer = cancelled;
            }
        };
        _renderer = new Thread(() => Render(compiled, project, fault, log))
        {
            IsBackground = true, Name = "Lunet GPU Preview",
        };
        _renderer.Start();
    }

    public Control View { get; }
    public long FramesRendered => Interlocked.Read(ref _frames);
    public string Backend => Volatile.Read(ref _backend);
    public bool CanInspect => false;
    public void ToggleInspector() => throw new NotSupportedException("Este host não inspeciona o jogo enquanto a GPU executa.");
    public void ToggleProfiler() => _profile.IsVisible = !_profile.IsVisible;
    public void SetPaused(bool paused) { _paused = paused; Wake(); }
    public void SetAppVisible(bool visible) { _hidden = !visible; Wake(); }
    public void Step() { Interlocked.Exchange(ref _step, 1); Wake(); }
    public void Restart() { Interlocked.Exchange(ref _restart, 1); Wake(); }
    public void Key(Keys key, bool down) => _keys.Enqueue((key, down));

    private void Wake()
    {
        if (_stopped) return;
        try { _wake.Set(); }
        catch (ObjectDisposedException) { }
    }

    private void SubmitPointer(PointerEventArgs e, TouchPhase phase)
    {
        double scale = Math.Min(_image.Bounds.Width / _width, _image.Bounds.Height / _height);
        if (scale <= 0) return;
        var point = e.GetPosition(_image);
        double left = (_image.Bounds.Width - scale * _width) * 0.5;
        double top = (_image.Bounds.Height - scale * _height) * 0.5;
        var sample = new TouchPoint(0, phase, new Vector2((float)((point.X - left) / scale), (float)((point.Y - top) / scale)));
        lock (_touchGate)
        {
            _pointer = sample;
            if (phase is TouchPhase.Pressed or TouchPhase.Released) _edges.Enqueue(sample);
        }
        e.Handled = true;
    }

    private void Render(CompileResult compiled, LunetProject project, Action<string> fault, Action<string> log)
    {
        try
        {
            do
            {
                using var backend = new WgpuGraphicsBackend();
                backend.Resize(_width, _height);
                RenderGame(compiled, project, backend, log);
                lock (_touchGate) { _edges.Clear(); _pointer = null; }
            } while (!_stopped);
        }
        catch (Exception error)
        {
            if (!_stopped) fault(error.Message);
        }
        finally { _wake.Dispose(); }
    }

    private void RenderGame(CompileResult compiled, LunetProject project, WgpuGraphicsBackend backend, Action<string> log)
    {
        using var loaded = GameLoader.Load(compiled.Assembly!, compiled.Symbols,
            new ProjectGameDefaults(project.Manifest.VirtualWidth, project.Manifest.VirtualHeight, project.Manifest.UpdatesPerSecond, project.Manifest.ViewportScaling));
        loaded.Game.Log.Written += (level, message) => UiDispatcher.UIThread.Post(() => { if (!_stopped) log($"[{level}] {message}"); });
        string saveRoot = project.Files.LocalDirectory ?? throw new InvalidOperationException("Pasta de jogo sem acesso local.");
        var host = new GameHost(loaded.Game, backend, new ProjectFilesContentSource(project.Files),
            saveStore: new DirectorySaveStore(Path.Combine(saveRoot, ".lunet", "desktop-saves")));
        try
        {
            if (!host.Start(_width, _height)) throw host.Fault!;
            host.ProfileFrameTimings = true;
            var caps = host.GraphicsDevice!.Capabilities;
            Volatile.Write(ref _backend, string.IsNullOrWhiteSpace(caps.Adapter) ? "GPU · wgpu" : "wgpu · " + caps.Adapter);
            var clock = Stopwatch.StartNew();
            Span<TouchPoint> touches = stackalloc TouchPoint[1];
            while (!_stopped && Interlocked.Exchange(ref _restart, 0) == 0)
            {
                bool paused = _paused || _hidden;
                if (paused != host.IsPaused) { if (paused) host.Pause(); else host.Resume(); }
                bool step = Interlocked.Exchange(ref _step, 0) != 0;
                if (_hidden || (paused && !step))
                {
                    clock.Restart();
                    _wake.WaitOne(40);
                    continue;
                }
                long start = Stopwatch.GetTimestamp();
                double elapsed = Math.Clamp(clock.Elapsed.TotalSeconds, 0, 0.1);
                clock.Restart();
                while (_keys.TryDequeue(out var key)) host.Input.SetKey(key.Key, key.Down);
                bool edge;
                int touchCount = 0;
                lock (_touchGate)
                {
                    edge = _edges.TryPeek(out var next);
                    if (edge) touches[touchCount++] = next;
                    else if (_pointer is { IsDown: true } active)
                        touches[touchCount++] = new TouchPoint(active.Id, TouchPhase.Moved, active.Position);
                }
                host.SetSurfaceTouches(touches[..touchCount]);
                if (!backend.BeginFrame()) continue;
                try
                {
                    if (step) host.Step();
                    else host.Tick(elapsed);
                }
                finally { backend.EndFrame(present: !host.IsFaulted); }
                if (host.IsFaulted) throw host.Fault!;
                if (edge && host.LastUpdateSteps != 0)
                    lock (_touchGate) _edges.Dequeue();
                long frame = Interlocked.Increment(ref _frames);
                if (Interlocked.Exchange(ref _pendingImage, 1) == 0)
                {
                    byte[] rgba = ArrayPool<byte>.Shared.Rent(_width * _height * 4);
                    try
                    {
                        backend.CopyScreenRgba(rgba);
                        double elapsedMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                        int draws = backend.FrameDrawCalls, tris = backend.FrameTriangles;
                        double updateMs = host.LastUpdateCpuMilliseconds, drawMs = host.LastDrawCpuMilliseconds;
                        int steps = host.LastUpdateSteps;
                        UiDispatcher.UIThread.Post(() => Present(rgba, frame, elapsedMs, draws, tris, updateMs, drawMs, steps));
                    }
                    catch
                    {
                        ArrayPool<byte>.Shared.Return(rgba);
                        Interlocked.Exchange(ref _pendingImage, 0);
                        throw;
                    }
                }
                _wake.WaitOne(Math.Clamp(16 - (int)Stopwatch.GetElapsedTime(start).TotalMilliseconds, 1, 16));
            }
        }
        finally { host.Stop(); }
    }

    private unsafe void Present(byte[] pixels, long frame, double elapsed, int draws, int triangles,
        double updateMs, double drawMs, int steps)
    {
        try
        {
            if (_stopped) return;
            _bitmap ??= new WriteableBitmap(new PixelSize(_width, _height), new Avalonia.Vector(96, 96),
                PixelFormat.Rgba8888, AlphaFormat.Unpremul);
            using (var target = _bitmap.Lock())
            {
                Span<byte> bytes = new((void*)target.Address, target.RowBytes * _height);
                for (int y = 0; y < _height; y++)
                    pixels.AsSpan(y * _width * 4, _width * 4).CopyTo(bytes.Slice(y * target.RowBytes, _width * 4));
            }
            _image.Source = _bitmap;
            _image.InvalidateVisual();
            // Feed the shared Desempenho window (FrameStats → PreviewProfilerReport); overlay stays a short live hint.
            _recordFrame?.Invoke(new FrameSample(elapsed, updateMs, drawMs, steps, draws, triangles, 0, HasGpuCounters: true));
            if (_profile.IsVisible) _profile.Text = $"{Backend} · {frame} · {elapsed:0.0} ms CPU + leitura · {draws} draws · {triangles} triângulos";
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(pixels);
            Interlocked.Exchange(ref _pendingImage, 0);
        }
    }

    public void Dispose()
    {
        if (_stopped) return;
        Wake();
        _stopped = true;
        _image.Source = null;
        _bitmap?.Dispose();
    }
}
