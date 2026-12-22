using System.Text.RegularExpressions;

namespace Lunet.Core.Rights;

/// <summary>
/// Versioned static catalog of structured licenses for Lunet assets (LUN-R13).
/// Resolves free-form legacy spellings into canonical SPDX / LicenseRef ids.
/// </summary>
public static partial class LicenseVocabulary
{
    public const int CurrentVersion = 1;
    public const string UnknownId = "unknown";

    private static readonly IReadOnlyDictionary<string, StructuredLicense> Catalog =
        BuildCatalog().ToDictionary(e => e.LicenseId, StringComparer.Ordinal);

    private static readonly IReadOnlyList<StructuredLicense> CatalogList =
        Catalog.Values.OrderBy(e => e.LicenseId, StringComparer.Ordinal).ToArray();

    /// <summary>All known entries for vocabulary version <see cref="CurrentVersion"/>.</summary>
    public static IReadOnlyList<StructuredLicense> All => CatalogList;

    /// <summary>Looks up a canonical id; returns null when absent from the catalog.</summary>
    public static StructuredLicense? TryGet(string licenseId) =>
        Catalog.TryGetValue(licenseId, out var entry) ? Clone(entry) : null;

    /// <summary>
    /// Deterministically resolves a raw license string into structured terms.
    /// Empty / unrecognized input yields <see cref="LicenseStatus.Unknown"/> with
    /// <see cref="UnknownId"/> (DP-LUN-12: does not refuse a local build by itself).
    /// </summary>
    public static StructuredLicense Resolve(string? rawLicense)
    {
        if (string.IsNullOrWhiteSpace(rawLicense))
            return Unknown();

        string trimmed = rawLicense.Trim();
        if (trimmed.Equals(UnknownId, StringComparison.OrdinalIgnoreCase))
            return Unknown();

        if (Catalog.TryGetValue(trimmed, out var exact))
            return Clone(exact);

        string? canonical = NormalizeAlias(trimmed);
        if (canonical is not null && Catalog.TryGetValue(canonical, out var aliased))
            return Clone(aliased);

        // Case-insensitive exact id match (e.g. "mit", "cc-by-4.0").
        foreach (var entry in CatalogList)
        {
            if (entry.LicenseId.Equals(trimmed, StringComparison.OrdinalIgnoreCase))
                return Clone(entry);
        }

        return Unknown(displayHint: trimmed);
    }

    private static StructuredLicense Unknown(string? displayHint = null) => new()
    {
        VocabularyVersion = CurrentVersion,
        LicenseId = UnknownId,
        DisplayName = string.IsNullOrWhiteSpace(displayHint) ? "Unknown license" : displayHint.Trim(),
        Status = LicenseStatus.Unknown,
        AllowsCommercialUse = false,
        AllowsModification = false,
        AllowsEmbeddedRedistribution = false,
        RequiresAttribution = false,
        IsCopyleft = false,
        TerritorialScope = "unspecified",
        ValidUntilUtc = null,
    };

    private static StructuredLicense Clone(StructuredLicense source) => new()
    {
        VocabularyVersion = source.VocabularyVersion,
        LicenseId = source.LicenseId,
        DisplayName = source.DisplayName,
        Status = source.Status,
        AllowsCommercialUse = source.AllowsCommercialUse,
        AllowsModification = source.AllowsModification,
        AllowsEmbeddedRedistribution = source.AllowsEmbeddedRedistribution,
        RequiresAttribution = source.RequiresAttribution,
        IsCopyleft = source.IsCopyleft,
        TerritorialScope = source.TerritorialScope,
        ValidUntilUtc = source.ValidUntilUtc,
    };

