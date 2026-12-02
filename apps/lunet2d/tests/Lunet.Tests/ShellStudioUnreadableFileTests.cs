using Avalonia.Controls;
using Avalonia.LogicalTree;
using Lunet.Client.Views;
namespace Lunet.Tests;
/// <summary>The shell Studios open an unreadable file (newer version) without throwing, and Back never overwrites it.</summary>
public sealed class ShellStudioUnreadableFileTests
{
    [Fact]
    public void EveryShellStudio_OpensAnUnreadableFile_AndBackPreservesIt()
    {
        var root = Directory.CreateTempSubdirectory("lunet-shell-future-").FullName;
        UiSession.Run(() =>
        {
            var shell = new Lunet.Client.LunetShell(root);
            var window = new Window { Width = 412, Height = 915, Content = shell };
            window.Show(); Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var studios = shell.Home.ShowStudios();
            var storage = studios.Storage;
            var results = new List<string>();
            void Check(string name, string path, string content, Func<Control> open)
            {
                storage.WriteText(path, content);
                try
                {
                    open(); Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    var back = studios.Back(); Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    results.Add($"{name}: back={back} unchanged={storage.ReadText(path) == content} report={shell.LastReport}");
                    if (!back) { studios.Back(); }
                }
                catch (Exception e) { results.Add($"{name}: THROW {e.GetType().Name}: {e.Message.Split('\n')[0]} unchanged={storage.ReadText(path) == content}"); }
            }
            Check("Sprite", "Content/Textures/f.sprite.json", """{"version":99,"width":16,"height":16,"frames":[]}""", () => studios.OpenSprite("Content/Textures/f.sprite.json"));
            Check("Mapa", "Content/Data/f.tilemap.json", """{"version":99,"texture":"x.png","width":2,"height":2,"tileWidth":8,"tileHeight":8,"layers":[]}""", () => studios.OpenMap("Content/Data/f.tilemap.json"));
            Check("Partículas", "Content/Effects/f.particles.json", """{"version":99}""", () => studios.OpenParticles("Content/Effects/f.particles.json"));
            Check("Som", "Content/Audio/f.sfx.json", """{"version":99}""", () => studios.OpenSound("Content/Audio/f.sfx.json"));
            Check("Música", "Content/Audio/f.song.json", """{"version":99}""", () => studios.OpenMusic("Content/Audio/f.song.json"));
            Check("Dados", "Content/Data/f.json", """{"version":99}""", () => studios.OpenData("Content/Data/f.json"));
            Check("Paleta", "Assets/f.palette.json", """{"version":99}""", () => studios.OpenPalette("Assets/f.palette.json"));
            Assert.All(results, r => Assert.Contains("back=True unchanged=True", r));
            window.Close();
        });
    }
}
