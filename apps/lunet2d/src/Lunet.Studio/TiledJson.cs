using System.Text;
using System.Text.Json;
using Lunet.Graphics;
using Lunet.Pathfinding;

namespace Lunet.Studio;

/// <summary>Intercâmbio de mapas Tiled finitos ortogonais com um tileset em grade regular.</summary>
public static class TiledJson
{
    public static TileMap Import(string json, string texture, int textureWidth, int textureHeight,
        Func<string, string>? readExternalTileset = null)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (String(root, "orientation") != "orthogonal" || Bool(root, "infinite", false) ||
            (String(root, "renderorder") is { } order && order != "right-down"))
            throw new InvalidDataException("Use um mapa Tiled finito, ortogonal e com ordem right-down.");
        int width = Int(root, "width"), height = Int(root, "height");
        int tileWidth = Int(root, "tilewidth"), tileHeight = Int(root, "tileheight");
        var template = TileMap.Create(texture, width, height, tileWidth, tileHeight);
        if (textureWidth <= 0 || textureHeight <= 0 || textureWidth % tileWidth != 0 || textureHeight % tileHeight != 0)
            throw new InvalidDataException("A textura selecionada precisa ter tiles completos.");

        var sets = Array(root, "tilesets");
        if (sets.GetArrayLength() != 1) throw new InvalidDataException("Selecione um único tileset no Tiled.");
        var entry = sets[0];
        int first = Int(entry, "firstgid");
        if (first < 1) throw new InvalidDataException("firstgid inválido.");
        using var external = OpenExternal(entry, readExternalTileset);
        var tileset = external?.RootElement ?? entry;
        if (String(tileset, "image") is not { Length: > 0 } image || !Relative(image) ||
            Int(tileset, "tilewidth") != tileWidth || Int(tileset, "tileheight") != tileHeight ||
            Int(tileset, "spacing", 0) != 0 || Int(tileset, "margin", 0) != 0 ||
            Int(tileset, "imagewidth", textureWidth) != textureWidth || Int(tileset, "imageheight", textureHeight) != textureHeight ||
            tileset.TryGetProperty("tileoffset", out _))
            throw new InvalidDataException("O tileset Tiled precisa corresponder a um único atlas sem margens ou deslocamento.");
        int capacity = checked((textureWidth / tileWidth) * (textureHeight / tileHeight));
        int count = Int(tileset, "tilecount", capacity);
        if (count <= 0 || count > capacity || Int(tileset, "columns", textureWidth / tileWidth) != textureWidth / tileWidth)
            throw new InvalidDataException("Contagem ou colunas do tileset não correspondem à textura.");
        if (tileset.TryGetProperty("tiles", out var tiles))
        {
            if (tiles.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Lista de tiles inválida.");
            foreach (var tile in tiles.EnumerateArray())
            {
                int id = Int(tile, "id");
                if ((uint)id >= (uint)count || tile.EnumerateObject().Any(property => property.Name is not ("id" or "properties" or "type" or "class")))
                    throw new InvalidDataException("Tiles com animação, imagem própria ou objetos exigem outro fluxo de importação.");
                ValidateProperties(tile);
            }
        }

        var layers = Array(root, "layers");
        if (layers.GetArrayLength() is < 1 or > 32) throw new InvalidDataException("Use de uma a 32 camadas de tiles.");
        ValidateProperties(root);
        ValidateProperties(tileset);
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", 1);
            writer.WriteString("texture", template.TexturePath);
            writer.WriteNumber("width", width); writer.WriteNumber("height", height);
            writer.WriteNumber("tileWidth", tileWidth); writer.WriteNumber("tileHeight", tileHeight);
            writer.WriteStartObject("metadata");
            Copy(root, "properties", writer, "tiledProperties");
            Copy(tileset, "properties", writer, "tilesetProperties");
            Copy(tileset, "tiles", writer, "tiles");
            Copy(tileset, "name", writer, "tilesetName");
            writer.WriteEndObject();
            writer.WriteStartArray("layers");
            foreach (var layer in layers.EnumerateArray())
            {
                if (String(layer, "type") != "tilelayer" || Int(layer, "width") != width || Int(layer, "height") != height ||
                    Int(layer, "x", 0) != 0 || Int(layer, "y", 0) != 0 || Number(layer, "offsetx", 0) != 0 || Number(layer, "offsety", 0) != 0 ||
                    Number(layer, "parallaxx", 1) != 1 || Number(layer, "parallaxy", 1) != 1 ||
                    layer.TryGetProperty("chunks", out _) || layer.TryGetProperty("tintcolor", out _))
                    throw new InvalidDataException("Camada incompatível. Use tiles em arrays com o mesmo retângulo e origem do mapa.");
                var gids = Array(layer, "data");
                if (gids.GetArrayLength() != checked(width * height))
                    throw new InvalidDataException("A camada não contém width × height GIDs.");
                ValidateProperties(layer);
                writer.WriteStartObject();
                writer.WriteString("name", String(layer, "name"));
                writer.WriteBoolean("visible", Bool(layer, "visible", true));
                writer.WriteBoolean("collision", Collision(layer));
                writer.WriteBoolean("locked", Bool(layer, "locked", false));
                writer.WriteNumber("opacity", Number(layer, "opacity", 1));
                writer.WriteStartObject("metadata");
                Copy(layer, "properties", writer, "tiledProperties");
                writer.WriteEndObject();
                writer.WriteStartArray("tiles");
                foreach (var cell in gids.EnumerateArray())
                {
                    if (cell.ValueKind != JsonValueKind.Number || !cell.TryGetUInt32(out uint gid) || (gid & 0xf0000000u) != 0 ||
                        (gid != 0 && (gid < first || (long)gid - first >= count)))
                        throw new InvalidDataException("GID fora do tileset ou com rotação/espelhamento não suportado.");
                    writer.WriteNumberValue(gid == 0 ? 0 : (int)(gid - first + 1));
                }
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return TileMap.Parse(Encoding.UTF8.GetString(output.ToArray()));
    }

    public static string Export(TileMap map, string relativeImage, int textureWidth, int textureHeight)
    {
        ArgumentNullException.ThrowIfNull(map);
        if (!Relative(relativeImage) || textureWidth <= 0 || textureHeight <= 0 ||
            textureWidth % map.TileWidth != 0 || textureHeight % map.TileHeight != 0)
            throw new InvalidDataException("Caminho ou dimensões de tileset inválidos.");
        int columns = textureWidth / map.TileWidth;
        int capacity = checked(columns * (textureHeight / map.TileHeight));
        using var output = new MemoryStream();
        using (var writer = new Utf8JsonWriter(output, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("type", "map"); writer.WriteString("version", "1.10");
            writer.WriteString("orientation", "orthogonal"); writer.WriteString("renderorder", "right-down");
            writer.WriteBoolean("infinite", false);
            writer.WriteNumber("width", map.Width); writer.WriteNumber("height", map.Height);
            writer.WriteNumber("tilewidth", map.TileWidth); writer.WriteNumber("tileheight", map.TileHeight);
            writer.WriteNumber("nextlayerid", map.LayerCount + 1); writer.WriteNumber("nextobjectid", 1);
            Copy(map.Metadata, "tiledProperties", writer, "properties");
            writer.WriteStartArray("tilesets"); writer.WriteStartObject();
            writer.WriteNumber("firstgid", 1);
            writer.WriteString("name", String(map.Metadata, "tilesetName") ?? Path.GetFileNameWithoutExtension(relativeImage));
            writer.WriteString("image", relativeImage);
            writer.WriteNumber("imagewidth", textureWidth); writer.WriteNumber("imageheight", textureHeight);
            writer.WriteNumber("tilewidth", map.TileWidth); writer.WriteNumber("tileheight", map.TileHeight);
            writer.WriteNumber("columns", columns); writer.WriteNumber("tilecount", capacity);
            writer.WriteNumber("spacing", 0); writer.WriteNumber("margin", 0);
            Copy(map.Metadata, "tilesetProperties", writer, "properties");
            Copy(map.Metadata, "tiles", writer, "tiles");
            writer.WriteEndObject(); writer.WriteEndArray();
            writer.WriteStartArray("layers");
            for (int layer = 0; layer < map.LayerCount; layer++)
            {
                writer.WriteStartObject();
                writer.WriteString("type", "tilelayer"); writer.WriteString("name", map.GetLayerName(layer));
                writer.WriteNumber("id", layer + 1);
                writer.WriteNumber("width", map.Width); writer.WriteNumber("height", map.Height);
                writer.WriteNumber("x", 0); writer.WriteNumber("y", 0);
                writer.WriteBoolean("visible", map.IsLayerVisible(layer));
                writer.WriteBoolean("locked", map.IsLayerLocked(layer));
                writer.WriteNumber("opacity", map.GetLayerOpacity(layer));
                writer.WriteStartArray("properties");
                if (map.LayerMetadata(layer) is { ValueKind: JsonValueKind.Object } data &&
                    data.TryGetProperty("tiledProperties", out var properties) && properties.ValueKind == JsonValueKind.Array)
                    foreach (var property in properties.EnumerateArray())
                        if (String(property, "name") != "collision") property.WriteTo(writer);
                writer.WriteStartObject();
                writer.WriteString("name", "collision"); writer.WriteString("type", "bool");
                writer.WriteBoolean("value", map.IsCollisionLayer(layer));
                writer.WriteEndObject();
                writer.WriteEndArray();
                writer.WriteStartArray("data");
                for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    int tile = map.GetTile(layer, new GridPoint(x, y));
                    if (tile > capacity) throw new InvalidDataException("Há tiles fora do atlas.");
                    writer.WriteNumberValue(tile);
                }
                writer.WriteEndArray(); writer.WriteEndObject();
            }
            writer.WriteEndArray(); writer.WriteEndObject();
        }
        return Encoding.UTF8.GetString(output.ToArray());
    }

    private static JsonDocument? OpenExternal(JsonElement entry, Func<string, string>? read)
    {
        string? path = String(entry, "source");
        if (path is null) return null;
        if (!Relative(path) || !path.EndsWith(".tsj", StringComparison.OrdinalIgnoreCase) || read is null)
            throw new InvalidDataException("O tileset externo deve ser um .tsj local selecionado com o mapa.");
        return JsonDocument.Parse(read(path));
    }

    private static bool Relative(string path) => path.Length > 0 && path.IndexOfAny(['\\', ':', '\0']) < 0 &&
        !path.Split('/').Any(segment => segment is "" or "." or "..");

    private static string? String(JsonElement node, string key) => node.ValueKind == JsonValueKind.Object &&
        node.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static int Int(JsonElement node, string key, int? fallback = null) =>
        node.TryGetProperty(key, out var value) ? value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int n) ? n :
        throw new InvalidDataException($"{key} precisa ser inteiro.") : fallback ?? throw new InvalidDataException($"Campo ausente: {key}.");
    private static double Number(JsonElement node, string key, double fallback) =>
        node.TryGetProperty(key, out var value) ? value.ValueKind == JsonValueKind.Number && value.TryGetDouble(out double n) && double.IsFinite(n) ?
        n : throw new InvalidDataException($"{key} precisa ser número finito.") : fallback;
    private static bool Bool(JsonElement node, string key, bool fallback) =>
        node.TryGetProperty(key, out var value) && value.ValueKind is JsonValueKind.True or JsonValueKind.False ? value.GetBoolean() : fallback;
    private static JsonElement Array(JsonElement node, string name) =>
        node.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.Array ? item : throw new InvalidDataException($"Array ausente: {name}.");

    private static void Copy(JsonElement source, string attr, Utf8JsonWriter writer, string name)
    {
        if (source.ValueKind != JsonValueKind.Object || !source.TryGetProperty(attr, out var value)) return;
        writer.WritePropertyName(name);
        value.WriteTo(writer);
    }

    private static void ValidateProperties(JsonElement node)
    {
        if (!node.TryGetProperty("properties", out var properties)) return;
        var names = new HashSet<string>(StringComparer.Ordinal);
        if (properties.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Lista de propriedades inválida.");
        foreach (var property in properties.EnumerateArray())
        {
            if (String(property, "name") is not { Length: > 0 } name || !names.Add(name) ||
                String(property, "type") is not { Length: > 0 } || !property.TryGetProperty("value", out _))
                throw new InvalidDataException("Propriedade Tiled sem tipo ou nome próprio.");
        }
    }

    private static bool Collision(JsonElement node)
    {
        if (!node.TryGetProperty("properties", out var properties)) return false;
        foreach (var property in properties.EnumerateArray())
        {
            if (String(property, "name") == "collision" && String(property, "type") == "bool")
                return Bool(property, "value", false);
        }
        return false;
    }
}
