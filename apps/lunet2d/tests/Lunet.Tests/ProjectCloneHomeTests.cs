using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Lunet.Client;
using Lunet.Client.Shell;
using Lunet.Client.Views;
using Lunet.Core;
using Lunet.Git;

namespace Lunet.Tests;

/// <summary>
/// Home → Clonar do Git…: serviço compartilhado + casca. Headless only — not DEVICE (ADD-0035).
/// </summary>
public sealed class ProjectCloneHomeTests
{
    private static T Wait<T>(Task<T> task)
    {
        while (!task.IsCompleted) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        return task.GetAwaiter().GetResult();
    }

    private static void Wait(Task task)
    {
        while (!task.IsCompleted) Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        task.GetAwaiter().GetResult();
    }

    private static string Dir(string root, string name)
    {
        var path = Path.Combine(root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private static void Git(string dir, params string[] arguments)
    {
        var start = new ProcessStartInfo("git") { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        start.Environment["GIT_CONFIG_GLOBAL"] = "/dev/null";
        start.Environment["GIT_CONFIG_SYSTEM"] = "/dev/null";
        start.Environment["GIT_AUTHOR_NAME"] = "Ana";
        start.Environment["GIT_AUTHOR_EMAIL"] = "ana@example.com";
        start.Environment["GIT_COMMITTER_NAME"] = "Ana";
        start.Environment["GIT_COMMITTER_EMAIL"] = "ana@example.com";
        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException($"git {string.Join(' ', arguments)} falhou: {error}");
    }

    /// <summary>Bare remoto com um projeto Lunet mínimo (lunet.json + Game.cs).</summary>
    private static string SeedLunetBare(string root, string projectName = "jogo-remoto")
    {
        var seed = Dir(root, "seed");
        Git(seed, "init", "-q", "-b", "main");
        var store = new ProjectStore(seed);
        store.Create(projectName, ProjectTemplate.Blank, "landscape");
        // Move contents to seed root so clone lands as a Lunet project root.
        var nested = Path.Combine(seed, projectName);
        foreach (var entry in Directory.EnumerateFileSystemEntries(nested))
        {
            var name = Path.GetFileName(entry);
            var dest = Path.Combine(seed, name);
            if (Directory.Exists(entry)) Directory.Move(entry, dest);
            else File.Move(entry, dest);
        }
        Directory.Delete(nested, recursive: true);

        Git(seed, "add", "-A");
        Git(seed, "commit", "-q", "-m", "projeto lunet");
        var bare = Dir(root, "remoto.git");
        Git(bare, "init", "-q", "--bare", "-b", "main");
        Git(seed, "push", "-q", bare, "main");
        return bare;
    }

    [Fact]
    public void CloneOk_OpensTheProject()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-clone-ok-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var bare = SeedLunetBare(root);
            UiSession.Run(() =>
            {
                var projects = Dir(root, "jogos");
                var shell = new LunetShell(projects) { GitTransport = (_, _) => new ProcessGitTransport(bare) };
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();

                shell.Home.ShowClone();
                Assert.NotNull(shell.Home.Sheet);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var url = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "CloneUrl");
                url.Text = "https://example.com/ana/jogo-remoto.git";
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var start = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "CloneStart");
                start.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                // Drain UI + clone task.
                for (var i = 0; i < 3000 && shell.State.Level != ShellLevel.Workspace; i++)
                {
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    Thread.Sleep(10);
                }

                Assert.Equal(ShellLevel.Workspace, shell.State.Level);
                Assert.Equal("jogo-remoto", shell.State.Project);
                Assert.True(File.Exists(Path.Combine(projects, "jogo-remoto", ProjectStore.ManifestFileName)));
                window.Close();
            });
        }
        finally
        {
            foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public async Task ExistingDestination_IsRefused()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-clone-exists-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var bare = SeedLunetBare(root);
            var projects = Dir(root, "jogos");
            Directory.CreateDirectory(Path.Combine(projects, "jogo-remoto"));

            var ex = Assert.Throws<ProjectException>(() =>
                ProjectCloneService.ResolveTarget(projects, "https://example.com/ana/jogo-remoto.git", null));
            Assert.Contains("Já existe", ex.Message);

            // Service path also refuses before touching the transport.
            await Assert.ThrowsAsync<ProjectException>(async () =>
                await ProjectCloneService.CloneAsync(
                    "https://example.com/ana/jogo-remoto.git",
                    projects,
                    null,
                    new GitAccount(),
                    (_, _) => new ProcessGitTransport(bare),
                    cancellation: TestContext.Current.CancellationToken));
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void InvalidUrl_ShowsError()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-clone-url-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.Home.ShowClone();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var url = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "CloneUrl");
                url.Text = "git@github.com:ana/jogo.git"; // SSH — not supported
                window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "CloneStart")
                    .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var error = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "CloneError");
                Assert.True(error.IsVisible);
                Assert.Contains("URL inválida", error.Text, StringComparison.OrdinalIgnoreCase);
                Assert.Equal(ShellNotifications.KindClone, shell.Notifications.Current?.Kind);
                Assert.Equal("Não foi possível clonar", shell.Notifications.Current?.Title);
                Assert.Contains("URL inválida", shell.Notifications.Current!.Detail, StringComparison.OrdinalIgnoreCase);
                Assert.True(shell.ErrorBanner.IsShowing);
                Assert.Null(shell.State.Project);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public async Task Cancel_CleansPartialFolder()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-clone-cancel-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var bare = SeedLunetBare(root);
            var projects = Dir(root, "jogos");
            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            IGitTransport Slow(string _, GitAccount __) => new GatedGitTransport(new ProcessGitTransport(bare), started, gate);

            using var cts = new CancellationTokenSource();
            var clone = ProjectCloneService.CloneAsync(
                "https://example.com/ana/jogo-remoto.git",
                projects,
                "parcial",
                new GitAccount(),
                Slow,
                cancellation: cts.Token);

            await started.Task.WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);
            // Pasta parcial já pode existir (Init); cancelamos antes do fetch terminar.
            cts.Cancel();
            gate.TrySetResult();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await clone);
            Assert.False(Directory.Exists(Path.Combine(projects, "parcial")));
        }
        finally
        {
            foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public void ShellClone_OpensProject_WithLocalBare()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-clone-shell-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var bare = SeedLunetBare(root, "meu-jogo");
            UiSession.Run(() =>
            {
                var projects = Dir(root, "jogos");
                var shell = new LunetShell(projects) { GitTransport = (_, _) => new ProcessGitTransport(bare) };
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();

                var result = Wait(shell.CloneProjectAsync("https://example.com/x/meu-jogo.git"));
                Assert.Equal("meu-jogo", result.ProjectName);
                Assert.False(result.InstalledIntoChosenFolder);
                Assert.Equal(ShellLevel.Workspace, shell.State.Level);
                Assert.Equal("meu-jogo", shell.State.Project);
                window.Close();
            });
        }
        finally
        {
            foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public void SafStore_ClonesViaStaging_InstallsAndOpens()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-clone-saf-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var bare = SeedLunetBare(root, "saf-jogo");
            var diskApp = Dir(root, "internal");
            var chosen = Dir(root, "chosen");
            var safStore = new ProjectStore(new SafFolder(new DiskProjectFiles(chosen)));
            UiSession.Run(() =>
            {
                var shell = new LunetShell(safStore, diskApp) { GitTransport = (_, _) => new ProcessGitTransport(bare) };
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                Assert.True(ProjectCloneService.IsSafStore(shell.Workspace.Store.Root));

                shell.Home.ShowClone();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var hint = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "CloneDestinationHint");
                Assert.Contains("sem caminho de disco", hint.Text, StringComparison.OrdinalIgnoreCase);

                var result = Wait(shell.CloneProjectAsync("https://example.com/x/saf-jogo.git"));
                Assert.Equal("saf-jogo", result.ProjectName);
                Assert.True(result.InstalledIntoChosenFolder);
                Assert.Equal(ShellLevel.Workspace, shell.State.Level);
                Assert.Equal("saf-jogo", shell.State.Project);
                Assert.True(safStore.Root.FileExists("saf-jogo/" + ProjectStore.ManifestFileName));
                // Staging cleaned after install.
                var staging = Path.Combine(diskApp, ".lunet", "clone-staging");
                Assert.True(!Directory.Exists(staging) || !Directory.EnumerateFileSystemEntries(staging).Any());
                window.Close();
            });
        }
        finally
        {
            foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            TempDirectory.Delete(root);
        }
    }

    [Fact]
    public void SafStore_ExistingName_ShowsFormAndBannerError()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-clone-saf-exists-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var diskApp = Dir(root, "internal");
            var chosen = Dir(root, "chosen");
            var safStore = new ProjectStore(new SafFolder(new DiskProjectFiles(chosen)));
            safStore.Create("ocupado", ProjectTemplate.Blank, "landscape");
            UiSession.Run(() =>
            {
                var shell = new LunetShell(safStore, diskApp);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.Home.ShowClone();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "CloneUrl").Text =
                    "https://example.com/x/ocupado.git";
                window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "CloneStart")
                    .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                for (var i = 0; i < 3000; i++)
                {
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    if (shell.Notifications.Current?.Kind == ShellNotifications.KindClone) break;
                    Thread.Sleep(10);
                }

                var error = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "CloneError");
                Assert.True(error.IsVisible);
                Assert.Contains("Já existe", error.Text);
                Assert.Equal(ShellNotifications.KindClone, shell.Notifications.Current?.Kind);
                Assert.Contains("Já existe", shell.Notifications.Current!.Detail);
                Assert.True(shell.ErrorBanner.IsShowing);
                Assert.Equal(ShellLevel.Home, shell.State.Level);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void UnexpectedFailure_ShowsFormAndBanner_AndCancelDoesNotRaiseBanner()
    {
        var root = Path.Combine(Path.GetTempPath(), "lunet-clone-unexpected-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root) { GitTransport = (_, _) => throw new InvalidOperationException("falha inesperada") };
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.Home.ShowClone();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var url = window.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "CloneUrl");
                var start = window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "CloneStart");
                var error = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "CloneError");
                void Click(Button b) => b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                void Until(Func<bool> done)
                {
                    for (var i = 0; i < 3000 && !done(); i++) { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
                    Assert.True(done());
                }

                url.Text = "ftp://example.com/jogo.git";
                Click(start);
                Assert.Contains("URL inválida", shell.Notifications.Current!.Detail);

                url.Text = "https://example.com/x/jogo.git";
                Click(start);
                Until(() => error.IsVisible && url.IsEnabled);
                Assert.Contains("falha inesperada", error.Text);
                Assert.Equal(error.Text, shell.Notifications.Current?.Detail);

                shell.Notifications.Dismiss();
                var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                shell.GitTransport = (_, _) => new GatedGitTransport(new ProcessGitTransport(root), started, gate);
                Click(start);
                Until(() => started.Task.IsCompleted);
                Click(window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "CloneCancel"));
                Until(() => error.IsVisible && url.IsEnabled);
                Assert.Equal("Clone cancelado.", error.Text);
                Assert.Null(shell.Notifications.Current);
                Assert.False(Directory.Exists(Path.Combine(root, "jogo")));
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    /// <summary>SAF-like storage: real bytes on disk, but <see cref="IProjectFiles.LocalDirectory"/> is null.</summary>
    private sealed class SafFolder(DiskProjectFiles disk) : IProjectFiles
    {
        public string Location => "provider:" + disk.Location;
        public string? LocalDirectory => null;
        public IReadOnlyList<ProjectFileEntry> List(string folder) => disk.List(folder);
        public bool FileExists(string path) => disk.FileExists(path);
        public bool DirectoryExists(string path) => disk.DirectoryExists(path);
        public byte[] Read(string path) => disk.Read(path);
        public void Write(string path, byte[] bytes) => disk.Write(path, bytes);
        public void CreateDirectory(string path) => disk.CreateDirectory(path);
        public void Move(string from, string to) => disk.Move(from, to);
        public void Delete(string path) => disk.Delete(path);
        public IProjectFiles Sub(string folder) => new SafFolder((DiskProjectFiles)disk.Sub(folder));
    }

    /// <summary>Atrasa o advertise até o teste liberar o gate — permite cancelar no meio.</summary>
    private sealed class GatedGitTransport(
        IGitTransport inner,
        TaskCompletionSource started,
        TaskCompletionSource gate) : IGitTransport
    {
        public async Task<byte[]> AdvertiseAsync(string service, CancellationToken cancellation)
        {
            started.TrySetResult();
            await gate.Task.WaitAsync(cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            return await inner.AdvertiseAsync(service, cancellation).ConfigureAwait(false);
        }

        public Task<byte[]> RpcAsync(string service, byte[] request, CancellationToken cancellation) =>
            inner.RpcAsync(service, request, cancellation);
    }
}
