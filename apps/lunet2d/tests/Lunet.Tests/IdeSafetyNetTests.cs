using Avalonia.Controls;
using Lunet.Client;

namespace Lunet.Tests;

/// <summary>G6: an exception in a UI handler is caught by the shell: the open text is saved and the error reported.</summary>
public sealed class IdeSafetyNetTests
{
    [Fact]
    public void AFailingHandler_DoesNotCloseTheIde_AndTheTextIsSaved()
    {
        var root = Directory.CreateTempSubdirectory("lunet-safety-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root) { HardwareKeyboard = false };
                var w = new Window { Width = 412, Height = 915, Content = shell };
                w.Show();
                shell.CreateProject();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var code = shell.WorkspaceView.Code;
                var path = code.OpenPath!;
                code.Surface.Text += "\n// escrito antes da falha";

                Avalonia.Threading.Dispatcher.UIThread.Post(() => throw new InvalidOperationException("falha de teste"));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Assert.Equal(1, shell.CaughtFailures);
                Assert.Contains("falha de teste", shell.LastReport);
                Assert.EndsWith("// escrito antes da falha", shell.Workspace.Project!.ReadText(path).TrimEnd());
                Assert.True(w.IsVisible);
                w.Close();
            });
        }
        finally { Directory.Delete(root, recursive: true); }
    }
}
