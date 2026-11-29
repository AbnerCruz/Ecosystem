using System.Text.Json.Serialization;

namespace Lunet.Studio;

public enum SpriteLayerBlend { Normal, Multiply, Additive }

public sealed class SpriteLayer
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public string Name { get; set; } = "";
    public byte Opacity { get; set; } = 255;
    public bool Visible { get; set; } = true;
    public bool Locked { get; set; }
    public SpriteLayerBlend Blend { get; set; }
    public List<uint[]> Cels { get; set; } = [];

    internal SpriteLayer Copy() => new()
    {
        Id = Id, Name = Name, Opacity = Opacity, Visible = Visible, Locked = Locked, Blend = Blend,
        Cels = Cels.Select(cel => (uint[])cel.Clone()).ToList()
    };
}

public sealed class SpriteFrameInfo
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public double? Duration { get; set; }
    public float PivotX { get; set; }
    public float PivotY { get; set; }
    public Dictionary<string, float[]> Anchors { get; set; } = new(StringComparer.Ordinal);
    internal SpriteFrameInfo Copy(bool newIdentity = false) => new()
    {
        Id = newIdentity ? Guid.NewGuid() : Id, Duration = Duration, PivotX = PivotX, PivotY = PivotY,
        Anchors = Anchors.ToDictionary(pair => pair.Key, pair => (float[])pair.Value.Clone(), StringComparer.Ordinal)
    };
}

public sealed class SpriteClip
{
    public string Name { get; set; } = "";
    public bool Loop { get; set; } = true;
    public List<Guid> Frames { get; set; } = [];
}

internal sealed class SpriteFile
{
    public int Version { get; set; } = 1;
    public int Width { get; set; } = 32;
    public int Height { get; set; } = 32;
    public int Fps { get; set; } = 8;
    public List<uint[]>? Frames { get; set; }
    public List<SpriteLayer>? Layers { get; set; }
    public List<SpriteFrameInfo>? FrameInfo { get; set; }
    public List<SpriteClip>? Clips { get; set; }
}

[JsonSourceGenerationOptions(WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, UseStringEnumConverter = true)]
[JsonSerializable(typeof(SpriteFile))]
internal partial class SpriteJsonContext : JsonSerializerContext;
