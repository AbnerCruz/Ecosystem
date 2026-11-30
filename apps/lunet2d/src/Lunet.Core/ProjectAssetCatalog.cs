namespace Lunet.Core;

/// <summary>Tipos de recursos visíveis no painel Assets. A pasta do projeto continua sendo a fonte de verdade.</summary>
public enum ProjectAssetKind { Sprite, TileMap, Image, Audio, Font, Data, Geometry, Shader, Material, Animation, Composition, Physics, Atlas, Vector, Interface, Module }

/// <summary>Projeção descartável de um arquivo de projeto; não cria banco de dados nem metadados persistentes.</summary>
public sealed record ProjectAsset(string Path, ProjectAssetKind Kind, string? PreviewPath, string? RuntimePath)
{
    /// <summary>Exemplo de acesso via as APIs públicas do framework Lunet, quando aplicável.</summary>
    public string UsageCode
    {
        get
        {
            if (RuntimePath is null) return "// Edite este recurso no Lunet Studio.";
            string path = RuntimePath.Replace("\\", "\\\\").Replace("\"", "\\\"");
            return Kind switch
            {
                ProjectAssetKind.Sprite or ProjectAssetKind.Image or ProjectAssetKind.Vector => $"Content.LoadTexture(\"{path}\")",
                ProjectAssetKind.TileMap => $"Content.LoadTileMap(\"{path}\")",
                ProjectAssetKind.Audio when path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) => $"Content.LoadSound(\"{path}\")",
                ProjectAssetKind.Audio => $"Content.LoadMusic(\"{path}\")",
                ProjectAssetKind.Interface => $"Content.LoadInterface(\"{path}\")",
                ProjectAssetKind.Atlas => $"Content.LoadAtlasPages(\"{path}\")",
                ProjectAssetKind.Physics => $"Content.LoadPhysicsBlueprint(\"{path}\")",
                ProjectAssetKind.Composition => $"Content.LoadSpatialComposition(\"{path}\")",
                ProjectAssetKind.Animation => $"Content.LoadAnimationClip(\"{path}\")",
                ProjectAssetKind.Material => $"Content.LoadGraphicsMaterial(\"{path}\")",
                ProjectAssetKind.Geometry => $"Content.LoadStaticModel(\"{path}\")",
                ProjectAssetKind.Font => $"Content.LoadTrueTypeFont(\"{path}\", 24)",
                _ => $"Content.ReadText(\"{path}\")"
            };
        }
    }
}

/// <summary>
/// Catálogo apenas de leitura, derivado de LunetProject.ListFiles em cada abertura.
/// Vincula uma fonte .sprite.json à PNG gerada sem mostrar duas cópias do mesmo recurso.
/// Nunca altera arquivos, remove outros PNGs ou usa caminhos fora de Content/ e Assets/.
/// </summary>
public static class ProjectAssetCatalog
{
    public const string ModuleExtension = ".modules.json";
    public const string InterfaceExtension = ".interface.json";
    public const string AtlasPackingExtension = ".atlaspack.json";
    public const string PhysicsExtension = ".physics.json";
    public const string CompositionExtension = ".composition.json";
    public const string AnimationExtension = ".animation.json";
    public const string MaterialExtension = ".material.json";
    public const string GeometrySourceExtension = ".geometry.json";

