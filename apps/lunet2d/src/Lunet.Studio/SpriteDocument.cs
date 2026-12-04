using System.Text.Json;

namespace Lunet.Studio;

/// <summary>Inspectable sprite source: ARGB pixels, row-major frames, uniform FPS.</summary>
public sealed class SpriteDocument
{
    public int Version { get; set; } = 1;
    public int Width { get; set; } = 32;
    public int Height { get; set; } = 32;
    public int Fps { get; set; } = 8;
    private List<uint[]> _flatFrames = [new uint[32 * 32]];
    private List<SpriteLayer>? _layers;
    private List<SpriteFrameInfo>? _frameInfo;
    private List<SpriteClip> _clips = [];
    private int _active;

    public List<uint[]> Frames
    {
        get => _layers is null ? _flatFrames : _layers[_active].Cels;
        set { if (_layers is null) _flatFrames = value; else _layers[_active].Cels = value; }
    }

    public IReadOnlyList<SpriteLayer> Layers => _layers is null ? [] : _layers.AsReadOnly();
    public IReadOnlyList<SpriteFrameInfo> FrameInfo => _frameInfo is null ? [] : _frameInfo.AsReadOnly();
    public IReadOnlyList<SpriteClip> Clips => _clips.AsReadOnly();
    public int ActiveLayer => _active;
    public bool CanEditLayer => _layers is null || !_layers[_active].Locked;
    internal Guid ActiveLayerId => _layers is null ? Guid.Empty : _layers[_active].Id;
    internal long RawBytes => (long)Width * Height * Frames.Count * (_layers?.Count ?? 1) * sizeof(uint);
    private const int LayerLimit = 32;
    private const long PixelLimit = 4L * 1024 * 1024;

    public static SpriteDocument Create(int size) => Create(size, size);
    public static SpriteDocument Create(int width, int height) =>
        new() { Width = width, Height = height, Frames = [new uint[CheckedSize(width, height)]] };
    private static int CheckedSize(int w, int h)
    {
        if (w is < 1 or > 128 || h is < 1 or > 128) throw new InvalidDataException("Dimensões devem ficar entre 1 e 128 pixels.");
        return w * h;
    }