    private static string? NormalizeAlias(string raw)
    {
        string n = CollapseWhitespace(raw);

        // Lunet private / own-use spellings.
        if (EqualsAny(n, "Uso próprio", "Uso proprio", "own use", "private", "proprietary",
                "LicenseRef-Lunet-Private", "Lunet-Private", "Lunet Private"))
            return "LicenseRef-Lunet-Private";

        if (EqualsAny(n, "LicenseRef-Lunet-Store-Standard", "Lunet-Store-Standard",
                "Lunet Store Standard", "Store Standard"))
            return "LicenseRef-Lunet-Store-Standard";

        // CC0
        if (EqualsAny(n, "CC0", "CC0 1.0", "CC0-1.0", "Creative Commons Zero",
                "Creative Commons Zero v1.0 Universal", "CC0 1.0 Universal",
                "Public Domain (CC0)"))
            return "CC0-1.0";

        // CC-BY-SA before CC-BY (avoid catching SA as plain BY).
        if (ContainsAny(n, "CC-BY-SA-4.0", "CC BY-SA 4.0", "CC BY SA 4.0") ||
            (ContainsCi(n, "Creative Commons") && ContainsCi(n, "Attribution") &&
             ContainsCi(n, "ShareAlike") && ContainsCi(n, "4.0")))
            return "CC-BY-SA-4.0";

        if (ContainsAny(n, "CC-BY-NC-SA-4.0", "CC BY-NC-SA 4.0") ||
            (ContainsCi(n, "Creative Commons") && ContainsCi(n, "NonCommercial") &&
             ContainsCi(n, "ShareAlike") && ContainsCi(n, "4.0")))
            return "CC-BY-NC-SA-4.0";

        if (ContainsAny(n, "CC-BY-NC-4.0", "CC BY-NC 4.0", "CC BY NC 4.0") ||
            (ContainsCi(n, "Creative Commons") && ContainsCi(n, "NonCommercial") &&
             ContainsCi(n, "4.0") && !ContainsCi(n, "ShareAlike") && !ContainsCi(n, "NoDeriv")))
            return "CC-BY-NC-4.0";

        if (ContainsAny(n, "CC-BY-ND-4.0", "CC BY-ND 4.0") ||
            (ContainsCi(n, "Creative Commons") && ContainsCi(n, "NoDeriv") && ContainsCi(n, "4.0")))
            return "CC-BY-ND-4.0";

        if (ContainsAny(n, "CC-BY-4.0", "CC BY 4.0", "CC-BY 4.0") ||
            (ContainsCi(n, "Creative Commons Attribution") && ContainsCi(n, "4.0") &&
             !ContainsCi(n, "ShareAlike") && !ContainsCi(n, "NonCommercial") && !ContainsCi(n, "NoDeriv")))
            return "CC-BY-4.0";

        if (ContainsAny(n, "CC-BY-3.0", "CC BY 3.0", "CC-BY 3.0") ||
            (ContainsCi(n, "Creative Commons Attribution") && ContainsCi(n, "3.0") &&
             !ContainsCi(n, "ShareAlike") && !ContainsCi(n, "NonCommercial") && !ContainsCi(n, "NoDeriv")))
            return "CC-BY-3.0";

        // Generic CC-BY without version → prefer 4.0.
        if (ContainsAny(n, "CC-BY", "CC BY") || ContainsCi(n, "Creative Commons Attribution"))
        {
            if (ContainsCi(n, "ShareAlike") && ContainsCi(n, "NonCommercial")) return "CC-BY-NC-SA-4.0";
            if (ContainsCi(n, "ShareAlike")) return "CC-BY-SA-4.0";
            if (ContainsCi(n, "NonCommercial")) return "CC-BY-NC-4.0";
            if (ContainsCi(n, "NoDeriv")) return "CC-BY-ND-4.0";
            return "CC-BY-4.0";
        }

        // Permissive software licenses.
        if (EqualsAny(n, "MIT", "MIT License", "The MIT License", "MIT licence"))
            return "MIT";
        if (EqualsAny(n, "ISC", "ISC License", "ISC Licence"))
            return "ISC";
        if (ContainsAny(n, "Apache-2.0", "Apache License 2.0", "Apache Licence 2.0",
                "Apache License, Version 2.0") ||
            (ContainsCi(n, "Apache") && (ContainsCi(n, "2.0") || ContainsCi(n, "2"))))
            return "Apache-2.0";
        if (ContainsAny(n, "BSD-3-Clause", "BSD 3-Clause", "BSD 3 Clause", "3-Clause BSD") ||
            (ContainsCi(n, "BSD") && ContainsCi(n, "3")))
            return "BSD-3-Clause";
        if (ContainsAny(n, "BSD-2-Clause", "BSD 2-Clause", "BSD 2 Clause", "2-Clause BSD") ||
            (ContainsCi(n, "BSD") && ContainsCi(n, "2")))
            return "BSD-2-Clause";
        if (ContainsCi(n, "BSD"))
            return "BSD-3-Clause";

        // Fonts.
        if (ContainsAny(n, "OFL-1.1", "OFL 1.1", "SIL Open Font License 1.1",
                "SIL Open Font License", "Open Font License 1.1", "OFL"))
            return "OFL-1.1";

        // Copyleft / weak copyleft.
        if (ContainsAny(n, "MPL-2.0", "Mozilla Public License 2.0", "Mozilla Public License Version 2.0") ||
            (ContainsCi(n, "Mozilla Public") && ContainsCi(n, "2")))
            return "MPL-2.0";
        if (ContainsAny(n, "LGPL-3.0-only", "LGPL-3.0", "LGPLv3", "LGPL 3.0",
                "GNU Lesser General Public License v3.0", "GNU Lesser General Public License version 3"))
            return "LGPL-3.0-only";
        if (ContainsAny(n, "LGPL-2.1-only", "LGPL-2.1", "LGPLv2.1", "LGPL 2.1",
                "GNU Lesser General Public License v2.1", "GNU Lesser General Public License version 2.1"))
            return "LGPL-2.1-only";
        if (ContainsCi(n, "LGPL") || ContainsCi(n, "Lesser General Public"))
            return "LGPL-3.0-only";

        if (ContainsAny(n, "AGPL-3.0-only", "AGPL-3.0", "AGPLv3", "AGPL 3.0",
                "GNU Affero General Public License v3.0", "GNU Affero General Public License version 3"))
            return "AGPL-3.0-only";
        if (ContainsCi(n, "AGPL") || ContainsCi(n, "Affero"))
            return "AGPL-3.0-only";

        if (ContainsAny(n, "GPL-3.0-only", "GPL-3.0", "GPLv3", "GPL 3.0",
                "GNU General Public License v3.0", "GNU General Public License version 3",
                "GNU GPL v3"))
            return "GPL-3.0-only";
        if (ContainsAny(n, "GPL-2.0-only", "GPL-2.0", "GPLv2", "GPL 2.0",
                "GNU General Public License v2.0", "GNU General Public License version 2",
                "GNU GPL v2"))
            return "GPL-2.0-only";
        if (ContainsCi(n, "GPL") || ContainsCi(n, "General Public License"))
            return "GPL-3.0-only";

        return null;
    }

