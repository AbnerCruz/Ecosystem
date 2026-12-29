using System.Diagnostics;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Lunet.Client;
using Lunet.Client.Shell;
using Lunet.Client.Views;
using Lunet.Core;
using Lunet.Debugging;
using Lunet.Host;
using Lunet.Runtime.Debugging;

namespace Lunet.Tests;

/// <summary>DebugProbe.Sink é global ao processo: sessões de depuração não rodam em paralelo entre si.</summary>
[CollectionDefinition(Name)]
public sealed class DebugSinkCollection
{
    public const string Name = "Debug sink";
}

/// <summary>L3c-2 parte A — UI/host do depurador: StartDebug, painel, passo e reset do sink.</summary>
[Collection(DebugSinkCollection.Name)]
public sealed class DebugPanelTests
{
    private const string GameSource = """
        using Lunet;
        public sealed class JogoDepurado : Game
        {
            protected override void Update(GameTime time)
            {
                int a = 1;
                int b = Dobrar(a);
                int c = b + 1;
                Total = c;
            }

            public int Total;

            private static int Dobrar(int x)
            {
                int dobro = x * 2;
                int mais = dobro + 1;
                return mais;
            }
        }
        """;

    private static (string Root, WorkspaceSession Session, string Entry) OpenProject()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-dbg-panel-" + Guid.NewGuid().ToString("N"));
        var session = new WorkspaceSession(root);
        var project = session.Create("Painel");
        var entry = project.Manifest.EntryPoint;
        project.WriteText(entry, GameSource);
        return (root, session, entry);
    }

    private static void WaitFor(Func<bool> condition, string what)
    {
        var sw = Stopwatch.StartNew();
        while (!condition())
        {
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(15), "tempo esgotado: " + what);
            Thread.Sleep(10);
        }
    }

    private static void WaitForUi(Func<bool> condition, string what)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            if (condition()) return;
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(15), "tempo esgotado: " + what);
            Thread.Sleep(10);
        }
    }

    private static void WaitStoppedAt(DebugController controller, int line) =>
        WaitFor(() => controller.IsStopped && controller.StackFrames.Count > 0 && controller.StackFrames[0].Line == line,
            $"pausa na linha {line} ({controller.State}: {controller.Message})");

    [Fact]
    public void WorkspaceSession_StartDebug_RunsTheGame_AndKeepsLastCompile()
    {
        var (root, workspace, entry) = OpenProject();
        try
        {
            var release = workspace.Compile();
            var bps = new Dictionary<string, IReadOnlyList<int>> { [entry] = [7] };
            var started = workspace.StartDebug(breakpoints: bps);
            Assert.Null(started.Error);
            Assert.Equal("JogoDepurado", started.TypeName);
            Assert.Null(started.MethodName);
            Assert.Same(release, workspace.LastCompile);
            using var session = started.Session!;

            Assert.Same(session, DebugProbe.Sink);
            Assert.True(session.WaitUntilStopped(TimeSpan.FromSeconds(10)), "deveria pausar no breakpoint programático");
            Assert.True(session.Handle(new DapRequest(DapRequests.Disconnect)).Success);
            Assert.Null(DebugProbe.Sink);
        }
        finally
        {
            DebugProbe.Sink = null;
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public void WorkspaceSession_StartDebug_ReportsCompileErrors()
    {
        var (root, workspace, entry) = OpenProject();
        try
        {
            workspace.Write(entry, "public class X { int a = \"b\"; }");
            var started = workspace.StartDebug();
            Assert.Null(started.Session);
            Assert.Contains("CS0029", started.Error);
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void DebugController_Start_PauseAtBreakpoint_Step_Continue_Stop_ResetsSink()
    {
        var (root, workspace, entry) = OpenProject();
        try
        {
            using var controller = new DebugController(workspace);
            controller.SetBreakpoints(entry, [7]);
            Assert.True(controller.Start(), controller.Message);
            Assert.True(controller.IsActive);

            WaitStoppedAt(controller, 7);
            Assert.Equal("JogoDepurado.Update", controller.StackFrames[0].Name);
            Assert.Contains(controller.Locals, l => l.Name == "a" && l.Value == "1");

            controller.StepIn();
            WaitStoppedAt(controller, 16);
            Assert.Equal(2, controller.StackFrames.Count);
            Assert.Equal("JogoDepurado.Dobrar", controller.StackFrames[0].Name);
            Assert.Equal(7, controller.StackFrames[1].Line);

            controller.StepOut();
            WaitStoppedAt(controller, 8);
            Assert.Contains(controller.Locals, l => l.Name == "b" && l.Value == "3");

            controller.Next();
            WaitStoppedAt(controller, 9);

            controller.ClearBreakpoints();
            controller.Continue();
            Assert.Equal(DebugUiState.Running, controller.State);
            Assert.Empty(controller.StackFrames);

            controller.Pause();
            WaitFor(() => controller.IsStopped, "pausa pedida");

            Assert.NotNull(DebugProbe.Sink);
            controller.Stop();
            Assert.Null(DebugProbe.Sink);
            Assert.Equal(DebugUiState.Ended, controller.State);
            WaitFor(() => controller.Teardown.IsCompleted, "descarte");

            Assert.True(controller.Start(), controller.Message);
            Assert.NotNull(DebugProbe.Sink);
            controller.Dispose();
            Assert.Null(DebugProbe.Sink);
            WaitFor(() => controller.Teardown.IsCompleted, "descarte");
        }
        finally
        {
            DebugProbe.Sink = null;
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public async Task DebugController_Next_StepsOverCalls_AndStopDuringCompileWins()
    {
        var (root, workspace, entry) = OpenProject();
        try
        {
            using var controller = new DebugController(workspace);
            controller.SetBreakpoints(entry, [7]);
            Assert.True(controller.Start(), controller.Message);
            WaitStoppedAt(controller, 7);
            controller.Next();
            WaitStoppedAt(controller, 8);

            var pending = controller.StartAsync();
            controller.Stop();
            Assert.False(await pending);
            Assert.Equal(DebugUiState.Ended, controller.State);
            Assert.Null(DebugProbe.Sink);
            WaitFor(() => controller.Teardown.IsCompleted, "descarte");
        }
        finally
        {
            DebugProbe.Sink = null;
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public void DebugController_Stop_LeavesAnotherSessionsSink()
    {
        var (root, workspace, entry) = OpenProject();
        try
        {
            var other = workspace.StartDebug(breakpoints: new Dictionary<string, IReadOnlyList<int>> { [entry] = [7] });
            using var session = other.Session!;
            using (var idle = new DebugController(workspace)) idle.Stop();
            Assert.Same(session, DebugProbe.Sink);
        }
        finally
        {
            DebugProbe.Sink = null;
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public void DebugView_PaletteAndSupportPanel_OpenIt_AndFrameOpensFileLine()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-dbg-view-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var project = shell.Workspace.Project!;
                var entry = project.Manifest.EntryPoint;
                project.WriteText(entry, GameSource);
                shell.WorkspaceView.ReloadFromDisk();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Button Named(string name) => window.GetVisualDescendants().OfType<Button>()
                    .First(b => b.IsEffectivelyVisible && AccessibilityAuditTests.SpokenName(b) == name);
                void Click(Button b)
                {
                    b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                }

                shell.State.ShowPanel(SupportPanel.More);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Click(Named("Depurador"));
                Assert.Equal(SupportPanel.Debug, shell.State.Panel);
                Assert.Empty(AccessibilityAuditTests.Audit(window, "Depurador"));

                shell.Debug.SetBreakpoints(entry, [7]);
                shell.OpenPalette(">Depurar");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var palette = shell.WorkspaceView.Support.Palette;
                palette.Run(palette.Items.First(i => i.Title == "Depurar"));
                Assert.Equal(SupportPanel.Debug, shell.State.Panel);
                WaitForUi(() => shell.Debug.IsStopped, "pausa na UI");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                foreach (var name in new[] { "Continuar a execução", "Próximo passo", "Entrar no método", "Sair do método", "Parar a depuração" })
                    Assert.NotNull(Named(name));
                Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => AutomationProperties.GetName(b) == "Pausar a execução");
                Assert.Empty(AccessibilityAuditTests.Audit(window, "Depurador pausado"));
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.StartsWith("a = 1", StringComparison.Ordinal) == true);

                Click(Named("Entrar no método"));
                WaitForUi(() => shell.Debug.IsStopped && shell.Debug.StackFrames.Count == 2, "entrar");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var frame = window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "DebugFrame");
                Assert.Equal($"Abrir {entry}:16", AutomationProperties.GetName(frame));
                Click(frame);
                Assert.Equal(WorkspaceTab.Code, shell.State.Tab);
                Assert.Equal(entry, shell.WorkspaceView.Code.OpenPath);
                var surface = Assert.IsType<CodeSurface>(shell.WorkspaceView.Code.Surface);
                Assert.Equal(16, surface.Editor.TextArea.Caret.Line);

                shell.GoHome();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Null(DebugProbe.Sink);
                Assert.Equal(DebugUiState.Idle, shell.Debug.State);
                WaitFor(() => shell.Debug.Teardown.IsCompleted, "descarte");
                window.Close();
            });
        }
        finally
        {
            DebugProbe.Sink = null;
            TempDirectory.Delete(root);
        }
    }
}
