using System.Text.Json;
using Lunet.Compiler;
using Lunet.Debugging;
using Lunet.Host;
using Lunet.Runtime.Debugging;

namespace Lunet.Client.Shell;

/// <summary>Frame da pilha na pausa atual.</summary>
public sealed record DebugStackFrame(int Id, string Name, string File, int Line, int Column);

/// <summary>Variável local visível na pausa atual.</summary>
public sealed record DebugLocal(string Name, string Value, string Type);

/// <summary>Estado observável da sessão de depuração na casca.</summary>
public enum DebugUiState { Idle, Compiling, Running, Stopped, Faulted, Ended }

/// <summary>
/// Ponte UI ↔ <see cref="DebugSession"/> (L3c-2 / LUN-R05). Compila com instrumentação via
/// <see cref="WorkspaceSession.StartDebug"/>, controla Continuar/Próximo/Entrar/Sair/Pausar/Parar
/// e nunca bloqueia a thread da UI: compilação, execução e encerramento ficam fora dela.
/// </summary>
public sealed class DebugController : IDisposable
{
    private readonly WorkspaceSession _workspace;
    private readonly object _gate = new();
    private readonly object _launchGate = new();
    private readonly Dictionary<string, int[]> _breakpoints = new(StringComparer.OrdinalIgnoreCase);
    private DebugSession? _session;
    private Task _teardown = Task.CompletedTask;
    private int _generation;
    private int _seq = 20;
    private bool _disposed;

    public DebugController(WorkspaceSession workspace) => _workspace = workspace;

    public DebugUiState State { get; private set; } = DebugUiState.Idle;
    public string? Message { get; private set; }
    public CompileResult? LastCompile { get; private set; }
    public string? TypeName { get; private set; }
    public string? MethodName { get; private set; }
    public IReadOnlyList<DebugStackFrame> StackFrames { get; private set; } = [];
    public IReadOnlyList<DebugLocal> Locals { get; private set; } = [];
    public bool IsStopped => State == DebugUiState.Stopped;
    public bool IsActive => State is DebugUiState.Running or DebugUiState.Stopped or DebugUiState.Compiling;

    /// <summary>Conclui quando a última sessão encerrada terminou de ser descartada.</summary>
    public Task Teardown { get { lock (_gate) return _teardown; } }

    /// <summary>Raised after any observable change, possibly from a background thread.</summary>
    public event Action? Changed;

