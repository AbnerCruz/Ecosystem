using Avalonia;
using System.Numerics;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.VisualTree;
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

                Press(view, "Clip");
                Field(view, "Nome do clip").Text = "porta";
                Field(view, "Duração em segundos").Text = "2";
                Press(view, "Aplicar clip");
                Press(view, "Trilha");
                Field(view, "ID do alvo").Text = "porta";
                Field(view, "Propriedade").Text = "altura";
                Press(view, "Adicionar trilha");
                Assert.Equal(0, view.SelectedTrack);
                // The key at 0 s exists with the track; the second is recorded at the playhead, then edited exactly.
                view.Time = 2;
                Press(view, "Nova chave");
                Assert.Equal(2, view.SelectedKey);
                Field(view, "Componentes numéricos separados por espaço").Text = "10";
                Press(view, "Gravar chave");

                // Direct manipulation: drag the 2 s diamond back to 1.5 s on the timeline.
                var from = view.KeyPoint(0, 2)!.Value;
                var to = view.KeyPoint(0, 1.5)!.Value;
                window.MouseDown(from, MouseButton.Left);
                window.MouseMove(new Point((from.X + to.X) / 2, from.Y));
                window.MouseMove(to);
                window.MouseUp(to, MouseButton.Left);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal(1.5, view.SelectedKey!.Value, 3);
                // ...and back with undo, a single step.
                Press(view, "Desfazer");
                Assert.Equal(10f, Lunet.Content.AnimationClip.Parse(view.Source).Tracks[0].Sample(2).X, 3);
                Assert.True(view.Close());
                window.Close();

                Assert.True(storage.Exists(path));
                var reopened = new AnimationStudioView(storage, path, () => { });
                var again = new Window { Width = 412, Height = 915, Content = reopened };
                again.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Press(reopened, "Clip");
                Assert.Equal("porta", Field(reopened, "Nome do clip").Text);
                again.Close();

                var content = new ContentManager(new DirectoryContentSource(Path.Combine(root, "Content")),
                    new Lunet.Graphics.GraphicsDevice(new Lunet.Graphics.HeadlessGraphicsBackend(), 10, 10));
                var clip = content.LoadAnimationClip(path["Content/".Length..]);
                Assert.Equal(2, clip.Duration, 3);
                Assert.Equal(5f, clip.Tracks.Single().Sample(1).X, 3);
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void Animation_DraggingAKeyOnTheCurveChangesItsValue_AndKeepsItsCurve()
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-anim-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var storage = new StudioAssetWorkspace(root);
                const string path = "Content/Animations/pulo.animation.json";
                storage.WriteText(path, File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures/Studios/pulo.animation.json")));
                var view = new AnimationStudioView(storage, path, () => { });
                var window = new Window { Width = 412, Height = 915, Content = view };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                // Pick the "escala" row on the dope sheet, then drag its 0.75 s key up on the curve.
                var row = view.KeyPoint(1, 0)!.Value;
                window.MouseDown(row + new Point(40, 0), MouseButton.Left);
                window.MouseUp(row + new Point(40, 0), MouseButton.Left);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, view.SelectedTrack);
                var key = view.CurvePoint(1, 0.75)!.Value;
                window.MouseDown(key, MouseButton.Left);
                window.MouseMove(key + new Point(0, -20));
                window.MouseMove(key + new Point(0, -40));
                window.MouseUp(key + new Point(0, -40), MouseButton.Left);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var clip = AnimationClip.Parse(view.Source);
                Assert.True(clip.Tracks[1].Sample(0.75).X > 1.3f);
                Assert.Equal(0.75, view.SelectedKey!.Value, 3);
                var editor = new Lunet.Studio.Animation.TimelineEditor(view.Source);
                Assert.Equal(Lunet.Ease.OutQuad, editor.KeyCurve(1, 0.75).Ease);
                Assert.True(view.Close());
                window.Close();
                Assert.Equal(view.Source, storage.ReadText(path));
            });
        }
        finally { TempDirectory.Delete(root); }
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
        finally { TempDirectory.Delete(root); }
    }

    /// <summary>
    /// The Geometry Studio as a tool (03/12): the tool sheet opens with the actions, the Faces mode puts Extrudir first,
    /// the model's centre stays above the sheet that floats over the view, and a tap there picks the face to extrude.
    /// </summary>
    [Fact]
    public void Geometry_PlaneFaceTapExtrude_SavesEightFaces()
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-geo-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.RunAsync(async () =>
            {
                var storage = new StudioAssetWorkspace(root);
                var path = GeometryStudioView.NewPath(storage);
                var view = new GeometryStudioView(storage, path, () => { });
                var window = new Window { Width = 412, Height = 915, Content = view };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var sheet = view.GetLogicalDescendants().OfType<Lunet.Client.Ui.StudioSheet>().Single();
                Assert.Equal("Ferramentas", sheet.Page);
                Press(view, "Plano");
                Assert.Single(view.Document.Objects);

                view.FaceTab.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal("Ferramentas", sheet.Page);
                var actions = sheet.GetLogicalDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible)
                    .Select(b => AutomationProperties.GetName(b)).Where(n => !string.IsNullOrEmpty(n)).ToList();
                Assert.Equal("Extrudir", actions.First(n => n is not ("Ferramentas" or "Recolher painel" or "Abrir painel")));

                // The point the Android journey taps after Faces opened: a face's centroid, above the sheet.
                Assert.True(view.FaceMode);
                var viewport = view.PreviewViewport;
                var tap = viewport.TranslatePoint(view.FacePoint(), window)!.Value;
                var sheetTop = sheet.TranslatePoint(new Point(0, 0), window)!.Value.Y;
                Assert.True(tap.Y < sheetTop - 48, $"o toque em {tap.Y:0} cai sob o painel (topo em {sheetTop:0})");
                window.MouseDown(tap, MouseButton.Left);
                window.MouseUp(tap, MouseButton.Left);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, view.SelectedFaces);

                Press(view, "Extrudir");
                Assert.True(8 == view.Document.Meshes[0].Faces.Length, string.Join(" | ", view.GetLogicalDescendants().OfType<TextBlock>().Select(t => t.Text).Where(t => t?.Length > 20)));
                Press(view, "Salvar");
                string glb = path[..^GeometryStudioView.Extension.Length] + ".glb";
                for (int i = 0; i < 500 && !(storage.Exists(path) && storage.Exists(glb)); i++) await Task.Delay(10);
                Assert.Equal(8, Lunet.Studio.Geometry.GeometryDocument.Parse(storage.ReadText(path)).Meshes[0].Faces.Length);
                Assert.True(storage.Exists(glb));
                view.Close();
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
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
        finally { TempDirectory.Delete(root); }
    }

    [Fact]
    public void Composition_AddFromResources_EditByAxis_DragInTheViewport_SaveReopen()
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-comp-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var storage = new StudioAssetWorkspace(root);
                CompositionFixture.Write(storage);
                var view = new CompositionStudioView(storage, CompositionFixture.Path, () => { });
                var window = new Window { Width = 412, Height = 915, Content = view };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                int before = view.Editor.Items.Count;

                // Sprite tool → the game's images → a tap adds one, selected.
                Press(view, "Sprite");
                var asset = view.GetLogicalDescendants().OfType<Button>().First(b => b.Name == "CompositionAsset-Textures/heroi.png");
                asset.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal(before + 1, view.Editor.Items.Count);
                var added = view.Selected!;
                Assert.Equal("Textures/heroi.png", view.Editor.Items.Single(i => i.Id == added).Resource);

                // Position by axis (Enter applies).
                var x = view.GetLogicalDescendants().OfType<TextBox>().First(t => t.Name == "CompositionPositionX");
                x.Text = "2";
                x.RaiseEvent(new KeyEventArgs { RoutedEvent = InputElement.KeyDownEvent, Key = Key.Enter });
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal(2, view.Editor.Items.Single(i => i.Id == added).Position.X, 3);

                // Tap on the house selects it; dragging it left moves it in the document (one undoable step).
                var house = view.Editor.Items.Single(i => i.Name == "casa");
                var at = view.Viewport.TranslatePoint(view.PointOf(house.Id)!.Value, window)!.Value;
                window.MouseDown(at, MouseButton.Left);
                window.MouseMove(at - new Point(20, 0));
                window.MouseMove(at - new Point(40, 0));

                window.MouseUp(at - new Point(40, 0), MouseButton.Left);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal(house.Id, view.Selected);
                Assert.True(view.Editor.Items.Single(i => i.Id == house.Id).Position.X < house.Position.X - 0.1f,
                    $"at={at} before={house.Position} after={view.Editor.Items.Single(i => i.Id == house.Id).Position} anchorNow={view.PointOf(house.Id)}");

                Assert.True(view.Close());
                window.Close();
                var saved = new Lunet.Studio.Composition.CompositionEditor(storage.ReadText(CompositionFixture.Path));
                Assert.Equal(before + 1, saved.Items.Count);
                Assert.Equal(2, saved.Items.Single(i => i.Id == added).Position.X, 3);
                Assert.True(saved.Items.Single(i => i.Id == house.Id).Position.X < house.Position.X - 0.1f);
            });
        }
        finally { TempDirectory.Delete(root); }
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
                    if (view is PhysicsStudioView physics) physics.ShowCode(true);   // the JSON is a mode of the viewport Studio
                    if (view is InterfaceStudioView ui) ui.ShowCode(true);           // and of the layout canvas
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
        finally { TempDirectory.Delete(root); }
    }

    /// <summary>
    /// Geometry journey opens via Home → Studios (not the workspace tab bar). Even if WorkspaceView was
    /// constructed earlier, Plano must stay hittable and AddShape must run — workspace chrome stays off the tree.
    /// </summary>
    [Fact]
    public void HomeStudios_OpenGeometry_PlanoAddsObject_WithoutWorkspaceTabBar()
    {
        var root = Directory.CreateTempSubdirectory("lunet-geo-home-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var shell = new Lunet.Client.LunetShell(root);
                var window = new Window { Width = 320, Height = 720, Content = shell };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                // Eager workspace (Report / Game.Log on Android) must not overlay Studios/Geometry.
                _ = shell.WorkspaceView;
                shell.Report("ci");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                var studios = shell.Home.ShowStudios();
                var path = GeometryStudioView.NewPath(studios.Storage);
                var view = studios.OpenGeometry(path);
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();

                Assert.DoesNotContain(window.GetVisualDescendants().OfType<Control>(),
                    c => c.Name == "WorkspaceTabBar" && c.IsEffectivelyVisible);
                var plano = view.GetLogicalDescendants().OfType<Button>()
                    .First(b => b.Name == "GeometryPlane" && AutomationProperties.GetName(b) == "Plano");
                Assert.True(plano.IsEffectivelyVisible);
                Assert.True(plano.Bounds.Width >= 1 && plano.Bounds.Height >= 1);
                Assert.True(view.PreviewViewport.Bounds.Width >= 1 && view.PreviewViewport.Bounds.Height >= 1);

                Press(view, "Plano");
                Assert.Single(view.Document.Objects);
                Assert.Equal("Plano", view.Document.Objects[0].Name);
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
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
                Press(animation, "Clip");
                Field(animation, "Nome do clip").Text = "abrir";
                Press(animation, "Aplicar clip");
                Assert.True(studios.Back(), "Animação");
                Assert.Contains("abrir", storage.ReadText("Content/Animations/v.animation.json"));

                var composition = studios.OpenComposition("Content/Compositions/v.composition.json");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Press(composition, "Grupo");
                Assert.True(studios.Back(), "Composição");
                Assert.Single(new Lunet.Studio.Composition.CompositionEditor(storage.ReadText("Content/Compositions/v.composition.json")).Items);

                var geometry = studios.OpenGeometry("Content/Models/v.geometry.json");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Press(geometry, "Caixa");
                Assert.True(studios.Back(), "Geometria");                 // saves in the background, then closes
                var deadline = DateTime.UtcNow.AddSeconds(10);
                while ((!storage.Exists("Content/Models/v.geometry.json") || !storage.Exists("Content/Models/v.glb")) && DateTime.UtcNow < deadline)
                { Avalonia.Threading.Dispatcher.UIThread.RunJobs(); Thread.Sleep(10); }
                Assert.True(storage.Exists("Content/Models/v.geometry.json"));
                Assert.True(storage.Exists("Content/Models/v.glb"));
                Assert.Contains("\"", storage.ReadText("Content/Models/v.geometry.json"));
                window.Close();
            });
        }
        finally { TempDirectory.Delete(root); }
    }
}
