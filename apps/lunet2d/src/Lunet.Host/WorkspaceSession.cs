using System.Diagnostics;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;
using Lunet.Compiler;
using Lunet.Content;
using Lunet.Core;
using Lunet.Input;
using Lunet.Runtime;
using Lunet.Runtime.Debugging;

namespace Lunet.Host;

/// <summary>One compiled-and-running game inside a non-Android host (LUNET-482/493): CPU-rendered frames and input.</summary>
public sealed class RunningGame : IDisposable
{
    private readonly LoadedGame _loaded;
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private double _last;
    private readonly Queue<double> _frameTimes = new();

    internal RunningGame(LoadedGame loaded, GameHost host, SoftwareGraphicsBackend screen)
    {
        _loaded = loaded; Host = host; Screen = screen;
    }

    public GameHost Host { get; }
    public SoftwareGraphicsBackend Screen { get; }
    public Game Game => _loaded.Game;
    /// <summary>Average CPU time of the last 60 frames (update + draw + rasterization), in milliseconds.</summary>
    public double AverageFrameMilliseconds => _frameTimes.Count == 0 ? 0 : _frameTimes.Average();
    /// <summary>CPU time of the last frame (update + draw + rasterization), in milliseconds.</summary>
    public double LastFrameMilliseconds { get; private set; }

    /// <summary>Advances by the real time since the last call (or by <paramref name="seconds"/>) and renders; false when the game faulted.</summary>
    public bool Frame(double? seconds = null)
    {
        var now = _clock.Elapsed.TotalSeconds;
        var started = Stopwatch.GetTimestamp();
        Host.Tick(seconds ?? Math.Min(0.1, now - _last));
        _last = now;
        LastFrameMilliseconds = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        _frameTimes.Enqueue(LastFrameMilliseconds);
        if (_frameTimes.Count > 60) _frameTimes.Dequeue();
        return !Host.IsFaulted;
    }

    /// <summary>Mouse or touch at a point of the surface (pixels, top-left origin); pointer id 0.</summary>
    public void Pointer(TouchPhase phase, float x, float y) => Host.SetSurfaceTouches([new TouchPoint(0, phase, new System.Numerics.Vector2(x, y))]);
    public void PointerUp() => Host.SetSurfaceTouches([]);
    public void Key(Keys key, bool down) => Host.Input.SetKey(key, down);

    public void Dispose()
    {
        Host.Stop();
        _loaded.Dispose();
    }
}

/// <summary>
/// A projects folder opened by a non-Android host (desktop first, DEC-0062): list, open, create, edit, compile and run,
/// using only the portable libraries (Core, Compiler, Runtime). The Android host keeps its own UI; this is the shared logic.
/// </summary>
public sealed class WorkspaceSession
{
    public WorkspaceSession(string projectsRoot) : this(new ProjectStore(projectsRoot), projectsRoot) { }

    public WorkspaceSession(ProjectStore store, string appData)
    {
        Store = store;
        Root = store.RootDirectory;
        _appData = appData;
    }

    private readonly string _appData;
    public string Root { get; }
    public ProjectStore Store { get; }
    public LunetProject? Project { get; private set; }
    public CompileResult? LastCompile { get; private set; }

    public IReadOnlyList<string> Projects() => Store.List();

    public LunetProject Open(string name) => Project = Store.Open(name);
    public LunetProject Create(string name, string orientation = "landscape") => Project = Store.Create(name, ProjectTemplate.Blank, orientation);
    public LunetProject Create(string name, ProjectTemplate template, string orientation) => Project = Store.Create(name, template, orientation);

    private LunetProject Require() => Project ?? throw new InvalidOperationException("Abra um projeto primeiro.");

    public IReadOnlyList<string> Files() => Require().ListFiles();
    public string Read(string path) => Require().ReadText(path);
    public void Write(string path, string text) => Require().WriteText(path, text);

    private readonly ConditionalWeakTable<LunetProject, GameCompiler> _compilers = new();

    public CompileResult Compile() => LastCompile = Compile(Require());

    /// <summary>Compiles the captured project, even if the workspace opens another one during compilation.</summary>
    public CompileResult Compile(LunetProject project) => Compile(project, GameCompileMode.Release);

    /// <summary>
    /// Compila o projeto capturado. <see cref="GameCompileMode.Release"/> (padrão) preserva LUN-R16;
    /// <see cref="GameCompileMode.DebugInstrumented"/> isola o cache e injeta sondas do depurador (LUN-R05).
    /// </summary>
    public CompileResult Compile(LunetProject project, GameCompileMode mode)
    {
        var sources = project.LoadSources().Select(s => new SourceFile(s.Path, s.Text)).ToList();
        var compiler = _compilers.GetValue(project, static _ => new GameCompiler(
            new LoadedAssembliesReferenceProvider(typeof(Game).Assembly, typeof(Lunet.Networking.NetworkSession).Assembly)));
        return compiler.Compile(GameBuildPipeline.StableAssemblyName(project), sources, mode);
    }

    /// <summary>Compiles game + <c>Tests/</c> and runs <c>[LunetTest]</c> methods headless (LUN-R06).</summary>
    public UserTestRunResult RunUserTests(TimeSpan? timeoutPerTest = null, string? filter = null, CancellationToken cancellationToken = default) =>
        new UserTestRunner().Run(Require(), timeoutPerTest, filter, cancellationToken);

