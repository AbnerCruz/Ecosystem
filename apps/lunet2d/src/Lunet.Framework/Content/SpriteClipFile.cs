using System.Collections.ObjectModel;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lunet.Graphics;

namespace Lunet.Content;

internal sealed class SpriteClipFile
{
    public int Version { get; set; }
    public string Texture { get; set; } = "";
    public SpriteSourceFrame[] Frames { get; set; } = [];
    public SpriteSourceClip[] Clips { get; set; } = [];

    internal SpriteAnimationClip Load(ContentManager content, string? clip)
    {
        if (Version != 1 || string.IsNullOrWhiteSpace(Texture) || Frames is not { Length: > 0 } || Clips is null)
            throw new InvalidDataException("Cabeçalho, textura ou quadros do clip inválidos.");
        var ids = new Dictionary<Guid, SpriteAnimationFrame>();
        var all = new SpriteAnimationFrame[Frames.Length];
        for (int i = 0; i < Frames.Length; i++)
        {
            var frame = Frames[i];
            if (frame is null || frame.Id == Guid.Empty || !float.IsFinite(frame.PivotX) || !float.IsFinite(frame.PivotY) || frame.Anchors is null)
                throw new InvalidDataException("ID, pivô ou âncoras do quadro inválidos.");
            var anchors = new Dictionary<string, Vector2>(StringComparer.Ordinal);
            foreach (var (name, point) in frame.Anchors)
            {
                if (string.IsNullOrWhiteSpace(name) || point is not [var x, var y] || !float.IsFinite(x) || !float.IsFinite(y))
                    throw new InvalidDataException("Âncora inválida.");
                anchors.Add(name, new Vector2(x, y));
            }
            var item = new SpriteAnimationFrame(new RectangleF(frame.X, frame.Y, frame.Width, frame.Height),
                frame.Duration, new(frame.PivotX, frame.PivotY), new ReadOnlyDictionary<string, Vector2>(anchors));
            if (!ids.TryAdd(frame.Id, item)) throw new InvalidDataException("ID de quadro duplicado.");
            all[i] = item;
        }
        var names = new HashSet<string>(StringComparer.Ordinal);
        SpriteSourceClip? chosen = null;
        foreach (var item in Clips)
        {
            if (item is null || string.IsNullOrWhiteSpace(item.Name) || !names.Add(item.Name) ||
                item.Frames is not { Length: > 0 } || item.Frames.Any(id => !ids.ContainsKey(id)))
                throw new InvalidDataException("Clip com nome ou referências inválidas.");
            if (item.Name == clip) chosen = item;
        }
        if (clip is not null && chosen is null) throw new KeyNotFoundException($"Clip não encontrado: {clip}");
        var texture = content.LoadTexture(Texture, TextureFilter.Point);
        try
        {
            return chosen is null ? new SpriteAnimationClip(texture, all) :
                new SpriteAnimationClip(texture, chosen.Frames.Select(id => ids[id]).ToArray(), chosen.Loop);
        }
        catch (ArgumentException ex) { throw new InvalidDataException("Região ou duração de quadro inválida.", ex); }
    }

    internal static SpriteClipFile Parse(string json)
    {
        try { return JsonSerializer.Deserialize(json, SpriteClipJsonContext.Default.SpriteClipFile) ?? throw new JsonException(); }
        catch (JsonException ex) { throw new InvalidDataException("JSON de clips inválido.", ex); }
    }
}

internal sealed class SpriteSourceFrame
{
    public Guid Id { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }
    public double Duration { get; set; }
    public float PivotX { get; set; }
    public float PivotY { get; set; }
    public Dictionary<string, float[]> Anchors { get; set; } = [];
}
internal sealed class SpriteSourceClip
{
    public string Name { get; set; } = "";
    public bool Loop { get; set; } = true;
    public Guid[] Frames { get; set; } = [];
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(SpriteClipFile))]
internal partial class SpriteClipJsonContext : JsonSerializerContext;
