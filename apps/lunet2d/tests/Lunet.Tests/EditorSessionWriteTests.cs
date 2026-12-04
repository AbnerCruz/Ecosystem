using Avalonia.Controls;
using Lunet.Client;

namespace Lunet.Tests;

/// <summary>LUNET-549: leaving a game without changes does not rewrite its editor session (a verified write on the phone).</summary>
public sealed class EditorSessionWriteTests
{
    [Fact]
    public void GoingHomeTwice_WithoutChanges_WritesTheSessionOnce()
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-sess-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                void Pump() => Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                shell.CreateProject(); Pump();
                string name = shell.State.Project!;
                shell.GoHome(); Pump();
                string file = Path.Combine(shell.Workspace.Store.Open(name).Directory, ".lunet", "editor-session.json");
                Assert.True(File.Exists(file));
                var first = File.GetLastWriteTimeUtc(file);
                File.SetLastWriteTimeUtc(file, first.AddMinutes(-5));
                var marked = File.GetLastWriteTimeUtc(file);
                shell.OpenProject(name); Pump();
                shell.GoHome(); Pump();
                Assert.Equal(marked, File.GetLastWriteTimeUtc(file));
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }
}