    public static IReadOnlyList<ProjectAsset> Build(IEnumerable<string> projectFiles)
    {
        ArgumentNullException.ThrowIfNull(projectFiles);
        var paths = new HashSet<string>(projectFiles, StringComparer.OrdinalIgnoreCase);
        var result = new List<ProjectAsset>();

        foreach (string path in paths.OrderBy(p => p, StringComparer.OrdinalIgnoreCase))
        {
            if (!(path.StartsWith("Content/", StringComparison.OrdinalIgnoreCase) ||
                  path.StartsWith("Assets/", StringComparison.OrdinalIgnoreCase))) continue;
            if (path.EndsWith(".sprite.json", StringComparison.OrdinalIgnoreCase))
            {
                string png = path[..^".sprite.json".Length] + ".png";
                bool hasPng = paths.Contains(png);
                result.Add(new ProjectAsset(path, ProjectAssetKind.Sprite, hasPng ? png : null,
                    hasPng ? ContentPath(png) : null));
                continue;
            }
            if (path.EndsWith(".tilemap.json", StringComparison.OrdinalIgnoreCase))
            {
                result.Add(new ProjectAsset(path, ProjectAssetKind.TileMap, null, ContentPath(path)));
                continue;
            }
            if (path.EndsWith(".sprite-clips.json", StringComparison.OrdinalIgnoreCase) &&
                paths.Contains(path[..^".sprite-clips.json".Length] + ".sprite.json")) continue;
            if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) &&
                paths.Contains(path[..^".png".Length] + ".sprite.json")) continue;
            if (path.EndsWith(GeometrySourceExtension, StringComparison.OrdinalIgnoreCase))
            {
                string glb = path[..^GeometrySourceExtension.Length] + ".glb";
                result.Add(new ProjectAsset(path, ProjectAssetKind.Geometry, null, paths.Contains(glb) ? ContentPath(glb) : null));
                continue;
            }
            if (path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase) &&
                paths.Contains(path[..^4] + GeometrySourceExtension)) continue;
            if (path.EndsWith(ModuleExtension, StringComparison.OrdinalIgnoreCase))
            {
                result.Add(new ProjectAsset(path, ProjectAssetKind.Module, null, null));
                continue;
            }
            if (path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            {
                string png = path[..^4] + ".png";
                bool rendered = paths.Contains(png);
                result.Add(new ProjectAsset(path, ProjectAssetKind.Vector, rendered ? png : null, rendered ? ContentPath(png) : null));
                continue;
            }
            if (path.EndsWith(AtlasPackingExtension, StringComparison.OrdinalIgnoreCase))
            {
                string index = path[..^AtlasPackingExtension.Length] + ".atlas-set.json";
                result.Add(new ProjectAsset(path, ProjectAssetKind.Atlas, null, paths.Contains(index) ? ContentPath(index) : null));
                continue;
            }
            var kind = Classify(path);
            if (kind is null) continue;
            result.Add(new ProjectAsset(path, kind.Value,
                kind == ProjectAssetKind.Image ? path : null, ContentPath(path)));
        }
        return result;
    }

    private static ProjectAssetKind? Classify(string path)
    {
        if (path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)) return ProjectAssetKind.Image;
        if (path.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".ogg", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)) return ProjectAssetKind.Audio;
        if (path.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".otf", StringComparison.OrdinalIgnoreCase)) return ProjectAssetKind.Font;
        if (path.EndsWith(".wgsl", StringComparison.OrdinalIgnoreCase)) return ProjectAssetKind.Shader;
        if (path.EndsWith(".glb", StringComparison.OrdinalIgnoreCase)) return ProjectAssetKind.Geometry;
        if (path.EndsWith(InterfaceExtension, StringComparison.OrdinalIgnoreCase)) return ProjectAssetKind.Interface;
        if (path.EndsWith(PhysicsExtension, StringComparison.OrdinalIgnoreCase)) return ProjectAssetKind.Physics;
        if (path.EndsWith(CompositionExtension, StringComparison.OrdinalIgnoreCase)) return ProjectAssetKind.Composition;
        if (path.EndsWith(AnimationExtension, StringComparison.OrdinalIgnoreCase)) return ProjectAssetKind.Animation;
        if (path.EndsWith(MaterialExtension, StringComparison.OrdinalIgnoreCase)) return ProjectAssetKind.Material;
        if (path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) return ProjectAssetKind.Data;
        return null;
    }

    private static string ContentPath(string path) => path.StartsWith("Content/", StringComparison.OrdinalIgnoreCase)
        ? path["Content/".Length..] : path;
}
