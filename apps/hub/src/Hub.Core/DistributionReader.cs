using System.Text.Json;

namespace Hub.Core;

/// <summary>Resolve somente o perfil current. Não transforma a direção target em um canal operacional.</summary>
public static class DistributionReader
{
    public const string ProfilePath = "docs/distribution/current.profile.json";
    internal const string AutomaticReleasesPath = "docs/distribution/automatic-releases.json";

    // A repeated key must not silently select the last channel or namespace.
    static readonly JsonDocumentOptions DistributionJson = new() { AllowDuplicateProperties = false };

    // Read-only projection of published tag namespaces. This is not package trust.
    internal static IReadOnlyDictionary<string, string>? ReadAutomaticTagPrefixes(Datum<string> source)
    {
        if (source.Availability != Availability.Derived || source.Value is null) return null;
        try
        {
            using var doc = JsonDocument.Parse(source.Value, DistributionJson);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("products", out var products) ||
                products.ValueKind != JsonValueKind.Object) return null;

            var prefixes = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var product in products.EnumerateObject())
            {
                if (AccountEdition.For(product.Name) is { } direct &&
                    (product.Value.ValueKind != JsonValueKind.Object || Str(product.Value, "publication") != "manual"
                     || Str(product.Value, "tagPrefix") != direct.Prefix)) continue;
                if (product.Value.ValueKind != JsonValueKind.Object ||
                    Str(product.Value, "tagPrefix") is not { } prefix ||
                    !prefix.StartsWith(product.Name + "-", StringComparison.Ordinal) ||
                    !prefix.EndsWith("-v", StringComparison.Ordinal) ||
                    !prefix.All(ch => char.IsAsciiLetterOrDigit(ch) || ch == '-') ||
                    // GitHubReader.ForChannel matches by ordinal prefix; equal or nested
                    // namespaces would assign a release to more than one Product.
                    prefixes.Values.Any(previous => prefix.StartsWith(previous, StringComparison.Ordinal)
                        || previous.StartsWith(prefix, StringComparison.Ordinal)) ||
                    !prefixes.TryAdd(product.Name, prefix)) return null;
            }
            return prefixes;
        }
        catch (JsonException) { return null; }
    }

    internal static bool IsCurrentProfile(Datum<string> profile)
    {
        if (profile.Availability != Availability.Derived || profile.Value is null) return false;
        try
        {
            using var d = JsonDocument.Parse(profile.Value, DistributionJson);
            return TryReadCurrentEntries(d.RootElement, out _);
        }
        catch (JsonException) { return false; }
    }

    static bool TryReadCurrentEntries(JsonElement root, out JsonElement entries)
    {
        entries = default;
        return root.ValueKind == JsonValueKind.Object && Str(root, "status") == "current"
            && root.TryGetProperty("entries", out entries) && entries.ValueKind == JsonValueKind.Array;
    }

    public static Datum<ReleaseChannel> ReleaseChannelFor(ProductSummary product, Datum<string> profile, RepositoryRef ecosystem)
    {
        var source = $"{profile.Source}#entries.{product.Id}.channels";
        if (profile.Value is null) return Datum<ReleaseChannel>.Missing(source, profile.Note ?? "perfil de distribuição indisponível");
        try
        {
            using var d = JsonDocument.Parse(profile.Value, DistributionJson);
            if (!TryReadCurrentEntries(d.RootElement, out var entries))
                return Datum<ReleaseChannel>.Missing(source, "perfil de distribuição não operacional ou inválido");
            var matches = entries.EnumerateArray().Where(e => e.ValueKind == JsonValueKind.Object && Str(e, "component") == product.Id).ToList();
            if (matches.Count != 1) return Datum<ReleaseChannel>.Missing(source, matches.Count == 0 ? "distribuição não declarada" : "distribuição ambígua");
            var entry = matches[0];
            if (Str(entry, "availability") == "unavailable") return Datum<ReleaseChannel>.Missing(source, "Product não distribuído neste perfil");
            if (!entry.TryGetProperty("channels", out var channels) || channels.ValueKind != JsonValueKind.Array)
                return Datum<ReleaseChannel>.Missing(source, "canal de releases não declarado");
            if (channels.EnumerateArray().Any(c => c.ValueKind == JsonValueKind.Object && Str(c, "kind") == "abi-android-https"))
                return Datum<ReleaseChannel>.Missing(source, "canal Android disponível somente pelo catálogo da Abi");
            var releases = channels.EnumerateArray().Where(c => c.ValueKind == JsonValueKind.Object
                && Str(c, "kind") == "github-release" && Str(c, "role") == "primary").ToList();
            if (releases.Count != 1) return Datum<ReleaseChannel>.Missing(source,
                releases.Count == 0 ? "canal GitHub Releases primário não declarado" : "canal GitHub Releases primário ambíguo");
            if (AccountEdition.For(product.Id) is not null &&
                (Str(entry, "availability") != "bundled" || Str(entry, "visibility") != "public" ||
                 Str(releases[0], "locationFrom") != "ecosystem.repository" ||
                 !releases[0].TryGetProperty("artifacts", out var artifacts) || artifacts.ValueKind != JsonValueKind.Array ||
                 !artifacts.EnumerateArray().Any(a => a.ValueKind == JsonValueKind.String && a.GetString() == "android-apk")))
                return Datum<ReleaseChannel>.Missing(source, "canal Android de Conta indisponível");
            var location = Str(releases[0], "locationFrom") switch
            {
                "source.repository" => product.Repository.Value,
                "ecosystem.repository" => $"https://github.com/{ecosystem.FullName}",
                "publicUrl" => product.PublicUrl.Value,
                _ => null,
            };
            var repo = Uri.TryCreate(location, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps
                ? RepositoryRef.TryParse(location) : null;
            if (repo is null) return Datum<ReleaseChannel>.Missing(source, "localização declarada não resolve um repositório GitHub");
            var ownRepo = repo.FullName.Equals(ecosystem.FullName, StringComparison.OrdinalIgnoreCase);
            return Datum<ReleaseChannel>.From(new(repo, $"https://github.com/{repo.FullName}/releases", ownRepo ? product.Id + "-v" : null), source);
        }
        catch (JsonException) { return Datum<ReleaseChannel>.Missing(source, "perfil de distribuição inválido"); }
    }

    static string? Str(JsonElement e, string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
}
