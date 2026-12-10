using System.Text.Json;
using System.Text.RegularExpressions;

namespace Urbe.Core;

/// <summary>
/// One note in .urbe/identity.json. <paramref name="Lines"/> is the optional bottom-k sketch of the note's lines
/// (<see cref="VaultIdentity.LineSketch"/>, field "lines", added after the 1.8.4 format): it lets a rename plus a small
/// edit outside the app be recognized (LegacyIdentity.Reconcile). Absent in sidecars written before it: they keep working.
/// </summary>
public sealed record VaultIdentityEntry(string Path, string Fingerprint, string Seen, string Lines = "");

public sealed class VaultIdentityState
{
    public VaultIdentityState(IReadOnlyDictionary<string, VaultIdentityEntry> documents)
    {
        Documents = documents;
    }

    public IReadOnlyDictionary<string, VaultIdentityEntry> Documents { get; }
}

public static class VaultIdentity
{
    public const int Version = 1;
    public const string Path = ".urbe/identity.json";

    private static readonly Regex TrailingSpaces = new(@"[ \t]+$", RegexOptions.Multiline | RegexOptions.CultureInvariant);
    private static readonly Regex TrailingNewlines = new(@"\n+$", RegexOptions.CultureInvariant);

    public static string Normalize(string? text)
    {
        var value = (text ?? string.Empty).Replace("\r\n", "\n", StringComparison.Ordinal)
            .Replace("\r", "\n", StringComparison.Ordinal);
        value = TrailingSpaces.Replace(value, string.Empty);
        return TrailingNewlines.Replace(value, string.Empty);
    }

    public static string Fingerprint(string? text)
    {
        var value = Normalize(text);
        if (value.Length == 0)
            return string.Empty;

        unchecked
        {
            uint h1 = 2166136261u;
            uint h2 = 0x811c9dc5u ^ 0x5bd1e995u;

            for (var i = 0; i < value.Length; i++)
            {
                var c = value[i];
                h1 ^= c;
                h1 *= 16777619u;
                h2 ^= (uint)(c + i);
                h2 *= 16777619u;
            }

            return h1.ToString("x8") + h2.ToString("x8") + ":" + ToBase36(value.Length);
        }
    }

    /// <summary>How many line hashes the sketch keeps (the smallest ones: stable when a few lines change).</summary>
    public const int SketchSize = 48;

