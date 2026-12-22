using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Lunet.Core.Rights;

namespace Lunet.Core;

/// <summary>
/// One packaged project file recorded in a release provenance ledger (LUN-R14).
/// Built from the files that would enter the APK, not from the Library catalog alone.
/// Additive LUN-R13 fields (<see cref="LicenseId"/>, <see cref="LicenseStatus"/>, …) are optional
/// for JSON written before the structured vocabulary existed.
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

    /// <summary>Canonical SPDX / LicenseRef id from <see cref="LicenseVocabulary"/> (LUN-R13); optional.</summary>
    public string? LicenseId { get; init; }

    /// <summary>Serialized <see cref="Rights.LicenseStatus"/> name; optional for legacy ledgers.</summary>
    public string? LicenseStatus { get; init; }

    /// <summary>Whether embedded redistribution is allowed; optional additive field.</summary>
    public bool? AllowsEmbeddedRedistribution { get; init; }

    /// <summary>Whether the license is copyleft / share-alike; optional additive field.</summary>
    public bool? IsCopyleft { get; init; }

    /// <summary>Optional absolute expiry for publication evaluation (LUN-R13).</summary>
    public DateTime? ValidUntilUtc { get; init; }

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

    /// <summary>
    /// Evaluates every ledger entry against a publication policy (LUN-R13).
    /// Does <strong>not</strong> refuse a local build — unknown licenses stay allowed locally (DP-LUN-12);
    /// only catalog publication is gated. Defaults to <see cref="PublicationLicensePolicy.StrictDefault"/>.
    /// </summary>
    public PublicationLicenseReport EvaluateForPublication(
        PublicationLicensePolicy? policy = null,
        DateTime? nowUtc = null)
    {
        var effective = policy ?? PublicationLicensePolicy.StrictDefault;
        DateTime now = (nowUtc ?? DateTime.UtcNow).ToUniversalTime();
        var findings = new List<PublicationLicenseFinding>();
        foreach (var entry in Assets)
        {
            var resolved = ResolveEntryLicense(entry);
            findings.AddRange(effective.EvaluateAsset(
                entry.AssetPath,
                resolved,
                entry.NoticeText,
                now));
        }
        return new PublicationLicenseReport
        {
            Findings = Array.AsReadOnly(findings.ToArray()),
        };
    }

    /// <summary>
    /// Resolves structured terms for a ledger entry, preferring additive fields when present
    /// and falling back to <see cref="LicenseVocabulary.Resolve"/> on the free-form license text.
    /// </summary>
    public static StructuredLicense ResolveEntryLicense(ProvenanceLedgerEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        StructuredLicense resolved;
        if (!string.IsNullOrWhiteSpace(entry.LicenseId) &&
            !entry.LicenseId.Equals(LicenseVocabulary.UnknownId, StringComparison.OrdinalIgnoreCase))
        {
            resolved = LicenseVocabulary.TryGet(entry.LicenseId.Trim())
                ?? LicenseVocabulary.Resolve(entry.LicenseId);
        }
        else
        {
            resolved = LicenseVocabulary.Resolve(entry.License);
        }

        DateTime? until = entry.ValidUntilUtc ?? resolved.ValidUntilUtc;
        if (until != resolved.ValidUntilUtc)
            resolved = resolved.WithValidUntilUtc(until);
        return resolved;
    }

    private static ProvenanceLedgerEntry NormalizeEntry(ProvenanceLedgerEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (string.IsNullOrWhiteSpace(entry.AssetPath) || string.IsNullOrWhiteSpace(entry.Sha256))
            throw new InvalidDataException("Entrada de ProvenanceLedger incompleta.");
        string license = string.IsNullOrWhiteSpace(entry.License)
            ? ProvenanceLedgerEntry.UnknownMarker
            : entry.License.Trim();
        var resolved = LicenseVocabulary.Resolve(
            !string.IsNullOrWhiteSpace(entry.LicenseId) ? entry.LicenseId : license);
        return new ProvenanceLedgerEntry
        {
            AssetPath = NormalizePath(entry.AssetPath),
            AssetId = entry.AssetId?.Trim() ?? "",
            Version = string.IsNullOrWhiteSpace(entry.Version) ? ProvenanceLedgerEntry.UnknownMarker : entry.Version.Trim(),
            Sha256 = entry.Sha256.Trim().ToUpperInvariant(),
            License = license,
            Origin = string.IsNullOrWhiteSpace(entry.Origin) ? "project-local" : entry.Origin.Trim(),
            Attribution = entry.Attribution ?? "",
            NoticeRequired = entry.NoticeRequired,
            NoticeText = entry.NoticeText ?? "",
            LicenseId = entry.LicenseId ?? resolved.LicenseId,
            LicenseStatus = entry.LicenseStatus ?? resolved.Status.ToString(),
            AllowsEmbeddedRedistribution = entry.AllowsEmbeddedRedistribution ?? resolved.AllowsEmbeddedRedistribution,
            IsCopyleft = entry.IsCopyleft ?? resolved.IsCopyleft,
            ValidUntilUtc = entry.ValidUntilUtc,
        };
    }

    private static ProvenanceLedgerEntry BuildEntry(string path, string sha, LibraryAssetVersion? receipt)
    {
        if (receipt is null)
        {
            var unknown = LicenseVocabulary.Resolve(null);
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
                LicenseId = unknown.LicenseId,
                LicenseStatus = unknown.Status.ToString(),
                AllowsEmbeddedRedistribution = unknown.AllowsEmbeddedRedistribution,
                IsCopyleft = unknown.IsCopyleft,
                ValidUntilUtc = null,
            };
        }

        string license = string.IsNullOrWhiteSpace(receipt.License)
            ? ProvenanceLedgerEntry.UnknownMarker
            : receipt.License.Trim();
        // Prefer structured id from the receipt when present (LUN-R13); else resolve free-form text.
        StructuredLicense resolved = !string.IsNullOrWhiteSpace(receipt.LicenseId)
            ? (LicenseVocabulary.TryGet(receipt.LicenseId.Trim())
                ?? LicenseVocabulary.Resolve(receipt.LicenseId))
            : (receipt.LicenseTerms ?? LicenseVocabulary.Resolve(license));
        if (receipt.ValidUntilUtc is { } receiptUntil)
            resolved = resolved.WithValidUntilUtc(receiptUntil);

        string attribution = receipt.Attribution ?? "";
        // R15: vocabulary RequiresAttribution (incl. OFL-1.1) flips NoticeRequired even when
        // Attribution is empty — ThirdPartyNotices then refuses the build.
        bool noticeRequired = resolved.RequiresAttribution || !string.IsNullOrWhiteSpace(attribution);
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
            LicenseId = resolved.LicenseId,
            LicenseStatus = resolved.Status.ToString(),
            AllowsEmbeddedRedistribution = resolved.AllowsEmbeddedRedistribution,
            IsCopyleft = resolved.IsCopyleft,
            ValidUntilUtc = resolved.ValidUntilUtc,
        };
    }

    /// <summary>
    /// True when the resolved vocabulary entry requires attribution/notice text (LUN-R13/R15),
    /// including free-form spellings normalized by <see cref="LicenseVocabulary.Resolve"/>
    /// (e.g. <c>MIT License</c>, <c>SIL Open Font License 1.1</c> → OFL-1.1).
    /// CC0 / unknown / private use do not require a notice by themselves.
    /// </summary>
    public static bool LicenseRequiresNotice(string? license) =>
        LicenseVocabulary.Resolve(license).RequiresAttribution;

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