    public void Validate()
    {
        int size = CheckedSize(Width, Height);
        if (Fps is < 1 or > 60) throw new InvalidDataException("FPS fora do intervalo de 1 a 60.");
        if (Version == 1)
        {
            if (_layers is not null || _flatFrames is not { Count: >= 1 and <= 64 } || _flatFrames.Any(f => f is null || f.Length != size))
                throw new InvalidDataException("Frames do Sprite v1 inválidos.");
            return;
        }
        if (Version != 2 || _layers is not { Count: >= 1 and <= LayerLimit } || _frameInfo is not { Count: >= 1 and <= 64 } ||
            (long)size * _frameInfo.Count * _layers.Count > PixelLimit)
            throw new InvalidDataException("O documento excede os limites de dimensões, camadas ou quadros.");
        var layerIds = new HashSet<Guid>();
        foreach (var layer in _layers)
        {
            if (layer is null || layer.Id == Guid.Empty || !layerIds.Add(layer.Id) || string.IsNullOrWhiteSpace(layer.Name) ||
                !Enum.IsDefined(layer.Blend) || layer.Cels is null || layer.Cels.Count != _frameInfo.Count ||
                layer.Cels.Any(cel => cel is null || cel.Length != size))
                throw new InvalidDataException("Uma camada contém ID, nome ou cels inválidos.");
        }
        var frameIds = new HashSet<Guid>();
        foreach (var info in _frameInfo)
        {
            if (info is null || info.Id == Guid.Empty || !frameIds.Add(info.Id) ||
                (info.Duration is double duration && !(duration >= 1d / 600 && duration <= 3600d)) ||
                !float.IsFinite(info.PivotX) || !float.IsFinite(info.PivotY) || info.Anchors is null ||
                info.Anchors.Any(anchor => string.IsNullOrWhiteSpace(anchor.Key) || anchor.Value is not { Length: 2 } || !anchor.Value.All(float.IsFinite)))
                throw new InvalidDataException("Um quadro contém ID, duração ou âncoras inválidas.");
        }
        var clipNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var clip in _clips)
        {
            if (clip is null || string.IsNullOrWhiteSpace(clip.Name) || !clipNames.Add(clip.Name) ||
                clip.Frames is not { Count: > 0 } || clip.Frames.Any(id => !frameIds.Contains(id)))
                throw new InvalidDataException("Um clip contém nome ou referências a quadros inválidos.");
        }
    }

    public string ToJson()
    {
        Validate();
        var file = new SpriteFile
        {
            Version = Version, Width = Width, Height = Height, Fps = Fps,
            Frames = Version == 1 ? _flatFrames : null,
            Layers = _layers, FrameInfo = _frameInfo, Clips = Version == 2 ? _clips : null
        };
        return JsonSerializer.Serialize(file, SpriteJsonContext.Default.SpriteFile);
    }

    public static SpriteDocument Parse(string json)
    {
        if (json.Length > 72_000_000) throw new InvalidDataException("Sprite excede o limite de fonte.");
        SpriteFile file;
        try { file = JsonSerializer.Deserialize(json, SpriteJsonContext.Default.SpriteFile) ?? throw new JsonException("Documento vazio."); }
        catch (JsonException ex) { throw new InvalidDataException("JSON de sprite inválido.", ex); }
        if ((file.Version == 1 && (file.Layers is not null || file.FrameInfo is not null || file.Clips is not null)) ||
            (file.Version == 2 && file.Frames is not null))
            throw new InvalidDataException("O sprite mistura estruturas de versões diferentes.");
        var document = new SpriteDocument
        {
            Version = file.Version, Width = file.Width, Height = file.Height, Fps = file.Fps,
            _flatFrames = file.Frames ?? [],
            _layers = file.Layers, _frameInfo = file.FrameInfo, _clips = file.Clips ?? []
        };
        document.Validate();
        return document;
    }

    private void Upgrade()
    {
        if (_layers is not null) return;
        _layers = [new SpriteLayer { Name = "Base", Cels = _flatFrames }];
        _frameInfo = _flatFrames.Select(_ => new SpriteFrameInfo()).ToList();
        _flatFrames = [];
        Version = 2;
    }

    public void SelectLayer(int index)
    {
        if (_layers is null && index == 0) return;
        if (_layers is null || (uint)index >= (uint)_layers.Count) throw new ArgumentOutOfRangeException(nameof(index));
        _active = index;
    }

    public void AddLayer(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        int count = _layers?.Count ?? 1;
        if (count >= LayerLimit || (long)(count + 1) * Frames.Count * Width * Height > PixelLimit)
            throw new InvalidOperationException("O documento atingiu o orçamento de camadas.");
        Upgrade();
        _layers!.Add(new SpriteLayer { Name = name, Cels = Frames.Select(_ => new uint[Width * Height]).ToList() });
        _active = _layers.Count - 1;
    }

    public void RemoveLayer(int index)
    {
        if (_layers is not { Count: > 1 }) return;
        _layers.RemoveAt(index);
        _active = Math.Clamp(_active > index ? _active - 1 : _active, 0, _layers.Count - 1);
    }

    public void MoveLayer(int index, int step)
    {
        if (_layers is null) return;
        int destination = (int)Math.Clamp((long)index + step, 0, _layers.Count - 1);
        var previous = ActiveLayerId;
        var layer = _layers[index];
        _layers.RemoveAt(index);
        _layers.Insert(destination, layer);
        _active = _layers.FindIndex(layer => layer.Id == previous);
    }

    public void SetLayer(int index, string name, byte opacity, bool visible, bool locked, SpriteLayerBlend blend)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!Enum.IsDefined(blend)) throw new ArgumentOutOfRangeException(nameof(blend));
        Upgrade();
        var layer = _layers![index];
        (layer.Name, layer.Opacity, layer.Visible, layer.Locked, layer.Blend) = (name, opacity, visible, locked, blend);
    }

    public void AddFrame(int copyFrom = -1)
    {
        int count = Frames.Count;
        if (count >= 64 || (long)(count + 1) * Width * Height * (_layers?.Count ?? 1) > PixelLimit)
            throw new InvalidOperationException("O documento atingiu o orçamento de quadros.");
        if (copyFrom >= count) throw new ArgumentOutOfRangeException(nameof(copyFrom));
        uint[] Cel(List<uint[]> cels) => copyFrom < 0 ? new uint[Width * Height] : (uint[])cels[copyFrom].Clone();
        if (_layers is null) { Frames.Add(Cel(Frames)); return; }
        foreach (var layer in _layers) layer.Cels.Add(Cel(layer.Cels));
        _frameInfo!.Add(copyFrom < 0 ? new SpriteFrameInfo() : _frameInfo[copyFrom].Copy(newIdentity: true));
    }

    public void RemoveFrame(int index)
    {
        if (Frames.Count <= 1) return;
        if (_layers is null) { Frames.RemoveAt(index); return; }
        foreach (var layer in _layers) layer.Cels.RemoveAt(index);
        Guid removed = _frameInfo![index].Id;
        _frameInfo.RemoveAt(index);
        foreach (var clip in _clips) clip.Frames.RemoveAll(id => id == removed);
        _clips.RemoveAll(clip => clip.Frames.Count == 0);
    }

    public double FrameDuration(int frame) => _frameInfo?[frame].Duration ?? 1d / Fps;

    public void SetFrameInfo(int frame, double? duration, float pivotX, float pivotY)
    {
        if ((duration is double seconds && !(seconds >= 1d / 600 && seconds <= 3600d)) ||
            !float.IsFinite(pivotX) || !float.IsFinite(pivotY))
            throw new ArgumentOutOfRangeException(nameof(duration));
        Upgrade();
        var info = _frameInfo![frame];
        (info.Duration, info.PivotX, info.PivotY) = (duration, pivotX, pivotY);
    }

    public void SetAnchor(int frame, string name, float x, float y)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (!float.IsFinite(x) || !float.IsFinite(y)) throw new ArgumentOutOfRangeException(nameof(x));
        Upgrade();
        _frameInfo![frame].Anchors[name] = [x, y];
    }

    public void SetClip(string name, int first, int last, bool loop)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        if (first < 0 || first > last || last >= Frames.Count) throw new ArgumentOutOfRangeException(nameof(first));
        Upgrade();
        var clip = _clips.FirstOrDefault(item => item.Name == name);
        if (clip is null) _clips.Add(clip = new SpriteClip { Name = name });
        clip.Frames = _frameInfo!.Skip(first).Take(last - first + 1).Select(info => info.Id).ToList();
        clip.Loop = loop;
    }

    public byte[] ClipMetadata(string texture)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(texture);
        Validate();
        if (_frameInfo is null) throw new InvalidOperationException("A folha legada não possui metadados de clips.");
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", 1);
            writer.WriteString("texture", texture);
            writer.WriteStartArray("frames");
            for (int i = 0; i < _frameInfo.Count; i++)
            {
                var frame = _frameInfo[i];
                writer.WriteStartObject();
                writer.WriteString("id", frame.Id);
                writer.WriteNumber("x", i * Width);
                writer.WriteNumber("y", 0);
                writer.WriteNumber("width", Width);
                writer.WriteNumber("height", Height);
                writer.WriteNumber("duration", FrameDuration(i));
                writer.WriteNumber("pivotX", frame.PivotX);
                writer.WriteNumber("pivotY", frame.PivotY);
                writer.WriteStartObject("anchors");
                foreach (var (name, point) in frame.Anchors.OrderBy(item => item.Key, StringComparer.Ordinal))
                {
                    writer.WriteStartArray(name);
                    writer.WriteNumberValue(point[0]);
                    writer.WriteNumberValue(point[1]);
                    writer.WriteEndArray();
                }
                writer.WriteEndObject();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteStartArray("clips");
            foreach (var clip in _clips)
            {
                writer.WriteStartObject();
                writer.WriteString("name", clip.Name);
                writer.WriteBoolean("loop", clip.Loop);
                writer.WriteStartArray("frames");
                foreach (Guid id in clip.Frames) writer.WriteStringValue(id);
                writer.WriteEndArray();
                writer.WriteEndObject();
            }
            writer.WriteEndArray();
            writer.WriteEndObject();
        }
        return stream.ToArray();
    }

    internal List<uint[]>? FrameLayer(Guid id)
    {
        if (_layers is null) return id == Guid.Empty ? _flatFrames : null;
        return _layers.FirstOrDefault(layer => layer.Id == id)?.Cels;
    }

    internal SpriteDocument Duplicate()
    {
        var copy = new SpriteDocument();
        copy.Restore(this);
        return copy;
    }

    internal void Restore(SpriteDocument source)
    {
        (Version, Width, Height, Fps, _active) = (source.Version, source.Width, source.Height, source.Fps, source._active);
        _flatFrames = source._flatFrames.Select(cel => (uint[])cel.Clone()).ToList();
        _layers = source._layers?.Select(layer => layer.Copy()).ToList();
        _frameInfo = source._frameInfo?.Select(info => info.Copy()).ToList();
        _clips = source._clips.Select(clip => new SpriteClip { Name = clip.Name, Loop = clip.Loop, Frames = [.. clip.Frames] }).ToList();
    }

    public void CompositeFrame(int frame, Span<uint> destination, ReadOnlySpan<uint> activeOverride = default)
    {
        if (destination.Length != Width * Height || (!activeOverride.IsEmpty && activeOverride.Length != destination.Length))
            throw new ArgumentException("O buffer deve ter o tamanho do quadro.", nameof(destination));
        if (_layers is null)
        {
            (activeOverride.IsEmpty ? _flatFrames[frame].AsSpan() : activeOverride).CopyTo(destination);
            return;
        }
        destination.Clear();
        for (int l = 0; l < _layers.Count; l++)
        {
            var layer = _layers[l];
            if (!layer.Visible || layer.Opacity == 0) continue;
            var cel = l == _active && !activeOverride.IsEmpty ? activeOverride : layer.Cels[frame];
            for (int i = 0; i < destination.Length; i++)
                destination[i] = CompositePixel(destination[i], cel[i], layer.Opacity, layer.Blend);
        }
    }

    private static uint CompositePixel(uint destination, uint source, int opacity, SpriteLayerBlend blend)
    {
        int sa = ((int)(source >> 24) * opacity + 127) / 255;
        if (sa == 0) return destination;
        int da = (int)(destination >> 24);
        if (da == 0 || (sa == 255 && blend == SpriteLayerBlend.Normal)) return ((uint)sa << 24) | (source & 0x00FF_FFFFu);
        int coverage = sa * 255 + da * (255 - sa);
        uint result = (uint)((coverage + 127) / 255) << 24;
        for (int shift = 0; shift <= 16; shift += 8)
        {
            int front = (byte)(source >> shift), behind = (byte)(destination >> shift);
            int merged = blend switch
            {
                SpriteLayerBlend.Multiply => (front * behind + 127) / 255,
                SpriteLayerBlend.Additive => Math.Min(255, front + behind),
                _ => front
            };
            int premultiplied = (255 - sa) * da * behind + (255 - da) * sa * front + sa * da * merged;
            result |= (uint)((premultiplied + coverage / 2) / coverage) << shift;
        }
        return result;
    }

    public void Stroke(int frame, int x0, int y0, int x1, int y1, uint color)
    {
        // Bresenham fills gaps between touch samples, including fast stylus movement.
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1, dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1, error = dx + dy;
        while (true)
        {
            if ((uint)x0 < Width && (uint)y0 < Height) Frames[frame][y0 * Width + x0] = color;
            if (x0 == x1 && y0 == y1) break;
            int twice = 2 * error;
            if (twice >= dy) { error += dy; x0 += sx; }
            if (twice <= dx) { error += dx; y0 += sy; }
        }
    }
    /// <summary>Square brush of <paramref name="size"/> pixels along a Bresenham line (size 1 equals <see cref="Stroke"/>).</summary>
    public void Brush(int frame, int x0, int y0, int x1, int y1, uint color, int size)
    {
        size = Math.Clamp(size, 1, 16);
        if (size == 1) { Stroke(frame, x0, y0, x1, y1, color); return; }
        int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1, dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1, error = dx + dy;
        int offset = (size - 1) / 2;
        var pixels = Frames[frame];
        while (true)
        {
            for (int by = y0 - offset; by < y0 - offset + size; by++)
            for (int bx = x0 - offset; bx < x0 - offset + size; bx++)
                if ((uint)bx < Width && (uint)by < Height) pixels[by * Width + bx] = color;
            if (x0 == x1 && y0 == y1) break;
            int twice = 2 * error;
            if (twice >= dy) { error += dy; x0 += sx; }
            if (twice <= dx) { error += dx; y0 += sy; }
        }
    }
    public void Fill(int frame, int x, int y, uint color)
    {
        var pixels = Frames[frame]; uint old = pixels[y * Width + x];
        if (old == color) return;
        var queue = new Queue<int>(); queue.Enqueue(y * Width + x); pixels[y * Width + x] = color;
        while (queue.TryDequeue(out int p))
        {
            void Visit(int n) { if (pixels[n] == old) { pixels[n] = color; queue.Enqueue(n); } }
            if (p % Width > 0) Visit(p - 1);
            if (p % Width < Width - 1) Visit(p + 1);
            if (p >= Width) Visit(p - Width);
            if (p < pixels.Length - Width) Visit(p + Width);
        }
    }
    /// <summary>Desenha o contorno ou preenche um retângulo entre dois pixels, com recorte seguro na imagem.</summary>
    public void Rectangle(int frame, int x0, int y0, int x1, int y1, uint color, bool filled = false)
    {
        int left = Math.Clamp(Math.Min(x0, x1), 0, Width);
        int right = Math.Clamp(Math.Max(x0, x1), -1, Width - 1);
        int top = Math.Clamp(Math.Min(y0, y1), 0, Height);
        int bottom = Math.Clamp(Math.Max(y0, y1), -1, Height - 1);
        if (left > right || top > bottom) return;
        var pixels = Frames[frame];
        for (int y = top; y <= bottom; y++)
        for (int x = left; x <= right; x++)
            if (filled || x == left || x == right || y == top || y == bottom)
                pixels[y * Width + x] = color;
    }

    public void Ellipse(int frame, int x0, int y0, int x1, int y1, uint color)
    {
        int left = Math.Max(0, Math.Min(x0, x1)), right = Math.Min(Width - 1, Math.Max(x0, x1));
        int top = Math.Max(0, Math.Min(y0, y1)), bottom = Math.Min(Height - 1, Math.Max(y0, y1));
        double cx = ((double)x0 + x1) * 0.5, cy = ((double)y0 + y1) * 0.5;
        double rx = (Math.Abs((double)x1 - x0) + 1) * 0.5, ry = (Math.Abs((double)y1 - y0) + 1) * 0.5;
        var pixels = Frames[frame];
        bool Inside(int x, int y)
        {
            double dx = (x - cx) / rx, dy = (y - cy) / ry;
            return dx * dx + dy * dy <= 1;
        }
        for (int y = top; y <= bottom; y++)
        for (int x = left; x <= right; x++)
            if (Inside(x, y) && (!Inside(x - 1, y) || !Inside(x + 1, y) || !Inside(x, y - 1) || !Inside(x, y + 1)))
                pixels[y * Width + x] = color;
    }

    /// <summary>Espelha um frame verticalmente, preservando os demais frames.</summary>
    public void FlipVertical(int frame)
    {
        var pixels = Frames[frame];
        for (int y = 0; y < Height / 2; y++)
        for (int x = 0; x < Width; x++)
        {
            int top = y * Width + x, bottom = (Height - y - 1) * Width + x;
            (pixels[top], pixels[bottom]) = (pixels[bottom], pixels[top]);
        }
    }

    public void FlipHorizontal(int frame)
    {
        var pixels = Frames[frame];
        for (int y = 0; y < Height; y++) for (int x = 0; x < Width / 2; x++)
        { int a = y * Width + x, b = y * Width + Width - x - 1; (pixels[a], pixels[b]) = (pixels[b], pixels[a]); }
    }
    /// <summary>RGBA bytes for a horizontal sheet, directly usable by SpriteSheet.</summary>
    public byte[] SheetRgba()
    {
        Validate();
        int sheetWidth = Width * Frames.Count;
        var data = new byte[sheetWidth * Height * 4];
        var composite = new uint[Width * Height];
        for (int frame = 0; frame < Frames.Count; frame++)
        {
            CompositeFrame(frame, composite);
            for (int y = 0; y < Height; y++)
            {
                int at = (y * sheetWidth + frame * Width) * 4;
                for (int x = 0; x < Width; x++)
                {
                    uint color = composite[y * Width + x];
                    data[at++] = (byte)(color >> 16); data[at++] = (byte)(color >> 8);
                    data[at++] = (byte)color; data[at++] = (byte)(color >> 24);
                }
            }
        }
        return data;
    }
}
