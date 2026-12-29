using System.Text.Json;
using Lunet.Compiler;
using Lunet.Debugging;
using Lunet.Host;
using Lunet.Runtime.Debugging;

namespace Lunet.Client.Shell;

/// <summary>Frame da pilha na pausa atual (MVP: um frame por stop do depurador embutido).</summary>
public sealed record DebugStackFrame(int Id, string Name, string File, int Line, int Column);

/// <summary>Variável local visível na pausa atual.</summary>
public sealed record DebugLocal(string Name, string Value, string Type);

/// <summary>Estado observável da sessão de depuração na casca.</summary>
public enum DebugUiState { Idle, Compiling, Running, Stopped, Faulted, Ended }

/// <summary>
/// Ponte UI ↔ <see cref="DebugSession"/> (L3c-2 / LUN-R05). Compila com instrumentação via
/// <see cref="WorkspaceSession.StartDebug"/>, controla Continuar/Próximo/Entrar/Sair/Pausar/Parar
/// e nunca bloqueia a thread da UI — a execução fica na worker da sessão.
/// </summary>
public sealed class DebugController : IDisposable
{
    private readonly WorkspaceSession _workspace;
    private readonly object _gate = new();
    private readonly Dictionary<string, List<int>> _breakpoints = new(StringComparer.OrdinalIgnoreCase);
    private DebugSession? _session;
    private CancellationTokenSource? _watchCts;
    private int _seq = 20;
    /// <summary>Incrementado a cada resume para o watcher não ficar preso se o próximo stop for imediato.</summary>
    private int _stopEpoch;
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

    /// <summary>Raised after any observable change (já no dispatcher da UI quando disponível).</summary>
    public event Action? Changed;

