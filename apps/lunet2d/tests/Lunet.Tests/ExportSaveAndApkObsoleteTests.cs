using Avalonia.Controls;
using Avalonia.VisualTree;
using Lunet.Client;
using Lunet.Client.Shell;
using Lunet.Client.Views;
using Lunet.Core;

namespace Lunet.Tests;

/// <summary>
/// Item D (usability): Gerar APK / Exportar ZIP save everything first and block on failure;
/// an APK built earlier is marked obsolete after the project changes.
/// </summary>
public sealed class ExportSaveAndApkObsoleteTests
{
    private static T Wait<T>(Task<T> task)
    {
        while (!task.IsCompleted) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        return task.GetAwaiter().GetResult();
    }

    [Fact]
    public void ExportZip_SaveFailure_BlocksAndNamesTheFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-export-save-fail-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var name = shell.State.Project!;
                var project = shell.Workspace.Project!;
                var path = project.Manifest.EntryPoint;
                var code = shell.WorkspaceView.Code;
                Assert.Equal(path, code.OpenPath);

                // Dirty buffer, then change disk so verified save fails.
                code.Surface.Text = "// dirty-before-export\n" + code.Surface.Text;
                project.WriteText(path, "// changed-outside\n");

                using var zip = new MemoryStream();
                var ex = Assert.Throws<ProjectException>(() => shell.ExportProjectZip(name, zip));
                Assert.Contains(path, ex.Message, StringComparison.Ordinal);
                Assert.Contains("Nada foi gerado", ex.Message, StringComparison.Ordinal);
                Assert.Equal(0, zip.Length);
                Assert.Equal(path, shell.LastSaveFailurePath);
                Assert.Equal(ShellNotifications.KindSave, shell.Notifications.Current?.Kind);
                Assert.Contains("Nada foi gerado", shell.Notifications.Current?.Detail ?? "", StringComparison.Ordinal);
                Assert.True(shell.ErrorBanner.IsShowing);
                Assert.Contains(shell.Notifications.Current!.Actions, a => a.Label == "Salvar cópia…");

                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void ExportZip_DirtyStudio_IsSavedViaISaveable_BeforeZip()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-export-studio-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root) { PlaySound = _ => { }, StopSound = () => { } };
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var name = shell.State.Project!;
                var studio = shell.WorkspaceView.NewSprite();
                studio.Paint(2, 3, first: true);
                var saveable = Assert.IsAssignableFrom<ISaveable>(studio);
                Assert.True(saveable.IsDirty);
                var onDisk = Path.Combine(shell.Workspace.Project!.Directory, saveable.DocumentPath);
                Assert.False(File.Exists(onDisk));

                using var zip = new MemoryStream();
                shell.ExportProjectZip(name, zip);
                Assert.True(zip.Length > 0);
                Assert.False(saveable.IsDirty);
                Assert.True(File.Exists(onDisk), "Export must flush the open Studio via ISaveable");
                Assert.Null(shell.Notifications.Current);

                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void StudioSaveFailure_BlocksZipAndApk_AndShowsTheBanner(bool apk)
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-export-studio-fail-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var packed = false;
                var shell = new LunetShell(root)
                {
                    PlaySound = _ => { },
                    StopSound = () => { },
                    PackageGameApk = (_, _) => { packed = true; return new GameApkBuildResult(new byte[512], "TEST"); },
                };
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var name = shell.State.Project!;
                var studio = shell.WorkspaceView.NewSprite();
                studio.Paint(2, 3, first: true);
                var saveable = Assert.IsAssignableFrom<ISaveable>(studio);
                var path = saveable.DocumentPath;
                var folder = Path.Combine(shell.Workspace.Project!.Directory, Path.GetDirectoryName(path)!);
                if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
                Directory.CreateDirectory(Path.GetDirectoryName(folder)!);
                File.WriteAllBytes(folder, [0x00]);

                if (apk)
                {
                    var view = shell.WorkspaceView.OpenApk();
                    Assert.Null(Wait(view.BuildAsync()));
                    Assert.False(packed);
                    Assert.Contains(path, view.Status ?? "", StringComparison.Ordinal);
                    view.Close();
                    Assert.Same(studio, shell.WorkspaceView.Studio);
                }
                else
                {
                    using var zip = new MemoryStream();
                    var ex = Assert.Throws<ProjectException>(() => shell.ExportProjectZip(name, zip));
                    Assert.Contains(path, ex.Message, StringComparison.Ordinal);
                    Assert.Equal(0, zip.Length);
                    shell.Notifications.Dismiss();
                    var export = shell.Home.ExportZip(name);
                    Assert.True(export.IsCompletedSuccessfully);
                }

                Assert.True(saveable.IsDirty);
                Assert.Equal(ShellNotifications.KindSave, shell.Notifications.Current?.Kind);
                Assert.Contains(path, shell.Notifications.Current!.Detail, StringComparison.Ordinal);
                Assert.Contains("Nada foi gerado", shell.Notifications.Current.Detail, StringComparison.Ordinal);
                Assert.True(shell.ErrorBanner.IsShowing);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void ExportZip_SaveOk_ProceedsWithSavedContent()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-export-save-ok-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var name = shell.State.Project!;
                var path = shell.Workspace.Project!.Manifest.EntryPoint;
                shell.WorkspaceView.Code.Surface.Text = "// export-ok\n" + shell.WorkspaceView.Code.Surface.Text;

                using var zip = new MemoryStream();
                shell.ExportProjectZip(name, zip);
                Assert.True(zip.Length > 0);
                Assert.Null(shell.WorkspaceView.LastSaveFailurePath);
                Assert.StartsWith("// export-ok", shell.Workspace.Project!.ReadText(path), StringComparison.Ordinal);

                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void GerarApk_SaveFailure_BlocksBuildAndNamesTheFile()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-apk-save-fail-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var packed = false;
                var shell = new LunetShell(root)
                {
                    PackageGameApk = (_, _) =>
                    {
                        packed = true;
                        return new GameApkBuildResult(new byte[512], "TEST");
                    },
                };
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var project = shell.Workspace.Project!;
                var path = project.Manifest.EntryPoint;
                var code = shell.WorkspaceView.Code;
                code.Surface.Text = "// dirty-before-apk\n" + code.Surface.Text;
                project.WriteText(path, "// changed-outside\n");

                var apk = shell.WorkspaceView.OpenApk();
                Assert.Null(Wait(apk.BuildAsync()));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Assert.False(packed);
                Assert.Contains(path, apk.Status ?? "", StringComparison.Ordinal);
                Assert.Contains("Nada foi gerado", apk.Status ?? "", StringComparison.Ordinal);
                Assert.Equal(path, shell.LastSaveFailurePath);
                Assert.Equal(ShellNotifications.KindSave, shell.Notifications.Current?.Kind);
                Assert.Contains("Nada foi gerado", shell.Notifications.Current?.Detail ?? "", StringComparison.Ordinal);
                Assert.True(shell.ErrorBanner.IsShowing);
                Assert.Contains(shell.Notifications.Current!.Actions, a => a.Label == "Salvar cópia…");

                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void GerarApk_SaveOk_ProceedsAndClearsObsoleteOnRebuild()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-apk-obsolete-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root)
                {
                    PackageGameApk = (_, _) => new GameApkBuildResult(new byte[2048], "TESTFINGERPRINT"),
                };
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var project = shell.Workspace.Project!;
                var entry = project.Manifest.EntryPoint;

                var apk = shell.WorkspaceView.OpenApk();
                var bytes = Wait(apk.BuildAsync());
                Assert.NotNull(bytes);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.False(apk.IsApkObsolete);
                Assert.True(apk.HasCurrentApk);
                Assert.NotNull(ApkContentStamp.LoadRemembered(project));
                Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Name == "SaveApk");

                // Edit after build → stamp no longer matches.
                project.WriteText(entry, project.ReadText(entry) + "\n// after-build\n");
                apk.RefreshFreshness();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Assert.True(apk.IsApkObsolete);
                Assert.False(apk.HasCurrentApk);
                Assert.Contains(
                    window.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>(),
                    t => (t.Text ?? "").Contains(ApkContentStamp.ObsoleteMessage, StringComparison.Ordinal));
                Assert.DoesNotContain(window.GetVisualDescendants().OfType<Button>(), b => b.Name == "SaveApk");

                // Generate again → stamp refreshed, warning cleared, Share/Salvar current again.
                Assert.NotNull(Wait(apk.BuildAsync()));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.False(apk.IsApkObsolete);
                Assert.True(apk.HasCurrentApk);
                Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Name == "SaveApk");
                Assert.DoesNotContain(
                    window.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>(),
                    t => (t.Text ?? "").Contains(ApkContentStamp.ObsoleteMessage, StringComparison.Ordinal));

                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void ApkContentStamp_ComputeChangesWhenProjectFileChanges()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-apk-stamp-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new ProjectStore(root);
            var project = store.Create("Stamp");
            var before = ApkContentStamp.Compute(project);
            ApkContentStamp.RememberBuilt(project, before);
            Assert.False(ApkContentStamp.IsObsolete(project));
            project.WriteText(project.Manifest.EntryPoint, project.ReadText(project.Manifest.EntryPoint) + "\n");
            Assert.NotEqual(before, ApkContentStamp.Compute(project));
            Assert.True(ApkContentStamp.IsObsolete(project));
            ApkContentStamp.RememberBuilt(project);
            Assert.False(ApkContentStamp.IsObsolete(project));
        }
        finally { TempDirectory.Delete(root); }
    }
}
