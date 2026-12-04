using System.IO.Compression;
using System.Numerics;
using Lunet.Compiler;
using Lunet.Content;
using Lunet.Core;
using Lunet.Graphics;
using Lunet.Pathfinding;
using Lunet.Runtime;
using Lunet.Studio;
using Lunet.Studio.Animation;
using Lunet.Studio.Atlas;
using Lunet.Studio.Composition;
using Lunet.Studio.Interface;
using Lunet.Studio.Physics;
using Lunet.Studio.Shaders;
using Lunet.Client.Shell;

namespace Lunet.Tests;

/// <summary>
/// Reproduces the same source-first journey as the Android editor using the real
/// ProjectStore, Studio documents, Roslyn compiler, Preview host and project ZIP.
/// LUNET_JOURNEY_OUTPUT additionally publishes the *same* edited project to CI,
/// where the offline packager installs and launches it on Android.
/// No Android UI interaction is claimed by this portable test.
/// </summary>
public sealed class ProjectJourneyTests
{
    // Stable, valid 1x1 RGBA PNG with an opaque green pixel; corresponds to the
    // edited SpriteDocument below. Fixture only, not a substitute for testing
    // the Sprite Studio's Android PNG exporter.
    private const string GreenPng =
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGNg+M/wHwAEAQH/cetH5QAAAABJRU5ErkJggg==";

