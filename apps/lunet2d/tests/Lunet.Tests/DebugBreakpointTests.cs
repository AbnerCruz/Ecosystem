using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Lunet.Client;
using Lunet.Client.Shell;
using Lunet.Client.Ui;
using Lunet.Client.Views;
using Lunet.Debugging;
using Lunet.Host;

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

    private static void Pump() => Avalonia.Threading.Dispatcher.UIThread.RunJobs();

    private static void WaitForUi(Func<bool> condition, string what)
    {
        var sw = Stopwatch.StartNew();
        while (true)
        {
            Pump();
            if (condition()) return;
            Assert.True(sw.Elapsed < TimeSpan.FromSeconds(15), "tempo esgotado: " + what);
            Thread.Sleep(10);
        }
    }

    private static void WithEditor(double width, Action<Window, LunetShell, DocumentEditor, CodeSurface, string> body)
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-bp-ui-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root) { HardwareKeyboard = false };
                var window = new Window { Width = width, Height = 800, Content = shell };
                window.Show();
                try
                {
                    shell.CreateProject();
                    var project = shell.Workspace.Project!;
                    var entry = project.Manifest.EntryPoint;
                    project.WriteText(entry, GameSource);
                    shell.WorkspaceView.ReloadFromDisk();
                    shell.State.SelectTab(WorkspaceTab.Code);
                    Pump();
                    window.UpdateLayout();
                    var code = shell.WorkspaceView.Code;
                    Assert.Equal(entry, code.OpenPath);
                    body(window, shell, code, Assert.IsType<CodeSurface>(code.Surface), entry);
                }
                finally
                {
                    shell.Debug.Stop();
                    WaitForUi(() => shell.Debug.Teardown.IsCompleted, "descarte");
                    window.Close();
                }
            });
        }
        finally
        {
            DebugProbe.Sink = null;
            TempDirectory.Delete(root);
        }
    }

    private static Point MarginPoint(Window window, CodeSurface surface, int line)
    {
        window.UpdateLayout();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Pump();
        var view = surface.Editor.TextArea.TextView;
        view.EnsureVisualLines();
        var visual = view.GetVisualLine(line)!;
        var margin = surface.BreakpointMargin;
        return margin.TranslatePoint(new Point(margin.Bounds.Width / 2, visual.VisualTop - view.VerticalOffset + visual.Height / 2), window)!.Value;
    }

    private static void Click(Window window, Point at)
    {
        window.MouseDown(at, MouseButton.Left);
        window.MouseUp(at, MouseButton.Left);
        Pump();
    }

    private static void F9(CodeSurface surface)
    {
        var key = new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.F9 };
        surface.Editor.TextArea.RaiseEvent(key);
        Pump();
        Assert.True(key.Handled);
    }

    private static int LineOffset(string text, int line)
    {
        var offset = 0;
        for (var i = 1; i < line; i++) offset = text.IndexOf('\n', offset) + 1;
        return offset;
    }

    [Fact]
    public void BreakpointStore_Toggle_Shift_AndPersist()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-bp-store-" + Guid.NewGuid().ToString("N"));
        try
        {
            var project = new WorkspaceSession(root).Create("BpStore");
            var entry = project.Manifest.EntryPoint;
            var store = new BreakpointStore();
            store.Bind(project);

            Assert.True(store.Toggle(entry, 7));
            Assert.True(store.Has(entry, 7));
            Assert.False(store.Toggle(entry, 7));
            Assert.False(store.Has(entry, 7));
            store.Set(entry, [8, 10]);

            var before = "a\nb\nc\nd\ne\nf\ng\nh\ni\nj\n";
            var insertAt = LineOffset(before, 8);
            Assert.True(store.ShiftAfterEdit(entry, before, insertAt, insertAt, "x\ny\n"));
            Assert.Equal(new[] { 10, 12 }, store.LinesOf(entry));

            var afterInsert = before[..insertAt] + "x\ny\n" + before[insertAt..];
            // Apagar as linhas 10 e 11: o breakpoint de 10 some e o de 12 sobe para 10.
            Assert.True(store.ShiftAfterEdit(entry, afterInsert, LineOffset(afterInsert, 10), LineOffset(afterInsert, 12), ""));
            Assert.Equal(new[] { 10 }, store.LinesOf(entry));

            store.Flush();
            Assert.True(project.Exists(BreakpointStore.RelativePath));
            var reloaded = new BreakpointStore();
            reloaded.Bind(project);
            Assert.Equal(new[] { 10 }, reloaded.LinesOf(entry));

            reloaded.Moved(entry, "Outro.cs");
            Assert.Equal(new[] { 10 }, reloaded.LinesOf("Outro.cs"));
            reloaded.Moved("Outro.cs", null);
            Assert.Empty(reloaded.Snapshot());
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void BreakpointStore_WholeDocumentRewrite_KeepsBreakpointsOnTheirCode()
    {
        var store = new BreakpointStore();
        const string text = "class A {\nvoid M() {\nint a = 1;\nint b = 2;\n}\n}\n";
        store.Set("A.cs", [3, 4]);
        var formatted = Lunet.Editor.CodeFormatter.Format(text);
        Assert.NotEqual(text, formatted);
        store.ShiftAfterEdit("A.cs", text, 0, text.Length, formatted);
        var lines = formatted.Split('\n');
        var kept = store.LinesOf("A.cs").Select(l => lines[l - 1].Trim()).ToArray();
        Assert.Equal(new[] { "int a = 1;", "int b = 2;" }, kept);
    }

    [Fact]
    public void Margin_ClickTapAndF9_Toggle_AndEditsShift()
    {
        WithEditor(320, (window, shell, code, surface, entry) =>
        {
            var margin = surface.BreakpointMargin;
            Assert.True(margin.IsEffectivelyVisible);
            Assert.True(margin.TouchWidth >= LunetTokens.MinTouch - 0.5, $"alvo com {margin.TouchWidth} dp");
            Assert.Equal("Margem de breakpoints: nenhum breakpoint", AutomationProperties.GetName(margin));

            code.HideKeyboard();
            Pump();
            Click(window, MarginPoint(window, surface, 7));
            Assert.Equal(new[] { 7 }, shell.Breakpoints.LinesOf(entry));
            Assert.Equal(new[] { 7 }, shell.Debug.Breakpoints[entry]);
            Assert.Equal("Margem de breakpoints: linhas 7", AutomationProperties.GetName(margin));
            Assert.False(code.KeyboardVisible, "clicar na margem abriu a barra de código");

            // O toque também vale sobre os números de linha, na borda direita do alvo.
            var at = MarginPoint(window, surface, 8) + new Point(margin.TouchWidth - margin.Bounds.Width / 2 - 2, 0);
            var finger = window.TouchBegin(at, RawInputModifiers.None);
            window.TouchEnd(finger, at, RawInputModifiers.None);
            Pump();
            Assert.Equal(new[] { 7, 8 }, shell.Breakpoints.LinesOf(entry));
            Assert.False(code.KeyboardVisible, "tocar na margem abriu a barra de código");

            var drag = window.TouchBegin(at, RawInputModifiers.None);
            window.TouchMove(drag, at + new Point(0, 40), RawInputModifiers.None);
            window.TouchEnd(drag, at + new Point(0, 40), RawInputModifiers.None);
            Pump();
            Assert.Equal(new[] { 7, 8 }, shell.Breakpoints.LinesOf(entry));

            surface.GoTo(8, 1);
            F9(surface);
            Assert.Equal(new[] { 7 }, shell.Breakpoints.LinesOf(entry));
            F9(surface);
            Assert.Equal(new[] { 7, 8 }, surface.BreakpointLines.Order());

            var line7 = LineOffset(surface.Text, 7);
            surface.Replace(line7, line7, "// extra\n", line7);
            Assert.Equal(new[] { 8, 9 }, shell.Breakpoints.LinesOf(entry));
            Assert.Equal(new[] { 8, 9 }, shell.Debug.Breakpoints[entry]);

            surface.Undo();
            Assert.Equal(new[] { 7, 8 }, shell.Breakpoints.LinesOf(entry));

            var line6 = LineOffset(surface.Text, 6);
            surface.Replace(line6, LineOffset(surface.Text, 7), "", line6);
            Assert.Equal(new[] { 6, 7 }, shell.Breakpoints.LinesOf(entry));
            surface.Undo();
            Assert.Equal(new[] { 7, 8 }, shell.Breakpoints.LinesOf(entry));

            // Persistem por arquivo ao trocar de aba.
            var other = code.NewCodeFile("Outro");
            Assert.Empty(surface.BreakpointLines);
            Assert.True(code.ToggleBreakpoint(3));
            code.Load(entry);
            Assert.Equal(new[] { 7, 8 }, surface.BreakpointLines.Order());
            Assert.Equal(new[] { 3 }, shell.Breakpoints.LinesOf(other));

            surface.GoTo(7, 1);
            code.ToggleFileMenu();
            Pump();
            window.UpdateLayout();
            var button = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "ToggleBreakpoint");
            Assert.Equal("Remover breakpoint da linha 7", AutomationProperties.GetName(button));
            Assert.True(button.Bounds.Height >= LunetTokens.MinTouch - 0.5 && button.Bounds.Width >= LunetTokens.MinTouch - 0.5);
            button.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Pump();
            Assert.Equal(new[] { 8 }, shell.Breakpoints.LinesOf(entry));

            var name = shell.Workspace.Project!.Name;
            shell.GoHome();
            Pump();
            Assert.Empty(shell.Breakpoints.Snapshot());
            shell.OpenProject(name);
            Pump();
            Assert.Equal(new[] { 8 }, shell.Breakpoints.LinesOf(entry));
            Assert.Equal(new[] { 8 }, shell.Debug.Breakpoints[entry]);
        });
    }

    [Fact]
    public void PauseOnMarkedBreakpoint_OpensFile_Highlights_AndRemoveDuringSession()
    {
        WithEditor(412, (window, shell, code, surface, entry) =>
        {
            Click(window, MarginPoint(window, surface, 7));
            var other = code.NewCodeFile("Outro");
            Assert.Equal(other, code.OpenPath);
            shell.State.SelectTab(WorkspaceTab.Notes);
            shell.State.ShowPanel(SupportPanel.Debug);
            Pump();

            var started = shell.StartDebug();
            WaitForUi(() => started.IsCompleted, "início");
            Assert.True(started.Result, shell.Debug.Message);
            WaitForUi(() => shell.Debug.IsStopped && surface.PausedLine == 7, "pausa no breakpoint 7");
            Assert.Equal(entry, code.OpenPath);
            Assert.Equal(WorkspaceTab.Code, shell.State.Tab);
            Assert.Equal(SupportPanel.Debug, shell.State.Panel);
            Assert.Equal(7, surface.CaretLine);

            // O destaque pertence só ao arquivo pausado.
            code.Load(other);
            Assert.Null(surface.PausedLine);
            code.Load(entry);
            Assert.Equal(7, surface.PausedLine);

            // Marcar outro durante a sessão: Continuar para nele.
            Assert.True(code.ToggleBreakpoint(8));
            shell.Debug.Continue();
            Assert.Null(surface.PausedLine);
            WaitForUi(() => shell.Debug.IsStopped && surface.PausedLine == 8, "pausa no breakpoint 8");

            Assert.False(code.ToggleBreakpoint(7));
            Assert.False(code.ToggleBreakpoint(8));
            Assert.False(shell.Debug.Breakpoints.ContainsKey(entry));
            shell.Debug.Continue();
            Assert.Null(surface.PausedLine);
            var sw = Stopwatch.StartNew();
            while (sw.ElapsedMilliseconds < 300) { Pump(); Thread.Sleep(10); }
            Assert.Equal(DebugUiState.Running, shell.Debug.State);
            Assert.Null(surface.PausedLine);
        });
    }
}
