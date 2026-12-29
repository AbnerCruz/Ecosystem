using Lunet.Compiler;
using Lunet.Host;
using Lunet.Input;

namespace Lunet.Client.Shell;

/// <summary>The state of the game in the workspace, as the speed bar shows it.</summary>
public enum GameState { Stopped, Running, Paused, Faulted, CompileErrors, Compiling }

/// <summary>
/// The game running inside the workspace (Godot 4.4 style "game embedded in the editor"): run, stop, pause, step one
/// frame and change speed, without leaving the code. No UI dependency: the view only blits <c>Game.Screen</c>.
/// </summary>
public sealed class GameSession : IDisposable
{
    /// <summary>The fixed step used by <see cref="Step"/> and while paused (one 60 Hz frame).</summary>
    public const double StepSeconds = 1 / 60.0;

    /// <summary>The speeds the bar offers.</summary>
    public static readonly IReadOnlyList<double> Speeds = [0.25, 0.5, 1, 2];

    private readonly WorkspaceSession _workspace;
    private RunningGame? _game;

    public GameSession(WorkspaceSession workspace) => _workspace = workspace;

    /// <summary>The head's GPU preview (Android: GLES); null keeps the portable CPU host (desktop, tests).</summary>
    public GpuPreviewFactory? GpuFactory { get; set; }
    public GpuPreviewFactory? WgpuFactory { get; set; }

    /// <summary>The game running on the GPU now, or null (CPU path or stopped).</summary>
    public IGpuGamePreview? Gpu => _gpu;
    private IGpuGamePreview? _gpu;

    public GameState State { get; private set; } = GameState.Stopped;
    public double Speed { get; private set; } = 1;
    public RunningGame? Game => _game;
    /// <summary>
    /// Structured diagnostics of the last run (compile errors keep file/line/column; faults are message-only).
    /// Empty when everything is fine. Authority for the Problemas panel (NN-001).
    /// </summary>
    public IReadOnlyList<LunetDiagnostic> Problems { get; private set; } = [];
    /// <summary>Frames drawn by this run: the CPU host's count, or the GPU preview's own count (M5).</summary>
    public long FramesRendered { get => _gpu?.FramesRendered ?? _cpuFrames; private set => _cpuFrames = value; }
    private long _cpuFrames;
    /// <summary>The last frames, kept while the game runs so the Desempenho panel can open at any time (M6).</summary>
    public FrameStats Frames { get; } = new();

    /// <summary>Lines the game or the session wrote (game log, compile result, faults), for the Console panel.</summary>
    public event Action<string>? Log;
    public event Action? StateChanged;

    /// <summary>Saves nothing by itself: the caller saves the open file first. Compiles and starts the game.</summary>
    public bool Run(int width, int height)
    {
        StopInternal();
        Problems = [];
        RunningGame? game;
        try { game = _workspace.Run(width, height); }
        catch (InvalidOperationException ex)
        {
            Problems = [MessageOnly(ex.Message)];
            Set(GameState.Faulted);
            Log?.Invoke(ex.Message);
            return false;
        }
        if (game is null)
        {
            // Keep structured LunetDiagnostic (file, line, column) for clickable Problemas rows.
            Problems = _workspace.LastCompile!.Diagnostics.ToArray();
            Set(GameState.CompileErrors);
            Log?.Invoke($"Compilação com {Problems.Count} problema(s).");
            return false;
        }
        _game = game;
        _game.Host.ProfileFrameTimings = true; // a few Stopwatch reads per frame, for the Desempenho panel
        Frames.Clear();
        _game.Game.Log.Written += (level, message) => Log?.Invoke($"[{level}] {message}");
        FramesRendered = 0;
        Log?.Invoke("Jogo iniciado.");
        Set(GameState.Running);
        return true;
    }

