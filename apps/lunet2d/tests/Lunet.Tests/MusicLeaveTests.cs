using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Lunet.Core;
using Lunet.Studio.Music;
using Lunet.Client;
using Lunet.Client.Views;

namespace Lunet.Tests;

/// <summary>UX07: leaving the music studio by any route (not only its Close) stops a preview still rendering.</summary>
public sealed class MusicLeaveTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LeavingTheStudioWhileThePreviewRenders_PlaysNothingAfterwards(bool filePlayback)
    {
        var root = Directory.CreateTempSubdirectory("lunet-music-leave-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var played = 0;
                var shell = new LunetShell(root) { PlaySound = _ => played++, StopSound = () => { } };
                if (filePlayback)
                {
                    shell.TryPlayPreparedWav = path =>
                    {
                        Assert.True(File.Exists(path));
                        played++;
                        File.Delete(path);
                        return true;
                    };
                    shell.PlaySound = null;
                }
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                shell.CreateProject();
                var path = Path.Combine(shell.Workspace.Project!.Directory, "Assets", "tema.song.json");
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                var music = new MusicStudioView(shell, path, () => { });
                var host = new Window { Width = 412, Height = 915, Content = music };
                host.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var stayed = music.PlaySong();                       // control: staying, it plays
                Wait(stayed);
                Assert.Equal(1, played);

                var left = music.PlaySong();
                host.Content = null;                                  // another destination took the screen
                Wait(left);
                Assert.Equal(1, played);                              // nothing plays over the next screen
                host.Close(); window.Close();
            });
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void CancellingLongSaveKeepsTheSourceAndPreviousWav()
    {
        var root = Directory.CreateTempSubdirectory("lunet-music-cancel-").FullName;
        try
        {
            UiSession.RunAsync(async () =>
            {
                const string source = "Content/Audio/tema.song.json";
                const string output = "Content/Audio/tema.wav";
                var storage = new StudioAssetWorkspace(root);
                var song = MusicSong.Empty("Arranjo");
                song.Order = Enumerable.Repeat(0, 100).ToList();
                string original = song.ToJson();
                byte[] previousWav = new MusicRenderer().RenderWav(MusicSong.Empty("Anterior"));
                storage.WriteBundle((source, System.Text.Encoding.UTF8.GetBytes(original)), (output, previousWav));

                bool closed = false;
                var music = new MusicStudioView(new LunetShell(root), source, () => closed = true, storage);
                var window = new Window { Width = 412, Height = 915, Content = music };
                window.Show();
                try
                {
                    music.Toggle(0, 0, first: true);
                    var save = music.CloseAsync();
                    var cancel = music.GetVisualDescendants().OfType<Button>().Single(button => button.Name == "CancelMusicExport");
                    cancel.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    await save;
                    Assert.False(closed);
                    Assert.Single(music.Song.Patterns[0].Notes);
                    Assert.Equal(original, storage.ReadText(source));
                    Assert.Equal(previousWav, storage.ReadBytes(output));
                }
                finally { window.Close(); }
            });
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void MusicTransportKeepsLabelsInsideTheButtonsAt320Dip()
    {
        var root = Directory.CreateTempSubdirectory("lunet-music-compact-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var music = new MusicStudioView(new LunetShell(root), "Content/Audio/tema.song.json",
                    () => { }, new StudioAssetWorkspace(root));
                var window = new Window { Width = 320, Height = 640, Content = music };
                window.Show();
                try
                {
                    window.UpdateLayout();
                    var names = new[] { "PlayPattern", "PlaySong", "StopMusic" };
                    var actions = music.GetVisualDescendants().OfType<Button>().Where(b => names.Contains(b.Name)).ToArray();
                    Assert.Equal(3, actions.Length);
                    foreach (var action in actions)
                    {
                        var label = action.GetVisualDescendants().OfType<TextBlock>().Single();
                        var start = label.TranslatePoint(default, action)!.Value;
                        Assert.True(start.X >= 0 && start.X + label.Bounds.Width <= action.Bounds.Width + 0.01,
                            $"Rótulo {label.Text} fora do botão: x={start.X}, texto={label.Bounds.Width}, botão={action.Bounds.Width}.");
                        Assert.True(action.Bounds.Height >= 48);
                    }
                }
                finally { window.Close(); }
            });
        }
        finally { Directory.Delete(root, true); }
    }

    private static void Wait(Task task)
    {
        var until = DateTime.UtcNow.AddSeconds(30);
        while (!task.IsCompleted && DateTime.UtcNow < until) { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); Thread.Sleep(5); }
        Assert.True(task.IsCompleted);
    }
}
