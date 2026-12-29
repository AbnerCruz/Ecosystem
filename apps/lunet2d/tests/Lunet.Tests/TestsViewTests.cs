using Avalonia.Controls;
using Avalonia.VisualTree;
using Lunet.Client;
using Lunet.Client.Shell;
using Lunet.Client.Views;
using Lunet.Host;

namespace Lunet.Tests;

/// <summary>LUN-R06 UI: painel Testes do jogo na casca Avalonia.</summary>
public sealed class TestsViewTests
{
    private static T Wait<T>(Task<T> task)
    {
        while (!task.IsCompleted) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        return task.GetAwaiter().GetResult();
    }

    private static void Wait(Task task)
    {
        while (!task.IsCompleted) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        task.GetAwaiter().GetResult();
    }

    [Fact]
    public void OpenTests_FromWorkspaceAndCommandPalette_ShowsEmptyStateWithoutTestsFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-tests-ui-empty-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                Assert.False(shell.WorkspaceView.OpenTests().HasTestSources);

                var view = shell.WorkspaceView.OpenTests();
                Assert.Same(view, shell.WorkspaceView.Studio);
                Assert.Null(view.LastResult);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var texts = view.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
                Assert.Contains(texts, t => t.Contains("[LunetTest]", StringComparison.Ordinal));
                Assert.Contains(texts, t => t.Contains("LunetAssert", StringComparison.Ordinal));
                Assert.Contains(texts, t => t.Contains("Ainda não há testes", StringComparison.Ordinal));

                shell.Back();
                Assert.Null(shell.WorkspaceView.Studio);

                shell.OpenPalette(">");
                var palette = shell.WorkspaceView.Support.Palette;
                palette.SetQuery(">Testes do jogo");
                Wait(palette.RefreshAsync());
                var item = Assert.Single(palette.Items, i => i.Title == "Testes do jogo");
                palette.Run(item);
                Assert.IsType<TestsView>(shell.WorkspaceView.Studio);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void RunTests_Saves_ShowsPassAndFail_AndOpensTestFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-tests-ui-run-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var entry = shell.Workspace.Project!.Manifest.EntryPoint;
                shell.Workspace.Write(entry, """
                    using Lunet;
                    public sealed class Jogo : Game
                    {
                        protected override void Initialize() { }
                    }
                    """);
                shell.Workspace.Write("Tests/Suite.cs", """
                    using Lunet.Testing;
                    public static class Suite
                    {
                        [LunetTest] public static void Passa() => LunetAssert.Equal(2, 1 + 1);
                        [LunetTest] public static void Falha() => LunetAssert.Equal(0, 1);
                    }
                    """);
                shell.WorkspaceView.ReloadFromDisk();
                shell.WorkspaceView.OpenFile(entry);
                shell.WorkspaceView.Code.Surface.Text = shell.Workspace.Read(entry) + "\n// rascunho";

