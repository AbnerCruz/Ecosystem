using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lunet.Studio.Modules;

public sealed class ModularSprite
{
    public const string Initial = """
        {
          "version": 1,
          "width": 32,
          "height": 32,
          "origin": [16, 16],
          "clip": "montagem",
          "loop": true,
          "variants": {},
          "parts": []
        }
        """;

    public int Version { get; set; }
    public int Width { get; set; } = 32;
    public int Height { get; set; } = 32;
    public int[] Origin { get; set; } = [16, 16];
    public string Clip { get; set; } = "montagem";
    public bool Loop { get; set; } = true;
    public double[]? Durations { get; set; }
    public Dictionary<string, string> Variants { get; set; } = new(StringComparer.Ordinal);
    public ModulePart[] Parts { get; set; } = [];

    public static ModularSprite Parse(string json)
    {
        try
        {
            var file = JsonSerializer.Deserialize(json, ModuleJson.Default.ModularSprite) ?? throw new JsonException();
            file.Validate();
            return file;
        }
        catch (JsonException ex) { throw new InvalidDataException("Arquivo de peças inválido.", ex); }
    }

    public string ToJson() { Validate(); return JsonSerializer.Serialize(this, ModuleJson.Default.ModularSprite); }

    private void Validate()
    {
        if (Version != 1 || Width is < 1 or > 128 || Height is < 1 or > 128 || Origin is not { Length: 2 } ||
            string.IsNullOrWhiteSpace(Clip) || Variants is null || Parts is null || Parts.Length > 32)
            throw new InvalidDataException("Cabeçalho ou quantidade de peças inválidos.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var piece in Parts)
        {
            if (piece is null || string.IsNullOrWhiteSpace(piece.Id) || !ids.Add(piece.Id) ||
                string.IsNullOrWhiteSpace(piece.Source) || !piece.Source.EndsWith(".sprite.json", StringComparison.OrdinalIgnoreCase) ||
                piece.Source.IndexOfAny(['\\', ':', '\0']) >= 0 || piece.Source.Split('/').Any(segment => segment is "" or "." or "..") ||
                piece.Offset is not { Length: 2 } || piece.QuarterTurns is < 0 or > 3)
                throw new InvalidDataException("Peça inválida, repetida ou sem fonte .sprite.json.");
        }
        foreach (var (slot, variant) in Variants)
            if (string.IsNullOrWhiteSpace(slot) || string.IsNullOrWhiteSpace(variant) ||
                !Parts.Any(piece => piece.Enabled && piece.Slot == slot && piece.Variant == variant))
                throw new InvalidDataException($"Variante indisponível para o slot {slot}.");
    }

    public SpriteDocument Assemble(Func<string, string> read, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(read);
        Validate();
        var active = Parts.Where(piece => piece.Enabled && (piece.Slot is not { } slot ||
            !Variants.TryGetValue(slot, out string? variant) || piece.Variant == variant)).ToArray();
        if (active.Length == 0) throw new InvalidDataException("Selecione pelo menos uma peça.");
        var documents = new Dictionary<string, SpriteDocument>(StringComparer.Ordinal);
        var prepared = new List<(ModulePart Part, SpriteDocument Sprite, int[] Frames)>();
        int frameCount = -1;
        double[]? times = null;
        foreach (var piece in active)
        {
            token.ThrowIfCancellationRequested();
            if (!documents.TryGetValue(piece.Source, out var sprite))
                documents.Add(piece.Source, sprite = SpriteDocument.Parse(read(piece.Source)));
            int[] frames = Frames(piece, sprite);
            if (frameCount < 0)
            {
                frameCount = frames.Length;
                times = frames.Select(sprite.FrameDuration).ToArray();
            }
            if (frames.Length != frameCount || (Durations is null && !frames.Select(sprite.FrameDuration).SequenceEqual(times!)))
                throw new InvalidDataException($"Tempos ou sequência incompatíveis na peça {piece.Id}. Selecione um clip ou mapeie seus quadros.");
            prepared.Add((piece, sprite, frames));
        }
        if (Durations is { } duration)
        {
            if (duration.Length != frameCount || duration.Any(seconds => !(seconds >= 1d / 600 && seconds <= 3600d)))
                throw new InvalidDataException("Tempos de saída incompatíveis com a sequência escolhida.");
            times = duration;
        }
        if ((long)Width * Height * frameCount * active.Length > 4L * 1024 * 1024)
            throw new InvalidDataException("A composição excede o orçamento de pixels editáveis.");
        var output = SpriteDocument.Create(Width, Height);
        for (int frame = 1; frame < frameCount; frame++) output.AddFrame();
        output.SetLayer(0, active[0].Id, 255, visible: true, locked: false, SpriteLayerBlend.Normal);
        for (int layer = 0; layer < prepared.Count; layer++)
        {
            var (piece, sprite, frames) = prepared[layer];
            if (layer > 0) output.AddLayer(piece.Id);
            output.Layers[layer].Id = StableId("layer|" + piece.Id);
            var cel = new uint[sprite.Width * sprite.Height];
            for (int f = 0; f < frameCount; f++)
            {
                token.ThrowIfCancellationRequested();
                int sourceFrame = frames[f];
                sprite.CompositeFrame(sourceFrame, cel);
                var metadata = sprite.FrameInfo.Count == 0 ? null : sprite.FrameInfo[sourceFrame];
                float ox = metadata?.PivotX ?? 0, oy = metadata?.PivotY ?? 0;
                if (piece.Anchor is { Length: > 0 } anchor)
                {
                    if (metadata is null || !metadata.Anchors.TryGetValue(anchor, out var point))
                        throw new InvalidDataException($"Âncora {anchor} ausente no quadro {sourceFrame + 1} de {piece.Id}.");
                    (ox, oy) = (point[0], point[1]);
                }
                var destination = output.Frames[f];
                for (int y = 0; y < sprite.Height; y++)
                for (int x = 0; x < sprite.Width; x++)
                {
                    uint color = cel[y * sprite.Width + x];
                    if ((color >> 24) == 0) continue;
                    var (tx, ty) = Place(x, y);
                    tx = Math.Round(tx, MidpointRounding.AwayFromZero);
                    ty = Math.Round(ty, MidpointRounding.AwayFromZero);
                    if (tx >= 0 && tx < Width && ty >= 0 && ty < Height) destination[(int)ty * Width + (int)tx] = color;
                }
                if (metadata is not null)
                    foreach (var (name, point) in metadata.Anchors)
                    {
                        var (x, y) = Place(point[0], point[1]);
                        output.SetAnchor(f, $"{piece.Id}.{name}", (float)x, (float)y);
                    }

                (double X, double Y) Place(double x, double y)
                {
                    double dx = (x - ox) * (piece.FlipX ? -1 : 1);
                    double dy = (y - oy) * (piece.FlipY ? -1 : 1);
                    (dx, dy) = piece.QuarterTurns switch { 1 => (-dy, dx), 2 => (-dx, -dy), 3 => (dy, -dx), _ => (dx, dy) };
                    return (dx + Origin[0] + piece.Offset[0], dy + Origin[1] + piece.Offset[1]);
                }
            }
        }
        for (int frame = 0; frame < frameCount; frame++)
        {
            output.FrameInfo[frame].Id = StableId($"clip|{Clip}|{frame}");
            output.SetFrameInfo(frame, times![frame], Origin[0], Origin[1]);
        }
        output.SetClip(Clip, 0, frameCount - 1, Loop);
        output.SelectLayer(0);
        return output;
    }

    private static int[] Frames(ModulePart piece, SpriteDocument sprite)
    {
        if (piece.FrameMap is { } map)
        {
            if (map.Length == 0 || map.Length > 64 || map.Any(index => (uint)index >= (uint)sprite.Frames.Count))
                throw new InvalidDataException($"Mapeamento de quadros inválido em {piece.Id}.");
            return map;
        }
        if (piece.Clip is not { Length: > 0 }) return Enumerable.Range(0, sprite.Frames.Count).ToArray();
        var clip = sprite.Clips.SingleOrDefault(item => item.Name == piece.Clip)
            ?? throw new InvalidDataException($"Clip {piece.Clip} não encontrado em {piece.Source}.");
        var lookup = sprite.FrameInfo.Select((frame, index) => (frame.Id, index)).ToDictionary(item => item.Id, item => item.index);
        return clip.Frames.Select(id => lookup[id]).ToArray();
    }

    private static Guid StableId(string input) => new(SHA256.HashData(Encoding.UTF8.GetBytes(input)).AsSpan(0, 16));
}

public sealed class ModulePart
{
    public string Id { get; set; } = "";
    public string Source { get; set; } = "";
    public string? Slot { get; set; }
    public string? Variant { get; set; }
    public string? License { get; set; }
    public string? Clip { get; set; }
    public string? Anchor { get; set; }
    public int[]? FrameMap { get; set; }
    public int[] Offset { get; set; } = [0, 0];
    public int QuarterTurns { get; set; }
    public bool FlipX { get; set; }
    public bool FlipY { get; set; }
    public bool Enabled { get; set; } = true;
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ModularSprite))]
internal partial class ModuleJson : JsonSerializerContext;
