using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lunet.Graphics;

/// <summary>Região nomeada de um atlas, em pixels, com pivô opcional (0–1, padrão no centro).</summary>
/// <param name="Name">Nome da região dentro do atlas.</param>
/// <param name="Bounds">Retângulo da região na textura, em pixels.</param>
/// <param name="PivotX">Pivô horizontal da região (0 = esquerda, 1 = direita).</param>
/// <param name="PivotY">Pivô vertical da região (0 = topo, 1 = base).</param>
/// <example>
/// <code>
/// var region = new AtlasRegion("hero", new RectangleF(0, 0, 32, 32));
/// var heroes = new TextureAtlas(texture, new[] { region });
/// </code>
/// </example>
public readonly record struct AtlasRegion(string Name, RectangleF Bounds, float PivotX = 0.5f, float PivotY = 0.5f)
{
    /// <summary>Tamanho anterior ao recorte, ou nulo para um atlas sem metadados de recorte.</summary>
    public Vector2? OriginalSize { get; init; }

    /// <summary>Deslocamento do recorte em pixels na imagem original.</summary>
    public Vector2 TrimOffset { get; init; }
}

/// <summary>Uma textura com várias regiões nomeadas. Formato JSON: veja <see cref="Parse"/>.</summary>
/// <example>
/// <code>
/// var sheet = content.LoadAtlas("Data/atlas.json");
/// batch.Draw(sheet, "hero", position, Color.White);
/// </code>
/// </example>
public sealed partial class TextureAtlas
{
    private readonly Dictionary<string, AtlasRegion> _regions;

    /// <summary>Cria um atlas.</summary>
    /// <param name="texture">Textura com todas as imagens.</param>
    /// <param name="regions">Regiões nomeadas.</param>
    public TextureAtlas(Texture2D texture, IEnumerable<AtlasRegion> regions)
    {
        Texture = texture ?? throw new ArgumentNullException(nameof(texture));
        _regions = new Dictionary<string, AtlasRegion>(StringComparer.Ordinal);
        foreach (var region in regions) _regions[region.Name] = region;
    }

    /// <summary>Textura do atlas.</summary>
    public Texture2D Texture { get; }

    /// <summary>Nomes das regiões.</summary>
    public IEnumerable<string> Names => _regions.Keys;

    /// <summary>Quantidade de regiões.</summary>
    public int Count => _regions.Count;

    /// <summary>Tenta obter uma região pelo nome.</summary>
    /// <param name="name">Nome da região.</param>
    /// <param name="region">Recebe a região.</param>
    /// <returns>Verdadeiro se existe.</returns>
    public bool TryGetRegion(string name, out AtlasRegion region) => _regions.TryGetValue(name, out region);

    /// <summary>Região pelo nome. Lança KeyNotFoundException se não existir.</summary>
    /// <param name="name">Nome da região.</param>
    /// <returns>A região.</returns>
    public AtlasRegion this[string name] =>
        _regions.TryGetValue(name, out var region) ? region : throw new KeyNotFoundException($"Região \"{name}\" não existe neste atlas.");

    /// <summary>
    /// Lê <c>{ "texture": "Textures/atlas.png", "regions": { "hero": { "x":0, "y":0, "width":16, "height":16, "pivotX":0.5, "pivotY":1 } } }</c>.
    /// Devolve o caminho da textura e as regiões.
    /// </summary>
    /// <param name="json">Conteúdo do arquivo JSON do atlas.</param>
    /// <returns>O caminho da textura e a lista de regiões.</returns>
    public static (string TexturePath, IReadOnlyList<AtlasRegion> Regions) Parse(string json)
    {
        AtlasFile? file;
        try { file = JsonSerializer.Deserialize(json, AtlasJsonContext.Default.AtlasFile); }
        catch (JsonException ex) { throw new InvalidDataException("Atlas inválido: " + ex.Message, ex); }
        if (file is null || string.IsNullOrWhiteSpace(file.Texture)) throw new InvalidDataException("Atlas sem o campo \"texture\".");
        var regions = new List<AtlasRegion>();
        foreach (var (name, r) in file.Regions ?? [])
        {
            if (r.Width <= 0 || r.Height <= 0) throw new InvalidDataException($"Região \"{name}\" com tamanho inválido.");
            var region = new AtlasRegion(name, new RectangleF(r.X, r.Y, r.Width, r.Height), r.PivotX, r.PivotY);
            if (r.OriginalWidth.HasValue || r.OriginalHeight.HasValue)
            {
                if (r.OriginalWidth is not float width || r.OriginalHeight is not float height ||
                    r.TrimX < 0 || r.TrimY < 0 || !(width >= r.TrimX + r.Width && height >= r.TrimY + r.Height))
                    throw new InvalidDataException($"Recorte original inválido na região {name}.");
                region = region with { OriginalSize = new Vector2(width, height), TrimOffset = new(r.TrimX, r.TrimY) };
            }
            regions.Add(region);
        }
        return (file.Texture, regions);
    }

    [JsonSourceGenerationOptions(PropertyNameCaseInsensitive = true)]
    [JsonSerializable(typeof(AtlasFile))]
    private partial class AtlasJsonContext : JsonSerializerContext;

    internal sealed class AtlasFile
    {
        public string? Texture { get; set; }
        public Dictionary<string, RegionFile>? Regions { get; set; }
    }

    internal sealed class RegionFile
    {
        public float X { get; set; }
        public float Y { get; set; }
        public float Width { get; set; }
        public float Height { get; set; }
        public float? OriginalWidth { get; set; }
        public float? OriginalHeight { get; set; }
        public float TrimX { get; set; }
        public float TrimY { get; set; }
        [JsonPropertyName("pivotX")] public float PivotX { get; set; } = 0.5f;
        [JsonPropertyName("pivotY")] public float PivotY { get; set; } = 0.5f;
    }
}
