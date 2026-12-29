using System.Collections.Concurrent;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Lunet.Debugging;

namespace Lunet.Runtime.Debugging;

/// <summary>
/// Sessão de depuração cooperativa (MVP síncrono): worker dedicado + <see cref="ManualResetEventSlim"/>,
/// cancelamento por <see cref="CancellationToken"/> (sem <c>Thread.Abort</c>), subconjunto DAP de 12 requests.
/// </summary>
public sealed class DebugSession : IDebugSink, IDisposable
{
    private readonly object _gate = new();
    private readonly ManualResetEventSlim _resume = new(false);
    private readonly ManualResetEventSlim _stoppedSignal = new(false);
    private readonly ConcurrentQueue<DapEvent> _events = new();
    private readonly Dictionary<string, HashSet<int>> _breakpoints = new(StringComparer.OrdinalIgnoreCase);
    private readonly DebugVariableStore _variables = new();

    private CancellationTokenSource? _cts;
    private AssemblyLoadContext? _context;
    private Thread? _worker;
    private StepMode _stepMode = StepMode.None;
    private bool _configurationDone;
    private bool _pauseRequested;
    private bool _running;
    private bool _disposed;
    private StoppedState? _stopped;
    private Exception? _fault;
    private int _localsScopeRef;
    private object?[]? _pendingInvokeArgs;
    private LoadedGame? _game;
    private Assembly? _userAssembly;
    private int _stepDepth;

    public bool IsStopped
    {
        get { lock (_gate) return _stopped is not null; }
    }

    public bool IsRunning
    {
        get { lock (_gate) return _running; }
    }

    public Exception? Fault
    {
        get { lock (_gate) return _fault; }
    }

    public DebugVariableStore Variables => _variables;

    /// <summary>Espera até a sessão pausar, terminar ou estourar o timeout. Retorna true se pausou.</summary>
    public bool WaitUntilStopped(TimeSpan timeout)
    {
        var deadline = Stopwatch.GetTimestamp() + (long)(timeout.TotalSeconds * Stopwatch.Frequency);
        while (true)
        {
            if (IsStopped) return true;
            lock (_gate)
            {
                if (!_running && _stopped is null) return false;
            }
            var remainingTicks = deadline - Stopwatch.GetTimestamp();
            if (remainingTicks <= 0) return IsStopped;
            var ms = Math.Max(1, (int)(remainingTicks * 1000.0 / Stopwatch.Frequency));
            _stoppedSignal.Wait(Math.Min(ms, 50));
        }
    }

    public IReadOnlyList<DapEvent> DrainEvents()
    {
        var list = new List<DapEvent>();
        while (_events.TryDequeue(out var ev)) list.Add(ev);
        return list;
    }

    public DapResponse Handle(DapRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        try
        {
            return request.Command switch
            {
                DapRequests.Initialize => Ok(request, new
                {
                    supportsConfigurationDoneRequest = true,
                    supportsStepInTargetsRequest = false,
                    supportsCancelRequest = false,
                }),
                DapRequests.SetBreakpoints => SetBreakpoints(request),
                DapRequests.Launch => Launch(request),
                DapRequests.ConfigurationDone => ConfigurationDone(request),
                DapRequests.Threads => Ok(request, new { threads = new[] { new { id = 1, name = "lunet-debug" } } }),
                DapRequests.StackTrace => StackTrace(request),
                DapRequests.Scopes => Scopes(request),
                DapRequests.Variables => VariablesResponse(request),
                DapRequests.Continue => Resume(request, StepMode.None),
                DapRequests.Next => Resume(request, StepMode.Next),
                DapRequests.StepIn => Resume(request, StepMode.StepIn),
                DapRequests.StepOut => Resume(request, StepMode.StepOut),
                DapRequests.Pause => Pause(request),
                DapRequests.Disconnect => Disconnect(request),
                _ => Fail(request, $"comando DAP não suportado no MVP: {request.Command}"),
            };
        }
        catch (Exception ex)
        {
            return Fail(request, ex.Message);
        }
    }

