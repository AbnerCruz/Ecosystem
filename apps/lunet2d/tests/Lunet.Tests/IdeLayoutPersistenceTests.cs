using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Lunet.Client;
using Lunet.Client.Shell;
using Lunet.Client.Views;
using Lunet.Core;

namespace Lunet.Tests;

/// <summary>
/// Layout de painéis da casca Avalonia: ida e volta por projeto em <c>.lunet/ide-layout.json</c>,
/// arquivo corrompido → padrão + aviso no Console, e clamp após mudança de tela.
/// </summary>
public sealed class IdeLayoutPersistenceTests
{
    private static void Click(Button b) => b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

    private static void RunJobs() => Avalonia.Threading.Dispatcher.UIThread.RunJobs();

    private static bool Shows(Window w, string name) =>
        w.GetVisualDescendants().OfType<Control>().Any(c => c.Name == name && c.IsEffectivelyVisible && c.Bounds.Width > 0 && c.Bounds.Height > 0);

    private static (Window Window, LunetShell Shell) Open(string root, double width, double height)
    {
        var shell = new LunetShell(root) { HardwareKeyboard = false };
        var window = new Window { Width = width, Height = height, Content = shell };
        window.Show();
        RunJobs();
        shell.CreateProject();
        RunJobs();
        return (window, shell);
    }

    private static string LayoutPath(LunetShell shell) =>
        Path.Combine(shell.Workspace.Project!.Directory, LayoutStore.ProjectRelativePath.Replace('/', Path.DirectorySeparatorChar));