    /// <summary>Does file and compiler work off-thread. The calling dispatcher owns the preview and session state.</summary>
    public async Task<bool> RunOnGpuAsync(GpuPreviewFactory factory, Lunet.Core.LunetProject project, Action openPreview)
    {
        StopInternal();
        Problems = [];
        var generation = _gpuGeneration;
        Set(GameState.Compiling);
        Lunet.Compiler.CompileResult compiled;
        try { compiled = await Task.Run(() => _workspace.Compile(project)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            if (generation == _gpuGeneration) StartFailed("Não foi possível compilar o jogo: " + ex.Message);
            return false;
        }

        if (generation != _gpuGeneration) return false;
        if (!compiled.Success || compiled.Assembly is null)
        {
            Problems = compiled.Diagnostics.ToArray();
            Set(GameState.CompileErrors);
            Log?.Invoke($"Compilação com {Problems.Count} problema(s).");
            return false;
        }
        try
        {
            _gpu = factory(compiled, project, message => Avalonia.Threading.Dispatcher.UIThread.Post(() => Fault(generation, message)));
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or UnauthorizedAccessException or NotSupportedException)
        {
            StartFailed("A prévia na GPU não abriu: " + ex.Message);
            return false;
        }
        FramesRendered = 0;
        Frames.Clear();
        Log?.Invoke("Jogo iniciado na GPU (" + _gpu.Backend + ").");
        // Move the empty game view into place before StateChanged mounts the native surface.
        openPreview();
        Set(GameState.Running);
        return true;
    }

    private void StartFailed(string message)
    {
        Problems = [MessageOnly(message)];
        Set(GameState.Faulted);
        Log?.Invoke(message);
    }

    /// <summary>Fault / I/O without a source location: still a <see cref="LunetDiagnostic"/> so Problems stays one list.</summary>
    private static LunetDiagnostic MessageOnly(string message) =>
        new(DiagnosticSeverity.Error, "LUNET", message, null, 0, 0, 0, 0);

    private int _gpuGeneration;

    /// <summary>A fault from the GPU game of this run (a late one from a stopped run is ignored).</summary>
    private void Fault(int generation, string message)
    {
        if (generation != _gpuGeneration || _gpu is null) return;
        Problems = [MessageOnly(message)];
        Log?.Invoke("O jogo parou com erro: " + message);
        StopInternal();
        Set(GameState.Faulted);
    }

    /// <summary>The head reports that the running game died outside the GPU callback (the isolated process).</summary>
    public void ReportFault(string message) => Fault(_gpuGeneration, message);

    /// <summary>A line from the running game (the GPU preview's log) for the Console panel.</summary>
    public void Write(string line) => Log?.Invoke(line);

    /// <summary>Restarts the running game from the start (GPU: in place; CPU: compile and run again).</summary>
    public void Restart() => _gpu?.Restart();

    /// <summary>Advances one display tick. Returns true when a new frame was rendered.</summary>
    public bool Tick(double realSeconds)
    {
        if (_game is null || State != GameState.Running) return false;
        return Advance(Math.Min(0.1, realSeconds) * Speed);
    }

    /// <summary>Pauses a running game, or resumes a paused one.</summary>
    public void TogglePause()
    {
        if (State == GameState.Running) Set(GameState.Paused);
        else if (State == GameState.Paused) Set(GameState.Running);
        _gpu?.SetPaused(State == GameState.Paused);
    }

    /// <summary>Advances exactly one 60 Hz frame; pauses first when running, so the frame is inspectable.</summary>
    public bool Step()
    {
        if (_gpu is not null)
        {
            if (State == GameState.Running) { Set(GameState.Paused); _gpu.SetPaused(true); }
            _gpu.Step();
            return false; // drawn by the GPU surface itself, nothing to blit
        }
        if (_game is null) return false;
        if (State == GameState.Running) Set(GameState.Paused);
        return State == GameState.Paused && Advance(StepSeconds);
    }

    public void SetSpeed(double speed)
    {
        if (!Speeds.Contains(speed)) throw new ArgumentOutOfRangeException(nameof(speed), speed, "Velocidade fora da barra.");
        Speed = speed;
        StateChanged?.Invoke();
    }

    public void Stop()
    {
        if (_game is null && _gpu is null && State == GameState.Stopped) return;
        StopInternal();
        Set(GameState.Stopped);
    }

    public void Pointer(TouchPhase phase, float x, float y) { if (State == GameState.Running) _game?.Pointer(phase, x, y); }
    public void PointerUp() => _game?.PointerUp();
    public void Key(Keys key, bool down) { if (State != GameState.Running) return; if (_gpu is not null) _gpu.Key(key, down); else _game?.Key(key, down); }

    private bool Advance(double seconds)
    {
        if (!_game!.Frame(seconds))
        {
            var fault = _game.Host.Fault;
            Problems = [MessageOnly(fault?.ToString() ?? "O jogo parou com erro.")];
            Log?.Invoke("O jogo parou com erro: " + fault?.Message);
            StopInternal();
            Set(GameState.Faulted);
            return false;
        }
        FramesRendered++;
        var host = _game.Host;
        Frames.Add(new FrameSample(_game.LastFrameMilliseconds, host.LastUpdateCpuMilliseconds, host.LastDrawCpuMilliseconds, host.LastUpdateSteps));
        return true;
    }

    /// <summary>
    /// Records a frame measured by a GPU preview host into the shared Desempenho window (LUN-R08).
    /// Ignored when the session is stopped/faulted so late posts cannot revive a cleared window.
    /// </summary>
    public void RecordFrame(FrameSample sample)
    {
        if (State is not (GameState.Running or GameState.Paused)) return;
        Frames.Add(sample);
    }

    /// <summary>
    /// Draws the current state again without advancing time, so a value changed in the Inspector shows while paused.
    /// Returns true when a frame was rendered. The frame is not counted in <see cref="Frames"/>: it measures nothing.
    /// </summary>
    public bool Redraw()
    {
        if (_game is null || State != GameState.Paused) return false;
        if (_game.Frame(0)) return true;
        Problems = [MessageOnly(_game.Host.Fault?.ToString() ?? "O jogo parou com erro.")];
        Log?.Invoke("O jogo parou com erro: " + _game.Host.Fault?.Message);
        StopInternal();
        Set(GameState.Faulted);
        return false;
    }

    private void StopInternal()
    {
        _game?.Dispose();
        _game = null;
        _gpuGeneration++;
        _gpu?.Dispose();
        _gpu = null;
    }

    private void Set(GameState state)
    {
        State = state;
        StateChanged?.Invoke();
    }

    public void Dispose() => StopInternal();
}