    private static string CollapseWhitespace(string value) =>
        WhitespaceRegex().Replace(value.Trim(), " ");

    private static bool EqualsAny(string value, params string[] options)
    {
        foreach (var option in options)
        {
            if (value.Equals(option, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool ContainsAny(string value, params string[] options)
    {
        foreach (var option in options)
        {
            if (value.Contains(option, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private static bool ContainsCi(string value, string fragment) =>
        value.Contains(fragment, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    private static IEnumerable<StructuredLicense> BuildCatalog()
    {
        yield return Entry("CC0-1.0", "Creative Commons Zero v1.0 Universal",
            commercial: true, modification: true, embedded: true,
            attribution: false, copyleft: false);
        yield return Entry("CC-BY-4.0", "Creative Commons Attribution 4.0 International",
            commercial: true, modification: true, embedded: true,
            attribution: true, copyleft: false);
        yield return Entry("CC-BY-3.0", "Creative Commons Attribution 3.0 Unported",
            commercial: true, modification: true, embedded: true,
            attribution: true, copyleft: false);
        yield return Entry("CC-BY-SA-4.0", "Creative Commons Attribution-ShareAlike 4.0 International",
            commercial: true, modification: true, embedded: true,
            attribution: true, copyleft: true);
        yield return Entry("CC-BY-NC-4.0", "Creative Commons Attribution-NonCommercial 4.0 International",
            commercial: false, modification: true, embedded: true,
            attribution: true, copyleft: false);
        yield return Entry("CC-BY-NC-SA-4.0", "Creative Commons Attribution-NonCommercial-ShareAlike 4.0 International",
            commercial: false, modification: true, embedded: true,
            attribution: true, copyleft: true);
        yield return Entry("CC-BY-ND-4.0", "Creative Commons Attribution-NoDerivatives 4.0 International",
            commercial: true, modification: false, embedded: true,
            attribution: true, copyleft: false);
        yield return Entry("MIT", "MIT License",
            commercial: true, modification: true, embedded: true,
            attribution: true, copyleft: false);
        yield return Entry("ISC", "ISC License",
            commercial: true, modification: true, embedded: true,
            attribution: true, copyleft: false);
        yield return Entry("Apache-2.0", "Apache License 2.0",
            commercial: true, modification: true, embedded: true,
            attribution: true, copyleft: false);
        yield return Entry("BSD-2-Clause", "BSD 2-Clause \"Simplified\" License",
            commercial: true, modification: true, embedded: true,
            attribution: true, copyleft: false);
        yield return Entry("BSD-3-Clause", "BSD 3-Clause \"New\" or \"Revised\" License",
            commercial: true, modification: true, embedded: true,
            attribution: true, copyleft: false);
        yield return Entry("OFL-1.1", "SIL Open Font License 1.1",
            commercial: true, modification: true, embedded: true,
            attribution: true, copyleft: false);
        yield return Entry("MPL-2.0", "Mozilla Public License 2.0",
            commercial: true, modification: true, embedded: true,
            attribution: true, copyleft: true);
        yield return Entry("LGPL-2.1-only", "GNU Lesser General Public License v2.1 only",
            commercial: true, modification: true, embedded: true,
            attribution: true, copyleft: true);
        yield return Entry("LGPL-3.0-only", "GNU Lesser General Public License v3.0 only",
            commercial: true, modification: true, embedded: true,
            attribution: true, copyleft: true);
        yield return Entry("GPL-2.0-only", "GNU General Public License v2.0 only",
            commercial: true, modification: true, embedded: true,
            attribution: true, copyleft: true);
        yield return Entry("GPL-3.0-only", "GNU General Public License v3.0 only",
            commercial: true, modification: true, embedded: true,
            attribution: true, copyleft: true);
        yield return Entry("AGPL-3.0-only", "GNU Affero General Public License v3.0 only",
            commercial: true, modification: true, embedded: true,
            attribution: true, copyleft: true);
        yield return Entry("LicenseRef-Lunet-Private", "Lunet private / own-use",
            commercial: false, modification: true, embedded: false,
            attribution: false, copyleft: false, scope: "unspecified");
        yield return Entry("LicenseRef-Lunet-Store-Standard", "Lunet Store Standard",
            commercial: true, modification: true, embedded: true,
            attribution: true, copyleft: false);
    }

    private static StructuredLicense Entry(
        string id,
        string displayName,
        bool commercial,
        bool modification,
        bool embedded,
        bool attribution,
        bool copyleft,
        string scope = "worldwide") => new()
    {
        VocabularyVersion = CurrentVersion,
        LicenseId = id,
        DisplayName = displayName,
        Status = LicenseStatus.Known,
        AllowsCommercialUse = commercial,
        AllowsModification = modification,
        AllowsEmbeddedRedistribution = embedded,
        RequiresAttribution = attribution,
        IsCopyleft = copyleft,
        TerritorialScope = scope,
        ValidUntilUtc = null,
    };
}
