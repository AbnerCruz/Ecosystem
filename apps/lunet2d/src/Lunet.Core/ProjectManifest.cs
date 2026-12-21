using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lunet.Core;

/// <summary>Conteúdo de <c>lunet.json</c>.</summary>
public sealed class ProjectManifest
{
    public const int CurrentFormatVersion = 1;

    public int FormatVersion { get; set; } = CurrentFormatVersion;
    public string Name { get; set; } = "";
    public string GameId { get; set; } = Guid.NewGuid().ToString("D");
    public string PackageId { get; set; } = "";
    /// <summary>Optional stable publisher identity (LUN-R21). Absent on older manifests.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? DeveloperId { get; set; }
    /// <summary>PackageId locked when this game was published; null means not yet published (LUN-R21).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? PublishedPackageId { get; set; }
    /// <summary>UTC instant of the publication that locked <see cref="PublishedPackageId"/>.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public DateTime? PublishedAtUtc { get; set; }
    public string Version { get; set; } = "0.1.0";
    public string FrameworkVersion { get; set; } = "0.1.0";
    public string EntryPoint { get; set; } = "Game.cs";
    // Missing/zero retains the legacy SDK policy. The import list itself lives in C#.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public int SdkImportsVersion { get; set; }
    public string Orientation { get; set; } = "portrait";
    public int VirtualWidth { get; set; } = 360;
    public int VirtualHeight { get; set; } = 640;
    public int UpdatesPerSecond { get; set; } = 60;
    public string ViewportScaling { get; set; } = "Fit";
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? GraphicsBackend { get; set; }

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
    };

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static ProjectManifest Parse(string json)
    {
        try
        {
            var manifest = JsonSerializer.Deserialize<ProjectManifest>(json, JsonOptions)
                ?? throw new ProjectException("lunet.json está vazio.");
            if (manifest.FormatVersion > CurrentFormatVersion)
                throw new ProjectException($"lunet.json usa o formato {manifest.FormatVersion}, mais novo que este Lunet ({CurrentFormatVersion}). Atualize o aplicativo.");
            if (string.IsNullOrWhiteSpace(manifest.Name)) throw new ProjectException("lunet.json precisa de um \"name\".");
            if (manifest.GraphicsBackend is not (null or "wgpu" or "gles"))
                throw new ProjectException("lunet.json: graphicsBackend deve ser wgpu ou gles.");
            return manifest;
        }
        catch (JsonException ex)
        {
            throw new ProjectException("lunet.json inválido: " + ex.Message);
        }
    }
}

public sealed class ProjectException(string message) : Exception(message);
