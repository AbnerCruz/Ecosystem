using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lunet.Core;

/// <summary>
/// One packaged project file recorded in a release provenance ledger (LUN-R14).
/// Built from the files that would enter the APK, not from the Library catalog alone.
/// </summary>
public sealed class ProvenanceLedgerEntry
{
    /// <summary>Project-relative path under Content/ or Assets/ (forward slashes).</summary>
    public string AssetPath { get; init; } = "";

    /// <summary>Library asset id when a fork receipt covers this file; otherwise empty.</summary>
    public string AssetId { get; init; } = "";

    /// <summary>Library version as decimal string, or <c>unknown</c> when no receipt.</summary>
    public string Version { get; init; } = UnknownMarker;

    /// <summary>SHA-256 of the packaged file bytes (uppercase hex).</summary>
    public string Sha256 { get; init; } = "";

    /// <summary>License text from the fork receipt, or <c>unknown</c> when absent (DP-LUN-12: do not block).</summary>
    public string License { get; init; } = UnknownMarker;

    /// <summary>Origin tag: <c>library:{id}@v{n}</c> or <c>project-local</c>.</summary>
    public string Origin { get; init; } = "project-local";

    /// <summary>Attribution string from the fork receipt (may be empty).</summary>
    public string Attribution { get; init; } = "";

    /// <summary>True when redistribution requires a notice/attribution text in the packaged game.</summary>
    public bool NoticeRequired { get; init; }

    /// <summary>Notice/attribution text to embed when <see cref="NoticeRequired"/> is true.</summary>
    public string NoticeText { get; init; } = "";

    public const string UnknownMarker = "unknown";
}

/// <summary>
/// Deterministic provenance ledger for the assets included in a local game build/release (LUN-R14).
/// Reads <c>.lunet/asset-forks/*.json</c> receipts in read-only mode; missing license stays
/// <see cref="ProvenanceLedgerEntry.UnknownMarker"/> and does not refuse the build (DP-LUN-12).
/// </summary>
public sealed class ProvenanceLedger
{
    public const int FormatVersion = 1;
    public const string ForksRelativeDirectory = ".lunet/asset-forks";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonSerializerOptions ForkJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public int SchemaVersion { get; init; } = FormatVersion;
    public IReadOnlyList<ProvenanceLedgerEntry> Assets { get; init; } = [];

    /// <summary>
    /// Builds a ledger covering every <c>Content/</c> and <c>Assets/</c> file in the project
    /// (the same set <see cref="OfflineGameApkBuilder"/> packages under <c>game/</c>).
    /// </summary>
    public static ProvenanceLedger Generate(LunetProject project, CancellationToken cancellation = default)
    {
        ArgumentNullException.ThrowIfNull(project);
        var packaged = new List<(string Path, byte[] Bytes)>();
        foreach (var relative in project.ListFiles())
        {
            cancellation.ThrowIfCancellationRequested();
            if (!relative.StartsWith("Content/", StringComparison.Ordinal) &&
                !relative.StartsWith("Assets/", StringComparison.Ordinal)) continue;
            packaged.Add((NormalizePath(relative), project.ReadBytes(relative)));
        }
        return Generate(project.Directory, packaged, cancellation);
    }

    /// <summary>
    /// Deterministic generator over an explicit packaged-file set (path + bytes).
    /// Removing a path from the set removes it from the next ledger.
    /// </summary>
    public static ProvenanceLedger Generate(
        string projectDirectory,
        IEnumerable<(string Path, byte[] Bytes)> packagedFiles,
        CancellationToken cancellation = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectDirectory);
        ArgumentNullException.ThrowIfNull(packagedFiles);