    [Fact]
    public void CreateEditAssetsPreviewExportAndReopen()
    {
        string? artifactRoot = Environment.GetEnvironmentVariable("LUNET_JOURNEY_OUTPUT");
        bool keepArtifacts = !string.IsNullOrWhiteSpace(artifactRoot);
        string root = keepArtifacts
            ? Path.GetFullPath(artifactRoot!)
            : Path.Combine(Path.GetTempPath(), "lunet-journey-" + Guid.NewGuid().ToString("N"));
        string projectsRoot = Path.Combine(root, "projects");
        Directory.CreateDirectory(projectsRoot);

        try
        {
            var store = new ProjectStore(projectsRoot);
            var project = store.Create("JourneyPortrait", ProjectTemplate.Blank, "portrait");
            Assert.Equal("portrait", project.Manifest.Orientation);
            Assert.True(OfflineGameApkBuilder.ValidPackage(project.Manifest.PackageId));

            // Edit an actual Studio source document and its PNG derivative.
            var sprite = SpriteDocument.Create(1);
            sprite.Stroke(0, 0, 0, 0, 0, 0xff00ff00);
            project.WriteText("Content/Textures/hero.sprite.json", sprite.ToJson());
            using (var image = new MemoryStream(Convert.FromBase64String(GreenPng)))
                project.Import("Content/Textures", "hero.png", image);
            Assert.Equal(0xff00ff00u,
                SpriteDocument.Parse(project.ReadText("Content/Textures/hero.sprite.json")).Frames[0][0]);

            var tiles = new TileStudioSession(
                TileMap.Create("Textures/hero.png", 2, 2, 1, 1), maxTileId: 1);
            tiles.BeginStroke();
            Assert.True(tiles.Paint(1, 0));
            Assert.True(tiles.EndStroke());
            project.WriteText("Content/Data/level.tilemap.json", tiles.Map.ToJson());
            Assert.Equal(1, TileMap.Parse(project.ReadText("Content/Data/level.tilemap.json"))
                .GetTile(0, new GridPoint(1, 0)));

            byte[] wav = WavGenerator.Beep(440, 0.12);
            using (var audio = new MemoryStream(wav))
                project.Import("Content/Audio", "beep.wav", audio);
            Assert.True(WaveAudioDocument.Parse(wav).FrameCount > 0);

            AddAuthoredResources(project, sprite);

            // Modify the *created* Game.cs: the preview must use the edited
            // code and the imported asset, never a hard-coded sample assembly.
            string original = project.ReadText("Game.cs");
            Assert.DoesNotContain("Configuration.VirtualWidth =", original);
            Assert.Equal(ProjectImports.ExplicitSdkVersion, project.Manifest.SdkImportsVersion);
            Assert.DoesNotContain("Texture2D", original);
            Assert.Contains("SpriteBatch batch", original);
            Assert.Contains("protected override void Update(GameTime time)", original);
            Assert.Contains("protected override void Draw(GameTime time)", original);

            // Edita o esqueleto existente em vez de substituí-lo por uma demo inteira.
            string edited = original
                .Replace("private SpriteBatch batch = null!;", """
                    private SpriteBatch batch = null!;
                        private Texture2D hero = null!;
                        private Lunet.UI.InterfaceLayout hud = null!;
                        private Lunet.Content.SpatialComposition? composition;
                        private Camera3D? camera;
                        private bool loggedComposition;
                        private System.Numerics.Vector2 loggedTouch = new(-1, -1);
                    """)
                .Replace("// Carregue texturas, fontes e áudio quando precisar.", """
                    hero = Content.LoadTexture("Textures/hero.png", TextureFilter.Point);
                            if (Content.LoadTileMap("Data/level.tilemap.json").Width != 2 ||
                                Content.LoadAnimationClip("Animations/door.animation.json").Tracks.Count != 1 ||
                                Content.LoadPhysicsBlueprint("Physics/test.physics.json").Gravity.Y >= 0 ||
                                Content.LoadSpriteClip("Textures/hero.sprite-clips.json", "idle").FrameCount != 1 ||
                                Content.LoadAtlasPages("Atlases/hero.atlas-set.json")[0].Count != 1 ||
                                Content.LoadParticles("Effects/fogo.particles.json").LifetimeSeconds <= 0 ||
                                Content.LoadSound("Audio/beep.wav") is null)
                                throw new System.Exception("Recursos de autoria não carregados.");
                            hud = Content.LoadInterface("Interface/menu.interface.json");
                            if (GraphicsDevice.SupportsProgrammableDrawing)
                            {
                                using var material = Content.LoadGraphicsMaterial("Materials/test.material.json");
                                composition = Content.LoadSpatialComposition("Compositions/test.composition.json");
                                camera = composition.CreateCamera("principal", GraphicsDevice.ViewSize.X / GraphicsDevice.ViewSize.Y);
                            }
                            Log.Info("Jornada editada iniciou");
                            Log.Info("Recursos de autoria carregados");
                    """)
                .Replace("// Atualize a lógica do jogo aqui.", """
                    hud.Arrange(GraphicsDevice.SafeArea);
                            hud.Update(Input.Pointer, (id, _) =>
                            {
                                if (id == "start") Log.Info("Interface autoria acionada start");
                            });
                    """)
                .Replace("GraphicsDevice.Clear(Color.CornflowerBlue);", "GraphicsDevice.Clear(Color.Green);")
                .Replace("// Desenhe o conteúdo do jogo aqui.", "batch.Draw(hero, System.Numerics.Vector2.Zero, Color.White);")
                .Replace("batch.End();", """
                    batch.End();
                            if (composition != null)
                            {
                                GraphicsDevice.ClearDepth();
                                composition.Draw(camera!, System.Numerics.Matrix4x4.Identity);
                                if (!loggedComposition)
                                {
                                    Log.Info("Composição Vulkan desenhada");
                                    loggedComposition = true;
                                }
                            }
                            hud.Arrange(GraphicsDevice.SafeArea);
                            hud.Draw(batch);
                            // Logged again whenever the surface changes (the first frame can precede the final
                            // size); the emulator journey taps the last position written.
                            var bounds = hud.Bounds("play");
                            var physical = GraphicsDevice.VirtualToSurface(new System.Numerics.Vector2(
                                bounds.X + bounds.Width * 0.5f, bounds.Y + bounds.Height * 0.5f));
                            physical = new System.Numerics.Vector2((int)physical.X, (int)physical.Y);
                            if (physical != loggedTouch)
                            {
                                Log.Info($"Interface autoria x={(int)physical.X} y={(int)physical.Y}");
                                loggedTouch = physical;
                            }
                    """)
                .Replace("// Libere recursos criados pelo jogo, quando houver.", """
                    composition?.Dispose();
                            hud?.Dispose();
                    """);
            Assert.NotEqual(original, edited);
            project.WriteText("Game.cs", edited);
            Assert.Equal(edited, project.ReadText("Game.cs"));

            var catalog = ProjectAssetCatalog.Build(project.ListFiles());
            Assert.Contains(catalog, a =>
                a.Kind == ProjectAssetKind.Sprite &&
                a.Path == "Content/Textures/hero.sprite.json" &&
                a.PreviewPath == "Content/Textures/hero.png" &&
                a.RuntimePath == "Textures/hero.png");
            Assert.Contains(catalog, a => a.Kind == ProjectAssetKind.TileMap);
            Assert.Contains(catalog, a => a.Kind == ProjectAssetKind.Audio);

            var reopened = store.Open(project.Name);
            var sources = reopened.LoadSources()
                .Select(s => new SourceFile(s.Path, s.Text)).ToList();
            var compiler = new GameCompiler(
                new LoadedAssembliesReferenceProvider(typeof(Game).Assembly));
            var compiled = compiler.Compile("journey_preview", sources);
            Assert.True(compiled.Success, string.Join("\n", compiled.Diagnostics));

            using (var loaded = GameLoader.Load(compiled.Assembly!, compiled.Symbols))
            {
                var backend = new RecordingBackend();
                var logs = new List<string>();
                loaded.Game.Log.Written += (_, message) => logs.Add(message);
                var host = new GameHost(loaded.Game, backend,
                    new DirectoryContentSource(Path.Combine(reopened.Directory, "Content")));
                Assert.True(host.Start(360, 640), host.Fault?.ToString());
                host.Tick(1.0 / 60);
                Assert.False(host.IsFaulted, host.Fault?.ToString());
                Assert.Contains(Color.Green, backend.Clears);
                Assert.Contains(logs, line => line.Contains("Jornada editada iniciou"));
                Assert.Contains("Recursos de autoria carregados", logs);
                Assert.Contains(logs, line => line.StartsWith("Interface autoria x=", StringComparison.Ordinal));
                Assert.Contains(backend.Pixels.Values, p =>
                    p.Width == 1 && p.Height == 1 &&
                    p.Rgba.Length == 4 && p.Rgba[1] == 255 && p.Rgba[3] == 255);
                host.Stop();
            }

            using var zipStream = new MemoryStream();
            reopened.ExportZip(zipStream);
            zipStream.Position = 0;
            using var zip = new ZipArchive(zipStream, ZipArchiveMode.Read, leaveOpen: true);
            string prefix = reopened.Name + "/";
            foreach (var path in new[] {
                "lunet.json", "Game.cs", "Project/Imports.cs", "Content/Textures/hero.sprite.json",
                "Content/Textures/hero.png", "Content/Data/level.tilemap.json",
                "Content/Audio/beep.wav", "Content/Textures/hero.sprite-clips.json", "Content/Interface/menu.interface.json",
                "Content/Materials/test.material.json", "Content/Compositions/test.composition.json", "Content/Atlases/hero.atlas-set.json" })
                Assert.NotNull(zip.GetEntry(prefix + path));
            Assert.DoesNotContain(zip.Entries, e => e.FullName.Contains("/.lunet/"));

            if (keepArtifacts)
            {
                File.WriteAllText(Path.Combine(root, "journey-package-id.txt"),
                    reopened.Manifest.PackageId);
                File.WriteAllText(Path.Combine(root, "journey-orientation.txt"),
                    reopened.Manifest.Orientation);
                File.WriteAllBytes(Path.Combine(root, "journey-export.zip"), zipStream.ToArray());
            }
        }
        finally
        {
            if (!keepArtifacts && Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }
    private static void AddAuthoredResources(LunetProject project, SpriteDocument sprite)
    {
        sprite.SetClip("idle", 0, 0, true);
        project.WriteText("Content/Textures/hero.sprite.json", sprite.ToJson());
        Import("Content/Textures", "hero.sprite-clips.json", sprite.ClipMetadata("Textures/hero.png"));

        var timeline = new TimelineEditor(TimelineEditor.InitialJson);
        timeline.AddTrack("door", "elevation", AnimationValueType.Scalar);
        timeline.SetKey(0, 1, [1], false, Ease.Linear);
        project.WriteText("Content/Animations/door.animation.json", timeline.Source);
        project.WriteText("Content/Interface/menu.interface.json", InterfacePreviewSession.Initial);
        project.WriteText("Content/Physics/test.physics.json", PhysicsPreviewSession.Initial);
        // Particle Studio: the same draft the screen edits, from a preset.
        project.WriteText("Content/Effects/fogo.particles.json", ParticleDraft.From(ParticlePresets.All[0]).ToJson());

        var atlas = new AtlasPacking { Version = 1, Entries = [new("hero", "Textures/hero.png")] };
        var page = Assert.Single(atlas.Pack(_ => Convert.FromBase64String(GreenPng), TestContext.Current.CancellationToken));
        Import("Content/Atlases", "hero-p1.png", PngEncoder.Rgba(page.Width, page.Height, page.Rgba));
        Import("Content/Atlases", "hero-p1.atlas.json", page.Metadata("Atlases/hero-p1.png"));
        project.WriteText("Content/Atlases/hero.atlas-set.json", """{"version":1,"pages":["Atlases/hero-p1.atlas.json"]}""");

        var composition = new CompositionEditor(CompositionEditor.Initial);
        composition.Add(CompositionResource.Sprite, "Textures/hero.png");
        project.WriteText("Content/Compositions/test.composition.json", composition.Source);
        project.WriteText("Content/Shaders/test.wgsl", ShaderPreview.InitialSource);
        project.WriteText("Content/Materials/test.material.json", ShaderPreview.InitialMaterial("Shaders/test.wgsl"));

        void Import(string directory, string name, byte[] bytes)
        {
            using var stream = new MemoryStream(bytes);
            project.Import(directory, name, stream);
        }
    }

}
