using Avalonia.Controls;
using Avalonia.VisualTree;
using Lunet.Client;
using Lunet.Client.Shell;
using Lunet.Client.Views;
using Lunet.Compiler;

namespace Lunet.Tests;

/// <summary>
/// Gerar APK: compile errors stay structured and open file:line in the editor (LiveProblems pattern).
/// Failures without a file (I/O) stay as clear status text.
/// </summary>
public sealed class ApkBuildErrorsNavigationTests
{
    private static T Wait<T>(Task<T> task)
    {
        while (!task.IsCompleted) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        return task.GetAwaiter().GetResult();
    }

    [Fact]
    public void GerarApk_CompileErrors_AreClickableFileLine_AndOpenTheEditor()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-apk-nav-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root)
                {
                    PackageGameApk = (_, _) => new Lunet.Core.GameApkBuildResult(new byte[512], "TEST"),
                };
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                shell.Workspace.Project!.CreateFile(
                    "Scripts/Broken.cs",
                    "namespace Scripts;\npublic static class Broken\n{\n    public static void Boom() { int x = \"a\"; }\n}\n");
                shell.WorkspaceView.ReloadFromDisk();

                var apk = shell.WorkspaceView.OpenApk();
                Assert.Null(Wait(apk.BuildAsync()));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Assert.Contains("não compila", apk.Status);
                var error = Assert.Single(apk.Errors, d => d.FilePath == "Scripts/Broken.cs" && d.Severity == DiagnosticSeverity.Error);
                Assert.True(error.Line >= 1);
                Assert.True(error.Column >= 1);
                Assert.False(string.IsNullOrWhiteSpace(error.Message));

                var row = window.GetVisualDescendants().OfType<Button>()
                    .First(b => b.Name == "ApkProblem"
                        && (Avalonia.Automation.AutomationProperties.GetName(b) ?? "")
                            .StartsWith($"Ir para Scripts/Broken.cs:{error.Line}:", StringComparison.Ordinal));
                Assert.Contains($"Scripts/Broken.cs:{error.Line}", Avalonia.Automation.AutomationProperties.GetName(row)!);

                row.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Assert.Null(shell.WorkspaceView.Studio);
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
    public void GerarApk_IoFailureWithoutFile_ShowsStatusText_WithoutCrash()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-apk-io-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root)
                {
                    PackageGameApk = (_, _) => throw new IOException("disco cheio no teste"),
                };
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var apk = shell.WorkspaceView.OpenApk();
                Assert.Null(Wait(apk.BuildAsync()));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Assert.Empty(apk.Errors);
                Assert.Contains("Não foi possível gerar", apk.Status);
                Assert.Contains("disco cheio no teste", apk.Status);
                Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), b => b.Name == "ApkProblem");
                Assert.Same(apk, shell.WorkspaceView.Studio);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void OpenProblem_WithoutFilePath_IsNoOp()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-apk-noop-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root)
                {
                    PackageGameApk = (_, _) => new Lunet.Core.GameApkBuildResult(new byte[64], "TEST"),
                };
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var apk = shell.WorkspaceView.OpenApk();
                var open = shell.WorkspaceView.Code.OpenPath;
                apk.OpenProblem(new LunetDiagnostic(DiagnosticSeverity.Error, "LUNETTEST", "sem arquivo", null, 0, 0, 0, 0));
                Assert.Same(apk, shell.WorkspaceView.Studio);
                Assert.Equal(open, shell.WorkspaceView.Code.OpenPath);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }
}
