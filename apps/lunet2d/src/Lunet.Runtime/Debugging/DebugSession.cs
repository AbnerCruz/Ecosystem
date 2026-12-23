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

    void IDebugSink.OnProbe(string file, int line, object?[]? values, string[]? names)
    {
        var token = _cts?.Token ?? CancellationToken.None;
        token.ThrowIfCancellationRequested();

        var stop = false;
        lock (_gate)
        {
            if (_pauseRequested || _stepMode is StepMode.Next or StepMode.StepIn)
                stop = true;
            else if (HasBreakpoint(file, line))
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
        _resume.Dispose();
        _stoppedSignal.Dispose();
        _cts?.Dispose();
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
            _running = true;
        }

        DebugProbe.Sink = this;
        var token = _cts.Token;
        _worker = new Thread(() => Worker(method, instance, invokeArgs, token))
        {
            IsBackground = true,
            Name = "lunet-debug-worker",
        };
        _worker.Start();
        _events.Enqueue(new DapEvent("initialized"));
        return Ok(request, new { });
    }

    private void Worker(MethodInfo method, object? instance, object?[]? args, CancellationToken token)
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
            method.Invoke(instance, args);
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
        var frame = new
        {
            id = 1,
            name = stopped.MethodName,
            line = stopped.Line,
            column = 1,
            source = new { path = stopped.File, name = Path.GetFileName(stopped.File) },
        };
        return Ok(request, new { stackFrames = new[] { frame }, totalFrames = 1 });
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
        var method = "user";
        try
        {
            var frame = new StackTrace(1, false).GetFrame(0);
            method = frame?.GetMethod()?.Name ?? method;
        }
        catch { /* ignore */ }

        lock (_gate)
        {
            _stopped = new StoppedState(file, line, method, locals);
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

    private enum StepMode { None, Next, StepIn }

    private sealed record StoppedState(string File, int Line, string MethodName, IReadOnlyList<(string Name, object? Value)> Locals);

    private sealed class DapLaunchArgsDto
    {
        public string? AssemblyBase64 { get; set; }
        public string? SymbolsBase64 { get; set; }
        public string? TypeName { get; set; }
        public string? MethodName { get; set; }
    }
}
