using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using UiDispatcher = Avalonia.Threading.Dispatcher;
using Lunet.Client;
using Lunet.Client.Views;

namespace Lunet.Tests;

/// <summary>
/// Usability B / finding 5: SaveAll (Ctrl+S, Android OnPause, desktop close) persists an open dirty Studio, leaves
/// clean ones alone, and reports I/O failures the way document saves do (LastReport).
/// </summary>
public sealed class StudioSaveAllTests
{
    private static void InShell(Action<LunetShell, Window> test)
    {
        var root = Directory.CreateTempSubdirectory("lunet-studio-saveall-").FullName;
        try
        {
            UiSession.Run(() =>
            {
                var shell = new LunetShell(root) { PlaySound = _ => { }, StopSound = () => { } };
                var window = new Window { Width = 412, Height = 915, Content = shell };
                window.Show();
                try { test(shell, window); }
                finally { window.Close(); }
            });
        }
        finally { TempDirectory.Delete(root); }
    }

    private static ISaveable Saveable(Control view) => Assert.IsAssignableFrom<ISaveable>(view);

    private static string OnDisk(string root, Control view) => Path.Combine(root, Saveable(view).DocumentPath);

    /// <summary>Puts a file where a folder of the Studio's path should be, so writing the Studio fails with I/O.</summary>
    private static void BlockFolder(string root, string folder)
    {
        var path = Path.Combine(root, folder);
        if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, [0x00]);
    }

    [Fact]
    public void SaveAll_PersistsADirtyWorkspaceStudio() => InShell((shell, _) =>
    {
        shell.CreateProject();
        var studio = shell.WorkspaceView.NewSprite();
        studio.Paint(2, 3, first: true);
        var path = OnDisk(shell.Workspace.Project!.Directory, studio);
        Assert.True(Saveable(studio).IsDirty);
        Assert.False(File.Exists(path));

        Assert.True(shell.WorkspaceView.SaveAll());
        Assert.False(Saveable(studio).IsDirty);
        Assert.True(File.Exists(path), "SaveAll must write the open Studio");
        Assert.Same(studio, shell.WorkspaceView.Studio); // stays open
    });

    [Fact]
    public void SaveAll_PersistsAFloatingSpriteSelection() => InShell((shell, _) =>
    {
        shell.CreateProject();
        var studio = shell.WorkspaceView.NewSprite();
        studio.Paint(0, 0, first: true);
        Assert.True(shell.TrySaveAll());
        studio.SelectAll();
        studio.MoveSelection(1, 1);
        Assert.True(Saveable(studio).IsDirty);

        Assert.True(shell.TrySaveAll());
        Assert.Null(studio.Floating);
        Assert.False(Saveable(studio).IsDirty);
    });

    [Fact]
    public void SaveAll_PersistsADirtyTileMap() => InShell((shell, _) =>
    {
        shell.CreateProject();
        var map = shell.WorkspaceView.NewMap();
        var path = OnDisk(shell.Workspace.Project!.Directory, map);
        var before = File.ReadAllText(path);
        map.SelectTile(2);
        map.Paint(1, 1, first: true);
        Assert.True(map.Session.EndStroke());
        map.Paint(2, 1, first: true);
        Assert.True(map.Session.EndStroke());
        map.Undo(); // marks the map as changed, as lifting the finger does
        Assert.True(Saveable(map).IsDirty);

        Assert.True(shell.TrySaveAll());
        Assert.NotEqual(before, File.ReadAllText(path));
    });

    [Fact]
    public void Pause_PersistsADirtyHomeStudio() => InShell((shell, _) =>
    {
        var studios = shell.Home.ShowStudios();
        UiDispatcher.UIThread.RunJobs();
        var studio = studios.NewSprite();
        studio.Paint(1, 1, first: true);
        var path = OnDisk(studios.Storage.RootDirectory, studio);
        Assert.False(File.Exists(path));

        shell.CancelStudioAudio(); // what ShellActivity.OnPause does, in the same order
        shell.SaveAll();
        Assert.False(Saveable(studio).IsDirty);
        Assert.True(File.Exists(path));
        Assert.Same(studio, studios.Studio);
    });

    [Fact]
    public void Shutdown_PersistsTheOpenStudio_LikeDesktopClose() => InShell((shell, window) =>
    {
        shell.CreateProject();
        var studio = shell.WorkspaceView.NewParticles(); // a new effect starts unsaved
        var path = OnDisk(shell.Workspace.Project!.Directory, studio);
        Assert.True(Saveable(studio).IsDirty);
        window.Close();
        shell.Shutdown();
        Assert.True(File.Exists(path), "Shutdown (desktop OnClosed) must persist the open Studio");
    });

    [Fact]
    public void Shutdown_PersistsADetachedGeometryStudio() => InShell((shell, window) =>
    {
        var studios = shell.Home.ShowStudios();
        var studio = studios.NewGeometry();
        UiDispatcher.UIThread.RunJobs();
        var path = OnDisk(studios.Storage.RootDirectory, studio);
        window.Content = null; // the view leaves the tree before the head shuts the shell down
        shell.Shutdown();
        Assert.True(File.Exists(path), shell.LastReport);
    });

    [Fact]
    public void CtrlS_PersistsTheOpenHomeStudio() => InShell((shell, window) =>
    {
        var studios = shell.Home.ShowStudios();
        var studio = studios.NewParticles();
        UiDispatcher.UIThread.RunJobs();
        window.KeyPress(Key.S, RawInputModifiers.Control, PhysicalKey.S, "s");
        UiDispatcher.UIThread.RunJobs();
        Assert.True(File.Exists(OnDisk(studios.Storage.RootDirectory, studio)));
    });

    [Theory]
    [InlineData("sprite")]
    [InlineData("sound")]
    [InlineData("music")]
    [InlineData("particles")]
    [InlineData("geometry")]
    [InlineData("module")]
    [InlineData("interface")]
    [InlineData("vector")]
    [InlineData("atlas")]
    [InlineData("physics")]
    [InlineData("composition")]
    [InlineData("animation")]
    [InlineData("shader")]
    public void EveryStudio_IsPersistedBySaveAll_AndNotRewrittenWhenClean(string kind) => InShell((shell, _) =>
    {
        var studios = shell.Home.ShowStudios();
        var storage = studios.Storage;
        Control studio = kind switch
        {
            "sprite" => Painted(studios.NewSprite()),
            "sound" => studios.NewSound(),
            "music" => studios.NewMusic(),
            "particles" => studios.NewParticles(),
            "geometry" => studios.NewGeometry(),
            "module" => studios.OpenModule(ModuleStudioView.NewPath(storage)),
            "interface" => studios.OpenInterface(InterfaceStudioView.NewPath(storage)),
            "vector" => studios.OpenVector(VectorStudioView.NewPath(storage)),
            "atlas" => studios.OpenAtlas(AtlasStudioView.NewPath(storage)),
            "physics" => studios.OpenPhysics(PhysicsStudioView.NewPath(storage)),
            "composition" => studios.OpenComposition(CompositionStudioView.NewPath(storage)),
            "animation" => studios.OpenAnimation(AnimationStudioView.NewPath(storage)),
            _ => studios.OpenShader(ShaderStudioView.NewPath(storage)),
        };
        UiDispatcher.UIThread.RunJobs();
        var saveable = Saveable(studio);
        Assert.True(saveable.IsDirty);

        Assert.True(shell.TrySaveAll(), shell.LastReport);
        Assert.False(saveable.IsDirty);
        var path = OnDisk(storage.RootDirectory, studio);
        Assert.True(File.Exists(path));
        if (kind == "music") Assert.True(File.Exists(path[..^".song.json".Length] + ".wav"));

        var stamp = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(path, stamp);
        Assert.True(shell.TrySaveAll());
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(path)); // a clean Studio is never rewritten
    });

    private static SpriteStudioView Painted(SpriteStudioView studio)
    {
        studio.Paint(0, 0, first: true);
        return studio;
    }

    [Fact]
    public void SaveAll_DoesNotWriteAnUntouchedNewSprite() => InShell((shell, _) =>
    {
        shell.CreateProject();
        var studio = shell.WorkspaceView.NewSprite();
        Assert.False(Saveable(studio).IsDirty);
        Assert.True(shell.TrySaveAll());
        Assert.False(File.Exists(OnDisk(shell.Workspace.Project!.Directory, studio)));
    });

    [Theory]
    [InlineData("sprite")]
    [InlineData("particles")]
    [InlineData("music")]
    [InlineData("geometry")]
    [InlineData("shader")]
    public void SaveAll_ReportsIoFailure_LikeDocumentSaves(string kind) => InShell((shell, _) =>
    {
        var studios = shell.Home.ShowStudios();
        var storage = studios.Storage;
        Control studio = kind switch
        {
            "sprite" => Painted(studios.NewSprite()),
            "particles" => studios.NewParticles(),
            "music" => studios.NewMusic(),
            "geometry" => studios.NewGeometry(),
            _ => studios.OpenShader(ShaderStudioView.NewPath(storage)),
        };
        var saveable = Saveable(studio);
        BlockFolder(storage.RootDirectory, Path.GetDirectoryName(saveable.DocumentPath)!);

        Assert.False(shell.TrySaveAll());
        Assert.True(saveable.IsDirty);
        Assert.StartsWith($"Não foi possível salvar {saveable.DocumentPath}: ", shell.LastReport);
        Assert.DoesNotContain("erro desconhecido", shell.LastReport);
    });

    [Fact]
    public void SaveAll_RetriesAFailedTableWrite() => InShell((shell, _) =>
    {
        var studios = shell.Home.ShowStudios();
        var table = studios.NewData();
        var saveable = Saveable(table);
        Assert.False(saveable.IsDirty);
        var folder = Path.Combine(studios.Storage.RootDirectory, "Content", "Data");
        var kept = folder + "-kept";
        Directory.Move(folder, kept);
        File.WriteAllBytes(folder, [0x00]);

        table.AddRecord();
        Assert.True(saveable.IsDirty);
        Assert.False(shell.TrySaveAll());
        Assert.Contains(saveable.DocumentPath, shell.LastReport);

        File.Delete(folder);
        Directory.Move(kept, folder);
        Assert.True(shell.TrySaveAll(), shell.LastReport);
        Assert.False(saveable.IsDirty);
    });

    [Fact]
    public void SaveAll_NeverOverwritesAnUnreadableStudio() => InShell((shell, _) =>
    {
        var studios = shell.Home.ShowStudios();
        const string path = "Content/Textures/f.sprite.json";
        const string content = """{"version":99,"width":16,"height":16,"frames":[]}""";
        studios.Storage.WriteText(path, content);
        studios.OpenSprite(path);
        Assert.True(shell.TrySaveAll());
        Assert.Equal(content, studios.Storage.ReadText(path));
    });
}
