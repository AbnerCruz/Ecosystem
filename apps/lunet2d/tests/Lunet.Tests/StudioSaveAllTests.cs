using Avalonia.Controls;
using Lunet.Client;
using Lunet.Client.Views;
using Lunet.Core;

namespace Lunet.Tests;

/// <summary>
/// Usability B / achado 5: SaveAll (Ctrl+S / OnPause / Shutdown) must persist an open dirty Studio, skip clean ones,
/// and report I/O failures the same way document saves do (LastReport).
/// </summary>
public sealed class StudioSaveAllTests
{
    [Fact]
    public void SaveAll_PersistsADirtyWorkspaceStudio()
    {
        var root = Directory.CreateTempSubdirectory("lunet-studio-saveall-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var studio = shell.WorkspaceView.NewSprite();
                studio.Paint(2, 3, first: true);
                Assert.True(studio.IsDirty);
                var path = Path.Combine(shell.Workspace.Project!.Directory, "Content", "Textures", "sprite-1.sprite.json");
                Assert.False(File.Exists(path));

                Assert.True(shell.TrySaveAll());
                Assert.False(studio.IsDirty);
                Assert.True(File.Exists(path), "SaveAll must write the open Studio");
                Assert.Same(studio, shell.WorkspaceView.Studio); // stays open
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void SaveAll_PersistsADirtyHomeStudio()
    {
        var root = Directory.CreateTempSubdirectory("lunet-studio-home-saveall-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                var studios = shell.Home.ShowStudios();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var studio = studios.NewSprite();
                studio.Paint(1, 1, first: true);
                Assert.True(studio.IsDirty);
                Assert.False(Directory.EnumerateFiles(studios.Storage.RootDirectory, "*.sprite.json", SearchOption.AllDirectories).Any());

                Assert.True(shell.TrySaveAll());
                Assert.False(studio.IsDirty);
                Assert.True(Directory.EnumerateFiles(studios.Storage.RootDirectory, "*.sprite.json", SearchOption.AllDirectories).Any());
                Assert.NotNull(studios.Studio);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void Shutdown_PersistsTheOpenStudio_LikeDesktopClose()
    {
        var root = Directory.CreateTempSubdirectory("lunet-studio-shutdown-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var studio = shell.WorkspaceView.NewParticles();
                // New particles start dirty (preset draft); SaveAll/Shutdown must flush them.
                Assert.True(((ISaveable)studio).IsDirty);
                shell.Shutdown();
                var path = Path.Combine(shell.Workspace.Project!.Directory, "Content", "Effects");
                Assert.True(Directory.Exists(path) && Directory.EnumerateFiles(path, "*.particles.json").Any(),
                    "Shutdown (desktop OnClosed) must persist the open Studio");
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void SaveAll_DoesNotRewriteWhenStudioIsClean()
    {
        var root = Directory.CreateTempSubdirectory("lunet-studio-clean-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var studio = shell.WorkspaceView.NewSprite();
                studio.Paint(0, 0, first: true);
                Assert.True(shell.TrySaveAll());
                var path = Path.Combine(shell.Workspace.Project!.Directory, "Content", "Textures", "sprite-1.sprite.json");
                var before = File.GetLastWriteTimeUtc(path);
                var bytes = File.ReadAllBytes(path);
                Thread.Sleep(20); // ensure timestamp would move if rewritten
                Assert.False(studio.IsDirty);
                Assert.True(shell.TrySaveAll());
                Assert.Equal(before, File.GetLastWriteTimeUtc(path));
                Assert.Equal(bytes, File.ReadAllBytes(path));
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void SaveAll_ReportsIoFailure_LikeDocumentSaves()
    {
        var root = Directory.CreateTempSubdirectory("lunet-studio-iofail-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var studio = shell.WorkspaceView.NewSprite();
                studio.Paint(4, 4, first: true);
                Assert.True(studio.IsDirty);

                // Turn Content into a file so WriteBundle cannot create Content/Textures (I/O failure).
                var projectDir = shell.Workspace.Project!.Directory;
                var content = Path.Combine(projectDir, "Content");
                if (Directory.Exists(content)) Directory.Delete(content, recursive: true);
                File.WriteAllBytes(content, [0x00]);

                Assert.False(shell.TrySaveAll());
                Assert.True(studio.IsDirty);
                Assert.False(string.IsNullOrEmpty(shell.LastReport));
                Assert.Contains("Não foi possível salvar", shell.LastReport, StringComparison.Ordinal);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void SaveAll_OnHomeWithoutWorkspace_StillSavesStudio()
    {
        // Simulates Android OnPause while only Home Studios is open (workspace never built).
        var root = Directory.CreateTempSubdirectory("lunet-studio-pause-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                var studios = shell.Home.ShowStudios();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                studios.NewParticles(); // dirty from the start
                shell.SaveAll(); // same entry the Android head calls on OnPause
                Assert.True(Directory.EnumerateFiles(studios.Storage.RootDirectory, "*.particles.json", SearchOption.AllDirectories).Any());
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }
}
