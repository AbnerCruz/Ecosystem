using System.Numerics;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Lunet.Client.Views;
using Lunet.Content;
using Lunet.Core;

namespace Lunet.Tests;

/// <summary>
/// LUNET-548: authoring journeys through the Studio screens themselves (not only their models): create, edit, save,
/// reopen, and the game reads the saved file through ContentManager.
/// </summary>
public sealed class StudioJourneyTests
{
    private static TextBox Field(Control view, string placeholder) =>
        view.GetLogicalDescendants().OfType<TextBox>().First(t => t.PlaceholderText == placeholder);

    private static void Press(Control view, string label)
    {
        view.GetLogicalDescendants().OfType<Button>().First(b => AutomationProperties.GetName(b) == label)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
    }

    [Fact]
    public void Animation_CreateEditSaveReopen_AndTheGameSamplesIt()
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-anim-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var storage = new StudioAssetWorkspace(root);
                var path = AnimationStudioView.NewPath(storage);
                var view = new AnimationStudioView(storage, path, () => { });
                var window = new Window { Width = 412, Height = 915, Content = view };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Field(view, "Nome do clip").Text = "porta";
                Field(view, "Duração em segundos").Text = "2";
                Press(view, "Aplicar clip");
                Field(view, "ID do alvo").Text = "porta";
                Field(view, "Propriedade").Text = "altura";
                Press(view, "Adicionar trilha");
                Field(view, "Tempo da chave em segundos").Text = "0";
                Field(view, "Componentes numéricos separados por espaço").Text = "0";
                Press(view, "Gravar chave");
                Field(view, "Tempo da chave em segundos").Text = "2";
                Field(view, "Componentes numéricos separados por espaço").Text = "10";
                Press(view, "Gravar chave");
                Assert.True(view.Close());
                window.Close();

                Assert.True(storage.Exists(path));
                var reopened = new AnimationStudioView(storage, path, () => { });
                var again = new Window { Width = 412, Height = 915, Content = reopened };
                again.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal("porta", Field(reopened, "Nome do clip").Text);
                again.Close();

