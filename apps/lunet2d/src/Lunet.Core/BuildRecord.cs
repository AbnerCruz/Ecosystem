using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Lunet.Core;

/// <summary>
/// Structured diagnostic captured with a local game build (compiler or packager).
/// Kept in Core so a BuildRecord never depends on the compiler assembly.
/// </summary>
public sealed record BuildDiagnostic(
    string Severity,
    string Id,
    string Message,
    string? FilePath = null,
    int Line = 0,
    int Column = 0);

/// <summary>
/// Immutable provenance record of a completed local game APK build (LUN-R16).
/// The canonical/reproducible core excludes <see cref="BuiltAtUtc"/> so two reproducible
/// builds of the same project share the same canonical JSON and record signature.
/// </summary>
public sealed class BuildRecord
{
    public const int FormatVersion = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private static readonly JsonSerializerOptions CanonicalOptions = new()
    {
        WriteIndented = false,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public int SchemaVersion { get; init; } = FormatVersion;
    public string ArtifactSha256 { get; init; } = "";
    public string SourceRevision { get; init; } = "";
    public string ToolchainVersion { get; init; } = "";
    public IReadOnlyList<BuildDiagnostic> Diagnostics { get; init; } = [];
    public string SignerFingerprint { get; init; } = "";
    public string GameId { get; init; } = "";
    public string PackageId { get; init; } = "";
    public string Version { get; init; } = "";
    public bool Reproducible { get; init; } = true;

    /// <summary>Execution timestamp; excluded from the canonical/reproducible core.</summary>
    public DateTimeOffset BuiltAtUtc { get; init; }

    public static BuildRecord Create(
        byte[] artifact,
        string sourceRevision,
        string toolchainVersion,
        string signerFingerprint,
        string gameId,
        string packageId,
        string version,
        IEnumerable<BuildDiagnostic>? diagnostics = null,
        bool reproducible = true,
        DateTimeOffset? builtAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(artifact);
        ArgumentException.ThrowIfNullOrWhiteSpace(sourceRevision);
        ArgumentException.ThrowIfNullOrWhiteSpace(toolchainVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(signerFingerprint);
        ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
        ArgumentException.ThrowIfNullOrWhiteSpace(packageId);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);

        var ordered = (diagnostics ?? [])
            .OrderBy(d => d.Severity, StringComparer.Ordinal)
            .ThenBy(d => d.Id, StringComparer.Ordinal)
            .ThenBy(d => d.FilePath ?? "", StringComparer.Ordinal)
            .ThenBy(d => d.Line)
            .ThenBy(d => d.Column)
            .ThenBy(d => d.Message, StringComparer.Ordinal)
            .ToArray();

        return new BuildRecord
        {
            SchemaVersion = FormatVersion,
            ArtifactSha256 = Convert.ToHexString(SHA256.HashData(artifact)),
            SourceRevision = sourceRevision.Trim(),
            ToolchainVersion = toolchainVersion.Trim(),
            Diagnostics = Array.AsReadOnly(ordered),
            SignerFingerprint = signerFingerprint.Trim().ToUpperInvariant(),
            GameId = gameId.Trim(),
            PackageId = packageId.Trim(),
            Version = version.Trim(),
            Reproducible = reproducible,
            BuiltAtUtc = builtAtUtc ?? DateTimeOffset.UtcNow,
        };
    }

    /// <summary>JSON of the reproducible core only (no <see cref="BuiltAtUtc"/>).</summary>
    public string ToCanonicalJson()
    {
        var payload = new CanonicalPayload(
            SchemaVersion,
            ArtifactSha256,
            SourceRevision,
            ToolchainVersion,
            Diagnostics.ToArray(),
            SignerFingerprint,
            GameId,
            PackageId,
            Version,
            Reproducible);
        return JsonSerializer.Serialize(payload, CanonicalOptions);
    }

    /// <summary>SHA-256 of <see cref="ToCanonicalJson"/> (uppercase hex).</summary>
    public string CanonicalDigest() => Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(ToCanonicalJson())));

    public bool CanonicalEquals(BuildRecord other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return string.Equals(ToCanonicalJson(), other.ToCanonicalJson(), StringComparison.Ordinal);
    }

    public string ToJson() => JsonSerializer.Serialize(this, JsonOptions);

    public static BuildRecord Parse(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        try
        {
            var record = JsonSerializer.Deserialize<BuildRecord>(json, JsonOptions)
                ?? throw new InvalidDataException("BuildRecord vazio.");
            if (record.SchemaVersion > FormatVersion)
                throw new InvalidDataException($"BuildRecord usa o formato {record.SchemaVersion}, mais novo que este Lunet ({FormatVersion}).");
            if (string.IsNullOrWhiteSpace(record.ArtifactSha256) ||
                string.IsNullOrWhiteSpace(record.SourceRevision) ||
                string.IsNullOrWhiteSpace(record.ToolchainVersion) ||
                string.IsNullOrWhiteSpace(record.SignerFingerprint) ||
                string.IsNullOrWhiteSpace(record.GameId) ||
                string.IsNullOrWhiteSpace(record.PackageId) ||
                string.IsNullOrWhiteSpace(record.Version))
                throw new InvalidDataException("BuildRecord incompleto.");
            record = new BuildRecord
            {
                SchemaVersion = record.SchemaVersion == 0 ? FormatVersion : record.SchemaVersion,
                ArtifactSha256 = record.ArtifactSha256.Trim().ToUpperInvariant(),
                SourceRevision = record.SourceRevision.Trim(),
                ToolchainVersion = record.ToolchainVersion.Trim(),
                Diagnostics = Array.AsReadOnly((record.Diagnostics ?? []).ToArray()),
                SignerFingerprint = record.SignerFingerprint.Trim().ToUpperInvariant(),
                GameId = record.GameId.Trim(),
                PackageId = record.PackageId.Trim(),
                Version = record.Version.Trim(),
                Reproducible = record.Reproducible,
                BuiltAtUtc = record.BuiltAtUtc,
            };
            return record;
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException("BuildRecord inválido: " + ex.Message, ex);
        }
    }

    private sealed record CanonicalPayload(
        int SchemaVersion,
        string ArtifactSha256,
        string SourceRevision,
        string ToolchainVersion,
        BuildDiagnostic[] Diagnostics,
        string SignerFingerprint,
        string GameId,
        string PackageId,
        string Version,
        bool Reproducible);
}

/// <summary>APK bytes plus the public signer fingerprint (no secrets) returned by a packaging head.</summary>
public sealed record GameApkBuildResult(byte[] Apk, string SignerFingerprint);