    /// <summary>Atalho tipado para testes/host sem montar JSON Base64 manualmente.</summary>
    public DapResponse LaunchAssembly(byte[] assembly, byte[]? symbols, string typeName, string methodName = "Run", object?[]? args = null, int seq = 1)
    {
        _pendingInvokeArgs = args;
        var json = JsonSerializer.SerializeToElement(new DapLaunchArgsDto
        {
            AssemblyBase64 = Convert.ToBase64String(assembly),
            SymbolsBase64 = symbols is null ? null : Convert.ToBase64String(symbols),
            TypeName = typeName,
            MethodName = methodName,
        }, DapJson.Options);
        return Handle(new DapRequest(DapRequests.Launch, seq, json));
    }

    /// <summary>
    /// Executa o ciclo de vida de um jogo (<c>Lunet.Game</c>) sem tela na thread dedicada da sessão,
    /// até a sessão ser encerrada ou o jogo falhar. O jogo é carregado na própria worker.
    /// </summary>
    public DapResponse LaunchGame(byte[] assembly, byte[]? symbols, ProjectGameDefaults? defaults = null,
        Lunet.Content.IContentSource? content = null, int seq = 1)
    {
        ArgumentNullException.ThrowIfNull(assembly);
        var request = new DapRequest(DapRequests.Launch, seq);
        lock (_gate)
        {
            if (_running) return Fail(request, "já existe uma sessão em execução");
        }
        ResetForLaunch();
        lock (_gate) _running = true;
        StartWorker(token => RunGame(assembly, symbols, defaults, content, token));
        _events.Enqueue(new DapEvent("initialized"));
        return Ok(request, new { });
    }

    private void RunGame(byte[] assembly, byte[]? symbols, ProjectGameDefaults? defaults,
        Lunet.Content.IContentSource? content, CancellationToken token)
    {
        LoadedGame loaded;
        try { loaded = GameLoader.Load(assembly, symbols, defaults); }
        catch (GameLoadException) when (token.IsCancellationRequested) { throw new OperationCanceledException(token); }
        lock (_gate)
        {
            _game = loaded;
            _userAssembly = loaded.Game.GetType().Assembly;
        }
        var game = loaded.Game;
        var host = new GameHost(game, new Lunet.Graphics.HeadlessGraphicsBackend(), content);
        try
        {
            host.Start(Math.Max(1, game.Configuration.VirtualWidth), Math.Max(1, game.Configuration.VirtualHeight));
            var step = 1.0 / Math.Max(1, game.Configuration.UpdatesPerSecond);
            var wait = TimeSpan.FromSeconds(step);
            while (!host.IsFaulted && !token.IsCancellationRequested)
            {
                lock (_gate)
                {
                    // Fim de um quadro: os métodos do usuário já retornaram ao host.
                    if (_stepMode is StepMode.Next or StepMode.StepOut) _stepMode = StepMode.StepIn;
                }
                host.Tick(step);
                if (token.WaitHandle.WaitOne(wait)) break;
            }
            token.ThrowIfCancellationRequested();
            if (host.Fault is { } fault)
            {
                lock (_gate) _fault = fault;
                _events.Enqueue(new DapEvent("output", new { category = "stderr", output = fault + "\n" }));
            }
        }
        finally
        {
            if (ReferenceEquals(DebugProbe.Sink, this)) DebugProbe.Sink = null;
            host.Stop();
        }
    }

    void IDebugSink.OnProbe(string file, int line, object?[]? values, string[]? names)
    {
        var token = _cts?.Token ?? CancellationToken.None;
        token.ThrowIfCancellationRequested();
        // Só a worker da sessão pausa; outras threads do jogo seguem adiante.
        if (_worker is { } worker && !ReferenceEquals(Thread.CurrentThread, worker)) return;

        var stop = false;
        lock (_gate)
        {
            if (_pauseRequested || _stepMode == StepMode.StepIn)
                stop = true;
            else if (_stepMode == StepMode.Next)
                stop = UserDepth() <= _stepDepth;
            else if (_stepMode == StepMode.StepOut)
                stop = UserDepth() < _stepDepth;
            if (!stop && HasBreakpoint(file, line))
                stop = true;
        }
        if (!stop) return;

        EnterStopped(file, line, values, names);
        _resume.Wait(token);
    }

    void IDebugSink.OnBackedge()
    {
        var token = _cts?.Token ?? CancellationToken.None;
        token.ThrowIfCancellationRequested();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { Disconnect(new DapRequest(DapRequests.Disconnect, 0)); }
        catch { /* best-effort */ }
        // Se a worker não respondeu ao cancelamento, ela ainda usa estes eventos.
        if (_worker is not { IsAlive: true })
        {
            _resume.Dispose();
            _stoppedSignal.Dispose();
            _cts?.Dispose();
        }
        if (ReferenceEquals(DebugProbe.Sink, this))
            DebugProbe.Sink = null;
    }