                var content = new ContentManager(new DirectoryContentSource(Path.Combine(root, "Content")),
                    new Lunet.Graphics.GraphicsDevice(new Lunet.Graphics.HeadlessGraphicsBackend(), 10, 10));
                var clip = content.LoadAnimationClip(path["Content/".Length..]);
                Assert.Equal(2, clip.Duration, 3);
                Assert.Equal(5f, clip.Tracks.Single().Sample(1).X, 3);
            });
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Modules_AddPartAssembleExport_AndTheSpriteReopens()
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-mod-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.RunAsync(async () =>
            {
                var storage = new StudioAssetWorkspace(root);
                var body = Lunet.Studio.SpriteDocument.Create(32);
                storage.WriteText("Content/Sprites/corpo.sprite.json", body.ToJson());
                var path = ModuleStudioView.NewPath(storage);
                var view = new ModuleStudioView(storage, path, () => { }, null);
                var window = new Window { Width = 412, Height = 915, Content = view };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var parts = view.GetLogicalDescendants().OfType<ComboBox>().First(c => c.PlaceholderText == "Sprite fonte");
                parts.SelectedItem = "Sprites/corpo.sprite.json";
                Press(view, "Adicionar peça");
                Press(view, "Montar");
                var status = view.GetLogicalDescendants().OfType<TextBlock>();
                for (var i = 0; i < 500 && !status.Any(t => t.Text?.Contains("quadro(s)") == true); i++) await Task.Delay(10);
                Assert.Contains(status, t => t.Text?.Contains("quadro(s)") == true);
                Press(view, "Exportar sprite");
                var exported = path[..^ProjectAssetCatalog.ModuleExtension.Length] + "-montado.sprite.json";
                Assert.True(storage.Exists(exported), string.Join(" | ", status.Select(t => t.Text)));
                Assert.True(storage.Exists(path));
                var sprite = Lunet.Studio.SpriteDocument.Parse(storage.ReadText(exported));
                Assert.Equal(32, sprite.Width);
                Assert.NotEmpty(sprite.Frames);
                Assert.True(view.Close());
                window.Close();

                var reopened = new ModuleStudioView(storage, path, () => { }, null);
                Assert.Contains("corpo", reopened.GetLogicalDescendants().OfType<AvaloniaEdit.TextEditor>().Single().Text);
            });
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Atlas_AddPackExport_AndTheGameLoadsTheRegions()
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-atlas-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.RunAsync(async () =>
            {
                var storage = new StudioAssetWorkspace(root);
                storage.WriteBytes("Content/Textures/a.png", Lunet.Client.Shell.PngEncoder.Rgba(8, 8, Enumerable.Repeat((byte)255, 8 * 8 * 4).ToArray()));
                storage.WriteBytes("Content/Textures/b.png", Lunet.Client.Shell.PngEncoder.Rgba(4, 6, Enumerable.Repeat((byte)128, 4 * 6 * 4).ToArray()));
                var path = AtlasStudioView.NewPath(storage);
                var view = new AtlasStudioView(storage, path, () => { });
                var window = new Window { Width = 412, Height = 915, Content = view };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var images = view.GetLogicalDescendants().OfType<ComboBox>().First(c => c.PlaceholderText == "Imagem PNG");
                images.SelectedItem = "Textures/a.png";
                Press(view, "Adicionar imagem");
                images.SelectedItem = "Textures/b.png";
                Press(view, "Adicionar imagem");
                Press(view, "Empacotar");
                var status = view.GetLogicalDescendants().OfType<TextBlock>();
                for (var i = 0; i < 500 && !status.Any(t => t.Text?.Contains("prontas para exportar") == true); i++) await Task.Delay(10);
                Press(view, "Exportar páginas");
                var stem = path[..^ProjectAssetCatalog.AtlasPackingExtension.Length];
                Assert.True(storage.Exists(stem + ".atlas-set.json"), string.Join(" | ", status.Select(t => t.Text)));
                Assert.True(view.Close());
                window.Close();

                var content = new ContentManager(new DirectoryContentSource(Path.Combine(root, "Content")),
                    new Lunet.Graphics.GraphicsDevice(new Lunet.Graphics.HeadlessGraphicsBackend(), 10, 10));
                var pages = content.LoadAtlasPages(stem["Content/".Length..] + ".atlas-set.json");
                Assert.Equal(2, pages.Sum(p => p.Count));
            });
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Composition_InstanceMoveSaveReopen_KeepsThePlacement()
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-comp-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var storage = new StudioAssetWorkspace(root);
                storage.WriteBytes("Content/Sprites/arvore.png", Lunet.Client.Shell.PngEncoder.Rgba(4, 4, Enumerable.Repeat((byte)200, 64).ToArray()));
                var path = CompositionStudioView.NewPath(storage);
                var view = new CompositionStudioView(storage, path, () => { });
                var window = new Window { Width = 412, Height = 915, Content = view };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var assets = view.GetLogicalDescendants().OfType<ComboBox>().First(c => c.PlaceholderText == "Recurso Content");
                assets.SelectedItem = assets.Items.Cast<object>().First(a => a.ToString()!.Contains("arvore"));
                Press(view, "Instanciar");
                Field(view, "Posição X Y Z").Text = "3 0 -2";
                Press(view, "Aplicar instância");
                Assert.True(view.Close());
                window.Close();

                var saved = new Lunet.Studio.Composition.CompositionEditor(storage.ReadText(path));
                var node = Assert.Single(saved.Items);
                Assert.Contains("arvore", node.Resource);
                Assert.Equal(new Vector3(3, 0, -2), node.Position);

                var reopened = new CompositionStudioView(storage, path, () => { });
                var again = new Window { Width = 412, Height = 915, Content = reopened };
                again.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Single(reopened.GetLogicalDescendants().OfType<ComboBox>().First(c => c.PlaceholderText == "Instância").Items);
                again.Close();
            });
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void SystemBack_FromEveryStudioWithASource_SavesTheEdit()
    {
        var root = Directory.CreateTempSubdirectory("lunet-back-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var shell = new Lunet.Client.LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var studios = shell.Home.ShowStudios();
                var storage = studios.Storage;
                var opened = new (string Name, Func<Control> Open, string Path)[]
                {
                    ("Atlas", () => studios.OpenAtlas("Content/Atlases/v.atlaspack.json"), "Content/Atlases/v.atlaspack.json"),
                    ("Peças", () => studios.OpenModule("Content/Modules/v.modules.json"), "Content/Modules/v.modules.json"),
                    ("Física", () => studios.OpenPhysics("Content/Physics/v.physics.json"), "Content/Physics/v.physics.json"),
                    ("Interface", () => studios.OpenInterface("Content/Interface/v.interface.json"), "Content/Interface/v.interface.json"),
                    ("Shader", () => studios.OpenShader("Content/Shaders/v.wgsl"), "Content/Shaders/v.wgsl"),
                    ("Vetor", () => studios.OpenVector("Content/Vectors/v.svg"), "Content/Vectors/v.svg"),
                };
                foreach (var (name, open, path) in opened)
                {
                    var view = open();
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    var editor = view.GetLogicalDescendants().OfType<AvaloniaEdit.TextEditor>().First();
                    var edited = editor.Text.TrimEnd() + "\n\n";
                    editor.Text = edited;
                    var back = studios.Back();                          // the system Back
                    Assert.True(back, name + ": " + string.Join(" | ", view.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).Where(t => !string.IsNullOrEmpty(t))) + " :: " + editor.Text);
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    Assert.True(storage.Exists(path), name);
                    Assert.Equal(edited, storage.ReadText(path));
                }
                window.Close();
            });
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void SystemBack_FromTheFormStudios_SavesTheEdit()
    {
        var root = Directory.CreateTempSubdirectory("lunet-back-forms-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var shell = new Lunet.Client.LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var studios = shell.Home.ShowStudios();
                var storage = studios.Storage;

                var animation = studios.OpenAnimation("Content/Animations/v.animation.json");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Field(animation, "Nome do clip").Text = "abrir";
                Press(animation, "Aplicar clip");
                Assert.True(studios.Back(), "Animação");
                Assert.Contains("abrir", storage.ReadText("Content/Animations/v.animation.json"));

                var composition = studios.OpenComposition("Content/Compositions/v.composition.json");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Press(composition, "Adicionar grupo");
                Assert.True(studios.Back(), "Composição");
                Assert.Single(new Lunet.Studio.Composition.CompositionEditor(storage.ReadText("Content/Compositions/v.composition.json")).Items);

                var geometry = studios.OpenGeometry("Content/Models/v.geometry.json");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Press(geometry, "Caixa");
                Assert.True(studios.Back(), "Geometria");                 // saves in the background, then closes
                var deadline = DateTime.UtcNow.AddSeconds(10);
                // The bundle writes the source and the GLB one after the other, in the background: wait for both.
                while (!(storage.Exists("Content/Models/v.geometry.json") && storage.Exists("Content/Models/v.glb")) && DateTime.UtcNow < deadline)
                { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
                Assert.True(storage.Exists("Content/Models/v.geometry.json"));
                Assert.True(storage.Exists("Content/Models/v.glb"));
                Assert.Contains("\"", storage.ReadText("Content/Models/v.geometry.json"));
                window.Close();
            });
        }
        finally { Directory.Delete(root, true); }
    }
}
