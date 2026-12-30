using System.Collections.Frozen;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Hub.Core;

/// <summary>Exact Android query scope. Visibility never grants permission to install or launch.</summary>
public static class AndroidQueries
{
    public static IReadOnlySet<string> Standard { get; }
    public static IReadOnlySet<string> AppLink { get; }
    internal static IReadOnlyList<AccountEdition> Direct { get; }

    static AndroidQueries()
    {
        using var input = typeof(AndroidQueries).Assembly.GetManifestResourceStream("Hub.AndroidQueries.json")
            ?? throw new InvalidDataException("Missing Android query scope.");
        using var doc = JsonDocument.Parse(input, new JsonDocumentOptions { AllowDuplicateProperties = false });
        Standard = doc.RootElement.GetProperty("standard").EnumerateArray()
            .Select(i => i.GetString()!).ToFrozenSet(StringComparer.Ordinal);
        Direct = doc.RootElement.GetProperty("appLinkAccountOnly").EnumerateArray()
            .Select(e => new AccountEdition(e.GetProperty("product").GetString()!, e.GetProperty("name").GetString()!,
                e.GetProperty("package").GetString()!, e.GetProperty("prefix").GetString()!, e.GetProperty("source").GetString()!))
            .ToArray();
        AppLink = Standard.Concat(Direct.Select(e => e.Package)).ToFrozenSet(StringComparer.Ordinal);
        if (Direct.Select(e => e.Product).Distinct().Count() != Direct.Count ||
            AppLink.Count != Standard.Count + Direct.Count ||
            Direct.Any(e => e.Prefix != e.Product + "-account-v" || string.IsNullOrWhiteSpace(e.Package)))
            throw new InvalidDataException("Ambiguous Android query scope.");
    }
}

// Account-only Products have no fallback to a legacy package or migration channel.
// No signer, approval, version or channel is granted by this local constraint.
internal sealed record AccountEdition(string Product, string Name, string Package, string Prefix, string Source)
{
    internal static AccountEdition? For(string id) => AndroidQueries.Direct.FirstOrDefault(e => e.Product == id);

    internal static bool MatchesIdentity(AndroidProductTrust t) => AndroidQueries.Direct.All(e =>
        (e.Product != t.ProductId && e.Package != t.PackageId && e.Prefix != t.TagPrefix) ||
        (e.Product == t.ProductId && e.Package == t.PackageId && e.Prefix == t.TagPrefix &&
         t.IdentitySource == e.Source &&
         !t.PublicDevelopmentKey && t.MigrationTagPrefix is null));

    internal bool Approved(ReleaseChannel? channel, IReadOnlyList<AndroidProductTrust> pins, Datum<string> decisions)
    {
        var candidates = pins.Where(t => t.ProductId == Product).Take(2).ToArray();
        if (candidates is not [var pin] || channel?.TagPrefix != Prefix ||
            channel.Repository.FullName != pin.Repository || InstallationPolicy.Approved(pin, decisions) is null)
            return false;
        return !pins.Any(t => t.ProductId != Product && (t.PackageId == Package ||
            t.CertificateSha256 is { } other && InstallationPolicy.NormalizeFingerprint(other) ==
                InstallationPolicy.NormalizeFingerprint(pin.CertificateSha256)));
    }

    internal bool Eligible(ReleaseInfo release, ReleaseChannel channel)
    {
        if (release.Prerelease || !release.Tag.StartsWith(Prefix, StringComparison.Ordinal) ||
            !Regex.IsMatch(release.Tag[Prefix.Length..], @"\A(0|[1-9][0-9]*)(\.(0|[1-9][0-9]*)){2}\z") ||
            release.Artifacts is not { } assets || assets.Count != release.Assets ||
            assets.Where(a => a.IsAndroidApk).Take(2).ToArray() is not [var apk]) return false;
        return ArtifactDownloader.Ineligible(new(Product, Name, channel, release.Tag, apk, false)) is null;
    }
}
