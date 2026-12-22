namespace Lunet.Core.Rights;

/// <summary>Stable finding codes for catalog publication (LUN-R13 / domain failure catalog).</summary>
public static class PublicationLicenseCodes
{
    public const string Unknown = "LICENSE_UNKNOWN";
    public const string Incompatible = "LICENSE_INCOMPATIBLE";
}

/// <summary>One publication-license finding for a packaged asset.</summary>
public sealed class PublicationLicenseFinding
{
    public string AssetPath { get; init; } = "";
    public string Code { get; init; } = "";
    public string Message { get; init; } = "";
    public string? LicenseId { get; init; }
}

/// <summary>Structured report from <see cref="ProvenanceLedger.EvaluateForPublication"/>.</summary>
public sealed class PublicationLicenseReport
{
    public bool IsAllowed => Findings.Count == 0;
    public IReadOnlyList<PublicationLicenseFinding> Findings { get; init; } = [];
}

/// <summary>
/// Configurable policy for evaluating whether ledger licenses may enter the catalog (LUN-R13).
/// Defaults are strict (Unity-style commercial catalog); a permissive open-source preset is available for tests.
/// </summary>
public sealed class PublicationLicensePolicy
{
    /// <summary>
    /// Strict catalog default: requires commercial + embedded redistribution, blocks unknown,
    /// expired, missing attribution notices, and copyleft families GPL / AGPL / CC-BY-SA.
    /// </summary>
    public static PublicationLicensePolicy StrictDefault { get; } = new()
    {
        RequireCommercialUse = true,
        RequireEmbeddedRedistribution = true,
        BlockUnknown = true,
        BlockExpired = true,
        BlockMissingAttributionNotice = true,
        BlockedCopyleftFamilies =
        [
            "GPL-",
            "AGPL-",
            "CC-BY-SA",
            "CC-BY-NC-SA",
        ],
    };

    /// <summary>
    /// Permissive preset for open-source / lab publication tests: allows non-commercial and
    /// copyleft when redistribution is still explicit; still blocks unknown, expired, and
    /// missing required notices.
    /// </summary>
    public static PublicationLicensePolicy PermissiveOpenSource { get; } = new()
    {
        RequireCommercialUse = false,
        RequireEmbeddedRedistribution = true,
        BlockUnknown = true,
        BlockExpired = true,
        BlockMissingAttributionNotice = true,
        BlockedCopyleftFamilies = [],
    };

    public bool RequireCommercialUse { get; init; } = true;
    public bool RequireEmbeddedRedistribution { get; init; } = true;
    public bool BlockUnknown { get; init; } = true;
    public bool BlockExpired { get; init; } = true;
    public bool BlockMissingAttributionNotice { get; init; } = true;

    /// <summary>
    /// LicenseId prefixes/ids treated as incompatible under this policy when <see cref="StructuredLicense.IsCopyleft"/> is true
    /// or the id itself matches (e.g. <c>GPL-</c>, <c>CC-BY-SA</c>).
    /// </summary>
    public IReadOnlyList<string> BlockedCopyleftFamilies { get; init; } = [];

    /// <summary>
    /// Evaluates one resolved license (plus optional notice text and absolute expiry) against this policy.
    /// </summary>
    public IReadOnlyList<PublicationLicenseFinding> EvaluateAsset(
        string assetPath,
        StructuredLicense license,
        string? noticeText,
        DateTime nowUtc)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(assetPath);
        ArgumentNullException.ThrowIfNull(license);

        var findings = new List<PublicationLicenseFinding>();

        if (BlockUnknown && license.Status == LicenseStatus.Unknown)
        {
            findings.Add(Finding(assetPath, PublicationLicenseCodes.Unknown,
                "Licença ausente ou não reconhecida no vocabulário estruturado.",
                license.LicenseId));
            return findings;
        }

        if (license.Status == LicenseStatus.Incompatible)
        {
            findings.Add(Finding(assetPath, PublicationLicenseCodes.Incompatible,
                "Licença marcada como incompatível com a política de publicação.",
                license.LicenseId));
        }

        DateTime? validUntil = license.ValidUntilUtc;
        if (BlockExpired && validUntil is { } until && until.ToUniversalTime() < nowUtc.ToUniversalTime())
        {
            findings.Add(Finding(assetPath, PublicationLicenseCodes.Incompatible,
                "Licença expirada (ValidUntilUtc anterior a agora).",
                license.LicenseId));
        }

        if (RequireEmbeddedRedistribution && !license.AllowsEmbeddedRedistribution)
        {
            findings.Add(Finding(assetPath, PublicationLicenseCodes.Incompatible,
                "Licença não permite redistribuição embutida em jogo publicado.",
                license.LicenseId));
        }

        if (RequireCommercialUse && !license.AllowsCommercialUse)
        {
            findings.Add(Finding(assetPath, PublicationLicenseCodes.Incompatible,
                "Licença não permite uso comercial exigido pela política estrita.",
                license.LicenseId));
        }

        if (IsBlockedCopyleftFamily(license))
        {
            findings.Add(Finding(assetPath, PublicationLicenseCodes.Incompatible,
                "Licença copyleft incompatível com a política de publicação do catálogo (GPL/AGPL/CC-BY-SA).",
                license.LicenseId));
        }

        if (BlockMissingAttributionNotice &&
            license.RequiresAttribution &&
            string.IsNullOrWhiteSpace(noticeText))
        {
            findings.Add(Finding(assetPath, PublicationLicenseCodes.Incompatible,
                "Aviso/atribuição obrigatório ausente para licença que exige atribuição.",
                license.LicenseId));
        }

        return findings;
    }

    private bool IsBlockedCopyleftFamily(StructuredLicense license)
    {
        if (BlockedCopyleftFamilies.Count == 0) return false;
        string id = license.LicenseId ?? "";
        foreach (var family in BlockedCopyleftFamilies)
        {
            if (string.IsNullOrWhiteSpace(family)) continue;
            if (id.StartsWith(family, StringComparison.OrdinalIgnoreCase) ||
                id.Equals(family, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static PublicationLicenseFinding Finding(
        string assetPath, string code, string message, string? licenseId) => new()
    {
        AssetPath = assetPath,
        Code = code,
        Message = message,
        LicenseId = licenseId,
    };
}
