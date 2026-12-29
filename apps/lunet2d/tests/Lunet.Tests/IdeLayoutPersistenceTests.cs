using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Lunet.Client;
using Lunet.Client.Shell;
using Lunet.Client.Ui;
using Lunet.Client.Views;

namespace Lunet.Tests;

/// <summary>The workspace's panel layout comes back per game, survives a broken file and fits a new screen size.</summary>
public sealed class IdeLayoutPersistenceTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("lunet-ide-layout-").FullName;

    public void Dispose() => TempDirectory.Delete(_root);

    private static void RunJobs() => Avalonia.Threading.Dispatcher.UIThread.RunJobs();

    private (Window Window, LunetShell Shell) Launch(double width, double height, string? project = null)
    {
        var shell = new LunetShell(_root) { HardwareKeyboard = true };
        var window = new Window { Width = width, Height = height, Content = shell };
        window.Show();
        RunJobs();
        if (project is null) shell.CreateProject();
        else shell.OpenProject(project);
        RunJobs();
        return (window, shell);
    }

    private static void Quit(Window window, LunetShell shell)
    {
        shell.Shutdown();
        window.Close();
        RunJobs();
    }

    private static Control Find(Window w, string name) => w.GetVisualDescendants().OfType<Control>().First(c => c.Name == name);

    private static bool Shows(Window w, string name) =>
        w.GetVisualDescendants().OfType<Control>().Any(c => c.Name == name && c.IsEffectivelyVisible && c.Bounds.Width > 0 && c.Bounds.Height > 0);

    private static void Click(Window w, string name)
    {
        Find(w, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        RunJobs();
    }

    private static void DragBy(Window w, string splitter, double dx, double dy)
    {
        var handle = Find(w, splitter);
        var from = handle.TranslatePoint(new Point(handle.Bounds.Width / 2, handle.Bounds.Height / 2), w)!.Value;
        var to = new Point(from.X + dx, from.Y + dy);
        w.MouseDown(from, MouseButton.Left);
        w.MouseMove(new Point(from.X + dx / 2, from.Y + dy / 2));
        w.MouseMove(to);
        w.MouseUp(to, MouseButton.Left);
        RunJobs();
    }

    [Fact]
    public void Layout_ComesBackAfterReopeningTheApp_PerProject()
    {
        UiSession.Run(() =>
        {
            var (w, shell) = Launch(1600, 900);
            var project = shell.Workspace.Project!;
            var name = project.Name;
            var manifest = project.ReadText("lunet.json");
            project.CreateFile("Extra.cs", "class Extra { }");
            shell.WorkspaceView.Code.Load("Extra.cs");
            shell.State.ShowPanel(SupportPanel.Console);
            RunJobs();

            var explorer = Find(w, "ExplorerColumn").Width;
            var support = Find(w, "SupportColumn").Width;
            DragBy(w, "ExplorerSplitter", 80, 0);
            DragBy(w, "SupportSplitter", -60, 0);
            DragBy(w, "CodeGameSplitter", 100, 0);
            Assert.Equal(explorer + 80, Find(w, "ExplorerColumn").Width, 1);
            Assert.Equal(support + 60, Find(w, "SupportColumn").Width, 1);
            var code = shell.WorkspaceView.Code.Bounds.Width;
            Assert.True(code > shell.WorkspaceView.Game.Bounds.Width);

            shell.WorkspaceView.Explorer.ShowSearch(true);
            var file = shell.WorkspaceView.LayoutFile!;
            Assert.StartsWith(shell.IdeLayoutFolder, file);
            Assert.False(file.StartsWith(project.Directory + Path.DirectorySeparatorChar, StringComparison.Ordinal));
            Quit(w, shell);

            var (w2, shell2) = Launch(1600, 900, name);
            Assert.Equal(SupportPanel.Console, shell2.State.Panel);
            Assert.Equal(explorer + 80, Find(w2, "ExplorerColumn").Width, 1);
            Assert.Equal(support + 60, Find(w2, "SupportColumn").Width, 1);
            Assert.Equal(code, shell2.WorkspaceView.Code.Bounds.Width, 1);
            Assert.True(shell2.WorkspaceView.Explorer.Searching);
            Assert.Equal(["Game.cs", "Extra.cs"], shell2.WorkspaceView.Code.OpenTabs);
            Assert.Equal("Extra.cs", shell2.WorkspaceView.Code.OpenPath);
            Assert.Equal(manifest, shell2.Workspace.Project!.ReadText("lunet.json"));

            // Another game keeps its own default layout.
            shell2.CreateProject();
            RunJobs();
            Assert.Equal(SupportPanel.None, shell2.State.Panel);
            Assert.Equal(explorer, Find(w2, "ExplorerColumn").Width, 1);
            Assert.False(shell2.WorkspaceView.Explorer.Searching);

            // Reopening the first game in the same session brings its layout back.
            shell2.OpenProject(name);
            RunJobs();
            Assert.Equal(SupportPanel.Console, shell2.State.Panel);
            Assert.Equal(explorer + 80, Find(w2, "ExplorerColumn").Width, 1);
            Quit(w2, shell2);
        });
    }

    [Fact]
    public void ClosedExplorer_TestsAndVersions_AndWorkspaceTab_ComeBack()
    {
        UiSession.Run(() =>
        {
            var (w, shell) = Launch(1200, 800);
            var name = shell.State.Project!;
            Click(w, "ExplorerButton");
            shell.State.SelectTab(WorkspaceTab.Notes);
            shell.State.ShowPanel(SupportPanel.Problems);
            shell.WorkspaceView.OpenTests();
            RunJobs();
            shell.GoHome();
            RunJobs();
            Quit(w, shell);

            var (w2, shell2) = Launch(1200, 800, name);
            Assert.IsType<TestsView>(shell2.WorkspaceView.Studio);
            Assert.Equal(WorkspaceTab.Notes, shell2.State.Tab);
            Assert.Equal(SupportPanel.Problems, shell2.State.Panel);
            Assert.True(shell2.WorkspaceView.CloseStudio());
            RunJobs();
            Assert.False(Shows(w2, "ExplorerColumn"));
            Assert.True(Shows(w2, "SupportColumn"));

            shell2.WorkspaceView.OpenGit();
            Quit(w2, shell2);

            var (w3, shell3) = Launch(1200, 800, name);
            Assert.IsType<GitView>(shell3.WorkspaceView.Studio);
            Quit(w3, shell3);
        });
    }

    [Fact]
    public void CompactLayout_RestoresDrawerAndConsole_AndSkipsThePalette()
    {
        UiSession.Run(() =>
        {
            var (w, shell) = Launch(320, 640);
            var name = shell.State.Project!;
            shell.State.ShowPanel(SupportPanel.Explorer);
            Quit(w, shell);

            var (w2, shell2) = Launch(320, 640, name);
            Assert.True(Shows(w2, "ExplorerDrawer"));
            shell2.State.ShowPanel(SupportPanel.Console);
            shell2.OpenPalette();
            Quit(w2, shell2);

            var (w3, shell3) = Launch(320, 640, name);
            Assert.Equal(SupportPanel.Console, shell3.State.Panel);
            Assert.True(Shows(w3, "BottomPanel"));
            Assert.True(Shows(w3, "WorkspaceTabBar"));
            Quit(w3, shell3);
        });
    }

    [Theory]
    [InlineData("{ quebrado")]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("{\"ExplorerWidth\": \"larga\"}")]
    [InlineData("{\"Version\": 99}")]
    public void CorruptedLayout_UsesDefault_AndWarnsInTheConsole(string content)
    {
        UiSession.Run(() =>
        {
            var (w, shell) = Launch(1200, 800);
            var name = shell.State.Project!;
            var file = shell.WorkspaceView.LayoutFile!;
            var explorer = Find(w, "ExplorerColumn").Width;
            Quit(w, shell);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content);

            var (w2, shell2) = Launch(1200, 800, name);
            Assert.Equal(ShellLevel.Workspace, shell2.State.Level);
            Assert.Equal(SupportPanel.None, shell2.State.Panel);
            Assert.Null(shell2.WorkspaceView.Studio);
            Assert.Equal(explorer, Find(w2, "ExplorerColumn").Width, 1);
            Assert.Contains(shell2.WorkspaceView.Support.ConsoleLines, l => l.Contains("corrompido", StringComparison.Ordinal));
            Quit(w2, shell2);
        });
    }

    [Fact]
    public void SizesFromAnotherScreen_FitTheCurrentLimits()
    {
        UiSession.Run(() =>
        {
            var (w, shell) = Launch(1920, 1080);
            var project = shell.Workspace.Project!;
            var name = project.Name;
            var store = new IdeLayoutStore(shell.IdeLayoutFolder, project.Manifest.GameId);
            Quit(w, shell);
            Directory.CreateDirectory(Path.GetDirectoryName(store.FilePath)!);
            File.WriteAllText(store.FilePath, """
                {"Version":1,"Workspace":"Nowhere","ExplorerOpen":true,"SupportOpen":true,"SupportTab":"Console",
                 "Page":"bogus","ExplorerWidth":5000,"SupportWidth":5000,"SupportFraction":9,"CodeFraction":-3}
                """);

            var (w2, shell2) = Launch(1000, 700, name);
            Assert.Equal(WorkspaceTab.Code, shell2.State.Tab);
            Assert.Null(shell2.WorkspaceView.Studio);
            var used = Find(w2, "ExplorerColumn").Width + Find(w2, "SupportColumn").Width;
            Assert.True(used <= 1000 - TextScaleHost.MinLogicalWidth, $"columns use {used}");
            Assert.Equal(IdeLayout.MinCodeFraction, shell2.WorkspaceView.CaptureLayout().CodeFraction);
            Quit(w2, shell2);

            var (w3, shell3) = Launch(840, 1000, name);
            var bottom = Find(w3, "SupportBottom");
            Assert.True(bottom.Bounds.Height <= 1000 - 152 - 120, $"support height {bottom.Bounds.Height}");
            Assert.True(shell3.WorkspaceView.Code.Bounds.Height >= 100);
            Quit(w3, shell3);

            var (w4, shell4) = Launch(320, 640, name);
            Assert.True(Shows(w4, "BottomPanel"));
            Assert.True(shell4.WorkspaceView.Code.Bounds.Height >= 100);
            Quit(w4, shell4);
        });
    }

    [Fact]
    public void BottomSplitter_Resizes_AndRestoreDefaultFromThePalette_ResetsEverything()
    {
        UiSession.Run(() =>
        {
            var (w, shell) = Launch(900, 1200);
            var explorer = Find(w, "ExplorerColumn").Width;
            shell.State.ShowPanel(SupportPanel.Console);
            RunJobs();
            var height = Find(w, "SupportBottom").Height;
            DragBy(w, "SupportBottomSplitter", 0, -100);
            Assert.Equal(height + 100, Find(w, "SupportBottom").Height, 1);
            DragBy(w, "ExplorerSplitter", 50, 0);
            Click(w, "ExplorerButton");

            shell.OpenPalette("Restaurar layout");
            RunJobs();
            var palette = shell.WorkspaceView.Support.Palette;
            palette.Run(Assert.Single(palette.Items, i => i.Title == "Restaurar layout padrão"));
            RunJobs();

            Assert.Equal(SupportPanel.None, shell.State.Panel);
            Assert.True(Shows(w, "ExplorerColumn"));
            Assert.Equal(explorer, Find(w, "ExplorerColumn").Width, 1);
            Assert.Equal(new IdeLayout(), shell.WorkspaceView.CaptureLayout());
            var saved = new IdeLayoutStore(shell.IdeLayoutFolder, shell.Workspace.Project!.Manifest.GameId).Load(out var warning);
            Assert.Null(warning);
            Assert.Equal(new IdeLayout(), saved);
            Quit(w, shell);
        });
    }

    [Fact]
    public void UntouchedDefault_WritesNoFile()
    {
        UiSession.Run(() =>
        {
            var (w, shell) = Launch(1200, 800);
            var file = shell.WorkspaceView.LayoutFile!;
            Quit(w, shell);
            Assert.False(File.Exists(file));
        });
    }

    [Fact]
    public void Splitter_FollowsTheCollapsedSupportColumn()
    {
        UiSession.Run(() =>
        {
            var (w, shell) = Launch(840, 400);
            shell.State.ShowPanel(SupportPanel.Console);
            RunJobs();
            Assert.True(Shows(w, "SupportSplitter"));
            shell.WorkspaceView.SetKeyboardOpen(true);
            RunJobs();
            Assert.False(Shows(w, "SupportColumn"));
            Assert.False(Find(w, "SupportSplitter") is LayoutSplitter { IsVisible: true });
            Quit(w, shell);
        });
    }
}
