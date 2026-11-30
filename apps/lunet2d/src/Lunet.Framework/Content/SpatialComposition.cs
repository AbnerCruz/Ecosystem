using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lunet.Graphics;
using Lunet.Pathfinding;

namespace Lunet.Content;

/// <summary>Instâncias de recursos visuais, câmeras e transformações de uma composição espacial.</summary>
/// <example>
/// <code>
/// using var composition = content.LoadSpatialComposition("Compositions/vila.composition.json");
/// var camera = composition.CreateCamera("principal", device.ViewSize.X / device.ViewSize.Y);
/// device.Clear(composition.Background);
/// device.ClearDepth();
/// composition.Draw(camera, Matrix4x4.Identity);
/// </code>
/// </example>
/// <remarks>O jogo escolhe quando desenhar, em que câmera e alvo. A composição preserva a ordem declarada e a GPU resolve profundidade.</remarks>
public sealed class SpatialComposition : IDisposable
{
    private readonly CompositionDocument _document;
    private readonly Entry[] _entries;
    private readonly List<IDisposable> _owned = [];
    private bool _disposed;
    private readonly Matrix4x4[] _mapInstances = new Matrix4x4[2048];

    private sealed record Entry(CompositionObject Node, Matrix4x4 Transform, bool Hidden)
    {
        public StaticModel? Model { get; init; }
        public SpatialSprite? Sprite { get; init; }
        public MapLayer[]? Layers { get; init; }
        public MeshDrawState? State { get; init; }
    }
    private sealed record MapLayer(SpatialSprite Sprite, Vector3[] Positions, Vector3 Min, Vector3 Max, bool Translucent);

    internal SpatialComposition(CompositionDocument document, GraphicsDevice device, ContentManager content)
    {
        _document = document;
        _entries = new Entry[document.Objects.Length];
        var worlds = document.Worlds(out var hidden);
        var sprites = new Dictionary<(string Path, Vector2 Size, Vector2 Pivot, RectangleF? Region), SpatialSprite>();
        var maps = new Dictionary<(string Path, Vector2 Cell, float LayerGap), MapLayer[]>();

        try
        {
            for (int i = 0; i < _entries.Length; i++)
            {
                var node = document.Objects[i];
                var entry = new Entry(node, worlds[i], hidden[i]);
                _entries[i] = node.Kind switch
                {
                    CompositionKind.Mesh => entry with { Model = content.LoadStaticModel(node.Source!) },
                    CompositionKind.Sprite => entry with { Sprite = LoadSprite(node), State = SpriteState(node.AlphaCutoff) },
                    CompositionKind.TileMap => entry with { Layers = LoadMap(node), State = SpriteState(node.AlphaCutoff ?? 0.5f) },
                    _ => entry
                };
            }
        }
        catch
        {
            Dispose();
            throw;
        }

        SpatialSprite LoadSprite(CompositionObject node)
        {
            RectangleF? region = node.Region is { } rect ? new RectangleF(rect[0], rect[1], rect[2], rect[3]) : null;
            var key = (node.Source!, CompositionDocument.Vector2(node.Size, Vector2.One),
                CompositionDocument.Vector2(node.Anchor, new Vector2(0.5f)), region);
            if (sprites.TryGetValue(key, out var sprite)) return sprite;
            var texture = content.LoadTexture(key.Item1);
            sprite = device.CreateSpatialSprite(texture, key.Item2, key.Item3, key.Item4);
            _owned.Add(sprite);
            return sprites[key] = sprite;
        }

        MapLayer[] LoadMap(CompositionObject node)
        {
            var key = (node.Source!, CompositionDocument.Vector2(node.Size, Vector2.One), node.LayerGap);
            if (maps.TryGetValue(key, out var known)) return known;
            var map = content.LoadTileMap(key.Item1);
            var texture = content.LoadTexture(map.TexturePath, TextureFilter.Point);
            if (texture.Width % map.TileWidth != 0 || texture.Height % map.TileHeight != 0)
                throw new InvalidDataException($"O mapa {key.Item1} precisa de atlas com tiles completos.");
            int columns = texture.Width / map.TileWidth;
            int capacity = checked(columns * (texture.Height / map.TileHeight));
            var regions = new Dictionary<(int Index, byte Alpha), SpatialSprite>();
            var result = new List<MapLayer>();
            for (int layer = 0; layer < map.LayerCount; layer++)
            {
                byte alpha = (byte)MathF.Round(map.GetLayerOpacity(layer) * 255);
                if (!map.IsLayerVisible(layer) || alpha == 0) continue;
                const int chunkSide = 24;
                var tiles = new Dictionary<(int Region, int X, int Y), List<Vector3>>();
                for (int y = 0; y < map.Height; y++)
                for (int x = 0; x < map.Width; x++)
                {
                    int index = map.GetTile(layer, new GridPoint(x, y)) - 1;
                    if (index < 0) continue;
                    if (index >= capacity) throw new InvalidDataException($"Tile {index + 1} ausente no atlas de {key.Item1}.");
                    var bucket = (index, x / chunkSide, y / chunkSide);
                    if (!tiles.TryGetValue(bucket, out var positions)) tiles[bucket] = positions = [];
                    positions.Add(new Vector3(x * key.Item2.X, -y * key.Item2.Y, layer * key.LayerGap));
                }
                foreach (var (bucket, positions) in tiles)
                {
                    int index = bucket.Region;
                    if (!regions.TryGetValue((index, alpha), out var sprite))
                    {
                        var source = new RectangleF(index % columns * map.TileWidth, index / columns * map.TileHeight,
                            map.TileWidth, map.TileHeight);
                        sprite = device.CreateSpatialSprite(texture, key.Item2, Vector2.Zero, source, Color.White.WithAlpha(alpha));
                        _owned.Add(sprite);
                        regions[(index, alpha)] = sprite;
                    }
                    Vector3 min = positions[0], max = min;
                    foreach (var position in positions)
                    {
                        min = Vector3.Min(min, position);
                        max = Vector3.Max(max, position);
                    }
                    min.Y -= key.Item2.Y;
                    max.X += key.Item2.X;
                    result.Add(new MapLayer(sprite, positions.ToArray(), min, max, alpha != 255));
                }
            }
            return maps[key] = result.ToArray();
        }
    }

