using System.Diagnostics;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.VisualTree;
using Lunet.Client;
using Lunet.Client.Shell;
using Lunet.Client.Ui;
using Lunet.Client.Views;
using Lunet.Core;
using Lunet.Debugging;
using Lunet.Host;
using Lunet.Runtime.Debugging;

namespace Lunet.Tests;

/// <summary>L3c-2 parte B — breakpoints na margem: alternar, deslocar, pausar, remover na sessão.</summary>
[Collection(DebugSinkCollection.Name)]
public sealed class DebugBreakpointTests
{
    private const string GameSource = """
        using Lunet;
        public sealed class JogoBp : Game
        {
            protected override void Update(GameTime time)
            {
                int a = 1;
                int b = a + 1;
                int c = b + 1;
                Total = c;
            }

            public int Total;
        }
        """;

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

    [Fact]
    public void BreakpointStore_Toggle_Shift_AndPersist()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-bp-store-" + Guid.NewGuid().ToString("N"));
        try
        {
            var session = new WorkspaceSession(root);
            var project = session.Create("BpStore");
            var entry = project.Manifest.EntryPoint;
            var store = new BreakpointStore();
            store.Bind(project);

            Assert.True(store.Toggle(entry, 7));
            Assert.True(store.Has(entry, 7));
            Assert.False(store.Toggle(entry, 7));
            Assert.False(store.Has(entry, 7));
            Assert.True(store.Toggle(entry, 8));
            Assert.True(store.Toggle(entry, 10));

            var before = "a\nb\nc\nd\ne\nf\ng\nh\ni\nj\n";
            // Insere duas linhas antes da linha 8 → BP 8 vira 10, BP 10 vira 12.
            var insertAt = before.IndexOf("h", StringComparison.Ordinal);
            store.ShiftAfterEdit(entry, before, insertAt, insertAt, "x\ny\n");
            Assert.Equal(new[] { 10, 12 }, store.LinesOf(entry));

            // Remove a linha do BP 10 (agora "h" deslocado): apaga linhas 10–11.
            var afterInsert = before[..insertAt] + "x\ny\n" + before[insertAt..];
            var line10 = LineOffset(afterInsert, 10);
            var line12 = LineOffset(afterInsert, 12);
            store.ShiftAfterEdit(entry, afterInsert, line10, line12, "");
            Assert.Equal(new[] { 10 }, store.LinesOf(entry)); // o BP da linha editada (10) permanece; o de 12 some no intervalo

            Assert.True(project.Exists(BreakpointStore.RelativePath));
            var reloaded = new BreakpointStore();
            reloaded.Bind(project);
            Assert.Equal(new[] { 10 }, reloaded.LinesOf(entry));
        }
        finally { TempDirectory.Delete(root); }
    }

    private static int LineOffset(string text, int line)
    {
        var current = 1;
        for (var i = 0; i < text.Length; i++)
        {
            if (current == line) return i;
            if (text[i] == '\n') current++;
        }
        return text.Length;
    }

    [Fact]
    public void Margin_Toggle_F9_PauseHighlight_AndRemoveDuringSession()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-bp-ui-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 320, Height = 640, Content = shell };
                window.Show();
                shell.CreateProject();
                var project = shell.Workspace.Project!;
                var entry = project.Manifest.EntryPoint;
                project.WriteText(entry, GameSource);
                shell.WorkspaceView.ReloadFromDisk();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();

                var code = shell.WorkspaceView.Code;
                var surface = Assert.IsType<CodeSurface>(code.Surface);
                Assert.Equal(entry, code.OpenPath);

                var margin = surface.BreakpointMargin;
                Assert.Equal("Margem de breakpoints", AutomationProperties.GetName(margin));
                Assert.True(margin.MinWidth >= LunetTokens.MinTouch - 0.5);
                Assert.True(margin.Width >= LunetTokens.MinTouch - 0.5 || margin.DesiredSize.Width >= LunetTokens.MinTouch - 0.5);

                Assert.True(code.ToggleBreakpoint(7));
                Assert.Contains(7, surface.BreakpointLines);
                Assert.True(shell.Breakpoints.Has(entry, 7));
                Assert.Equal(new[] { 7 }, shell.Debug.Breakpoints[entry]);

                surface.GoTo(8, 1);
                Assert.True(code.ToggleBreakpointAtCaret()); // mesmo caminho do atalho F9
                Assert.Equal(new[] { 7, 8 }, surface.BreakpointLines.OrderBy(l => l));

                // Deslocar: inserir uma linha acima do BP 7.
                var text = surface.Text;
                var line7 = text.Split('\n').Take(6).Sum(l => l.Length + 1);
                surface.Replace(line7, line7, "// extra\n", line7);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal(new[] { 8, 9 }, shell.Breakpoints.LinesOf(entry));
                Assert.Equal(new[] { 8, 9 }, shell.Debug.Breakpoints[entry]);

                // F9 / caret: desliga o BP na linha 9.
                surface.GoTo(9, 1);
                Assert.Equal(9, surface.CaretLine);
                Assert.False(code.ToggleBreakpointAtCaret());
                Assert.Equal(new[] { 8 }, shell.Breakpoints.LinesOf(entry));

                Assert.True(shell.StartDebug().GetAwaiter().GetResult(), shell.Debug.Message);
                WaitForUi(() => shell.Debug.IsStopped && shell.Debug.StackFrames.Count > 0
                    && shell.Debug.StackFrames[0].Line == 8, "pausa no breakpoint 8");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal(8, surface.PausedLine);
                Assert.Equal(entry, code.OpenPath);

                // Remover o breakpoint durante a sessão e continuar: a execução não deve re-parar nele.
                Assert.False(code.ToggleBreakpoint(8));
                Assert.False(shell.Debug.Breakpoints.ContainsKey(entry));
                shell.Debug.Continue();
                WaitForUi(() => shell.Debug.State is DebugUiState.Ended or DebugUiState.Faulted
                    || (shell.Debug.State == DebugUiState.Running && surface.PausedLine is null),
                    "continuar sem o BP");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Null(surface.PausedLine);
                if (shell.Debug.IsActive) shell.Debug.Stop();
                WaitForUi(() => !shell.Debug.IsActive, "sessão encerrada");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Null(surface.PausedLine);

                // Persistência no projeto.
                Assert.True(project.Exists(BreakpointStore.RelativePath));

                shell.GoHome();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Empty(shell.Breakpoints.Snapshot());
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

    [Fact]
    public void EditorMargin_PauseOpensFile_AndContinueClearsHighlight()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-bp-pause-" + Guid.NewGuid().ToString("N"));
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

                var code = shell.WorkspaceView.Code;
                Assert.True(code.ToggleBreakpoint(7));
                shell.State.SelectTab(WorkspaceTab.Game); // arquivo não é o foco; a pausa deve reabrir Código
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Assert.True(shell.StartDebug().GetAwaiter().GetResult(), shell.Debug.Message);
                WaitForUi(() => shell.Debug.IsStopped, "pausa");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Assert.Equal(WorkspaceTab.Code, shell.State.Tab);
                Assert.Equal(entry, code.OpenPath);
                var surface = Assert.IsType<CodeSurface>(code.Surface);
                Assert.Equal(7, surface.PausedLine);

                shell.Debug.ClearBreakpoints();
                shell.Debug.Continue();
                WaitForUi(() => surface.PausedLine is null, "Continuar remove o destaque");
                Assert.Null(surface.PausedLine);

                shell.Debug.Stop();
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