    [Fact]
    public void Layout_RoundTrips_PanelExplorerStudio_AndOpenFiles_PerProject()
    {
        var root = Directory.CreateTempSubdirectory("lunet-ide-layout-rt-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var (w, shell) = Open(root, 1200, 800);
                Assert.Equal(ShellLayout.Expanded, shell.State.Layout);

                shell.State.ShowPanel(SupportPanel.Console);
                RunJobs();
                Click(w.GetVisualDescendants().OfType<Button>().First(b => b.Name == "ExplorerButton"));
                RunJobs();
                Assert.False(Shows(w, "ExplorerColumn"));

                shell.WorkspaceView.OpenTests();
                RunJobs();
                Assert.IsType<TestsView>(shell.WorkspaceView.Studio);

                var project = shell.Workspace.Project!;
                project.WriteText("Extra.cs", "class Extra { }");
                shell.WorkspaceView.Code.Load("Extra.cs");
                Assert.Equal("Extra.cs", shell.WorkspaceView.Code.OpenPath);

                Assert.True(shell.WorkspaceView.SaveAll());
                Assert.True(File.Exists(LayoutPath(shell)));
                var lunetJson = File.ReadAllText(Path.Combine(project.Directory, "lunet.json"));
                Assert.DoesNotContain("PanelFraction", lunetJson, StringComparison.Ordinal);
                Assert.DoesNotContain("StudioPage", lunetJson, StringComparison.Ordinal);

                var saved = File.ReadAllText(LayoutPath(shell));
                Assert.Contains("tests", saved, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("console", saved, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("\"ExplorerVisible\": false", saved, StringComparison.OrdinalIgnoreCase);

                var name = project.Name;
                shell.GoHome();
                RunJobs();
                w.Close();

                var shell2 = new LunetShell(root) { HardwareKeyboard = false };
                var w2 = new Window { Width = 1200, Height = 800, Content = shell2 };
                w2.Show();
                RunJobs();
                shell2.OpenProject(name);
                RunJobs();

                Assert.IsType<TestsView>(shell2.WorkspaceView.Studio);
                Assert.Equal(SupportPanel.Console, shell2.State.Panel);
                Assert.Equal("Extra.cs", shell2.WorkspaceView.Code.OpenPath);
                Assert.False(shell2.WorkspaceView.IdeLayout!.ExplorerVisible);
                Assert.True(shell2.WorkspaceView.CloseStudio());
                RunJobs();
                Assert.False(Shows(w2, "ExplorerColumn"));
                Assert.True(Shows(w2, "SupportColumn"));
                w2.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void CorruptedLayout_UsesDefault_AndReportsConsoleWarning()
    {
        var root = Directory.CreateTempSubdirectory("lunet-ide-layout-bad-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var (w, shell) = Open(root, 840, 900);
                var path = LayoutPath(shell);
                var name = shell.Workspace.Project!.Name;
                shell.GoHome();
                RunJobs();
                w.Close();
                // Corrompe depois do GoHome: SaveAll no caminho de saída reescreveria um JSON válido.
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, "{ quebrado");

                var shell2 = new LunetShell(root) { HardwareKeyboard = false };
                var w2 = new Window { Width = 840, Height = 900, Content = shell2 };
                w2.Show();
                RunJobs();
                shell2.OpenProject(name);
                RunJobs();

                Assert.Equal(SupportPanel.None, shell2.State.Panel);
                Assert.Null(shell2.WorkspaceView.Studio);
                Assert.Contains("corrompido", shell2.LastReport ?? "", StringComparison.OrdinalIgnoreCase);
                Assert.True(shell2.WorkspaceView.Code.IsEffectivelyVisible);
                w2.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void ClampToViewport_AfterScreenChange_KeepsEditorFloor()
    {
        var layout = new WorkspaceLayout
        {
            ExplorerWidthDp = 900,
            SupportWidthDp = 900,
            PanelFraction = 0.99,
            ExplorerVisible = true,
            ShowPanel = true,
            PanelTab = "console",
        }.ClampToViewport(840, 400);

        Assert.InRange(layout.ExplorerWidthDp, WorkspaceLayout.MinExplorerWidth, WorkspaceLayout.MaxExplorerColumnWidth);
        Assert.InRange(layout.SupportWidthDp, WorkspaceLayout.MinExplorerWidth, WorkspaceLayout.MaxSupportWidth);
        Assert.True(layout.ExplorerWidthDp + layout.SupportWidthDp + TextScaleHost.MinLogicalWidth <= 840 + 1
            || layout.ExplorerWidthDp + layout.SupportWidthDp <= 840);
        Assert.True(layout.PanelFraction <= 0.45);

        var wide = new WorkspaceLayout { ExplorerWidthDp = 250, SupportWidthDp = 350, ShowPanel = true, PanelTab = "console" }
            .ClampToViewport(1200, 800);
        Assert.Equal(250, wide.ExplorerWidthDp);
        Assert.Equal(350, wide.SupportWidthDp);
    }

    [Fact]
    public void RestoreDefaultLayout_ClearsStudioAndSupport_AndIsInPalette()
    {
        var root = Directory.CreateTempSubdirectory("lunet-ide-layout-restore-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var (w, shell) = Open(root, 1200, 800);
                shell.OpenPalette("Restaurar");
                RunJobs();
                Assert.Contains(shell.WorkspaceView.Support.Palette.Items, i => i.Title == "Restaurar layout padrão");

                shell.State.ShowPanel(SupportPanel.Problems);
                shell.WorkspaceView.OpenGit();
                RunJobs();
                Assert.IsType<GitView>(shell.WorkspaceView.Studio);

                shell.WorkspaceView.RestoreDefaultLayout();
                RunJobs();
                Assert.Null(shell.WorkspaceView.Studio);
                Assert.Equal(SupportPanel.None, shell.State.Panel);
                Assert.True(Shows(w, "ExplorerColumn"));
                w.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void LayoutStore_LastLoadWarning_OnCorruption()
    {
        var root = Directory.CreateTempSubdirectory("lunet-layout-warn-").FullName;
        try
        {
            var path = Path.Combine(root, "ide-layout.json");
            File.WriteAllText(path, "not-json");
            var store = new LayoutStore(path);
            store.Load();
            Assert.NotNull(store.LastLoadWarning);
            Assert.Equal(0.3, store.Current.PanelFraction);
            Assert.True(store.Current.ExplorerVisible);
        }
        finally { TempDirectory.Delete(root); }
    }
}
