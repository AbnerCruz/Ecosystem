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

/// <summary>LUNET-549: the Home keeps each game's edit time, and re-reads the one that was open.</summary>
public sealed class HomeEditTimeTests
{
    [Fact]
    public void TheGameJustEdited_BecomesContinue_EvenWithOthersRemembered()
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-home-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                void Pump() => Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                shell.CreateProject(); Pump();
                string first = shell.State.Project!;
                shell.GoHome(); Pump();
                shell.CreateProject(); Pump();
                string second = shell.State.Project!;
                shell.GoHome(); Pump();
                // Age both games, then the Home remembers those times.
                foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                    File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(-2));
                shell.OpenProject(second); Pump(); shell.GoHome(); Pump();
                shell.OpenProject(first); Pump(); shell.GoHome(); Pump();
                Assert.NotNull(shell.Home.Arranged.Continue);

                shell.OpenProject(second); Pump();
                File.WriteAllText(Path.Combine(shell.Workspace.Project!.Directory, "Novo.cs"), "// editado");
                shell.GoHome(); Pump();
                Assert.Equal(second, shell.Home.Arranged.Continue!.Name);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }
}

/// <summary>
/// LUNET-549 guard: opening and closing panels never takes the code editor out of the visual tree.
/// Re-attaching it re-measured every visible line, and that was about 85% of a switch.
/// </summary>
public sealed class WorkspaceReconcileTests
{
    [Fact]
    public void PanelsAndCodeTab_DoNotDetachTheEditor_NorRecreateTheRoot()
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-rec-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                void Pump() => Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                shell.CreateProject(); Pump();
                var editor = ((Lunet.Client.Views.CodeSurface)shell.WorkspaceView.Code.Surface!).Editor;
                Assert.NotNull(TopLevel.GetTopLevel(editor));
                int detached = 0;
                editor.DetachedFromVisualTree += (_, _) => detached++;
                var content = shell.WorkspaceView.Content;
                foreach (var panel in new[] { Lunet.Client.Shell.SupportPanel.Console, Lunet.Client.Shell.SupportPanel.Problems,
                             Lunet.Client.Shell.SupportPanel.Ai, Lunet.Client.Shell.SupportPanel.Docs, Lunet.Client.Shell.SupportPanel.Explorer })
                {
                    shell.State.ShowPanel(panel); Pump();
                    shell.State.ShowPanel(Lunet.Client.Shell.SupportPanel.None); Pump();
                }
                shell.State.SelectTab(Lunet.Client.Shell.WorkspaceTab.Code); Pump();
                Assert.Equal(0, detached);
                Assert.Same(content, shell.WorkspaceView.Content);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }
}

/// <summary>LUNET-549: a game is compiled in the background after it opens, so the first ▶ finds it ready.</summary>
public sealed class CompileWarmUpTests
{
    [Fact]
    public void OpeningAGame_CompilesItInTheBackground_SoTheFirstRunIsCached()
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-warm-" + Guid.NewGuid().ToString("N"));
        var delay = LunetShell.CompileWarmUpDelay;
        LunetShell.CompileWarmUpDelay = TimeSpan.Zero;
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                shell.CreateProject();
                Assert.True(shell.CompileWarmUp.Wait(TimeSpan.FromSeconds(60)));
                var result = shell.Workspace.Compile(shell.Workspace.Project!);
                Assert.True(result.Success);
                Assert.True(result.FromCache);
            });
        }
        finally { LunetShell.CompileWarmUpDelay = delay; TempDirectory.Delete(root); }
    }
}
