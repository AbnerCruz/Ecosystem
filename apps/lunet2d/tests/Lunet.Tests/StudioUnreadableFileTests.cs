using Avalonia.Controls;
using Lunet.Client.Views;
using Lunet.Core;

namespace Lunet.Tests;

/// <summary>
/// A file this Lunet cannot read (written by a newer version, or damaged) opens as a notice in every Studio, never as
/// a crash, and closing the Studio never overwrites it. Found by probing: Animation, Composition and Geometry threw
/// from their constructors.
/// </summary>
public sealed class StudioUnreadableFileTests
{
    public static TheoryData<string> Studios => ["Física", "Interface", "Atlas", "Peças", "Animação", "Composição", "Geometria"];

    [Theory]
    [MemberData(nameof(Studios))]
    public void AFutureVersion_OpensAsANotice_AndIsNeverOverwritten(string studio)
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-unreadable-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var storage = new StudioAssetWorkspace(root);
                (string Path, string Initial, Func<UserControl> Open, Func<UserControl, bool> Close) c = studio switch
                {
                    "Física" => ("Content/Physics/f.physics.json", Lunet.Studio.Physics.PhysicsPreviewSession.Initial, () => new PhysicsStudioView(storage, "Content/Physics/f.physics.json", () => { }), v => ((PhysicsStudioView)v).Close()),
                    "Interface" => ("Content/Interface/f.interface.json", Lunet.Studio.Interface.InterfacePreviewSession.Initial, () => new InterfaceStudioView(storage, "Content/Interface/f.interface.json", () => { }), v => ((InterfaceStudioView)v).Close()),
                    "Atlas" => ("Content/Atlases/f.atlaspack.json", Lunet.Studio.Atlas.AtlasPacking.Initial, () => new AtlasStudioView(storage, "Content/Atlases/f.atlaspack.json", () => { }), v => ((AtlasStudioView)v).Close()),
                    "Peças" => ("Content/Modules/f.modules.json", Lunet.Studio.Modules.ModularSprite.Initial, () => new ModuleStudioView(storage, "Content/Modules/f.modules.json", () => { }, null), v => ((ModuleStudioView)v).Close()),
                    "Animação" => ("Content/Animations/f.animation.json", Lunet.Studio.Animation.TimelineEditor.InitialJson, () => new AnimationStudioView(storage, "Content/Animations/f.animation.json", () => { }), v => ((AnimationStudioView)v).Close()),
                    "Composição" => ("Content/Compositions/f.composition.json", Lunet.Studio.Composition.CompositionEditor.Initial, () => new CompositionStudioView(storage, "Content/Compositions/f.composition.json", () => { }), v => ((CompositionStudioView)v).Close()),
                    _ => ("Content/Models/f.geometry.json", """{"version":1,"objects":[],"meshes":[],"materials":[]}""", () => new GeometryStudioView(storage, "Content/Models/f.geometry.json", () => { }), v => ((GeometryStudioView)v).Close()),
                };
                var future = System.Text.RegularExpressions.Regex.Replace(c.Initial, "\"version\"\\s*:\\s*1", "\"version\": 99");
                Assert.NotEqual(c.Initial, future);
                storage.WriteText(c.Path, future);

                var view = c.Open();                                          // no exception
                var window = new Window { Width = 412, Height = 915, Content = view };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.True(c.Close(view));
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.Equal(future, storage.ReadText(c.Path));                // preserved for a newer Lunet
                window.Close();
            });
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }
}
