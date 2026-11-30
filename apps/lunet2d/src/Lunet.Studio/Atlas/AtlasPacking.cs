using System.Text.Json;
using System.Text.Json.Serialization;
using Lunet.Content;

namespace Lunet.Studio.Atlas;

public sealed record AtlasEntry(string Name, string Texture, int X = 0, int Y = 0, int? Width = null, int? Height = null,
    float PivotX = 0.5f, float PivotY = 0.5f);
public sealed record PackedAtlasRegion(string Name, int X, int Y, int Width, int Height, int OriginalWidth, int OriginalHeight,
    int TrimX, int TrimY, float PivotX, float PivotY);

public sealed record PackedAtlasPage(int Width, int Height, byte[] Rgba, IReadOnlyList<PackedAtlasRegion> Regions)
{
    public byte[] Metadata(string texture)
    {
        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteString("texture", texture);
            writer.WriteStartObject("regions");
            foreach (var region in Regions.OrderBy(item => item.Name, StringComparer.Ordinal))
            {
                writer.WriteStartObject(region.Name);
                writer.WriteNumber("x", region.X);
                writer.WriteNumber("y", region.Y);
                writer.WriteNumber("width", region.Width);
                writer.WriteNumber("height", region.Height);
                writer.WriteNumber("pivotX", region.PivotX);
                writer.WriteNumber("pivotY", region.PivotY);
                writer.WriteNumber("originalWidth", region.OriginalWidth);
                writer.WriteNumber("originalHeight", region.OriginalHeight);
                writer.WriteNumber("trimX", region.TrimX);
                writer.WriteNumber("trimY", region.TrimY);
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
            writer.WriteEndObject();
        }
        return stream.ToArray();
    }
}

public sealed class AtlasPacking
{
    public const string Initial = """
        {
          "version": 1,
          "pageWidth": 1024,
          "pageHeight": 1024,
          "margin": 1,
          "extrusion": 1,
          "trim": false,
          "entries": []
        }
        """;

    public int Version { get; set; }
    public int PageWidth { get; set; } = 1024;
    public int PageHeight { get; set; } = 1024;
    public int Margin { get; set; } = 1;
    public int Extrusion { get; set; } = 1;
    public bool Trim { get; set; }
    public AtlasEntry[] Entries { get; set; } = [];

    private const long PixelBudget = 16L * 1024 * 1024;

    private sealed record Candidate(AtlasEntry Entry, DecodedImage Image, int OriginalWidth, int OriginalHeight,
        int Left, int Top, int Width, int Height);

    private sealed record Placement(Candidate Candidate, PackedAtlasRegion Region);
    private sealed class Page
    {
        public readonly List<Placement> Items = [];
        public int X, Y, RowHeight, Width, Height;
    }

    public static AtlasPacking Parse(string json)
    {
        AtlasPacking document;
        try { document = JsonSerializer.Deserialize(json, AtlasPackingJson.Default.AtlasPacking) ?? throw new JsonException(); }
        catch (JsonException ex) { throw new InvalidDataException("JSON do atlas inválido.", ex); }
        document.Validate();
        return document;
    }

    public string ToJson() { Validate(); return JsonSerializer.Serialize(this, AtlasPackingJson.Default.AtlasPacking); }