    /// <summary>Breakpoints registrados por arquivo (projeção da margem/editor ou programáticos).</summary>
    public IReadOnlyDictionary<string, IReadOnlyList<int>> Breakpoints
    {
        get
        {
            lock (_gate)
                return _breakpoints.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<int>)kv.Value, StringComparer.OrdinalIgnoreCase);
        }
    }

    /// <summary>Registra breakpoints do arquivo (margem do editor ou programáticos). Lista vazia remove.</summary>
    public void SetBreakpoints(string sourcePath, IEnumerable<int> lines)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        var path = sourcePath.Replace('\\', '/');
        var set = lines.Where(l => l > 0).Distinct().OrderBy(l => l).ToArray();
        lock (_gate)
        {
            if (set.Length == 0) _breakpoints.Remove(path);
            else _breakpoints[path] = set;
            var args = JsonSerializer.SerializeToElement(new { sourcePath = path, lines = set });
            _session?.Handle(new DapRequest(DapRequests.SetBreakpoints, ++_seq, args));
        }
    }

    public void ClearBreakpoints()
    {
        lock (_gate)
        {
            foreach (var path in _breakpoints.Keys)
            {
                var args = JsonSerializer.SerializeToElement(new { sourcePath = path, lines = Array.Empty<int>() });
                _session?.Handle(new DapRequest(DapRequests.SetBreakpoints, ++_seq, args));
            }
            _breakpoints.Clear();
        }
    }

    /// <summary>Inicia a depuração fora da thread chamadora. A tarefa termina quando a sessão foi lançada ou falhou.</summary>
    public Task<bool> StartAsync(string? typeName = null, string methodName = "Run")
    {
        int generation;
        lock (_gate)
        {
            if (_disposed) return Task.FromResult(false);
            Detach();
            generation = ++_generation;
            if (_workspace.Project is null)
            {
                Set(DebugUiState.Idle, "Abra um jogo antes de depurar.");
                generation = -1;
            }
            else Set(DebugUiState.Compiling, "Compilando com instrumentação…");
        }
        Notify();
        if (generation < 0) return Task.FromResult(false);
        var project = _workspace.Project;
        return Task.Run(() => Launch(generation, project, typeName, methodName));
    }

    /// <summary>Versão síncrona de <see cref="StartAsync"/> para hosts sem UI e testes.</summary>
    public bool Start(string? typeName = null, string methodName = "Run") =>
        StartAsync(typeName, methodName).GetAwaiter().GetResult();

    private bool Launch(int generation, Lunet.Core.LunetProject? project, string? typeName, string methodName)
    {
        lock (_launchGate) return LaunchCore(generation, project, typeName, methodName);
    }

    private bool LaunchCore(int generation, Lunet.Core.LunetProject? project, string? typeName, string methodName)
    {
        Task previous;
        lock (_gate) previous = _teardown;
        previous.Wait();

        Dictionary<string, IReadOnlyList<int>> bps;
        lock (_gate)
        {
            if (generation != _generation) return false;
            bps = _breakpoints.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<int>)kv.Value, StringComparer.OrdinalIgnoreCase);
        }

        DebugStartResult? result = null;
        string? failure = null;
        try
        {
            if (!ReferenceEquals(_workspace.Project, project)) throw new InvalidOperationException("o jogo aberto mudou.");
            result = _workspace.StartDebug(typeName, methodName, bps.Count == 0 ? null : bps);
        }
        catch (Exception ex) { failure = "Falha ao iniciar a depuração: " + ex.Message; }

        bool started;
        lock (_gate)
        {
            if (generation != _generation)
            {
                if (result?.Session is { } stale) Release(stale);
                return false;
            }
            LastCompile = result?.Compile;
            TypeName = result?.TypeName;
            MethodName = result?.MethodName;
            started = result?.Session is not null;
            if (result?.Session is { } session)
            {
                _session = session;
                // Breakpoints alterados durante a compilação.
                foreach (var path in bps.Keys.Union(_breakpoints.Keys, StringComparer.OrdinalIgnoreCase))
                {
                    var now = _breakpoints.TryGetValue(path, out var set) ? set : [];
                    if (bps.TryGetValue(path, out var sent) && sent.SequenceEqual(now)) continue;
                    var args = JsonSerializer.SerializeToElement(new { sourcePath = path, lines = now });
                    session.Handle(new DapRequest(DapRequests.SetBreakpoints, ++_seq, args));
                }
                Set(DebugUiState.Running, MethodName is null ? $"Depurando {TypeName}" : $"Depurando {TypeName}.{MethodName}");
                new Thread(() => Watch(session)) { IsBackground = true, Name = "lunet-debug-ui-watch" }.Start();
            }
            else Set(DebugUiState.Faulted, failure ?? result?.Error ?? "Não foi possível iniciar a sessão.");
        }
        Notify();
        return started;
    }

    public void Continue() => Resume(DapRequests.Continue);
    public void Next() => Resume(DapRequests.Next);
    public void StepIn() => Resume(DapRequests.StepIn);
    public void StepOut() => Resume(DapRequests.StepOut);

    public void Pause()
    {
        lock (_gate)
        {
            if (_session is not { IsRunning: true } session || session.IsStopped) return;
            session.Handle(new DapRequest(DapRequests.Pause, ++_seq));
            Message = "Pausando no próximo passo…";
        }
        Notify();
    }

    /// <summary>Encerra a sessão sem esperar a worker; <see cref="DebugProbe.Sink"/> é limpo na hora.</summary>
    public void Stop()
    {
        lock (_gate)
        {
            if (!IsActive && _session is null) return;
            _generation++;
            Detach();
            Set(DebugUiState.Ended, "Depuração interrompida.");
        }
        Notify();
    }

    /// <summary>Volta ao estado inicial ao trocar de jogo.</summary>
    public void Reset()
    {
        lock (_gate)
        {
            _generation++;
            Detach();
            _breakpoints.Clear();
            LastCompile = null;
            TypeName = MethodName = null;
            Set(DebugUiState.Idle, null);
        }
        Notify();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _generation++;
            Detach();
            Set(DebugUiState.Idle, null);
        }
    }

    private void Resume(string command)
    {
        lock (_gate)
        {
            if (_session is not { IsStopped: true } session || State != DebugUiState.Stopped) return;
            ClearSnapshot();
            Set(DebugUiState.Running, "Em execução");
            session.Handle(new DapRequest(command, ++_seq));
        }
        Notify();
    }

    private void Watch(DebugSession session)
    {
        while (true)
        {
            var changed = false;
            var done = false;
            lock (_gate)
            {
                if (!ReferenceEquals(_session, session)) return;
                if (session.IsStopped)
                {
                    if (State != DebugUiState.Stopped)
                    {
                        RefreshSnapshot(session);
                        Set(DebugUiState.Stopped, StackFrames.Count > 0
                            ? $"{Path.GetFileName(StackFrames[0].File)}:{StackFrames[0].Line}"
                            : "Pausado");
                        changed = true;
                    }
                }
                else if (!session.IsRunning)
                {
                    var fault = session.Fault;
                    Detach();
                    Set(fault is null ? DebugUiState.Ended : DebugUiState.Faulted,
                        fault is null ? "A depuração terminou." : $"{fault.GetType().Name}: {fault.Message}");
                    changed = done = true;
                }
            }
            if (changed) Notify();
            if (done) return;
            try
            {
                if (session.IsStopped) Thread.Sleep(15);
                else session.WaitUntilStopped(TimeSpan.FromMilliseconds(50));
            }
            catch (ObjectDisposedException) { return; }
        }
    }

    private void RefreshSnapshot(DebugSession session)
    {
        var frames = new List<DebugStackFrame>();
        var locals = new List<DebugLocal>();
        try
        {
            var stack = session.Handle(new DapRequest(DapRequests.StackTrace, ++_seq));
            if (stack.Success && stack.Body is not null)
            {
                foreach (var frame in JsonSerializer.SerializeToElement(stack.Body).GetProperty("stackFrames").EnumerateArray())
                {
                    frames.Add(new DebugStackFrame(
                        frame.GetProperty("id").GetInt32(),
                        frame.GetProperty("name").GetString() ?? "frame",
                        frame.GetProperty("source").GetProperty("path").GetString() ?? "",
                        frame.GetProperty("line").GetInt32(),
                        frame.GetProperty("column").GetInt32()));
                }
            }

            var scopes = session.Handle(new DapRequest(DapRequests.Scopes, ++_seq));
            if (scopes.Success && scopes.Body is not null)
            {
                var localsRef = JsonSerializer.SerializeToElement(scopes.Body).GetProperty("scopes")[0]
                    .GetProperty("variablesReference").GetInt32();
                foreach (var v in session.Variables.Expand(localsRef))
                    locals.Add(new DebugLocal(v.Name, v.Value, v.Type));
            }
        }
        catch (Exception ex)
        {
            locals.Add(new DebugLocal("erro", "Falha ao ler a pausa: " + ex.Message, ""));
        }

        StackFrames = frames;
        Locals = locals;
    }

    private void ClearSnapshot()
    {
        StackFrames = [];
        Locals = [];
    }

    private void Detach()
    {
        var session = _session;
        _session = null;
        ClearSnapshot();
        if (session is not null) Release(session);
    }

    private void Release(DebugSession session)
    {
        // Só o sink desta sessão: outra sessão no mesmo processo não é afetada.
        if (ReferenceEquals(DebugProbe.Sink, session)) DebugProbe.Sink = null;
        _teardown = _teardown.ContinueWith(_ =>
        {
            try { session.Dispose(); }
            catch (Exception) { /* best-effort */ }
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
    }

    private void Set(DebugUiState state, string? message)
    {
        State = state;
        Message = message;
    }

    private void Notify() => Changed?.Invoke();
}
