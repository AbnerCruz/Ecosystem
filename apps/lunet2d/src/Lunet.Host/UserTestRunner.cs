using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using Lunet.Compiler;
using Lunet.Core;
using Lunet.Runtime;
using Lunet.Testing;

namespace Lunet.Host;

/// <summary>Resultado de um único método <see cref="LunetTestAttribute"/>.</summary>
public enum UserTestOutcome
{
    /// <summary>Asserções passaram sem exceção.</summary>
    Passed,
    /// <summary>Asserção falhou ou o método lançou.</summary>
    Failed,
    /// <summary>O método não terminou no tempo limite.</summary>
    Timeout
}

/// <summary>Resultado estruturado e determinístico de um teste do usuário (LUN-R06).</summary>
/// <param name="Name">Nome estável (<c>Tipo.Método</c> ou <see cref="LunetTestAttribute.Name"/>).</param>
/// <param name="Outcome">Passou, falhou ou timeout.</param>
/// <param name="Duration">Duração medida do método.</param>
/// <param name="Message">Mensagem de erro ou timeout; null se passou.</param>
/// <param name="StackTrace">Stack resumido (sem frames do runner); null se passou.</param>
public sealed record UserTestCaseResult(
    string Name,
    UserTestOutcome Outcome,
    TimeSpan Duration,
    string? Message,
    string? StackTrace);

/// <summary>Relatório da suíte: compilação + cada teste, com totais.</summary>
/// <param name="Compiled">True quando a compilação do jogo+testes teve sucesso.</param>
/// <param name="Diagnostics">Diagnósticos Roslyn (sempre presentes; erros bloqueiam a execução).</param>
/// <param name="Tests">Resultados na ordem determinística de descoberta.</param>
/// <param name="Total">Quantidade de testes executados (0 se não compilou ou não havia testes).</param>
/// <param name="Passed">Quantidade com <see cref="UserTestOutcome.Passed"/>.</param>
/// <param name="Failed">Quantidade com <see cref="UserTestOutcome.Failed"/>.</param>
/// <param name="TimedOut">Quantidade com <see cref="UserTestOutcome.Timeout"/>.</param>
/// <param name="Duration">Tempo total da execução (compilação + testes).</param>
public sealed record UserTestRunResult(
    bool Compiled,
    IReadOnlyList<LunetDiagnostic> Diagnostics,
    IReadOnlyList<UserTestCaseResult> Tests,
    int Total,
    int Passed,
    int Failed,
    int TimedOut,
    TimeSpan Duration);

/// <summary>
/// Compila o projeto do usuário (fontes + <c>Tests/</c>), carrega num <see cref="AssemblyLoadContext"/>
/// coletável e executa métodos <see cref="LunetTestAttribute"/> sobre <see cref="HeadlessGameRunner"/> (LUN-R06).
/// 100% local/offline: sem control plane externo, conta ou rede (NN-003 / NN-023).
/// </summary>
public sealed class UserTestRunner
{
    /// <summary>Timeout padrão por teste (evita loop infinito do script travar o runner).</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(5);

    private readonly IReferenceProvider _references;
    private readonly GameCompiler _compiler;

    /// <summary>Cria o runner com o provedor de referências já usado pelo host (Framework + Networking).</summary>
    public UserTestRunner(IReferenceProvider? references = null)
    {
        _references = references ?? new LoadedAssembliesReferenceProvider(
            typeof(Game).Assembly, typeof(Lunet.Networking.NetworkSession).Assembly);
        _compiler = new GameCompiler(_references);
    }