    /// <summary>
    /// Compila com <see cref="GameCompileMode.DebugInstrumented"/> e inicia uma <see cref="DebugSession"/>
    /// (L3c-2 / LUN-R05). A execução do método ocorre na thread dedicada da sessão — nunca na UI.
    /// </summary>
    /// <param name="typeName">Tipo a invocar; se null, descobre o primeiro tipo público com o método indicado.</param>
    /// <param name="methodName">Método de entrada (padrão <c>Run</c>).</param>
    /// <param name="breakpoints">Mapa caminho→linhas (1-based) antes do <c>configurationDone</c>.</param>
    /// <param name="args">Argumentos opcionais do método.</param>
    public DebugStartResult StartDebug(
        string? typeName = null,
        string methodName = "Run",
        IReadOnlyDictionary<string, IReadOnlyList<int>>? breakpoints = null,
        object?[]? args = null)
    {
        var project = Require();
        var compile = Compile(project, GameCompileMode.DebugInstrumented);
        LastCompile = compile;
        if (!compile.Success || compile.Assembly is null)
            return new DebugStartResult(compile, null, null, null, "A compilação instrumentada falhou.");

        var resolved = ResolveDebugEntry(compile.Assembly, typeName, methodName);
        if (resolved is null)
            return new DebugStartResult(compile, null, null, null,
                $"Não há método público '{methodName}' para depurar. Declare um método público (estático ou de instância com construtor sem parâmetros).");

        var session = new DebugSession();
        session.Handle(new DapRequest(DapRequests.Initialize));
        if (breakpoints is not null)
        {
            var seq = 2;
            foreach (var (path, lines) in breakpoints)
            {
                var bpArgs = JsonSerializer.SerializeToElement(new { sourcePath = path, lines = lines.ToArray() });
                session.Handle(new DapRequest(DapRequests.SetBreakpoints, seq++, bpArgs));
            }
        }

        var launch = session.LaunchAssembly(compile.Assembly, compile.Symbols, resolved.Value.TypeName, resolved.Value.MethodName, args);
        if (!launch.Success)
        {
            session.Dispose();
            return new DebugStartResult(compile, null, resolved.Value.TypeName, resolved.Value.MethodName, launch.Message);
        }

        session.Handle(new DapRequest(DapRequests.ConfigurationDone));
        return new DebugStartResult(compile, session, resolved.Value.TypeName, resolved.Value.MethodName, null);
    }

    private static (string TypeName, string MethodName)? ResolveDebugEntry(byte[] assemblyBytes, string? preferredType, string methodName)
    {
        var context = new AssemblyLoadContext("lunet-debug-entry-" + Guid.NewGuid().ToString("N"), isCollectible: true);
        try
        {
            var assembly = context.LoadFromStream(new MemoryStream(assemblyBytes, writable: false));
            var flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
            if (!string.IsNullOrWhiteSpace(preferredType))
            {
                var type = assembly.GetType(preferredType) ?? assembly.GetTypes().FirstOrDefault(t => t.Name == preferredType);
                if (type?.GetMethod(methodName, flags) is { } preferred && CanInvoke(preferred, type))
                    return (type.FullName ?? type.Name, methodName);
            }

            foreach (var type in assembly.GetExportedTypes())
            {
                if (type.GetMethod(methodName, BindingFlags.Public | BindingFlags.Static | BindingFlags.Instance) is { } method
                    && CanInvoke(method, type))
                    return (type.FullName ?? type.Name, methodName);
            }
            return null;
        }
        finally
        {
            context.Unload();
        }

        static bool CanInvoke(MethodInfo method, Type type) =>
            method.IsStatic || type.GetConstructor(Type.EmptyTypes) is not null;
    }

    /// <summary>Compiles and starts the game with a CPU renderer of the given surface size; null when compilation fails.</summary>
    public RunningGame? Run(int surfaceWidth, int surfaceHeight)
    {
        var project = Require();
        var result = Compile();
        if (!result.Success) return null;
        var loaded = GameLoader.Load(result.Assembly!, result.Symbols,
            new ProjectGameDefaults(project.Manifest.VirtualWidth, project.Manifest.VirtualHeight, project.Manifest.UpdatesPerSecond, project.Manifest.ViewportScaling));
        var screen = new SoftwareGraphicsBackend(surfaceWidth, surfaceHeight);
        var saves = project.Files.LocalDirectory is { } disk
            ? Path.Combine(disk, ".lunet", "desktop-saves")
            : Path.Combine(_appData, "preview-saves", project.Manifest.GameId);
        var host = new GameHost(loaded.Game, screen, new ProjectFilesContentSource(project.Files), null, new Lunet.Storage.DirectorySaveStore(saves));
        var running = new RunningGame(loaded, host, screen);
        if (!host.Start(surfaceWidth, surfaceHeight)) { running.Dispose(); throw new InvalidOperationException("O jogo falhou ao iniciar: " + host.Fault?.Message, host.Fault); }
        return running;
    }
}

/// <summary>Resultado de <see cref="WorkspaceSession.StartDebug"/> — sessão já em thread dedicada quando <see cref="Session"/> não é null.</summary>
public sealed record DebugStartResult(
    CompileResult Compile,
    DebugSession? Session,
    string? TypeName,
    string? MethodName,
    string? Error);
