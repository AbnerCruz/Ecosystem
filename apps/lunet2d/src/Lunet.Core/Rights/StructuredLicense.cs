namespace Lunet.Core.Rights;

/// <summary>
/// Resolution status of a license string against the versioned vocabulary (LUN-R13).
/// </summary>
public enum LicenseStatus
{
    /// <summary>Matched a known vocabulary entry.</summary>
    Known = 0,

    /// <summary>Empty, free-form, or unrecognized; local build may continue (DP-LUN-12).</summary>
    Unknown = 1,

    /// <summary>Known but marked incompatible with the publication policy in force.</summary>
    Incompatible = 2,
}

/// <summary>
/// Structured license terms used by provenance, notices and publication gates (LUN-R13).
/// </summary>
public sealed class StructuredLicense
{
    /// <summary>Vocabulary version that produced this resolution (<see cref="LicenseVocabulary.CurrentVersion"/>).</summary>
    public int VocabularyVersion { get; init; }

    /// <summary>Canonical SPDX id, <c>LicenseRef-*</c>, or <c>unknown</c>.</summary>
    public string LicenseId { get; init; } = LicenseVocabulary.UnknownId;

    /// <summary>Human-readable display name.</summary>
    public string DisplayName { get; init; } = "";

    /// <summary>Whether the id was recognized, unknown, or policy-incompatible.</summary>
    public LicenseStatus Status { get; init; } = LicenseStatus.Unknown;

    /// <summary>True when commercial use is permitted by the license terms.</summary>
    public bool AllowsCommercialUse { get; init; }

    /// <summary>True when modification/derivation is permitted.</summary>
    public bool AllowsModification { get; init; }

    /// <summary>True when the asset may be redistributed embedded inside a published game.</summary>
    public bool AllowsEmbeddedRedistribution { get; init; }

    /// <summary>True when redistribution requires attribution / notice text (LUN-R15).</summary>
    public bool RequiresAttribution { get; init; }

    /// <summary>True for share-alike / copyleft licenses (GPL, AGPL, CC-BY-SA, MPL, LGPL, …).</summary>
    public bool IsCopyleft { get; init; }

    /// <summary>One of <c>worldwide</c>, <c>restricted</c>, or <c>unspecified</c>.</summary>
    public string TerritorialScope { get; init; } = "unspecified";

    /// <summary>Optional expiry; when set and past <c>nowUtc</c>, publication is blocked.</summary>
    public DateTime? ValidUntilUtc { get; init; }

    public StructuredLicense WithValidUntilUtc(DateTime? validUntilUtc) => new()
    {
        VocabularyVersion = VocabularyVersion,
        LicenseId = LicenseId,
        DisplayName = DisplayName,
        Status = Status,
        AllowsCommercialUse = AllowsCommercialUse,
        AllowsModification = AllowsModification,
        AllowsEmbeddedRedistribution = AllowsEmbeddedRedistribution,
        RequiresAttribution = RequiresAttribution,
        IsCopyleft = IsCopyleft,
        TerritorialScope = TerritorialScope,
        ValidUntilUtc = validUntilUtc,
    };
}
