using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Lunet.Client;
using Lunet.Client.Shell;
using Lunet.Client.Views;
using Lunet.Core;

namespace Lunet.Tests;

/// <summary>
/// Global error banner (usability C): open/save/draft failures stay visible; Salvar cópia preserves the buffer;
/// Fechar dismisses; a failure never closes the IDE.
/// </summary>
public sealed class ErrorBannerTests
{
    private static void Click(Button b)
    {
        b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    private static Button Named(Window w, string name) =>
        w.GetVisualDescendants().OfType<Button>().First(b => b.Name == name);

    private static Control Banner(Window w) =>
        w.GetVisualDescendants().OfType<Control>().First(c => c.Name == "ErrorBanner" && c.IsVisible);

    [Theory]
    [InlineData(320)]
    [InlineData(960)]
    public void OpenProjectFailure_PublishesBannerWithRetry_AndDoesNotCloseIde(double width)
    {
        var root = Directory.CreateTempSubdirectory("lunet-banner-open-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var store = new ProjectStore(root);
                var project = store.Create("Jogo");
                // Corrupt the project so Open throws ProjectException / IO failure.
                File.WriteAllText(Path.Combine(project.Directory, ProjectStore.ManifestFileName), "{não-json");

                var shell = new LunetShell(store, root) { HardwareKeyboard = false };
                var window = new Window { Width = width, Height = 720, Content = shell };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                shell.OpenProject("Jogo");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Assert.Equal(ShellLevel.Home, shell.State.Level);
                Assert.Equal(ShellNotifications.KindOpen, shell.Notifications.Current?.Kind);
                Assert.Equal("Não foi possível abrir o jogo", shell.Notifications.Current?.Title);
                Assert.Contains(shell.Notifications.Current!.Actions, a => a.Label == "Tentar de novo");
                Assert.True(shell.ErrorBanner.IsShowing);
                Assert.NotNull(Banner(window));
                Assert.True(window.IsVisible);

                Click(Named(window, "ErrorBannerClose"));
                Assert.Null(shell.Notifications.Current);
                Assert.False(shell.ErrorBanner.IsShowing);
                Assert.True(window.IsVisible);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void SaveFailure_PublishesBanner_AndSaveCopyWritesBufferWithoutLosingEditor()
    {
        var root = Directory.CreateTempSubdirectory("lunet-banner-save-").FullName;
        try
        {
            var project = new ProjectStore(root).Create("Game");
            var draftRoot = Path.Combine(root, ".lunet", "drafts");
            var file = project.Manifest.EntryPoint;
            var previous = project.ReadText(file);
            project.WriteText(file, "// edição externa");
            var journal = new AutosaveJournal(project, draftRoot);
            Assert.Throws<IOException>(() => journal.SaveVerified(file, previous, "// meu rascunho"));

            UiSession.Run(() =>
            {
                var shell = new LunetShell(root) { HardwareKeyboard = false };
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.OpenProject("Game");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var editor = shell.WorkspaceView.Code;
                Assert.Equal("// meu rascunho", editor.Surface.Text);
                Assert.False(editor.Save());

                Assert.Equal(ShellNotifications.KindSave, shell.Notifications.Current?.Kind);
                Assert.Equal("Não foi possível salvar", shell.Notifications.Current?.Title);
                Assert.Contains(shell.Notifications.Current!.Actions, a => a.Label == "Salvar cópia…");
                Assert.True(shell.ErrorBanner.IsShowing);
                Assert.Equal(ShellLevel.Workspace, shell.State.Level);
                Assert.True(window.IsVisible);

                var kept = editor.Surface.Text;
                var open = editor.OpenPath;
                shell.ErrorBanner.Rebuild(); // ensure the action row is built after the failure publish
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Name == "ErrorBannerSaveCopy");
                Click(Named(window, "ErrorBannerSaveCopy"));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Assert.Equal(kept, editor.Surface.Text);
                Assert.Equal(open, editor.OpenPath);
                Assert.Null(shell.Notifications.Current);
                Assert.Equal("// edição externa", project.ReadText(file));

                var copies = Directory.GetFiles(shell.SafetyCopiesPath, "*", SearchOption.AllDirectories);
                Assert.Contains(copies, c => File.ReadAllText(c) == "// meu rascunho");
                Assert.True(window.IsVisible);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void DraftRecoveryFailure_PublishesBanner_AndCloseRemovesIt()
    {
        var root = Directory.CreateTempSubdirectory("lunet-banner-draft-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var store = new ProjectStore(root);
                var project = store.Create("Game");
                var shell = new LunetShell(store, root) { HardwareKeyboard = false };
                var window = new Window { Width = 412, Height = 720, Content = shell };
                window.Show();
                shell.OpenProject("Game");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var file = project.Manifest.EntryPoint;
                if (OperatingSystem.IsWindows())
                {
                    // Windows CI: exercise the same banner path the editor uses when ReadBuffer throws.
                    shell.ReportError(
                        ShellNotifications.KindDraft,
                        "Não foi possível recuperar o rascunho",
                        file + ": acesso negado (teste)",
                        new ShellNotificationAction("Tentar de novo", () => { }, "ErrorBannerRetryDraft"));
                }
                else
                {
                    static string Key(string value) =>
                        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)))[..24];
                    var journalDir = Path.Combine(shell.RecoveryPath, Key(project.Manifest.GameId + "\n" + project.Files.Location));
                    var bufferPath = Path.Combine(journalDir, Key(file) + ".buf");
                    Directory.CreateDirectory(journalDir);
                    File.WriteAllText(bufferPath, "rascunho-ilegivel");
                    File.SetUnixFileMode(bufferPath, UnixFileMode.None); // ReadAllText → UnauthorizedAccessException
                    shell.WorkspaceView.Code.Load(file);
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    try { File.SetUnixFileMode(bufferPath, UnixFileMode.UserRead | UnixFileMode.UserWrite); }
                    catch (IOException) { /* cleanup best-effort */ }
                }

                Assert.Equal(ShellNotifications.KindDraft, shell.Notifications.Current?.Kind);
                Assert.Equal("Não foi possível recuperar o rascunho", shell.Notifications.Current?.Title);
                Assert.True(shell.ErrorBanner.IsShowing);
                Assert.Equal(ShellLevel.Workspace, shell.State.Level);
                Assert.True(window.IsVisible);
                Assert.Contains(window.GetVisualDescendants().OfType<Button>(), b => b.Name == "ErrorBannerClose");

                Click(Named(window, "ErrorBannerClose"));
                Assert.Null(shell.Notifications.Current);
                Assert.False(shell.ErrorBanner.IsShowing);
                Assert.True(window.IsVisible);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void SaveSafetyCopy_CanTargetExplicitPath_AndKeepsBuffer()
    {
        var root = Directory.CreateTempSubdirectory("lunet-banner-copy-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root) { HardwareKeyboard = false };
                var window = new Window { Width = 412, Height = 720, Content = shell };
                window.Show();
                shell.CreateProject();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var editor = shell.WorkspaceView.Code;
                editor.Surface.Text = "// buffer vivo";
                var dest = Path.Combine(root, "copia-explicita.cs");
                Assert.Equal(dest, editor.SaveSafetyCopy(dest));
                Assert.Equal("// buffer vivo", File.ReadAllText(dest));
                Assert.Equal("// buffer vivo", editor.Surface.Text);
                Assert.Equal("Game.cs", editor.OpenPath);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }
}