    private static MeshDrawState SpriteState(float? cutoff) => cutoff.HasValue
        ? new MeshDrawState { AlphaCutoff = cutoff, Sampler = SamplerState.PointClamp }
        : new MeshDrawState { Blend = BlendState.Alpha, DepthWrite = false };

    /// <summary>Cor de fundo declarada no recurso.</summary>
    public Color Background => new((byte)_document.Background![0], (byte)_document.Background[1], (byte)_document.Background[2], (byte)_document.Background[3]);

    /// <summary>Cria uma câmera declarada no recurso para o aspecto atual.</summary>
    /// <param name="id">Nome da câmera.</param>
    /// <param name="aspect">Largura dividida pela altura.</param>
    /// <returns>Câmera pronta para projeção, picking ou desenho.</returns>
    public Camera3D CreateCamera(string id, float aspect)
    {
        if (!(aspect > 0 && float.IsFinite(aspect))) throw new ArgumentOutOfRangeException(nameof(aspect));
        var camera = _document.Cameras.FirstOrDefault(item => item.Id == id) ??
            throw new KeyNotFoundException($"Câmera ausente: {id}");
        var eye = CompositionDocument.Vector3(camera.Eye, default);
        var target = CompositionDocument.Vector3(camera.Target, default);
        var up = CompositionDocument.Vector3(camera.Up, Vector3.UnitY);
        Matrix4x4 projection = camera.OrthographicHeight is float height
            ? Matrix4x4.CreateOrthographic(height * aspect, height, camera.Near, camera.Far)
            : Matrix4x4.CreatePerspectiveFieldOfView(camera.VerticalFov, aspect, camera.Near, camera.Far);
        return new Camera3D(Matrix4x4.CreateLookAt(eye, target, up), projection);
    }

    /// <summary>Consulta a transformação resolvida de uma instância, incluindo seu grupo pai.</summary>
    /// <param name="id">ID da instância.</param>
    /// <returns>Transformação para o sistema de coordenadas da composição.</returns>
    public Matrix4x4 Transform(string id)
    {
        foreach (var entry in _entries)
            if (entry.Node.Id == id) return entry.Transform;
        throw new KeyNotFoundException($"Instância ausente: {id}");
    }