    /// <summary>
    /// A bottom-k sketch of the note's distinct non-empty lines (trimmed, case kept): the <see cref="SketchSize"/>
    /// smallest 24-bit hashes, ascending, as 6 hex digits joined by ",". Exact for notes of up to
    /// <see cref="SketchSize"/> distinct lines. Used only to compare an old note with a new one; never an identity itself.
    /// </summary>
    public static string LineSketch(string? text)
    {
        var hashes = new SortedSet<uint>();
        foreach (var raw in Normalize(text).Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            uint h = 2166136261u;
            foreach (var c in line) { h ^= c; h *= 16777619u; }
            hashes.Add((h ^ (h >> 24)) & 0xFFFFFF);
        }
        return string.Join(",", hashes.Take(SketchSize).Select(h => h.ToString("x6", System.Globalization.CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// The similarity of two sketches in 0..1 (Jaccard of the lines, estimated over the k smallest hashes of their union),
    /// and how many distinct lines the smaller one has. 0 when either is empty.
    /// </summary>
    public static (double Similarity, int Lines) SketchSimilarity(string? a, string? b)
    {
        var sa = Split(a);
        var sb = Split(b);
        if (sa.Count == 0 || sb.Count == 0) return (0, 0);
        var union = new SortedSet<string>(sa, StringComparer.Ordinal);
        union.UnionWith(sb);
        var bottom = union.Take(SketchSize).ToList();
        var shared = bottom.Count(h => sa.Contains(h) && sb.Contains(h));
        return ((double)shared / bottom.Count, Math.Min(sa.Count, sb.Count));

        static HashSet<string> Split(string? s) =>
            string.IsNullOrEmpty(s) ? [] : new HashSet<string>(s.Split(',', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
    }

    /// <summary>The length (in characters of the normalized text) a fingerprint ends with, or -1.</summary>
    public static int FingerprintLength(string? fingerprint)
    {
        var i = fingerprint?.LastIndexOf(':') ?? -1;
        if (i < 0) return -1;
        long n = 0;
        foreach (var c in fingerprint![(i + 1)..])
        {
            var d = c >= '0' && c <= '9' ? c - '0' : c >= 'a' && c <= 'z' ? c - 'a' + 10 : -1;
            if (d < 0 || (n = n * 36 + d) > int.MaxValue) return -1;
        }
        return (int)n;
    }

    public static VaultIdentityState? Parse(ReadOnlyMemory<byte> bytes, out bool future)
    {
        future = false;
        try
        {
            using var json = JsonDocument.Parse(bytes);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("version", out var versionElement) ||
                !versionElement.TryGetInt32(out var version))
                return null;

            if (version > Version)
            {
                future = true;
                return null;
            }

            if (version != Version ||
                !root.TryGetProperty("docs", out var docs) ||
                docs.ValueKind != JsonValueKind.Object)
                return null;

            var result = new Dictionary<string, VaultIdentityEntry>(StringComparer.Ordinal);
            foreach (var property in docs.EnumerateObject())
            {
                if (property.Value.ValueKind != JsonValueKind.Object)
                    continue;
                if (!property.Value.TryGetProperty("path", out var path) ||
                    path.ValueKind != JsonValueKind.String)
                    continue;

                var fingerprint = property.Value.TryGetProperty("fingerprint", out var fp) &&
                                  fp.ValueKind == JsonValueKind.String
                    ? fp.GetString() ?? string.Empty
                    : string.Empty;
                var seen = property.Value.TryGetProperty("seen", out var seenElement) &&
                           seenElement.ValueKind == JsonValueKind.String
                    ? seenElement.GetString() ?? string.Empty
                    : string.Empty;

                var lines = property.Value.TryGetProperty("lines", out var ls) && ls.ValueKind == JsonValueKind.String
                    ? ls.GetString() ?? string.Empty
                    : string.Empty;

                result[property.Name] = new VaultIdentityEntry(path.GetString() ?? string.Empty, fingerprint, seen, lines);
            }

            return new VaultIdentityState(result);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public static VaultIdentityState Build(
        IEnumerable<VaultWriteDocument> documents,
        VaultIdentityState? previous,
        DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(documents);
        var timestamp = UtcIso(now);
        var result = new Dictionary<string, VaultIdentityEntry>(StringComparer.Ordinal);
        var previousDocs = previous?.Documents;

        foreach (var document in documents)
        {
            var fingerprint = Fingerprint(document.Content);
            var lines = LineSketch(document.Content);
            var seen = timestamp;

            if (previousDocs is not null &&
                previousDocs.TryGetValue(document.Id, out var old) &&
                string.Equals(old.Path, document.Path, StringComparison.Ordinal) &&
                string.Equals(old.Fingerprint, fingerprint, StringComparison.Ordinal) &&
                !string.IsNullOrEmpty(old.Seen))
                seen = old.Seen;

            result[document.Id] = new VaultIdentityEntry(document.Path, fingerprint, seen, lines);
        }

        return new VaultIdentityState(result);
    }

    public static byte[] Serialize(VaultIdentityState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        using var stream = new MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            writer.WriteStartObject();
            writer.WriteNumber("version", Version);
            writer.WritePropertyName("docs");
            writer.WriteStartObject();

            foreach (var pair in state.Documents.OrderBy(pair => pair.Key, StringComparer.Ordinal))
            {
                writer.WritePropertyName(pair.Key);
                writer.WriteStartObject();
                writer.WriteString("path", pair.Value.Path);
                writer.WriteString("fingerprint", pair.Value.Fingerprint);
                writer.WriteString("seen", pair.Value.Seen);
                if (pair.Value.Lines.Length > 0) writer.WriteString("lines", pair.Value.Lines);
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return stream.ToArray();
    }

    private static string UtcIso(DateTimeOffset value) =>
        value.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", System.Globalization.CultureInfo.InvariantCulture);

    private static string ToBase36(int value)
    {
        const string alphabet = "0123456789abcdefghijklmnopqrstuvwxyz";
        if (value == 0)
            return "0";

        Span<char> buffer = stackalloc char[16];
        var index = buffer.Length;
        var current = value;

        while (current > 0)
        {
            buffer[--index] = alphabet[current % 36];
            current /= 36;
        }

        return new string(buffer[index..]);
    }
}
