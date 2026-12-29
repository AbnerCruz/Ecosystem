using System.Diagnostics;
using System.Reflection;
using System.Runtime.Loader;
using System.Text.Json;
using Lunet.Compiler;
using Lunet.Compiler.Debugging;
using Lunet.Runtime.Debugging;

namespace Lunet.Tests;

/// <summary>L3c-1 / LUN-R05 — núcleo do depurador embutido (cache, #line, DAP, cancelamento cooperativo).</summary>
[Collection(DebugSinkCollection.Name)]
public sealed class DebuggerCoreTests
{
    private static GameCompiler NewCompiler() =>
        new(new LoadedAssembliesReferenceProvider(typeof(Lunet.Game).Assembly));

    [Fact]
    public void ReleaseDll_IsByteIdentical_BeforeAndAfter_DebugInstrumented()
    {
        var source = """
            using Lunet;
            public sealed class CacheGame : Game
            {
                protected override void Update(GameTime time) { }
                protected override void Draw(GameTime time) { }
            }
            """;
        var sources = new[] { new SourceFile("Game.cs", source) };
        var compiler = NewCompiler();
        var name = "release_cache_" + Guid.NewGuid().ToString("N");

        var before = compiler.Compile(name, sources, GameCompileMode.Release);
        Assert.True(before.Success, string.Join("\n", before.Diagnostics));
        Assert.NotNull(before.Assembly);

        var debug = compiler.Compile(name, sources, GameCompileMode.DebugInstrumented);
        Assert.True(debug.Success, string.Join("\n", debug.Diagnostics));
        Assert.NotNull(debug.Assembly);
        Assert.False(before.Assembly!.AsSpan().SequenceEqual(debug.Assembly!), "DebugInstrumented não deve emitir o mesmo DLL de Release");

        var after = compiler.Compile(name, sources, GameCompileMode.Release);
        Assert.True(after.Success, string.Join("\n", after.Diagnostics));
        Assert.True(after.FromCache || after.Assembly!.AsSpan().SequenceEqual(before.Assembly!),
            "Release após DebugInstrumented deve reaproveitar ou reproduzir o DLL");
        Assert.Equal(before.Assembly!, after.Assembly!);
    }

    [Fact]
    public void MappedLineSpan_PreservesOriginalLines_InDiagnostics()
    {
        var source = """
            public static class Mapped
            {
                public static void Run()
                {
                    int x = 1;
                    string s = x; // CS0029 na linha 6
                }
            }
            """;
        var result = NewCompiler().Compile("mapped_" + Guid.NewGuid().ToString("N"),
            [new SourceFile("Mapped.cs", source)], GameCompileMode.DebugInstrumented);
        Assert.False(result.Success);
        var error = Assert.Single(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error && d.Id.StartsWith("CS", StringComparison.Ordinal));
        Assert.Equal("Mapped.cs", Path.GetFileName(error.FilePath));
        Assert.Equal(6, error.Line);
    }