    /// <summary>
    /// Compila e executa os testes do projeto. Exceções de um teste não derrubam o runner;
    /// o <see cref="AssemblyLoadContext"/> é descarregado ao final.
    /// </summary>
    /// <param name="project">Projeto aberto (pasta do jogo).</param>
    /// <param name="timeoutPerTest">Limite por método; null usa <see cref="DefaultTimeout"/>.</param>
    /// <param name="filter">Substring opcional do nome do teste (ordinal ignore case).</param>
    /// <param name="cancellationToken">Cancelamento da suíte (não substitui o timeout por teste).</param>
    public UserTestRunResult Run(
        LunetProject project,
        TimeSpan? timeoutPerTest = null,
        string? filter = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        var clock = Stopwatch.StartNew();
        var timeout = timeoutPerTest is { } t && t > TimeSpan.Zero ? t : DefaultTimeout;

        var gameSources = project.LoadSources().Select(s => new SourceFile(s.Path, s.Text));
        var testSources = project.LoadTestSources().Select(s => new SourceFile(s.Path, s.Text));
        var sources = gameSources.Concat(testSources).ToList();
        var assemblyName = GameBuildPipeline.StableAssemblyName(project) + "_usertests";
        var compile = _compiler.Compile(assemblyName, sources);
        if (!compile.Success)
        {
            return new UserTestRunResult(
                false, compile.Diagnostics, [], 0, 0, 0, 0, clock.Elapsed);
        }

        if (project.LoadTestSources().Count == 0)
        {
            return new UserTestRunResult(
                true, compile.Diagnostics, [], 0, 0, 0, 0, clock.Elapsed);
        }

        // ALC coletável: HeadlessGameRunner → GameLoader → GameLoadContext(isCollectible: true).
        HeadlessGameRunner? runner = null;
        try
        {
            runner = HeadlessGameRunner.Load(
                compile.Assembly!,
                compile.Symbols,
                Path.Combine(project.Directory, "Content"),
                saveDirectory: null);
            if (!runner.Start())
            {
                var fault = runner.Host.Fault?.Message ?? "O jogo falhou ao iniciar.";
                return new UserTestRunResult(
                    true,
                    compile.Diagnostics,
                    [new UserTestCaseResult("Game.Start", UserTestOutcome.Failed, clock.Elapsed, fault, SummarizeStack(runner.Host.Fault))],
                    1, 0, 1, 0, clock.Elapsed);
            }

            var methods = Discover(runner.Game.GetType().Assembly, filter);
            var cases = new List<UserTestCaseResult>(methods.Count);
            foreach (var method in methods)
            {
                cancellationToken.ThrowIfCancellationRequested();
                cases.Add(InvokeOne(method.Method, method.Name, runner.Game, timeout, cancellationToken));
            }

            var passed = cases.Count(c => c.Outcome == UserTestOutcome.Passed);
            var failed = cases.Count(c => c.Outcome == UserTestOutcome.Failed);
            var timedOut = cases.Count(c => c.Outcome == UserTestOutcome.Timeout);
            return new UserTestRunResult(
                true, compile.Diagnostics, cases, cases.Count, passed, failed, timedOut, clock.Elapsed);
        }
        finally
        {
            runner?.Dispose(); // Unload do AssemblyLoadContext coletável
        }
    }

    private static readonly string LunetTestAttributeFullName = typeof(LunetTestAttribute).FullName!;

    /// <summary>
    /// Lê <see cref="LunetTestAttribute"/> de forma segura entre <see cref="AssemblyLoadContext"/>s:
    /// <c>GetCustomAttribute&lt;T&gt;</c> pode falhar quando o atributo foi instanciado noutro contexto.
    /// </summary>
    internal static (bool Present, string CustomName) ReadLunetTest(MethodInfo method)
    {
        foreach (var attr in method.GetCustomAttributes(inherit: false))
        {
            if (attr is LunetTestAttribute typed)
                return (true, typed.Name ?? "");
            if (string.Equals(attr.GetType().FullName, LunetTestAttributeFullName, StringComparison.Ordinal))
            {
                var name = attr.GetType().GetProperty("Name")?.GetValue(attr) as string ?? "";
                return (true, name);
            }
        }
        return (false, "");
    }