        var receipts = LoadForkReceipts(projectDirectory, cancellation);
        var entries = new List<ProvenanceLedgerEntry>();
        foreach (var (rawPath, bytes) in packagedFiles.OrderBy(f => NormalizePath(f.Path), StringComparer.Ordinal))
        {
            cancellation.ThrowIfCancellationRequested();
            ArgumentNullException.ThrowIfNull(bytes);
            string path = NormalizePath(rawPath);
            if (path.Length == 0) throw new ArgumentException("Caminho de asset empacotado vazio.", nameof(packagedFiles));
            if (!path.StartsWith("Content/", StringComparison.Ordinal) &&
                !path.StartsWith("Assets/", StringComparison.Ordinal))
                throw new ArgumentException("Asset empacotado fora de Content/ ou Assets/: " + path, nameof(packagedFiles));

            string sha = Convert.ToHexString(SHA256.HashData(bytes));
            var receipt = FindReceipt(receipts, path, sha);
            entries.Add(BuildEntry(path, sha, receipt));
        }

        return new ProvenanceLedger
        {
            SchemaVersion = FormatVersion,
            Assets = Array.AsReadOnly(entries.ToArray()),
        };
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static ProvenanceLedger Parse(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        try
        {
            var ledger = JsonSerializer.Deserialize<ProvenanceLedger>(json, JsonOptions)
                ?? throw new InvalidDataException("ProvenanceLedger vazio.");
            if (ledger.SchemaVersion > FormatVersion)
                throw new InvalidDataException(
                    $"ProvenanceLedger usa o formato {ledger.SchemaVersion}, mais novo que este Lunet ({FormatVersion}).");
            var assets = (ledger.Assets ?? []).Select(NormalizeEntry).ToArray();
            return new ProvenanceLedger
            {
                SchemaVersion = ledger.SchemaVersion == 0 ? FormatVersion : ledger.SchemaVersion,
                Assets = Array.AsReadOnly(assets),
            };
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("ProvenanceLedger inválido: " + ex.Message, ex);
        }
    }