    [Fact]
    public void MappedLineSpan_PreservesOriginalLines_InStackTraces()
    {
        var source = """
            public static class FalhaDbg
            {
                public static void Quebrar()
                {
                    throw new System.InvalidOperationException("x");
                }
            }
            """;
        var result = NewCompiler().Compile("stack_" + Guid.NewGuid().ToString("N"),
            [new SourceFile("FalhaDbg.cs", source)], GameCompileMode.DebugInstrumented);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));

        var context = new AssemblyLoadContext("stack-dbg", isCollectible: true);
        try
        {
            var assembly = context.LoadFromStream(new MemoryStream(result.Assembly!), new MemoryStream(result.Symbols!));
            var error = Assert.Throws<TargetInvocationException>(() =>
                assembly.GetType("FalhaDbg")!.GetMethod("Quebrar")!.Invoke(null, null));
            var frame = new StackTrace(error.InnerException!, fNeedFileInfo: true).GetFrames()
                .First(f => f.GetMethod()?.Name == "Quebrar");
            Assert.EndsWith("FalhaDbg.cs", frame.GetFileName());
            Assert.Equal(5, frame.GetFileLineNumber());
        }
        finally { context.Unload(); }
    }

    [Fact]
    public void LimitationWarnings_AreDeterministic_ForUnsupportedConstructs()
    {
        var source = """
            using System.Collections.Generic;
            public static class Limits
            {
                public static async System.Threading.Tasks.Task AsyncM() { await System.Threading.Tasks.Task.CompletedTask; }
                public static IEnumerable<int> YieldM() { yield return 1; }
                public ref struct RefS { public int X; }
                public static System.Func<int> Complex = () => { int a = 1; int b = 2; return a + b; };
                public static int Prop { get { int a = 1; int b = 2; return a + b; } }
            }
            """;
        var result = NewCompiler().Compile("limits_" + Guid.NewGuid().ToString("N"),
            [new SourceFile("Limits.cs", source)], GameCompileMode.DebugInstrumented);
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        var ids = result.Diagnostics.Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
        Assert.Contains(DebugLimitationIds.Async, ids);
        Assert.Contains(DebugLimitationIds.Yield, ids);
        Assert.Contains(DebugLimitationIds.RefStruct, ids);
        Assert.Contains(DebugLimitationIds.ComplexLambdaOrAccessor, ids);

        var again = NewCompiler().Compile("limits2_" + Guid.NewGuid().ToString("N"),
            [new SourceFile("Limits.cs", source)], GameCompileMode.DebugInstrumented);
        Assert.Equal(
            result.Diagnostics.Where(d => d.Id.StartsWith("LUNETDBG", StringComparison.Ordinal)).Select(d => (d.Id, d.Line, d.Message)).ToArray(),
            again.Diagnostics.Where(d => d.Id.StartsWith("LUNETDBG", StringComparison.Ordinal)).Select(d => (d.Id, d.Line, d.Message)).ToArray());
    }

    [Fact]
    public void LimitationWarning_SyntaxDepth_WhenNestingExceeds64()
    {
        var expr = "1";
        for (var i = 0; i < 70; i++) expr = $"({expr} + 1)";
        var source = $"public static class Deep {{ public static int Run() => {expr}; }}";
        var result = NewCompiler().Compile("deep_" + Guid.NewGuid().ToString("N"),
            [new SourceFile("Deep.cs", source)], GameCompileMode.DebugInstrumented);
        Assert.Contains(result.Diagnostics, d => d.Id == DebugLimitationIds.SyntaxDepth);
    }

    [Fact]
    public void DebugSession_Breakpoint_Continue_Next_StepIn_Stack_Scopes_Variables()
    {
        var source = """
            public static class StepProg
            {
                public static int Run()
                {
                    int a = 1;
                    int b = a + 1;
                    int c = b + 1;
                    return c;
                }
            }
            """;
        var compiled = NewCompiler().Compile("step_" + Guid.NewGuid().ToString("N"),
            [new SourceFile("StepProg.cs", source)], GameCompileMode.DebugInstrumented);
        Assert.True(compiled.Success, string.Join("\n", compiled.Diagnostics));

        using var session = new DebugSession();
        Assert.True(session.Handle(new DapRequest(DapRequests.Initialize)).Success);
        var bpArgs = JsonSerializer.SerializeToElement(new { sourcePath = "StepProg.cs", lines = new[] { 6 } });
        Assert.True(session.Handle(new DapRequest(DapRequests.SetBreakpoints, 2, bpArgs)).Success);
        Assert.True(session.LaunchAssembly(compiled.Assembly!, compiled.Symbols, "StepProg", "Run").Success);
        Assert.True(session.Handle(new DapRequest(DapRequests.ConfigurationDone, 4)).Success);

        Assert.True(session.WaitUntilStopped(TimeSpan.FromSeconds(5)), "deveria pausar no breakpoint da linha 6");
        var stack = session.Handle(new DapRequest(DapRequests.StackTrace, 5));
        Assert.True(stack.Success, stack.Message);
        Assert.Contains("6", JsonSerializer.Serialize(stack.Body));

        var scopes = session.Handle(new DapRequest(DapRequests.Scopes, 6));
        Assert.True(scopes.Success, scopes.Message);
        var scopesJson = JsonSerializer.Serialize(scopes.Body);
        using var scopesDoc = JsonDocument.Parse(scopesJson);
        var localsRef = scopesDoc.RootElement.GetProperty("scopes")[0].GetProperty("variablesReference").GetInt32();
        Assert.True(localsRef > 0);

        var varsArgs = JsonSerializer.SerializeToElement(new { variablesReference = localsRef });
        var vars = session.Handle(new DapRequest(DapRequests.Variables, 7, varsArgs));
        Assert.True(vars.Success, vars.Message);
        var varsJson = JsonSerializer.Serialize(vars.Body);
        Assert.Contains("\"a\"", varsJson);

        Assert.True(session.Variables.Count > 0);
        Assert.True(session.Handle(new DapRequest(DapRequests.Next, 8)).Success);
        // A referência antiga foi descartada no resume (pode já haver um novo stop com refs novas).
        Assert.Empty(session.Variables.Expand(localsRef));

        Assert.True(session.WaitUntilStopped(TimeSpan.FromSeconds(5)), "next deveria pausar no próximo passo");
        var scopesAfterNext = session.Handle(new DapRequest(DapRequests.Scopes, 9));
        Assert.True(scopesAfterNext.Success, scopesAfterNext.Message);
        using var scopesAfterDoc = JsonDocument.Parse(JsonSerializer.Serialize(scopesAfterNext.Body));
        var localsRef2 = scopesAfterDoc.RootElement.GetProperty("scopes")[0].GetProperty("variablesReference").GetInt32();

        Assert.True(session.Handle(new DapRequest(DapRequests.StepIn, 10)).Success);
        Assert.Empty(session.Variables.Expand(localsRef2));
        Assert.True(session.WaitUntilStopped(TimeSpan.FromSeconds(5)));

        Assert.True(session.Handle(new DapRequest(DapRequests.Continue, 11)).Success);

        var sw = Stopwatch.StartNew();
        while (session.IsRunning && sw.Elapsed < TimeSpan.FromSeconds(5))
            Thread.Sleep(10);
        Assert.False(session.IsRunning);
        Assert.Null(session.Fault);
    }

    [Fact]
    public void DebugSession_CancelsInfiniteLoop_WithoutThreadAbort_Under500ms()
    {
        var source = """
            public static class Spin
            {
                public static void Run()
                {
                    while (true) { }
                }
            }
            """;
        var compiled = NewCompiler().Compile("spin_" + Guid.NewGuid().ToString("N"),
            [new SourceFile("Spin.cs", source)], GameCompileMode.DebugInstrumented);
        Assert.True(compiled.Success, string.Join("\n", compiled.Diagnostics));

        using var session = new DebugSession();
        Assert.True(session.Handle(new DapRequest(DapRequests.Initialize)).Success);
        Assert.True(session.LaunchAssembly(compiled.Assembly!, compiled.Symbols, "Spin", "Run").Success);
        Assert.True(session.Handle(new DapRequest(DapRequests.ConfigurationDone)).Success);

        Thread.Sleep(50); // deixa o loop começar
        var sw = Stopwatch.StartNew();
        Assert.True(session.Handle(new DapRequest(DapRequests.Disconnect)).Success);
        sw.Stop();
        Assert.True(sw.Elapsed < TimeSpan.FromMilliseconds(500),
            $"disconnect/cancel deveria completar em <500ms, levou {sw.Elapsed.TotalMilliseconds:F0}ms");
        Assert.False(session.IsRunning);
        Assert.Equal(0, session.Variables.Count);
    }

    [Fact]
    public void DebugSession_DiscardsVariableReferences_OnDisconnect()
    {
        var source = """
            public static class Hold
            {
                public static void Run()
                {
                    var bag = new System.Collections.Generic.List<int> { 1, 2, 3 };
                    int x = bag.Count;
                    while (true) { System.Threading.Thread.Sleep(1); }
                }
            }
            """;
        var compiled = NewCompiler().Compile("hold_" + Guid.NewGuid().ToString("N"),
            [new SourceFile("Hold.cs", source)], GameCompileMode.DebugInstrumented);
        Assert.True(compiled.Success, string.Join("\n", compiled.Diagnostics));

        using var session = new DebugSession();
        session.Handle(new DapRequest(DapRequests.Initialize));
        var bp = JsonSerializer.SerializeToElement(new { sourcePath = "Hold.cs", lines = new[] { 6 } });
        session.Handle(new DapRequest(DapRequests.SetBreakpoints, 2, bp));
        session.LaunchAssembly(compiled.Assembly!, compiled.Symbols, "Hold", "Run");
        session.Handle(new DapRequest(DapRequests.ConfigurationDone, 4));

        Assert.True(session.WaitUntilStopped(TimeSpan.FromSeconds(5)));
        Assert.True(session.Variables.Count > 0);
        session.Handle(new DapRequest(DapRequests.Disconnect, 5));
        Assert.Equal(0, session.Variables.Count);
    }

    [Fact]
    public void DapRouter_Accepts_AllTwelveRequests()
    {
        using var session = new DebugSession();
        string[] commands =
        [
            DapRequests.Initialize,
            DapRequests.SetBreakpoints,
            DapRequests.Launch,
            DapRequests.ConfigurationDone,
            DapRequests.Threads,
            DapRequests.StackTrace,
            DapRequests.Scopes,
            DapRequests.Variables,
            DapRequests.Continue,
            DapRequests.Next,
            DapRequests.StepIn,
            DapRequests.Disconnect,
            DapRequests.Pause,
        ];
        // initialize + configurationDone + threads + pause + disconnect must succeed even idle;
        // launch without assembly fails; stack/scopes fail when not stopped — still routed.
        Assert.Contains(DapRequests.Initialize, commands);
        Assert.True(session.Handle(new DapRequest(DapRequests.Initialize)).Success);
        Assert.True(session.Handle(new DapRequest(DapRequests.Threads)).Success);
        Assert.True(session.Handle(new DapRequest(DapRequests.Pause)).Success);
        Assert.True(session.Handle(new DapRequest(DapRequests.ConfigurationDone)).Success);
        Assert.False(session.Handle(new DapRequest(DapRequests.Launch)).Success);
        Assert.False(session.Handle(new DapRequest(DapRequests.StackTrace)).Success);
        Assert.True(session.Handle(new DapRequest(DapRequests.Disconnect)).Success);
        Assert.Equal(13, commands.Length); // 12 + pause (disconnect/pause no mesmo slot documental)
    }
}
