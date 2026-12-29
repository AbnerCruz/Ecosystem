using Avalonia.Controls;
using Avalonia.VisualTree;
using Lunet.Client;
using Lunet.Client.Shell;
using Lunet.Client.Views;
using Lunet.Compiler;

namespace Lunet.Tests;

/// <summary>
/// Rodar: compile errors stay structured and open arquivo:linha:coluna in the editor (ApkView / LiveProblems pattern).
/// Faults without a file stay as plain text in Problemas.
/// </summary>
public sealed class RunCompileErrorsNavigationTests
{
    private static void Wait(Task task)
    {
        while (!task.IsCompleted) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        task.GetAwaiter().GetResult();
    }

    [Fact]
    public void Rodar_CompileErrors_AreClickableFileLineColumn_AndOpenTheEditor()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-run-nav-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 320, Height = 640, Content = shell };
                window.Show();
                shell.CreateProject();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                shell.Workspace.Project!.CreateFile(
                    "Scripts/Broken.cs",
                    "namespace Scripts;\npublic static class Broken\n{\n    public static void Boom() { int x = \"a\"; }\n}\n");
                shell.WorkspaceView.ReloadFromDisk();

                Wait(shell.RunGame());
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Assert.Equal(GameState.CompileErrors, shell.Game.State);
                Assert.Equal(SupportPanel.Problems, shell.State.Panel);
                var error = Assert.Single(shell.Game.Problems, d => d.FilePath == "Scripts/Broken.cs" && d.Severity == DiagnosticSeverity.Error);
                Assert.True(error.Line >= 1);
                Assert.True(error.Column >= 1);
                Assert.False(string.IsNullOrWhiteSpace(error.Message));

                var location = $"Scripts/Broken.cs:{error.Line}:{Math.Max(1, error.Column)}";
                var row = window.GetVisualDescendants().OfType<Button>()
                    .First(b => b.Name == "RunProblem"
                        && (Avalonia.Automation.AutomationProperties.GetName(b) ?? "")
                            .StartsWith($"Ir para {location}:", StringComparison.Ordinal));
                Assert.True(row.MinHeight >= Lunet.Client.Ui.LunetTokens.MinTouch);

                row.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Assert.Equal(SupportPanel.None, shell.State.Panel);
                Assert.Equal(WorkspaceTab.Code, shell.State.Tab);
                var code = shell.WorkspaceView.Code;
                Assert.Equal("Scripts/Broken.cs", code.OpenPath);
                var surface = Assert.IsType<CodeSurface>(code.Surface);
                Assert.Equal(error.Line, surface.Editor.TextArea.Caret.Line);
                Assert.Equal(Math.Max(1, error.Column), surface.Editor.TextArea.Caret.Column);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void Rodar_FaultWithoutFile_ShowsPlainText_WithoutCrash()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-run-fault-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 320, Height = 640, Content = shell };
                window.Show();
                shell.CreateProject();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                // Force a message-only fault via GPU path that fails before compile (no file).
                shell.Game.GpuFactory = (_, _, _) => throw new InvalidOperationException("prévia indisponível no teste");
                Wait(shell.RunGame());
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Assert.Equal(GameState.Faulted, shell.Game.State);
                Assert.Equal(SupportPanel.Problems, shell.State.Panel);
                var fault = Assert.Single(shell.Game.Problems);
                Assert.Null(fault.FilePath);
                Assert.Contains("prévia indisponível no teste", fault.Message);
                Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), b => b.Name == "RunProblem");
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void OpenProblem_WithoutFilePath_IsNoOp()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-run-noop-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 320, Height = 640, Content = shell };
                window.Show();
                shell.CreateProject();
                shell.State.ShowPanel(SupportPanel.Problems);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var open = shell.WorkspaceView.Code.OpenPath;
                shell.WorkspaceView.Support.OpenProblem(new LunetDiagnostic(DiagnosticSeverity.Error, "LUNETTEST", "sem arquivo", null, 0, 0, 0, 0));
                Assert.Equal(SupportPanel.Problems, shell.State.Panel);
                Assert.Equal(open, shell.WorkspaceView.Code.OpenPath);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }
}