                var view = shell.WorkspaceView.OpenTests();
                Assert.True(view.HasTestSources);
                var result = Wait(view.RunAsync());
                Assert.NotNull(result);
                Assert.True(result!.Compiled);
                Assert.Equal(2, result.Total);
                Assert.Equal(1, result.Passed);
                Assert.Equal(1, result.Failed);
                Assert.Equal(0, result.TimedOut);
                Assert.Equal(1, view.FailureCount);
                Assert.Contains("falhou", view.Status!, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(2, result.Tests.Count);
                Assert.Contains(result.Tests, t => t.Name.Contains("Passa", StringComparison.Ordinal) && t.Outcome == UserTestOutcome.Passed);
                Assert.Contains(result.Tests, t => t.Name.Contains("Falha", StringComparison.Ordinal) && t.Outcome == UserTestOutcome.Failed && t.Message is { Length: > 0 });
                Assert.Contains(result.Tests, t => t.Duration >= TimeSpan.Zero);

                // SaveAll before run: dirty buffer persisted (or at least SaveAll was invoked without losing the file).
                Assert.Contains("// rascunho", shell.Workspace.Read(entry), StringComparison.Ordinal);

                var fail = result.Tests.First(t => t.Outcome == UserTestOutcome.Failed);
                Assert.True(view.OpenTest(fail));
                Assert.Null(shell.WorkspaceView.Studio);
                Assert.Equal("Tests/Suite.cs", shell.WorkspaceView.Code.OpenPath);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void RunTests_CompileFailure_ShowsDiagnostics_NotZeroTests_AndOpensFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-tests-ui-compile-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                shell.Workspace.Write(shell.Workspace.Project!.Manifest.EntryPoint, "isto não compila {{{");
                shell.Workspace.Write("Tests/T.cs", """
                    using Lunet.Testing;
                    public static class T { [LunetTest] public static void X() { } }
                    """);
                shell.WorkspaceView.ReloadFromDisk();

                var view = shell.WorkspaceView.OpenTests();
                var result = Wait(view.RunAsync());
                Assert.NotNull(result);
                Assert.False(result!.Compiled);
                Assert.Equal(0, result.Total);
                Assert.Contains("Compilação falhou", view.Status!, StringComparison.Ordinal);
                Assert.DoesNotContain("0 teste", view.Status!, StringComparison.OrdinalIgnoreCase);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var texts = view.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
                Assert.Contains(texts, t => t.Contains("não é \"0 testes\"", StringComparison.Ordinal)
                    || t.Contains("não compilam", StringComparison.Ordinal));

                Assert.Contains(result.Diagnostics, d => d.FilePath is { Length: > 0 });
                var diagnostic = result.Diagnostics.First(d => d.FilePath is { Length: > 0 });
                Assert.True(view.OpenDiagnostic(diagnostic));
                Assert.Equal(diagnostic.FilePath, shell.WorkspaceView.Code.OpenPath);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void RunTests_CanCancel_AndSummaryCountsTimedOutAsFailures()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-tests-ui-cancel-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                shell.Workspace.Write(shell.Workspace.Project!.Manifest.EntryPoint, """
                    using Lunet;
                    public sealed class Jogo : Game { protected override void Initialize() { } }
                    """);
                shell.Workspace.Write("Tests/Lento.cs", """
                    using System.Threading;
                    using Lunet.Testing;
                    public static class Lento
                    {
                        [LunetTest] public static void Infinito() { while (true) Thread.Sleep(50); }
                        [LunetTest] public static void Ok() => LunetAssert.True(true);
                    }
                    """);
                shell.WorkspaceView.ReloadFromDisk();

                var view = shell.WorkspaceView.OpenTests();
                // Summary helper counts Failed + TimedOut.
                var fake = new UserTestRunResult(true, [],
                    [
                        new UserTestCaseResult("A", UserTestOutcome.Failed, TimeSpan.FromMilliseconds(1), "x", null),
                        new UserTestCaseResult("B", UserTestOutcome.Timeout, TimeSpan.FromMilliseconds(1), "t", null),
                        new UserTestCaseResult("C", UserTestOutcome.Passed, TimeSpan.FromMilliseconds(1), null, null),
                    ],
                    3, 1, 1, 1, TimeSpan.FromMilliseconds(3));
                Assert.Equal(2, fake.Failed + fake.TimedOut);
                Assert.Contains("2 falhou", TestsView.Summarize(fake), StringComparison.Ordinal);

                var run = view.RunAsync();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.True(view.Busy);
                view.Cancel();
                var cancelled = Wait(run);
                Assert.Null(cancelled);
                Assert.Contains("cancelada", view.Status!, StringComparison.OrdinalIgnoreCase);
                Assert.False(view.Busy);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void Summarize_CompileFailure_IsExplicit()
    {
        var result = new UserTestRunResult(false,
            [new Lunet.Compiler.LunetDiagnostic(Lunet.Compiler.DiagnosticSeverity.Error, "CS0000", "boom", "Game.cs", 1, 1, 1, 1)],
            [], 0, 0, 0, 0, TimeSpan.Zero);
        Assert.Contains("Compilação falhou", TestsView.Summarize(result), StringComparison.Ordinal);
        Assert.DoesNotContain("0 teste", TestsView.Summarize(result), StringComparison.OrdinalIgnoreCase);
    }
}