    /// <summary>Registra breakpoints programáticos (parte A). Margem do editor fica para a parte B.</summary>
    public void SetBreakpoints(string sourcePath, IEnumerable<int> lines)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        lock (_gate)
            _breakpoints[sourcePath.Replace('\\', '/')] = lines.Where(l => l > 0).Distinct().OrderBy(l => l).ToList();
    }

    public void ClearBreakpoints()
    {
        lock (_gate) _breakpoints.Clear();
    }

    /// <summary>Compila instrumentado e inicia a sessão. Retorna false quando falha (veja <see cref="Message"/>).</summary>
    public bool Start(string? typeName = null, string methodName = "Run")
    {
        if (_workspace.Project is null)
        {
            SetState(DebugUiState.Idle, "Abra um jogo antes de depurar.");
            return false;
        }

        StopInternal(resetSink: true);
        SetState(DebugUiState.Compiling, "Compilando com instrumentação…");

        Dictionary<string, IReadOnlyList<int>> bps;
        lock (_gate)
            bps = _breakpoints.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<int>)kv.Value.ToArray(), StringComparer.OrdinalIgnoreCase);

        DebugStartResult result;
        try
        {
            result = _workspace.StartDebug(typeName, methodName, bps.Count == 0 ? null : bps);
        }
        catch (Exception ex)
        {
            SetState(DebugUiState.Faulted, "Falha ao iniciar a depuração: " + ex.Message);
            return false;
        }

        LastCompile = result.Compile;
        TypeName = result.TypeName;
        MethodName = result.MethodName;

        if (result.Session is null)
        {
            var detail = result.Error
                ?? (result.Compile.Success ? "Não foi possível iniciar a sessão." : string.Join("\n", result.Compile.Diagnostics.Select(d => d.Message)));
            SetState(DebugUiState.Faulted, detail);
            return false;
        }

        _session = result.Session;
        SetState(DebugUiState.Running, $"Depurando {result.TypeName}.{result.MethodName}");
        StartWatcher(result.Session);
        return true;
    }

    public void Continue() => Resume(DapRequests.Continue);
    public void Next() => Resume(DapRequests.Next);
    public void StepIn() => Resume(DapRequests.StepIn);
    /// <summary>MVP de um frame: Sair equivale a Próximo (pilha unitária do depurador embutido).</summary>
    public void StepOut() => Resume(DapRequests.Next);

    public void Pause()
    {
        var session = _session;
        if (session is null || !session.IsRunning) return;
        session.Handle(new DapRequest(DapRequests.Pause, NextSeq()));
        Notify();
    }

    public void Stop() => StopInternal(resetSink: true);

    /// <summary>Abre o arquivo:linha do frame (callback da view via shell).</summary>
    public DebugStackFrame? FrameAt(int index) =>
        index >= 0 && index < StackFrames.Count ? StackFrames[index] : null;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopInternal(resetSink: true);
    }

    private void Resume(string command)
    {
        var session = _session;
        if (session is null || !session.IsStopped) return;
        ClearSnapshot();
        SetState(DebugUiState.Running, null);
        // Antes do Handle: se o próximo probe pausar na hora, o watcher sai do wait deste stop.
        Interlocked.Increment(ref _stopEpoch);
        session.Handle(new DapRequest(command, NextSeq()));
        Notify();
    }

    private void StartWatcher(DebugSession session)
    {
        _watchCts?.Cancel();
        _watchCts?.Dispose();
        _watchCts = new CancellationTokenSource();
        var token = _watchCts.Token;
        var thread = new Thread(() => Watch(session, token))
        {
            IsBackground = true,
            Name = "lunet-debug-ui-watch",
        };
        thread.Start();
    }

    private void Watch(DebugSession session, CancellationToken token)
    {
        try
        {
            while (!token.IsCancellationRequested)
            {
                if (session.WaitUntilStopped(TimeSpan.FromMilliseconds(200)))
                {
                    if (token.IsCancellationRequested) return;
                    var epoch = Volatile.Read(ref _stopEpoch);
                    RefreshSnapshot(session);
                    SetState(DebugUiState.Stopped, MessageForStop(session));
                    while (!token.IsCancellationRequested
                           && session.IsStopped
                           && Volatile.Read(ref _stopEpoch) == epoch)
                        Thread.Sleep(40);
                    continue;
                }

                if (!session.IsRunning)
                {
                    if (ReferenceEquals(DebugProbe.Sink, session))
                        DebugProbe.Sink = null;
                    var fault = session.Fault;
                    ClearSnapshot();
                    SetState(fault is null ? DebugUiState.Ended : DebugUiState.Faulted,
                        fault is null ? "A depuração terminou." : fault.Message);
                    return;
                }
            }
        }
        catch (OperationCanceledException) { /* stop */ }
        catch (ObjectDisposedException) { /* session disposed */ }
    }

    private static string MessageForStop(DebugSession session) =>
        session.Fault is { } f ? f.Message : "Pausado";

    private void RefreshSnapshot(DebugSession session)
    {
        if (!session.IsStopped)
        {
            ClearSnapshot();
            return;
        }

        var frames = new List<DebugStackFrame>();
        var locals = new List<DebugLocal>();
        try
        {
            var stack = session.Handle(new DapRequest(DapRequests.StackTrace, NextSeq()));
            if (stack.Success && stack.Body is not null)
            {
                using var doc = JsonDocument.Parse(JsonSerializer.Serialize(stack.Body));
                if (doc.RootElement.TryGetProperty("stackFrames", out var arr))
                {
                    foreach (var frame in arr.EnumerateArray())
                    {
                        var id = frame.TryGetProperty("id", out var idEl) ? idEl.GetInt32() : frames.Count + 1;
                        var name = frame.TryGetProperty("name", out var n) ? n.GetString() ?? "frame" : "frame";
                        var line = frame.TryGetProperty("line", out var l) ? l.GetInt32() : 0;
                        var column = frame.TryGetProperty("column", out var c) ? c.GetInt32() : 1;
                        var file = "";
                        if (frame.TryGetProperty("source", out var src) && src.TryGetProperty("path", out var path))
                            file = path.GetString() ?? "";
                        frames.Add(new DebugStackFrame(id, name, file, line, column));
                    }
                }
            }

            var scopes = session.Handle(new DapRequest(DapRequests.Scopes, NextSeq()));
            if (scopes.Success && scopes.Body is not null)
            {
                using var scopesDoc = JsonDocument.Parse(JsonSerializer.Serialize(scopes.Body));
                if (scopesDoc.RootElement.TryGetProperty("scopes", out var scopeArr) && scopeArr.GetArrayLength() > 0)
                {
                    var localsRef = scopeArr[0].GetProperty("variablesReference").GetInt32();
                    var varsArgs = JsonSerializer.SerializeToElement(new { variablesReference = localsRef });
                    var vars = session.Handle(new DapRequest(DapRequests.Variables, NextSeq(), varsArgs));
                    if (vars.Success && vars.Body is not null)
                    {
                        using var varsDoc = JsonDocument.Parse(JsonSerializer.Serialize(vars.Body));
                        if (varsDoc.RootElement.TryGetProperty("variables", out var varArr))
                        {
                            foreach (var v in varArr.EnumerateArray())
                            {
                                locals.Add(new DebugLocal(
                                    v.TryGetProperty("name", out var vn) ? vn.GetString() ?? "?" : "?",
                                    v.TryGetProperty("value", out var vv) ? vv.GetString() ?? "" : "",
                                    v.TryGetProperty("type", out var vt) ? vt.GetString() ?? "" : ""));
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            Message = "Falha ao ler a pausa: " + ex.Message;
        }

        StackFrames = frames;
        Locals = locals;
    }

    private void ClearSnapshot()
    {
        StackFrames = [];
        Locals = [];
    }

    private void StopInternal(bool resetSink)
    {
        _watchCts?.Cancel();
        var session = _session;
        _session = null;
        if (session is not null)
        {
            try { session.Handle(new DapRequest(DapRequests.Disconnect, NextSeq())); }
            catch { /* best-effort */ }
            try { session.Dispose(); }
            catch { /* best-effort */ }
        }
        if (resetSink && DebugProbe.Sink is not null)
            DebugProbe.Sink = null;
        ClearSnapshot();
        if (State is not (DebugUiState.Idle or DebugUiState.Ended or DebugUiState.Faulted))
            SetState(DebugUiState.Ended, "Depuração interrompida.");
        else
            Notify();
    }

    private void SetState(DebugUiState state, string? message)
    {
        State = state;
        if (message is not null) Message = message;
        Notify();
    }

    private void Notify()
    {
        var handlers = Changed;
        if (handlers is null) return;
        // Headless tests (sem Application Avalonia) disparam na thread atual.
        if (Avalonia.Application.Current is null || Avalonia.Threading.Dispatcher.UIThread.CheckAccess())
        {
            handlers();
            return;
        }
        try { Avalonia.Threading.Dispatcher.UIThread.Post(() => handlers()); }
        catch (InvalidOperationException) { handlers(); }
    }

    private int NextSeq() => Interlocked.Increment(ref _seq);
}