    private DapResponse SetBreakpoints(DapRequest request)
    {
        var args = ReadBreakpoints(request.Arguments);
        lock (_gate)
        {
            _breakpoints[NormalizePath(args.SourcePath)] = new HashSet<int>(args.Lines);
        }
        var breakpoints = args.Lines.Select(line => new { line, verified = true }).ToArray();
        return Ok(request, new { breakpoints });
    }

    private DapResponse Launch(DapRequest request)
    {
        var invokeArgs = _pendingInvokeArgs;
        _pendingInvokeArgs = null;

        lock (_gate)
        {
            if (_running) return Fail(request, "já existe uma sessão em execução");
        }

        if (request.Arguments is not { } el)
            return Fail(request, "launch exige assembly");
        var dto = DapJson.Deserialize<DapLaunchArgsDto>(el);
        if (dto?.AssemblyBase64 is not { Length: > 0 })
            return Fail(request, "launch exige assembly");

        var assemblyBytes = Convert.FromBase64String(dto.AssemblyBase64);
        var symbolBytes = dto.SymbolsBase64 is null ? null : Convert.FromBase64String(dto.SymbolsBase64);
        var typeName = dto.TypeName ?? "";
        var methodName = dto.MethodName ?? "Run";
        if (string.IsNullOrWhiteSpace(typeName)) return Fail(request, "launch exige typeName");

        ResetForLaunch();

        var context = new AssemblyLoadContext("lunet-debug-" + Guid.NewGuid().ToString("N"), isCollectible: true);
        Assembly assembly;
        try
        {
            using var pe = new MemoryStream(assemblyBytes, writable: false);
            using var pdb = symbolBytes is null ? null : new MemoryStream(symbolBytes, writable: false);
            assembly = context.LoadFromStream(pe, pdb);
        }
        catch (Exception ex)
        {
            context.Unload();
            return Fail(request, "falha ao carregar assembly: " + ex.Message);
        }

        var type = assembly.GetType(typeName) ?? assembly.GetTypes().FirstOrDefault(t => t.Name == typeName);
        if (type is null)
        {
            context.Unload();
            return Fail(request, $"tipo não encontrado: {typeName}");
        }
        var method = type.GetMethod(methodName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance);
        if (method is null)
        {
            context.Unload();
            return Fail(request, $"método não encontrado: {methodName}");
        }

        object? instance = null;
        if (!method.IsStatic)
        {
            if (type.GetConstructor(Type.EmptyTypes) is null)
            {
                context.Unload();
                return Fail(request, $"{type.FullName} precisa de construtor sem parâmetros");
            }
            instance = Activator.CreateInstance(type);
        }

        lock (_gate)
        {
            _context = context;
            _userAssembly = assembly;
            _running = true;
        }

        StartWorker(_ => method.Invoke(instance, invokeArgs));
        _events.Enqueue(new DapEvent("initialized"));
        return Ok(request, new { });
    }

    private void ResetForLaunch()
    {
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        _fault = null;
        _stopped = null;
        _stoppedSignal.Reset();
        _resume.Reset();
        _variables.Clear();
        _stepMode = StepMode.None;
        _pauseRequested = false;
        _localsScopeRef = 0;
        _userAssembly = null;
    }

    private void StartWorker(Action<CancellationToken> body)
    {
        DebugProbe.Sink = this;
        var token = _cts!.Token;
        _worker = new Thread(() => Worker(body, token))
        {
            IsBackground = true,
            Name = "lunet-debug-worker",
        };
        _worker.Start();
    }

