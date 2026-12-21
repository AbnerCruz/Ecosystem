using System.Reflection;
using System.Security.Cryptography;

namespace Lunet.Core;

/// <summary>
/// Shared offline game packaging helpers (LUN-R16): collect APK game inputs and
/// create/persist a <see cref="BuildRecord"/> after a successful build.
/// Does not touch signing keys, keystores or AtomicFile/ProjectStore.
/// </summary>
public static class GameBuildPipeline
{
    /// <summary>Portable toolchain identity from Core (and optional extra assemblies) plus the runtime version.</summary>
    public static string DefaultToolchainIdentity(params Assembly[] extra)
    {
        var assemblies = new List<Assembly> { typeof(OfflineGameApkBuilder).Assembly };
        if (extra is { Length: > 0 }) assemblies.AddRange(extra);
        return string.Join("|", assemblies
            .Select(a => a.ManifestModule.ModuleVersionId.ToString("N"))
            .Distinct(StringComparer.Ordinal)) + "|" + Environment.Version;
    }

    /// <summary>
    /// Canonical toolchain string for package BuildRecords on the shell path (ApkView).
    /// Heads must not persist a second record with a different toolchain for the same build.
    /// </summary>
    public static string PackageToolchainIdentity(params Assembly[] extra)
    {
        // Core is always included by DefaultToolchainIdentity; callers may add Compiler/Game/host assemblies.
        return DefaultToolchainIdentity(extra);
    }

    /// <summary>SHA-256 fingerprint of a signer certificate DER (uppercase hex). Never accepts private keys.</summary>
    public static string CertificateFingerprint(ReadOnlySpan<byte> certificateDer)
    {
        if (certificateDer.IsEmpty) throw new ArgumentException("Certificado vazio.", nameof(certificateDer));
        return Convert.ToHexString(SHA256.HashData(certificateDer));
    }

    public static string CertificateFingerprint(IGameApkSigner signer)
    {
        ArgumentNullException.ThrowIfNull(signer);
        return CertificateFingerprint(signer.CertificateDer);
    }

    /// <summary>
    /// Builds the offline APK payload map: <c>game/Game.dll</c>, <c>game/lunet.json</c>,
    /// every <c>Content/</c> and <c>Assets/</c> file under <c>game/</c>, then
    /// <c>game/THIRD-PARTY.txt</c> from <see cref="ProvenanceLedger"/> + <see cref="ThirdPartyNotices"/>
    /// (LUN-R14/R15). Refuses when a notice is required but missing.
    /// </summary>
    public static Dictionary<string, byte[]> CollectPackageFiles(
        LunetProject project,
        byte[] assembly,
        CancellationToken cancellation = default,
        string? runtimeThirdPartyRoot = null,
        AndroidAssetOpener? androidAssets = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(assembly);
        if (assembly.Length == 0) throw new ArgumentException("Assembly vazio.", nameof(assembly));

        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["game/Game.dll"] = assembly,
            ["game/lunet.json"] = System.Text.Encoding.UTF8.GetBytes(project.Manifest.ToJson()),
        };
        foreach (var relative in project.ListFiles())
        {
            cancellation.ThrowIfCancellationRequested();
            if (!relative.StartsWith("Content/", StringComparison.Ordinal) &&
                !relative.StartsWith("Assets/", StringComparison.Ordinal)) continue;
            files.Add("game/" + relative, project.ReadBytes(relative));
        }

        // LUN-R14/R15: provenance over the same Content/Assets set, then inject THIRD-PARTY.txt.
        // NoticeRequired without text → ThirdPartyNoticeException (build refuses explicitly).
        var ledger = ProvenanceLedger.Generate(project, cancellation);
        var notices = ThirdPartyNotices.CreatePackageEntry(ledger, runtimeThirdPartyRoot, androidAssets);
        if (!files.TryAdd(notices.Key, notices.Value))
            throw new InvalidOperationException("Entrada duplicada no pacote: " + notices.Key);
        return files;
    }

    /// <summary>
    /// Captures <see cref="PlayableRevision.Key"/> for the current project as the build's source revision.
    /// <paramref name="stagingRoot"/> must lie outside the project directory.
    /// </summary>
    public static string CaptureSourceRevision(
        LunetProject project,
        string toolchainIdentity,
        string stagingRoot,
        CancellationToken cancellation = default)
    {
        using var revision = PlayableRevision.Capture(project, stagingRoot, toolchainIdentity, cancellation);
        return revision.Key;
    }

    /// <summary>
    /// Creates the <see cref="BuildRecord"/> for a finished APK and persists it under the project
    /// as <c>.lunet/builds/{PlayableRevision.Key}.json</c> (plus <c>latest.json</c>).
    /// </summary>
    public static BuildRecord CompleteBuild(
        LunetProject project,
        byte[] apk,
        string sourceRevision,
        string toolchainVersion,
        string signerFingerprint,
        IEnumerable<BuildDiagnostic>? diagnostics = null,
        bool reproducible = true,
        DateTimeOffset? builtAtUtc = null)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(apk);
        if (apk.Length == 0) throw new ArgumentException("APK vazio.", nameof(apk));

        var record = BuildRecord.Create(
            artifact: apk,
            sourceRevision: sourceRevision,
            toolchainVersion: toolchainVersion,
            signerFingerprint: signerFingerprint,
            gameId: project.Manifest.GameId,
            packageId: project.Manifest.PackageId,
            version: project.Manifest.Version,
            diagnostics: diagnostics,
            reproducible: reproducible,
            builtAtUtc: builtAtUtc);

        new BuildRecordStore(project).Save(record);
        return record;
    }

    /// <summary>
    /// Stable assembly name shared by WorkspaceSession, ApkView and MainActivity.GameBuild
    /// (same GameId ⇒ same name; pairs with deterministic emit for LUN-R16).
    /// </summary>
    public static string StableAssemblyName(LunetProject project)
    {
        ArgumentNullException.ThrowIfNull(project);
        return StableAssemblyName(project.Manifest.GameId);
    }

    /// <summary>Stable assembly name from a GameId (dots/dashes → underscores).</summary>
    public static string StableAssemblyName(string gameId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
        var id = gameId.Replace('.', '_').Replace('-', '_');
        return "LunetGame_" + id;
    }
}