    private static ProvenanceLedgerEntry NormalizeEntry(ProvenanceLedgerEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(entry.AssetPath) || string.IsNullOrWhiteSpace(entry.Sha256))
            throw new InvalidDataException("Entrada de ProvenanceLedger incompleta.");
        return new ProvenanceLedgerEntry
        {
            AssetPath = NormalizePath(entry.AssetPath),
            AssetId = entry.AssetId?.Trim() ?? "",
            Version = string.IsNullOrWhiteSpace(entry.Version) ? ProvenanceLedgerEntry.UnknownMarker : entry.Version.Trim(),
            Sha256 = entry.Sha256.Trim().ToUpperInvariant(),
            License = string.IsNullOrWhiteSpace(entry.License) ? ProvenanceLedgerEntry.UnknownMarker : entry.License.Trim(),
            Origin = string.IsNullOrWhiteSpace(entry.Origin) ? "project-local" : entry.Origin.Trim(),
            Attribution = entry.Attribution ?? "",
            NoticeRequired = entry.NoticeRequired,
            NoticeText = entry.NoticeText ?? "",
        };
    }

    private static ProvenanceLedgerEntry BuildEntry(string path, string sha, LibraryAssetVersion? receipt)
    {
        if (receipt is null)
        {
            return new ProvenanceLedgerEntry
            {
                AssetPath = path,
                AssetId = "",
                Version = ProvenanceLedgerEntry.UnknownMarker,
                Sha256 = sha,
                License = ProvenanceLedgerEntry.UnknownMarker,
                Origin = "project-local",
                Attribution = "",
                NoticeRequired = false,
                NoticeText = "",
            };
        }

        string license = string.IsNullOrWhiteSpace(receipt.License)
            ? ProvenanceLedgerEntry.UnknownMarker
            : receipt.License.Trim();
        string attribution = receipt.Attribution ?? "";
        // R15: licenses that require attribution/notice flip NoticeRequired even when the
        // creator left Attribution empty — ThirdPartyNotices then refuses the build.
        bool noticeRequired = LicenseRequiresNotice(license) || !string.IsNullOrWhiteSpace(attribution);
        // Notice text is the explicit attribution/aviso. Do not invent one from title/license
        // alone, or a CC-BY asset without Attribution would silently pass validation.
        string noticeText = !string.IsNullOrWhiteSpace(attribution) ? ComposeNotice(receipt) : "";
        return new ProvenanceLedgerEntry
        {
            AssetPath = path,
            AssetId = receipt.Id ?? "",
            Version = receipt.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Sha256 = sha,
            License = license,
            Origin = $"library:{receipt.Id}@v{receipt.Version}",
            Attribution = attribution,
            NoticeRequired = noticeRequired,
            NoticeText = noticeText,
        };
    }

    /// <summary>
    /// True for redistributable licenses that require attribution or a notice in the binary
    /// (CC-BY*, MIT, Apache-2.0, BSD-*, ISC, MPL-*, LGPL-*, GPL-*, …), including free-form
    /// spellings such as <c>MIT License</c>, <c>Apache License 2.0</c>,
    /// <c>Creative Commons Attribution…</c>, <c>BSD 3-Clause</c>,
    /// <c>GNU General Public License…</c>. CC0 / unknown / private use do not require a notice
    /// by themselves.
    /// </summary>
    public static bool LicenseRequiresNotice(string? license)
    {
        if (string.IsNullOrWhiteSpace(license)) return false;
        string n = license.Trim();
        if (n.Equals(ProvenanceLedgerEntry.UnknownMarker, StringComparison.OrdinalIgnoreCase)) return false;
        // CC0 / public-domain style first — must not be caught by Creative Commons / Attribution.
        if (n.Equals("CC0", StringComparison.OrdinalIgnoreCase) ||
            n.StartsWith("CC0-", StringComparison.OrdinalIgnoreCase) ||
            n.StartsWith("CC0 ", StringComparison.OrdinalIgnoreCase) ||
            n.Contains("Creative Commons Zero", StringComparison.OrdinalIgnoreCase) ||
            n.Contains("CC0 1.0", StringComparison.OrdinalIgnoreCase))
            return false;
        if (n.Contains("CC-BY", StringComparison.OrdinalIgnoreCase) ||
            n.Contains("CC BY", StringComparison.OrdinalIgnoreCase) ||
            n.Contains("Creative Commons Attribution", StringComparison.OrdinalIgnoreCase))
            return true;
        if (n.Equals("MIT", StringComparison.OrdinalIgnoreCase) ||
            n.StartsWith("MIT ", StringComparison.OrdinalIgnoreCase) ||
            n.Contains("MIT License", StringComparison.OrdinalIgnoreCase))
            return true;
        if (n.Equals("ISC", StringComparison.OrdinalIgnoreCase) ||
            n.StartsWith("ISC ", StringComparison.OrdinalIgnoreCase) ||
            n.Contains("ISC License", StringComparison.OrdinalIgnoreCase))
            return true;
        if (n.Contains("Apache", StringComparison.OrdinalIgnoreCase))
            return true;
        if (n.Contains("BSD", StringComparison.OrdinalIgnoreCase))
            return true;
        if (n.Contains("MPL", StringComparison.OrdinalIgnoreCase) ||
            n.Contains("Mozilla Public", StringComparison.OrdinalIgnoreCase))
            return true;
        if (n.Contains("LGPL", StringComparison.OrdinalIgnoreCase) ||
            n.Contains("GPL", StringComparison.OrdinalIgnoreCase) ||
            n.Contains("General Public License", StringComparison.OrdinalIgnoreCase))
            return true;
        return false;
    }

    private static string ComposeNotice(LibraryAssetVersion receipt)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(receipt.Title)) parts.Add(receipt.Title.Trim());
        if (!string.IsNullOrWhiteSpace(receipt.Author)) parts.Add("Autor: " + receipt.Author.Trim());
        if (!string.IsNullOrWhiteSpace(receipt.License)) parts.Add("Licença: " + receipt.License.Trim());
        if (!string.IsNullOrWhiteSpace(receipt.Attribution)) parts.Add(receipt.Attribution.Trim());
        return string.Join(" — ", parts);
    }

    private static LibraryAssetVersion? FindReceipt(
        IReadOnlyList<(LibraryAssetVersion Manifest, HashSet<string> Paths)> receipts,
        string path,
        string sha)
    {
        // Prefer a receipt that lists this path with a matching hash; otherwise any receipt that lists the path.
        LibraryAssetVersion? pathOnly = null;
        foreach (var (manifest, paths) in receipts)
        {
            if (!paths.Contains(path)) continue;
            var file = manifest.Files?.FirstOrDefault(f =>
                string.Equals(f.Path, path, StringComparison.OrdinalIgnoreCase));
            if (file is not null &&
                string.Equals(file.Sha256, sha, StringComparison.OrdinalIgnoreCase))
                return manifest;
            pathOnly ??= manifest;
        }
        return pathOnly;
    }

    private static List<(LibraryAssetVersion Manifest, HashSet<string> Paths)> LoadForkReceipts(
        string projectDirectory,
        CancellationToken cancellation)
    {
        var result = new List<(LibraryAssetVersion Manifest, HashSet<string> Paths)>();
        if (string.IsNullOrWhiteSpace(projectDirectory)) return result;
        string forks = Path.Combine(
            Path.GetFullPath(projectDirectory),
            ForksRelativeDirectory.Replace('/', Path.DirectorySeparatorChar));
        if (!Directory.Exists(forks)) return result;

        foreach (var file in Directory.EnumerateFiles(forks, "*.json").OrderBy(f => f, StringComparer.Ordinal))
        {
            cancellation.ThrowIfCancellationRequested();
            string name = Path.GetFileName(file);
            string text = File.ReadAllText(file);
            string trimmed = text.Trim();
            // Explicit empty forms before deserialize — name the file, do not skip silently.
            if (trimmed.Length == 0 ||
                trimmed.Equals("null", StringComparison.OrdinalIgnoreCase) ||
                trimmed == "{}")
            {
                throw new InvalidDataException(
                    $"Recibo de proveniência vazio ou inválido em .lunet/asset-forks/{name}. " +
                    "Corrija ou remova o arquivo antes de gerar o ledger/APK.");
            }
            LibraryAssetVersion? manifest;
            try
            {
                manifest = JsonSerializer.Deserialize<LibraryAssetVersion>(text, ForkJsonOptions);
            }
            catch (JsonException ex)
            {
                throw new InvalidDataException(
                    $"Recibo de proveniência corrompido em .lunet/asset-forks/{name}. " +
                    "Corrija ou remova o arquivo antes de gerar o ledger/APK.",
                    ex);
            }
            // Deserialized null / receipt without usable Files: refuse naming the file (do not skip).
            if (manifest is null || manifest.Files is null || manifest.Files.Length == 0)
            {
                throw new InvalidDataException(
                    $"Recibo de proveniência vazio ou inválido em .lunet/asset-forks/{name}. " +
                    "Corrija ou remova o arquivo antes de gerar o ledger/APK.");
            }
            var paths = new HashSet<string>(
                manifest.Files.Where(f => f?.Path is not null).Select(f => NormalizePath(f.Path!)),
                StringComparer.OrdinalIgnoreCase);
            if (paths.Count == 0)
            {
                throw new InvalidDataException(
                    $"Recibo de proveniência vazio ou inválido em .lunet/asset-forks/{name}. " +
                    "Corrija ou remova o arquivo antes de gerar o ledger/APK.");
            }
            result.Add((manifest, paths));
        }
        return result;
    }

    private static string NormalizePath(string path) =>
        path.Replace('\\', '/').Trim().TrimStart('/');
}