    private void Worker(Action<CancellationToken> body, CancellationToken token)
    {
        try
        {
            var spin = Stopwatch.StartNew();
            while (!_configurationDone && !token.IsCancellationRequested)
            {
                if (spin.Elapsed > TimeSpan.FromSeconds(5)) break;
                Thread.Sleep(5);
            }
            token.ThrowIfCancellationRequested();
            body(token);
        }
        catch (OperationCanceledException)
        {
            // cancelamento cooperativo esperado
        }
        catch (TargetInvocationException ex) when (ex.InnerException is OperationCanceledException)
        {
            // cancelamento cooperativo esperado
        }
        catch (TargetInvocationException ex)
        {
            lock (_gate) _fault = ex.InnerException ?? ex;
            _events.Enqueue(new DapEvent("output", new { category = "stderr", output = (_fault?.ToString() ?? "") + "\n" }));
        }
        catch (Exception ex)
        {
            lock (_gate) _fault = ex;
            _events.Enqueue(new DapEvent("output", new { category = "stderr", output = ex + "\n" }));
        }
        finally
        {
            lock (_gate)
            {
                _running = false;
                _stopped = null;
            }
            _variables.Clear();
            _resume.Set();
            _stoppedSignal.Set();
            if (ReferenceEquals(DebugProbe.Sink, this))
                DebugProbe.Sink = null;
            _events.Enqueue(new DapEvent("terminated"));
        }
    }

    private DapResponse ConfigurationDone(DapRequest request)
    {
        _configurationDone = true;
        return Ok(request);
    }

    private DapResponse StackTrace(DapRequest request)
    {
        StoppedState? stopped;
        lock (_gate) stopped = _stopped;
        if (stopped is null) return Fail(request, "não há frame pausado");
        var frames = stopped.Frames.Select((f, i) => new
        {
            id = i + 1,
            name = f.MethodName,
            line = f.Line,
            column = 1,
            source = new { path = f.File, name = Path.GetFileName(f.File) },
        }).ToArray();
        return Ok(request, new { stackFrames = frames, totalFrames = frames.Length });
    }

    private DapResponse Scopes(DapRequest request)
    {
        StoppedState? stopped;
        lock (_gate) stopped = _stopped;
        if (stopped is null) return Fail(request, "não há frame pausado");
        return Ok(request, new
        {
            scopes = new[]
            {
                new { name = "Locals", variablesReference = _localsScopeRef, expensive = false },
            },
        });
    }

    private DapResponse VariablesResponse(DapRequest request)
    {
        var reference = 0;
        if (request.Arguments is { } el && el.TryGetProperty("variablesReference", out var vr))
            reference = vr.GetInt32();
        var vars = _variables.Expand(reference)
            .Select(v => new { name = v.Name, value = v.Value, type = v.Type, variablesReference = v.VariablesReference })
            .ToArray();
        return Ok(request, new { variables = vars });
    }

    private DapResponse Resume(DapRequest request, StepMode mode)
    {
        // Descarte estrito de variablesReference antes de retomar (não retém o ALC coletável).
        DiscardVariableReferences();
        lock (_gate)
        {
            _stepDepth = _stopped?.Depth ?? int.MaxValue;
            _stepMode = mode;
            _pauseRequested = false;
            _stopped = null;
        }
        _stoppedSignal.Reset();
        _resume.Set();
        return Ok(request, new { allThreadsContinued = true });
    }

    private DapResponse Pause(DapRequest request)
    {
        lock (_gate) _pauseRequested = true;
        return Ok(request);
    }

    private DapResponse Disconnect(DapRequest request)
    {
        DiscardVariableReferences();
        try { _cts?.Cancel(); } catch { /* ignore */ }
        _configurationDone = true;
        _resume.Set();
        var worker = _worker;
        if (worker is { IsAlive: true } && !ReferenceEquals(Thread.CurrentThread, worker))
            worker.Join(TimeSpan.FromSeconds(2));

        lock (_gate)
        {
            _running = false;
            _stopped = null;
            var ctx = _context;
            _context = null;
            if (ctx is not null)
            {
                try { ctx.Unload(); } catch { /* ignore */ }
            }
            var game = _game;
            _game = null;
            _userAssembly = null;
            if (game is not null)
            {
                try { game.Dispose(); } catch { /* ignore */ }
            }
        }
        if (ReferenceEquals(DebugProbe.Sink, this))
            DebugProbe.Sink = null;
        _events.Enqueue(new DapEvent("exited", new { exitCode = 0 }));
        return Ok(request);
    }