    /// <summary>Descobre métodos <see cref="LunetTestAttribute"/> em ordem determinística pelo nome de exibição.</summary>
    internal static IReadOnlyList<(string Name, MethodInfo Method)> Discover(Assembly assembly, string? filter)
    {
        var found = new List<(string Name, MethodInfo Method)>();
        foreach (var type in assembly.GetExportedTypes().OrderBy(t => t.FullName, StringComparer.Ordinal))
        {
            // Classes estáticas são abstract+sealed no CLR; só pular tipos abstratos instanciáveis.
            if ((type.IsAbstract && !type.IsSealed) || type.IsGenericTypeDefinition) continue;
            foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly)
                .OrderBy(m => m.Name, StringComparer.Ordinal))
            {
                var (present, customName) = ReadLunetTest(method);
                if (!present) continue;
                if (method.ReturnType != typeof(void)) continue;
                var parameters = method.GetParameters();
                if (parameters.Length > 1) continue;
                // Compara por nome completo: o tipo Game do assembly do usuário pode ser outro RuntimeType.
                if (parameters.Length == 1
                    && !string.Equals(parameters[0].ParameterType.FullName, typeof(Game).FullName, StringComparison.Ordinal))
                    continue;
                if (!method.IsStatic && type.GetConstructor(Type.EmptyTypes) is null) continue;

                var name = DisplayName(method, customName);
                if (!string.IsNullOrEmpty(filter)
                    && name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) < 0)
                    continue;
                found.Add((name, method));
            }
        }

        return found.OrderBy(x => x.Name, StringComparer.Ordinal).ToList();
    }

    /// <summary>Nome estável do método descoberto (mesma regra do relatório).</summary>
    internal static string DisplayName(MethodInfo method, string? customName = null)
    {
        if (customName is null)
            customName = ReadLunetTest(method).CustomName;
        if (!string.IsNullOrWhiteSpace(customName)) return customName;
        var type = method.DeclaringType;
        return (type?.FullName ?? type?.Name ?? "?") + "." + method.Name;
    }

    private static UserTestCaseResult InvokeOne(
        MethodInfo method, string name, Game game, TimeSpan timeout, CancellationToken suiteCancel)
    {
        var sw = Stopwatch.StartNew();
        object? instance = null;
        try
        {
            if (!method.IsStatic)
                instance = Activator.CreateInstance(method.DeclaringType!)
                    ?? throw new InvalidOperationException("Não foi possível instanciar " + method.DeclaringType!.FullName);

            var args = method.GetParameters().Length == 0 ? Array.Empty<object?>() : new object?[] { game };
            // A dedicated thread: on a busy thread pool a queued test would time out before it even started,
            // and a test stuck in a loop would hold a pool thread forever.
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var task = Task.Factory.StartNew(() =>
            {
                started.TrySetResult();
                method.Invoke(instance, args);
            }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            started.Task.Wait(suiteCancel);

            try
            {
                if (!task.Wait(timeout, suiteCancel))
                {
                    return new UserTestCaseResult(
                        name, UserTestOutcome.Timeout, sw.Elapsed,
                        $"Timeout após {timeout.TotalSeconds:0.###}s.", null);
                }
            }
            catch (OperationCanceledException) when (suiteCancel.IsCancellationRequested)
            {
                throw;
            }
            catch (AggregateException aggregate) when (Flatten(aggregate) is { } ex)
            {
                return Failure(name, sw.Elapsed, ex);
            }

            if (task.IsFaulted && Flatten(task.Exception) is { } fault)
                return Failure(name, sw.Elapsed, fault);

            return new UserTestCaseResult(name, UserTestOutcome.Passed, sw.Elapsed, null, null);
        }
        catch (TargetInvocationException tie) when (tie.InnerException is not null)
        {
            return Failure(name, sw.Elapsed, tie.InnerException);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return Failure(name, sw.Elapsed, ex);
        }
    }

    private static UserTestCaseResult Failure(string name, TimeSpan duration, Exception ex)
    {
        var root = Unwrap(ex);
        return new UserTestCaseResult(
            name,
            UserTestOutcome.Failed,
            duration,
            root.Message,
            SummarizeStack(root));
    }

    private static Exception Unwrap(Exception ex)
    {
        while (ex is TargetInvocationException { InnerException: { } inner })
            ex = inner;
        if (ex is AggregateException aggregate && Flatten(aggregate) is { } flat)
            return flat;
        return ex;
    }

    private static Exception? Flatten(Exception? ex)
    {
        if (ex is null) return null;
        if (ex is AggregateException aggregate)
        {
            var inner = aggregate.Flatten().InnerExceptions.FirstOrDefault() ?? aggregate.InnerException;
            return inner is null ? aggregate : Unwrap(inner);
        }
        return Unwrap(ex);
    }

    /// <summary>Stack resumido: no máximo 8 frames, sem caminhos absolutos longos.</summary>
    internal static string? SummarizeStack(Exception? ex)
    {
        if (ex?.StackTrace is not { Length: > 0 } stack) return null;
        var lines = stack.Replace('\r', '\n').Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join("\n", lines.Take(8));
    }
}
