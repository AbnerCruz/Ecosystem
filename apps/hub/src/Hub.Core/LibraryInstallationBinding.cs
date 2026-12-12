using System.Text.Json;

namespace Hub.Core;

/// <summary>Vínculo de uso exclusivo da Biblioteca; não expõe autoridade para instalar ou abrir.</summary>
public sealed class LibraryInstallationBinding
{
    readonly AndroidProductTrust _trust;
    LibraryInstallationBinding(AndroidProductTrust trust) => _trust = trust;

    public InstalledObservation Observe(Func<string, AndroidPackageEvidence?> query) =>
        InstallationPolicy.ObserveInstalled(_trust, query(_trust.PackageId));

    public static bool HasEligibleArtifact(string productId, IReadOnlyList<ArtifactChoice> choices) =>
        choices.Any(choice => choice.ProductId == productId && !choice.Stale
            && ArtifactDownloader.Ineligible(choice) is null);

    public static IReadOnlyDictionary<string, LibraryInstallationBinding> Resolve(HubSnapshot? snapshot,
        Datum<string> catalog, Datum<string> decisions, IReadOnlySet<string> visiblePackages,
        IReadOnlyList<ArtifactChoice> choices)
    {
        var result = new Dictionary<string, LibraryInstallationBinding>();
        // Nem a biblioteca offline nem o histórico de releases inferem um vínculo atual.
        if (snapshot is not { Stale: false, DistributionProfileUnavailable: false, ReleaseChannels: { } channels }
            || catalog is not { Availability: Availability.Derived, Value: { } json }
            || decisions is not { Availability: Availability.Derived, Value: not null })
            return result;

        AndroidProductTrust?[] candidates;
        try { candidates = JsonSerializer.Deserialize<AndroidProductTrust?[]>(json) ?? []; }
        catch (JsonException) { return result; }

        foreach (var group in candidates.OfType<AndroidProductTrust>().GroupBy(x => x.ProductId))
        {
            // Duplicidade é ambígua antes de filtrar por visibilidade.
            var candidate = group.Take(2).ToArray();
            if (candidate.Length != 1 || candidate[0] is not { ProductId: { Length: > 0 } id,
                    PackageId: { Length: > 0 } package, CertificateSha256: { Length: > 0 } })
                continue;
            if (!visiblePackages.Contains(package) || HasEligibleArtifact(id, choices)
                || snapshot.Products.Count(p => p.Id == id) != 1
                || channels.GetValueOrDefault(id) is not { Availability: Availability.Derived, Value: { } channel }
                || channel.Repository.FullName != candidate[0].Repository || channel.TagPrefix != candidate[0].TagPrefix)
                continue;

            if (InstallationPolicy.Approved(candidate[0], decisions) is { } approved)
                result[id] = new LibraryInstallationBinding(approved);
        }
        return result;
    }
}