    private void EnterStopped(string file, int line, object?[]? values, string[]? names)
    {
        DiscardVariableReferences();
        var locals = new List<(string Name, object? Value)>();
        if (values is not null && names is not null)
        {
            var n = Math.Min(values.Length, names.Length);
            for (var i = 0; i < n; i++)
                locals.Add((names[i], values[i]));
        }
        _localsScopeRef = _variables.Register(new DebugVariableStore.LocalsBag(locals));
        var frames = new List<FrameInfo>();
        var depth = 0;
        try
        {
            foreach (var frame in new StackTrace(1, true).GetFrames())
            {
                if (!IsUserFrame(frame, out var method)) continue;
                depth++;
                var name = $"{method.DeclaringType?.Name}.{method.Name}";
                if (frames.Count == 0) frames.Add(new FrameInfo(name, file, line));
                else if (frame.GetFileName() is { Length: > 0 } callerFile && frame.GetFileLineNumber() > 0)
                    frames.Add(new FrameInfo(name, callerFile, frame.GetFileLineNumber()));
            }
        }
        catch { /* ignore */ }
        if (frames.Count == 0) frames.Add(new FrameInfo("user", file, line));

        lock (_gate)
        {
            _stopped = new StoppedState(file, line, frames, depth, locals);
            _stepMode = StepMode.None;
            _pauseRequested = false;
        }
        _resume.Reset();
        _stoppedSignal.Set();
        _events.Enqueue(new DapEvent("stopped", new
        {
            reason = "breakpoint",
            threadId = 1,
            allThreadsStopped = true,
        }));
    }

    private int UserDepth()
    {
        var depth = 0;
        foreach (var frame in new StackTrace(1, false).GetFrames())
            if (IsUserFrame(frame, out _)) depth++;
        return depth;
    }

    private bool IsUserFrame(StackFrame frame, out MethodBase method)
    {
        method = frame.GetMethod()!;
        if (method is null) return false;
        var assembly = method.Module.Assembly;
        if (_userAssembly is { } user) return ReferenceEquals(assembly, user);
        // Construtor do jogo roda antes de o assembly ser registrado.
        return assembly.IsCollectible;
    }

    private void DiscardVariableReferences() => _variables.Clear();

    private bool HasBreakpoint(string file, int line)
    {
        var key = NormalizePath(file);
        if (_breakpoints.TryGetValue(key, out var lines) && lines.Contains(line)) return true;
        var name = Path.GetFileName(file);
        foreach (var (path, set) in _breakpoints)
        {
            if (Path.GetFileName(path).Equals(name, StringComparison.OrdinalIgnoreCase) && set.Contains(line))
                return true;
        }
        return false;
    }

    private static string NormalizePath(string path) => path.Replace('\\', '/');

    private static DapSetBreakpointsArgs ReadBreakpoints(JsonElement? arguments)
    {
        if (arguments is null) return new DapSetBreakpointsArgs();
        var el = arguments.Value;
        var typed = DapJson.Deserialize<DapSetBreakpointsArgs>(el);
        if (typed is { SourcePath.Length: > 0 } || typed is { Lines.Length: > 0 })
            return typed!;

        var path = el.TryGetProperty("sourcePath", out var p) ? p.GetString() ?? ""
            : el.TryGetProperty("source", out var src) && src.TryGetProperty("path", out var sp) ? sp.GetString() ?? ""
            : "";
        var lines = Array.Empty<int>();
        if (el.TryGetProperty("lines", out var arr) && arr.ValueKind == JsonValueKind.Array)
            lines = arr.EnumerateArray().Select(x => x.GetInt32()).ToArray();
        else if (el.TryGetProperty("breakpoints", out var bps) && bps.ValueKind == JsonValueKind.Array)
            lines = bps.EnumerateArray().Select(x => x.TryGetProperty("line", out var l) ? l.GetInt32() : 0).Where(l => l > 0).ToArray();
        return new DapSetBreakpointsArgs { SourcePath = path, Lines = lines };
    }

    private static DapResponse Ok(DapRequest request, object? body = null) =>
        new(true, request.Command, request.Seq, body);

    private static DapResponse Fail(DapRequest request, string message) =>
        new(false, request.Command, request.Seq, message: message);

    private enum StepMode { None, Next, StepIn, StepOut }

    private sealed record FrameInfo(string MethodName, string File, int Line);

    private sealed record StoppedState(string File, int Line, IReadOnlyList<FrameInfo> Frames, int Depth, IReadOnlyList<(string Name, object? Value)> Locals);

    private sealed class DapLaunchArgsDto
    {
        public string? AssemblyBase64 { get; set; }
        public string? SymbolsBase64 { get; set; }
        public string? TypeName { get; set; }
        public string? MethodName { get; set; }
    }
}