    /// <summary>Desenha os recursos visíveis usando a câmera do chamador.</summary>
    /// <param name="camera">Câmera usada para projeção e billboards.</param>
    /// <param name="world">Transformação adicional para a composição.</param>
    public void Draw(Camera3D camera, Matrix4x4 world)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentNullException.ThrowIfNull(camera);
        if (!Camera3D.IsFinite(world)) throw new ArgumentOutOfRangeException(nameof(world));
        foreach (var entry in _entries)
        {
            if (entry.Hidden) continue;
            Matrix4x4 transform = entry.Transform * world;
            if (entry.Model is { } model) model.Draw(camera, transform);
            if (entry.Sprite is { } sprite)
            {
                if (entry.Node.Billboard is BillboardMode mode)
                {
                    var scale = new Vector2(new Vector3(transform.M11, transform.M12, transform.M13).Length(),
                        new Vector3(transform.M21, transform.M22, transform.M23).Length());
                    sprite.DrawBillboard(camera, transform.Translation, scale, mode, state: entry.State);
                }
                else sprite.Draw(camera, transform, entry.State);
            }
            if (entry.Layers is not { } layers) continue;
            Matrix4x4 clip = transform * camera.ViewProjection;
            foreach (var layer in layers)
            {
                if (Outside(clip, layer.Min, layer.Max)) continue;
                for (int offset = 0; offset < layer.Positions.Length; offset += _mapInstances.Length)
                {
                    int count = Math.Min(_mapInstances.Length, layer.Positions.Length - offset);
                    for (int i = 0; i < count; i++)
                        _mapInstances[i] = Matrix4x4.CreateTranslation(layer.Positions[offset + i]) * transform;
                    layer.Sprite.DrawInstances(camera, _mapInstances.AsSpan(0, count), layer.Translucent ? null : entry.State);
                }
            }
        }
    }

    private static bool Outside(Matrix4x4 clip, Vector3 min, Vector3 max)
    {
        // Tiles are coplanar. When all four corners miss one clip plane,
        // every tile in the chunk misses it as well.
        int common = 63;
        for (int corner = 0; corner < 4; corner++)
        {
            var point = new Vector4((corner & 1) == 0 ? min.X : max.X, (corner & 2) == 0 ? min.Y : max.Y, min.Z, 1);
            var p = Vector4.Transform(point, clip);
            int outside = (p.X < -p.W ? 1 : 0) | (p.X > p.W ? 2 : 0) | (p.Y < -p.W ? 4 : 0) |
                (p.Y > p.W ? 8 : 0) | (p.Z < 0 ? 16 : 0) | (p.Z > p.W ? 32 : 0);
            common &= outside;
        }
        return common != 0;
    }

    /// <summary>Libera a geometria criada para sprites e mapas. Os recursos Content podem ser usados por outras composições.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        foreach (var resource in _owned) resource.Dispose();
        _owned.Clear();
    }
}

internal enum CompositionKind { Group, Mesh, Sprite, TileMap }
internal sealed class CompositionObject
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string? Parent { get; set; }
    public CompositionKind Kind { get; set; }
    public string? Source { get; set; }
    public bool Hidden { get; set; }
    public float[]? Position { get; set; }
    public float[]? Scale { get; set; }
    public float[]? Rotation { get; set; }
    public float[]? Pivot { get; set; }
    public float[]? Size { get; set; }
    public float[]? Anchor { get; set; }
    public float[]? Region { get; set; }
    public float? AlphaCutoff { get; set; }
    public BillboardMode? Billboard { get; set; }
    public float LayerGap { get; set; } = 0.01f;
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}
internal sealed class CompositionCamera
{
    public string Id { get; set; } = "";
    public float[] Eye { get; set; } = [0, 2, 6];
    public float[] Target { get; set; } = [0, 0, 0];
    public float[]? Up { get; set; }
    public float Near { get; set; } = 0.05f;
    public float Far { get; set; } = 1000;
    public float VerticalFov { get; set; } = 1f;
    public float? OrthographicHeight { get; set; }
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }
}

internal sealed class CompositionDocument
{
    public int Version { get; set; }
    public int[]? Background { get; set; } = [22, 25, 35, 255];
    public CompositionObject[] Objects { get; set; } = [];
    public CompositionCamera[] Cameras { get; set; } = [];
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    internal static CompositionDocument Parse(string text)
    {
        CompositionDocument document;
        try
        {
            document = JsonSerializer.Deserialize(text, CompositionJsonContext.Default.CompositionDocument) ??
                throw new JsonException();
        }
        catch (JsonException ex) { throw new InvalidDataException("JSON de composição inválido.", ex); }
        _ = document.Worlds(out _);
        return document;
    }