    private void Validate()
    {
        if (Version != 1 || PageWidth is < 1 or > 8192 || PageHeight is < 1 or > 8192 ||
            Margin is < 0 or > 32 || Extrusion is < 0 or > 32 || Entries is null)
            throw new InvalidDataException("Versão, limites de página ou margens inválidos.");
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in Entries)
        {
            if (entry is null || string.IsNullOrWhiteSpace(entry.Name) || !names.Add(entry.Name) ||
                string.IsNullOrWhiteSpace(entry.Texture) || !entry.Texture.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ||
                entry.Texture.IndexOfAny(['\\', ':', '\0']) >= 0 || entry.Texture.Split('/').Any(part => part is "" or "." or "..") ||
                entry.X < 0 || entry.Y < 0 || entry.Width is <= 0 || entry.Height is <= 0 ||
                !float.IsFinite(entry.PivotX) || !float.IsFinite(entry.PivotY))
                throw new InvalidDataException("Região do atlas inválida, sem PNG ou com nome em duplicidade.");
        }
    }

    public PackedAtlasPage[] Pack(Func<string, byte[]> read, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(read);
        Validate();
        if (Entries.Length == 0) throw new InvalidDataException("Adicione regiões antes de empacotar.");
        var images = new Dictionary<string, DecodedImage>(StringComparer.Ordinal);
        long sourcePixels = 0;
        var candidates = new List<Candidate>();
        int pad = Margin + Extrusion;
        foreach (var entry in Entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!images.TryGetValue(entry.Texture, out var image))
            {
                image = PngDecoder.Decode(read(entry.Texture));
                sourcePixels += (long)image.Width * image.Height;
                if (sourcePixels > PixelBudget) throw new InvalidDataException("As imagens excedem o orçamento do atlas.");
                images.Add(entry.Texture, image);
            }
            int w = entry.Width ?? image.Width - entry.X, h = entry.Height ?? image.Height - entry.Y;
            if (w <= 0 || h <= 0 || (long)entry.X + w > image.Width || (long)entry.Y + h > image.Height)
                throw new InvalidDataException($"O recorte {entry.Name} excede a textura.");
            var (left, top, width, height) = Trim ? VisibleBounds(image, entry.X, entry.Y, w, h) : (0, 0, w, h);
            if ((long)width + 2 * pad > PageWidth || (long)height + 2 * pad > PageHeight)
                throw new InvalidDataException($"A região {entry.Name} excede a página com as margens selecionadas.");
            candidates.Add(new Candidate(entry, image, w, h, left, top, width, height));
        }

        var pages = new List<Page>();
        foreach (var item in candidates.OrderByDescending(item => item.Height).ThenByDescending(item => item.Width)
            .ThenBy(item => item.Entry.Name, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            int width = item.Width + 2 * pad, height = item.Height + 2 * pad;
            bool placed = false;
            foreach (var page in pages)
            {
                if (TryPlace(page)) { placed = true; break; }
            }
            if (!placed)
            {
                var page = new Page();
                pages.Add(page);
                if (!TryPlace(page)) throw new InvalidOperationException("A região validada não coube numa página vazia.");
            }

            bool TryPlace(Page page)
            {
                int x = page.X, y = page.Y, row = page.RowHeight;
                if (x + width > PageWidth) { x = 0; y += row; row = 0; }
                if (y + height > PageHeight) return false;
                page.X = x + width; page.Y = y; page.RowHeight = Math.Max(height, row);
                page.Width = Math.Max(page.Width, x + width); page.Height = Math.Max(page.Height, y + height);
                var region = new PackedAtlasRegion(item.Entry.Name, x + pad, y + pad, item.Width, item.Height,
                    item.OriginalWidth, item.OriginalHeight, item.Left, item.Top,
                    (item.Entry.PivotX * item.OriginalWidth - item.Left) / item.Width,
                    (item.Entry.PivotY * item.OriginalHeight - item.Top) / item.Height);
                page.Items.Add(new Placement(item, region));
                return true;
            }
        }

        if (pages.Sum(page => (long)page.Width * page.Height) > PixelBudget)
            throw new InvalidDataException("As páginas empacotadas excedem o orçamento de pixels.");
        var result = new PackedAtlasPage[pages.Count];
        for (int i = 0; i < result.Length; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = pages[i];
            var rgba = new byte[checked(page.Width * page.Height * 4)];
            foreach (var placement in page.Items)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var (item, region) = placement;
                for (int y = -Extrusion; y < region.Height + Extrusion; y++)
                for (int x = -Extrusion; x < region.Width + Extrusion; x++)
                {
                    int sx = item.Entry.X + item.Left + Math.Clamp(x, 0, region.Width - 1);
                    int sy = item.Entry.Y + item.Top + Math.Clamp(y, 0, region.Height - 1);
                    int from = (sy * item.Image.Width + sx) * 4;
                    int to = ((region.Y + y) * page.Width + region.X + x) * 4;
                    item.Image.Rgba.AsSpan(from, 4).CopyTo(rgba.AsSpan(to, 4));
                }
            }
            result[i] = new PackedAtlasPage(page.Width, page.Height, rgba, page.Items.Select(item => item.Region).ToArray());
        }
        return result;
    }

    private static (int Left, int Top, int Width, int Height) VisibleBounds(DecodedImage image, int x, int y, int w, int h)
    {
        int left = w, top = h, right = -1, bottom = -1;
        for (int row = 0; row < h; row++)
        for (int col = 0; col < w; col++)
        {
            if (image.Rgba[(((y + row) * image.Width) + x + col) * 4 + 3] == 0) continue;
            left = Math.Min(left, col); right = Math.Max(right, col);
            top = Math.Min(top, row); bottom = Math.Max(bottom, row);
        }
        return right < left ? (0, 0, 1, 1) : (left, top, right - left + 1, bottom - top + 1);
    }
}

[JsonSourceGenerationOptions(WriteIndented = true, PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(AtlasPacking))]
internal partial class AtlasPackingJson : JsonSerializerContext;
