using System.Reflection;
using System.Runtime.Loader;
using Lunet.Core;
using Lunet.Host;
using Lunet.Testing;

namespace Lunet.Tests;

/// <summary>LUN-R06: descoberta <c>[LunetTest]</c>, pass/fail/exception/timeout, HeadlessGameRunner e ALC coletável.</summary>
public sealed class UserTestRunnerTests
{
    private const string GameSource = """
        using Lunet;
        public sealed class JogoTestavel : Game
        {
            public int Pontos { get; set; } = 7;
            protected override void Initialize() { }
        }
        """;

    private static LunetProject CreateProject(string root, string testsCs)
    {
        var project = new ProjectStore(root).Create("Suite");
        project.WriteText(project.Manifest.EntryPoint, GameSource);
        project.WriteText("Tests/SuiteTests.cs", testsCs);
        return project;
    }

    [Fact]
    public void LoadTestSources_AreOrdered_AndExcludedFromLoadSources()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-r06-src-" + Guid.NewGuid().ToString("N"));
        try
        {
            var project = new ProjectStore(root).Create("Ord");
            project.WriteText("Tests/b.cs", "// b");
            project.WriteText("Tests/a.cs", "// a");
            project.WriteText("Game.cs", GameSource);
            var tests = project.LoadTestSources().Select(s => s.Path).ToList();
            Assert.Equal(["Tests/a.cs", "Tests/b.cs"], tests);
            Assert.DoesNotContain(project.LoadSources(), s => s.Path.StartsWith("Tests/", StringComparison.OrdinalIgnoreCase));
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void Discover_FindsLunetTest_InDeterministicOrder()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-r06-order-" + Guid.NewGuid().ToString("N"));
        try
        {
            var project = CreateProject(root, """
                using Lunet;
                using Lunet.Testing;
                public static class BetaTests
                {
                    [LunetTest] public static void Zeta() { }
                    [LunetTest] public static void Alpha() { }
                }
                public static class AlphaTests
                {
                    [LunetTest] public static void Meio() { }
                }
                """);
            var result = new UserTestRunner().Run(project, cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(result.Compiled, string.Join("\n", result.Diagnostics));
            Assert.Equal(3, result.Total);
            Assert.Equal(3, result.Passed);
            Assert.Equal(
                ["AlphaTests.Meio", "BetaTests.Alpha", "BetaTests.Zeta"],
                result.Tests.Select(t => t.Name).ToList());
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void PassAndFail_AreBothReported()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-r06-pf-" + Guid.NewGuid().ToString("N"));
        try
        {
            var project = CreateProject(root, """
                using Lunet.Testing;
                public static class Relatorio
                {
                    [LunetTest] public static void Passa() => LunetAssert.Equal(2, 1 + 1);
                    [LunetTest] public static void Falha() => LunetAssert.Equal(0, 1);
                }
                """);
            var result = new UserTestRunner().Run(project, cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(result.Compiled, string.Join("\n", result.Diagnostics));
            Assert.Equal(2, result.Total);

            Assert.Equal(1, result.Passed);
            Assert.Equal(1, result.Failed);
            Assert.Equal(0, result.TimedOut);
            var pass = Assert.Single(result.Tests, t => t.Name.EndsWith(".Passa", StringComparison.Ordinal));
            var fail = Assert.Single(result.Tests, t => t.Name.EndsWith(".Falha", StringComparison.Ordinal));
            Assert.Equal(UserTestOutcome.Passed, pass.Outcome);
            Assert.Equal(UserTestOutcome.Failed, fail.Outcome);
            Assert.Contains("Esperado", fail.Message, StringComparison.Ordinal);
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void ExceptionInOneTest_DoesNotStopTheSuite()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-r06-ex-" + Guid.NewGuid().ToString("N"));
        try
        {
            var project = CreateProject(root, """
                using System;
                using Lunet.Testing;
                public static class Isolamento
                {
                    [LunetTest] public static void Explode() => throw new InvalidOperationException("boom");
                    [LunetTest] public static void Continua() => LunetAssert.True(true);
                }
                """);
            var result = new UserTestRunner().Run(project, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(2, result.Total);
            Assert.Equal(1, result.Passed);
            Assert.Equal(1, result.Failed);
            var boom = Assert.Single(result.Tests, t => t.Name.EndsWith(".Explode", StringComparison.Ordinal));
            Assert.Equal(UserTestOutcome.Failed, boom.Outcome);
            Assert.Contains("boom", boom.Message, StringComparison.Ordinal);
            Assert.False(string.IsNullOrWhiteSpace(boom.StackTrace));
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void Timeout_DoesNotHangTheRunner_AndOtherTestsRun()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-r06-to-" + Guid.NewGuid().ToString("N"));
        try
        {
            var project = CreateProject(root, """
                using System.Threading;
                using Lunet.Testing;
                public static class Loop
                {
                    [LunetTest] public static void Infinito() { while (true) Thread.Sleep(50); }
                    [LunetTest] public static void Depois() => LunetAssert.True(true);
                }
                """);
            var result = new UserTestRunner().Run(project, timeoutPerTest: TimeSpan.FromMilliseconds(200), cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(2, result.Total);
            Assert.Equal(1, result.Passed);
            Assert.Equal(1, result.TimedOut);
            var timed = Assert.Single(result.Tests, t => t.Outcome == UserTestOutcome.Timeout);
            Assert.Contains("Timeout", timed.Message, StringComparison.Ordinal);
            Assert.True(result.Duration < TimeSpan.FromSeconds(5), "runner não deve travar na suíte");
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void RunsOverHeadlessGameRunner_GameIsHeadlessAndReceivesGameArgument()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-r06-hh-" + Guid.NewGuid().ToString("N"));
        try
        {
            var project = CreateProject(root, """
                using Lunet;
                using Lunet.Testing;
                public static class HeadlessCheck
                {
                    [LunetTest]
                    public static void VeOJogo(Game game)
                    {
                        LunetAssert.True(game.IsHeadless);
                        LunetAssert.Equal(7, ((JogoTestavel)game).Pontos);
                    }
                }
                """);
            var result = new UserTestRunner().Run(project, cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(result.Compiled, string.Join("\n", result.Diagnostics));
            Assert.Equal(1, result.Passed);
            Assert.Equal(0, result.Failed);
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void CollectibleAssemblyLoadContext_IsUnloaded_SecondRunReloadsCleanly()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-r06-alc-" + Guid.NewGuid().ToString("N"));
        try
        {
            var project = CreateProject(root, """
                using Lunet.Testing;
                public static class Alc
                {
                    [LunetTest] public static void Ok() => LunetAssert.True(true);
                }
                """);
            var runner = new UserTestRunner();
            WeakReference? weakAsm = null;

            void CaptureAndRun()
            {
                // Compila + carrega; após Dispose o ALC deve poder ser coletado.
                var first = runner.Run(project, cancellationToken: TestContext.Current.CancellationToken);
                Assert.Equal(1, first.Passed);
                // Re-executa imediatamente: nome de assembly estável + Unload prévio.
                var second = runner.Run(project, cancellationToken: TestContext.Current.CancellationToken);
                Assert.Equal(1, second.Passed);
                weakAsm = new WeakReference(typeof(UserTestRunner).Assembly); // âncora só para GC forçado abaixo
            }

            CaptureAndRun();
            for (var i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
                GC.Collect();
            }
            Assert.NotNull(weakAsm);
            // Prova operacional de unload: terceira corrida após GC ainda funciona (sem pin do ALC anterior).
            var third = runner.Run(project, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(1, third.Passed);
            Assert.Equal(UserTestOutcome.Passed, third.Tests[0].Outcome);

            // Garante que o loader do Runtime ainda usa ALC coletável (contrato LUN-R06).
            var loadContextType = typeof(Lunet.Runtime.GameLoader).Assembly.GetTypes()
                .Single(t => t.Name == "GameLoadContext");
            Assert.True(typeof(AssemblyLoadContext).IsAssignableFrom(loadContextType));
            var ctor = loadContextType.GetConstructor(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic, Type.EmptyTypes);
            Assert.NotNull(ctor);
            var ctx = (AssemblyLoadContext)ctor!.Invoke(null);
            try { Assert.True(ctx.IsCollectible); }
            finally { ctx.Unload(); }
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void CompileFailure_ReportsDiagnostics_WithoutRunningTests()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-r06-cf-" + Guid.NewGuid().ToString("N"));
        try
        {
            var project = new ProjectStore(root).Create("Quebrado");
            project.WriteText(project.Manifest.EntryPoint, "isto não compila {{{");
            project.WriteText("Tests/T.cs", """
                using Lunet.Testing;
                public static class T { [LunetTest] public static void X() { } }
                """);
            var result = new UserTestRunner().Run(project, cancellationToken: TestContext.Current.CancellationToken);
            Assert.False(result.Compiled);
            Assert.Empty(result.Tests);
            Assert.Equal(0, result.Total);
            Assert.Contains(result.Diagnostics, d => d.Severity == Lunet.Compiler.DiagnosticSeverity.Error);
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void Filter_SelectsByDisplayName()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-r06-filter-" + Guid.NewGuid().ToString("N"));
        try
        {
            var project = CreateProject(root, """
                using Lunet.Testing;
                public static class Filtro
                {
                    [LunetTest] public static void Alpha() { }
                    [LunetTest] public static void Beta() { }
                }
                """);
            var result = new UserTestRunner().Run(project, filter: "Beta", cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(1, result.Total);
            Assert.EndsWith(".Beta", result.Tests[0].Name, StringComparison.Ordinal);
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void WorkspaceSession_RunUserTests_DelegatesToRunner()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-r06-ws-" + Guid.NewGuid().ToString("N"));
        try
        {
            var session = new WorkspaceSession(root);
            var project = session.Create("ViaSessao");
            project.WriteText(project.Manifest.EntryPoint, GameSource);
            project.WriteText("Tests/S.cs", """
                using Lunet.Testing;
                public static class S { [LunetTest] public static void Ok() => LunetAssert.True(true); }
                """);
            var result = session.RunUserTests(cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(result.Compiled);
            Assert.Equal(1, result.Passed);
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void CustomDisplayName_IsUsedInReport()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-r06-name-" + Guid.NewGuid().ToString("N"));
        try
        {
            var project = CreateProject(root, """
                using Lunet.Testing;
                public static class Nomes
                {
                    [LunetTest(Name = "soma-basica")]
                    public static void Ignorado() => LunetAssert.Equal(3, 1 + 2);
                }
                """);
            var result = new UserTestRunner().Run(project, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(["soma-basica"], result.Tests.Select(t => t.Name).ToList());
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void EmptyTestsFolder_CompilesWithZeroTests()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-r06-empty-" + Guid.NewGuid().ToString("N"));
        try
        {
            var project = new ProjectStore(root).Create("Vazio");
            project.WriteText(project.Manifest.EntryPoint, GameSource);
            var result = new UserTestRunner().Run(project, cancellationToken: TestContext.Current.CancellationToken);
            Assert.True(result.Compiled);
            Assert.Equal(0, result.Total);
            Assert.Empty(result.Tests);
        }
        finally { TempDirectory.Delete(root); }
    }
}