    internal Matrix4x4[] Worlds(out bool[] hidden)
    {
        if (Version != 1 || Background is not { Length: 4 } || Background.Any(channel => channel is < 0 or > 255) || Objects is null || Cameras is null)
            throw new InvalidDataException("Versão ou cabeçalho da composição inválido.");
        var id = new Dictionary<string, int>(StringComparer.Ordinal);
        var world = new Matrix4x4[Objects.Length];
        hidden = new bool[Objects.Length];
        var parents = new int[Objects.Length];
        var children = new List<int>?[Objects.Length];
        var ready = new Queue<int>();
        for (int i = 0; i < Objects.Length; i++)
        {
            var node = Objects[i];
            if (node is null || string.IsNullOrWhiteSpace(node.Id) || !Enum.IsDefined(node.Kind) || !id.TryAdd(node.Id, i))
                throw new InvalidDataException("ID ausente, duplicado ou tipo inválido de instância.");
            ValidateResource(node);
            world[i] = Local(node);
            hidden[i] = node.Hidden;
        }
        for (int i = 0; i < Objects.Length; i++)
        {
            if (Objects[i].Parent is not { } parent)
            {
                parents[i] = -1;
                ready.Enqueue(i);
                continue;
            }
            if (!id.TryGetValue(parent, out int at) || Objects[at].Kind != CompositionKind.Group)
                throw new InvalidDataException($"Grupo pai ausente: {parent}");
            parents[i] = at;
            (children[at] ??= []).Add(i);
        }
        int visited = 0;
        while (ready.TryDequeue(out int node))
        {
            if (parents[node] >= 0)
            {
                world[node] *= world[parents[node]];
                hidden[node] |= hidden[parents[node]];
            }
            if (!Camera3D.IsFinite(world[node])) throw new InvalidDataException($"Transformação inválida: {Objects[node].Id}");
            if (children[node] is { } childList)
                foreach (int child in childList) ready.Enqueue(child);
            visited++;
        }
        if (visited != Objects.Length) throw new InvalidDataException("A composição contém um ciclo entre grupos.");
        var cameraIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var camera in Cameras)
        {
            if (camera is null || string.IsNullOrWhiteSpace(camera.Id) || !cameraIds.Add(camera.Id) ||
                !Valid(camera.Eye, 3, required: true) || !Valid(camera.Target, 3, required: true) || !Valid(camera.Up, 3) ||
                !(camera.Near > 0 && camera.Far > camera.Near && float.IsFinite(camera.Far)) ||
                (camera.OrthographicHeight is float height ? !(height > 0 && float.IsFinite(height)) : !(camera.VerticalFov > 0 && camera.VerticalFov < MathF.PI)))
                throw new InvalidDataException("Câmera inválida ou repetida.");
            var direction = Vector3(camera.Target, default) - Vector3(camera.Eye, default);
            if (!(System.Numerics.Vector3.Cross(direction, Vector3(camera.Up, System.Numerics.Vector3.UnitY)).LengthSquared() > 1e-12f))
                throw new InvalidDataException($"A câmera {camera.Id} tem direção ou eixo inválido.");
        }
        return world;
    }

    internal static Vector3 Vector3(float[]? v, Vector3 fallback) => v is null ? fallback : new(v[0], v[1], v[2]);
    internal static Vector2 Vector2(float[]? v, Vector2 fallback) => v is null ? fallback : new(v[0], v[1]);

    private static bool Valid(float[]? value, int n, bool required = false) =>
        value is null ? !required : value.Length == n && value.All(float.IsFinite);

    private static Matrix4x4 Local(CompositionObject node)
    {
        if (!Valid(node.Position, 3) || !Valid(node.Scale, 3) || !Valid(node.Pivot, 3) || !Valid(node.Rotation, 4))
            throw new InvalidDataException($"Componentes de transformação inválidos: {node.Id}");
        var rotation = node.Rotation is { } q ? new Quaternion(q[0], q[1], q[2], q[3]) : Quaternion.Identity;
        float lengthSquared = rotation.LengthSquared();
        if (!(lengthSquared > 0 && float.IsFinite(lengthSquared))) throw new InvalidDataException($"Rotação inválida: {node.Id}");
        return Matrix4x4.CreateTranslation(-Vector3(node.Pivot, default)) *
            Matrix4x4.CreateScale(Vector3(node.Scale, System.Numerics.Vector3.One)) *
            Matrix4x4.CreateFromQuaternion(Quaternion.Normalize(rotation)) * Matrix4x4.CreateTranslation(Vector3(node.Position, default));
    }

    private static void ValidateResource(CompositionObject node)
    {
        string extension = node.Kind switch
        {
            CompositionKind.Mesh => ".glb",
            CompositionKind.Sprite => ".png",
            CompositionKind.TileMap => ".tilemap.json",
            _ => ""
        };
        if (extension.Length != 0 && (string.IsNullOrWhiteSpace(node.Source) ||
            !node.Source.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ||
            node.Source.IndexOfAny(['\\', ':', '\0']) >= 0 || node.Source.Split('/').Any(segment => segment is "" or "." or "..")))
            throw new InvalidDataException($"Referência de recurso inválida: {node.Id}");
        if (!Valid(node.Size, 2) || node.Size?.Any(value => value <= 0) == true || !Valid(node.Anchor, 2) ||
            !Valid(node.Region, 4) || !(node.LayerGap >= 0 && float.IsFinite(node.LayerGap)) ||
            (node.AlphaCutoff is float alpha && !(alpha >= 0 && alpha <= 1)) ||
            (node.Billboard.HasValue && !Enum.IsDefined(node.Billboard.Value)))
            throw new InvalidDataException($"Propriedades visuais inválidas: {node.Id}");
    }
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(CompositionDocument))]
internal partial class CompositionJsonContext : JsonSerializerContext;
