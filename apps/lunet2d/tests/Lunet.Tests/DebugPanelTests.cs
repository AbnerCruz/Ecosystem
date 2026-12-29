using System.Diagnostics;
using Lunet.Client.Shell;
using Lunet.Core;
using Lunet.Debugging;
using Lunet.Host;
using Lunet.Runtime.Debugging;

namespace Lunet.Tests;

/// <summary>L3c-2 parte A — UI/host do depurador: StartDebug, painel, passo e reset do sink.</summary>
public sealed class DebugPanelTests
{
    private const string ProgSource = """
        public static class PainelProg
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

    private static (string Root, WorkspaceSession Session) OpenProjectWithProg()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-dbg-panel-" + Guid.NewGuid().ToString("N"));
        var store = new ProjectStore(root);
        var project = store.Create("Painel");
        project.WriteText("PainelProg.cs", ProgSource);
        var session = new WorkspaceSession(store, root);
        session.Open(project.Name);
        return (root, session);
    }

    [Fact]
    public void WorkspaceSession_StartDebug_Pauses_Steps_Continues_Stops_And_ResetsSink()
    {
        var (root, workspace) = OpenProjectWithProg();
        try
        {
            var bps = new Dictionary<string, IReadOnlyList<int>>(StringComparer.OrdinalIgnoreCase)
            {
                ["PainelProg.cs"] = new[] { 6 },
            };
            var started = workspace.StartDebug(breakpoints: bps);
            Assert.Null(started.Error);
            Assert.True(started.Compile.Success, string.Join("\n", started.Compile.Diagnostics));
            Assert.NotNull(started.Session);
            using var session = started.Session!;

            Assert.Same(session, DebugProbe.Sink);
            Assert.True(session.WaitUntilStopped(TimeSpan.FromSeconds(5)), "deveria pausar no breakpoint programático");

            Assert.True(session.Handle(new DapRequest(DapRequests.Next)).Success);
            Assert.True(session.WaitUntilStopped(TimeSpan.FromSeconds(5)), "próximo deveria pausar de novo");

            Assert.True(session.Handle(new DapRequest(DapRequests.Continue)).Success);
            var sw = Stopwatch.StartNew();
            while (session.IsRunning && sw.Elapsed < TimeSpan.FromSeconds(5))
                Thread.Sleep(10);
            Assert.False(session.IsRunning);
            Assert.Null(DebugProbe.Sink);

            // Segunda sessão: parar no meio e garantir reset do sink.
            var again = workspace.StartDebug(breakpoints: bps);
            Assert.NotNull(again.Session);
            using var session2 = again.Session!;
            Assert.True(session2.WaitUntilStopped(TimeSpan.FromSeconds(5)));
            Assert.Same(session2, DebugProbe.Sink);
            Assert.True(session2.Handle(new DapRequest(DapRequests.Disconnect)).Success);
            Assert.Null(DebugProbe.Sink);
        }
        finally
        {
            DebugProbe.Sink = null;
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public void DebugController_Start_PauseAtBreakpoint_Step_Continue_Stop_ResetsSink()
    {
        var (root, workspace) = OpenProjectWithProg();
        try
        {
            using var controller = new DebugController(workspace);
            controller.SetBreakpoints("PainelProg.cs", [6]);
            Assert.True(controller.Start(), controller.Message);
            Assert.True(controller.IsActive);

            var sw = Stopwatch.StartNew();
            while (!controller.IsStopped && sw.Elapsed < TimeSpan.FromSeconds(5))
                Thread.Sleep(20);
            Assert.True(controller.IsStopped, "controller deveria refletir a pausa: " + controller.Message);
            Assert.NotEmpty(controller.StackFrames);
            Assert.Contains(controller.Locals, l => l.Name == "a");

            controller.Next();
            sw.Restart();
            while (!controller.IsStopped && sw.Elapsed < TimeSpan.FromSeconds(5))
                Thread.Sleep(20);
            Assert.True(controller.IsStopped, "após Próximo deveria pausar de novo");

            controller.Continue();
            sw.Restart();
            while (controller.IsActive && controller.State != DebugUiState.Ended && sw.Elapsed < TimeSpan.FromSeconds(5))
                Thread.Sleep(20);
            Assert.True(controller.State is DebugUiState.Ended or DebugUiState.Idle, controller.State.ToString());
            Assert.Null(DebugProbe.Sink);

            // Parar no meio de uma nova sessão.
            controller.SetBreakpoints("PainelProg.cs", [6]);
            Assert.True(controller.Start(), controller.Message);
            sw.Restart();
            while (!controller.IsStopped && sw.Elapsed < TimeSpan.FromSeconds(5))
                Thread.Sleep(20);
            Assert.NotNull(DebugProbe.Sink);
            controller.Stop();
            Assert.Null(DebugProbe.Sink);
            Assert.False(controller.IsActive);
        }
        finally
        {
            DebugProbe.Sink = null;
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public void SupportPanel_Includes_Debug_And_ShellState_Toggles()
    {
        var state = new ShellState();
        state.OpenProject("Demo");
        state.ShowPanel(SupportPanel.Debug);
        Assert.Equal(SupportPanel.Debug, state.Panel);
        state.TogglePanel(SupportPanel.Debug);
        Assert.Equal(SupportPanel.None, state.Panel);
    }
}
