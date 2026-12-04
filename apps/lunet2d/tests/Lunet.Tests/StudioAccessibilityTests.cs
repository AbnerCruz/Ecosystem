using Avalonia.Controls;
using Lunet.Client.Views;
using Lunet.Core;

namespace Lunet.Tests;

/// <summary>UX12 extended to the Studios: every control can be named by a screen reader and touched (412 dp phone).</summary>
public sealed class StudioAccessibilityTests
{
    [Fact]
    public void EveryStudio_NamesItsControls_AndKeepsTouchTargets()
    {
        string root = Path.Combine(Path.GetTempPath(), "lunet-studio-a11y-" + Guid.NewGuid().ToString("N"));
        try
        {
            UiSession.Run(() =>
            {
                var storage = new StudioAssetWorkspace(root);
                var problems = new List<string>();
                void Check(string where, Control view)
                {
                    var window = new Window { Width = 412, Height = 915, Content = view };
                    window.Show();
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    problems.AddRange(AccessibilityAuditTests.Audit(window, where));
                    window.Close();
                }
                Check("Animação", new AnimationStudioView(storage, AnimationStudioView.NewPath(storage), () => { }));
                Check("Atlas", new AtlasStudioView(storage, AtlasStudioView.NewPath(storage), () => { }));
                Check("Composição", new CompositionStudioView(storage, CompositionStudioView.NewPath(storage), () => { }));
                Check("Geometria", new GeometryStudioView(storage, GeometryStudioView.NewPath(storage), () => { }));
                Check("Interface", new InterfaceStudioView(storage, InterfaceStudioView.NewPath(storage), () => { }));
                Check("Peças", new ModuleStudioView(storage, ModuleStudioView.NewPath(storage), () => { }, null));
                Check("Física", new PhysicsStudioView(storage, PhysicsStudioView.NewPath(storage), () => { }));
                Check("Shader", new ShaderStudioView(storage, ShaderStudioView.NewPath(storage), () => { }));
                Check("Vetor", new VectorStudioView(storage, VectorStudioView.NewPath(storage), () => { }));
                Assert.True(problems.Count == 0, string.Join("\n", problems.Distinct()));
            });
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void TheShellStudios_NameTheirControls_AndKeepTouchTargets()
    {
        var root = Directory.CreateTempSubdirectory("lunet-studio-a11y-shell-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var shell = new Lunet.Client.LunetShell(root);
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                var problems = new List<string>();
                var studios = shell.Home.ShowStudios();
                void Check(string where, Action open)
                {
                    open();
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    problems.AddRange(AccessibilityAuditTests.Audit(window, where));
                    studios.Back();
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                }
                Check("Sprite", () => studios.NewSprite());
                Check("Mapa", () => studios.NewMap());
                Check("Som", () => studios.NewSound());
                Check("Música", () => studios.NewMusic());
                Check("Paleta", () => studios.NewPalette());
                Check("Partículas", () => studios.NewParticles());
                Check("Dados", () => studios.NewData());
                Assert.True(problems.Count == 0, string.Join("\n", problems.Distinct()));
                window.Close();
            });
        }
        finally { Directory.Delete(root, true); }
    }
}
