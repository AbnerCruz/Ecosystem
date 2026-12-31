using System.Security.Cryptography;
using System.Text.Json;

namespace Hub.Core;

// Local Hub policy, not a shared capability or an authority for Product build identity.
public sealed record AndroidProductTrust(string ProductId, string PackageId, string Repository,
    string TagPrefix, string CertificateSha256, string ApprovalDecision, string ApprovalOption,
    string IdentitySource, bool PublicDevelopmentKey, string? MigrationTagPrefix = null);
public sealed record AndroidPackageEvidence(string PackageId, long VersionCode, string? VersionName,
    IReadOnlyList<string> CurrentSigners);
public sealed record InstallVerdict(bool Allowed, string Message);
public enum InstalledObservationState { Unverified, NotFoundOrHidden, Untrusted, Verified }
public sealed record InstalledObservation(InstalledObservationState State, string? VersionName = null, long? VersionCode = null)
{
    bool HasVerifiedVersion => State == InstalledObservationState.Verified && !string.IsNullOrWhiteSpace(VersionName);

    public string StatusText => State switch
    {
        InstalledObservationState.Verified when HasVerifiedVersion => $"Instalado: {VersionName}.",
        InstalledObservationState.Verified => "Instalado. Versão não informada.",
        InstalledObservationState.NotFoundOrHidden => "Não encontrado ou não visível no Android.",
        InstalledObservationState.Untrusted => "Pacote encontrado; identidade não confirmada.",
        _ => "Instalação não verificada.",
    };

    public string ActionText => State switch
    {
        InstalledObservationState.Verified => "Atualizar",
        InstalledObservationState.Untrusted => "Conferir pacote",
        _ => "Instalar",
    };

    // O histórico não compara nem divulga versão que não foi confirmada pelo SO e pelo vínculo aprovado.
    public Datum<string> AsHistoryVersion() => HasVerifiedVersion
        ? Datum<string>.From(VersionName!, "Android") with { Note = StatusText }
        : Datum<string>.Missing("Android", StatusText);
}

public static class InstallationPolicy
{
    public static string NormalizeFingerprint(string fingerprint) => fingerprint.Replace(":", "").ToUpperInvariant();
    public static string ApprovalOptionFor(AndroidProductTrust t)
    {
        var payload = JsonSerializer.Serialize(new[] { t.ProductId, t.PackageId, t.Repository, t.TagPrefix,
            NormalizeFingerprint(t.CertificateSha256), t.ApprovalDecision, t.IdentitySource, t.PublicDevelopmentKey ? "public" : "private" });
        var binding = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(payload)));
        return $"A — Aprovar {t.ProductId}, {t.PackageId}, {t.Repository}, {t.TagPrefix}, certificado {NormalizeFingerprint(t.CertificateSha256)}"
            + (t.PublicDevelopmentKey ? " (desenvolvimento público)" : " (chave privada)") + $"; configuração SHA-256 {binding}";
    }
    internal static IReadOnlyList<AndroidProductTrust> CatalogCandidates(Datum<string> catalog)
    {
        if (catalog is not { Availability: Availability.Derived, Value: { } json }) return [];
        try
        {
            using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var values = doc.RootElement.Deserialize<AndroidProductTrust?[]>();
            if (values is null || values.Any(v => v is null)) return [];
            // An omitted bool defaults to false. Never infer private custody from a missing field.
            return values.OfType<AndroidProductTrust>().Select((t, i) =>
                AccountEdition.For(t.ProductId) is not null &&
                !doc.RootElement[i].TryGetProperty(nameof(t.PublicDevelopmentKey), out _)
                    ? t with { ApprovalOption = "" } : t).ToArray();
        }
        catch (JsonException) { return []; }
    }

    public static IReadOnlySet<string> VisibleProductIds(Datum<string> catalog, IReadOnlySet<string> visiblePackages) =>
        CatalogCandidates(catalog).Where(t => visiblePackages.Contains(t.PackageId))
            .Select(t => t.ProductId).ToHashSet(StringComparer.Ordinal);

    public static AndroidProductTrust? Approved(AndroidProductTrust candidate, Datum<string> decisions)
    {
        // Never accept permission from a cached/stale snapshot or approval of another fingerprint/channel.
        if (decisions.Availability != Availability.Derived || decisions.Value is null ||
            !Valid(candidate)) return null;
        try
        {
            using var doc = JsonDocument.Parse(decisions.Value, new JsonDocumentOptions { AllowDuplicateProperties = false });
            var matches = doc.RootElement.GetProperty("decisions").EnumerateArray()
                .Where(d => d.GetProperty("id").GetString() == candidate.ApprovalDecision).ToArray();
            if (matches.Length != 1) return null;
            var d = matches[0];
            var prefix = "Alternativa A — " + candidate.ApprovalOption + " (escolhida pelo proprietário pelo portal; Issue ";
            return d.GetProperty("status").GetString() == "decided" &&
                d.GetProperty("record").GetString() == $"docs/governance/responses/{candidate.ApprovalDecision}.md" &&
                d.GetProperty("decision").GetString()?.StartsWith(prefix, StringComparison.Ordinal) == true ? candidate : null;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or KeyNotFoundException) { return null; }
    }

    static bool Valid(AndroidProductTrust t) => !string.IsNullOrWhiteSpace(t.ProductId) &&
        !string.IsNullOrEmpty(t.PackageId) && !string.IsNullOrEmpty(t.CertificateSha256) &&
        !string.IsNullOrEmpty(t.ApprovalDecision) && !string.IsNullOrEmpty(t.IdentitySource) &&
        System.Text.RegularExpressions.Regex.IsMatch(t.PackageId, @"^[a-zA-Z][a-zA-Z0-9_]*(\.[a-zA-Z][a-zA-Z0-9_]*)+$") &&
        NormalizeFingerprint(t.CertificateSha256) is { Length: 64 } f && f.All(Uri.IsHexDigit) &&
        !string.IsNullOrWhiteSpace(t.Repository) && !string.IsNullOrWhiteSpace(t.TagPrefix) &&
        AccountEdition.MatchesIdentity(t) && t.ApprovalOption == ApprovalOptionFor(t);

    public static bool TrustedPackage(AndroidProductTrust trust, AndroidPackageEvidence package) =>
        package.PackageId == trust.PackageId && package.VersionCode > 0 &&
        package.CurrentSigners is { Count: 1 } &&
        NormalizeFingerprint(package.CurrentSigners[0]) == NormalizeFingerprint(trust.CertificateSha256);

    /// <summary>Observação local para a Biblioteca; por si só não permite iniciar nem atualizar o pacote.</summary>
    public static InstalledObservation ObserveInstalled(AndroidProductTrust? trust, AndroidPackageEvidence? package) =>
        trust is null ? new(InstalledObservationState.Unverified)
        : package is null ? new(InstalledObservationState.NotFoundOrHidden)
        : !TrustedPackage(trust, package) ? new(InstalledObservationState.Untrusted)
        : new(InstalledObservationState.Verified, package.VersionName, package.VersionCode);

    internal static bool MatchesRelease(AndroidProductTrust trust, ArtifactChoice choice) =>
        choice.ProductId == trust.ProductId && choice.Channel.Repository.FullName == trust.Repository &&
        choice.Channel.TagPrefix == trust.TagPrefix && choice.Tag.StartsWith(trust.TagPrefix, StringComparison.Ordinal);

    public static InstallVerdict Evaluate(AndroidProductTrust? trust, ArtifactChoice choice,
        AndroidPackageEvidence? candidate, AndroidPackageEvidence? installed, bool explicitConsent)
    {
        if (trust is null) return Denied("Identidade/certificado sem aprovação atual; use o canal independente.");
        if (!explicitConsent) return Denied("Instalação exige ação explícita do usuário.");
        if (ArtifactDownloader.Ineligible(choice) is not null || !MatchesRelease(trust, choice))
            return Denied("APK não pertence ao Product/canal aprovado.");
        if (candidate is null || !TrustedPackage(trust, candidate))
            return Denied("Identidade, versão ou assinatura do APK não corresponde à aprovação.");
        if (candidate.PackageId == "com.abicruz.numa" && candidate.VersionCode is 2000087 or 2000088)
            return Denied("Esta emissão do Numa foi interrompida. Escolha uma versão publicada.");
        if (choice.Asset.Route is { } route && (trust != route.Pin || candidate.VersionCode != choice.Asset.DirectCode ||
            choice.Tag != trust.TagPrefix + candidate.VersionName))
            return Denied("APK não corresponde à identidade e à versão do catálogo atual.");
        if (AccountEdition.For(trust.ProductId) is { } edition &&
            (string.IsNullOrEmpty(candidate.VersionName) || choice.Tag != edition.Prefix + candidate.VersionName))
            return Denied("Versão do APK diferente da versão publicada.");
        if (installed is not null && !TrustedPackage(trust, installed))
            return Denied("App instalado tem assinatura incompatível; não será removido.");
        if (installed is not null && candidate.VersionCode <= installed.VersionCode)
            return Denied("Esta versão já está instalada ou é anterior; downgrade bloqueado.");
        return new(true, trust.PublicDevelopmentKey
            ? "Canal de desenvolvimento com chave pública: o certificado não comprova autoria. O Android pedirá confirmação."
            : "Identidade e certificado conferidos; o Android pedirá confirmação.");
    }

    static InstallVerdict Denied(string reason) => new(false, reason);

    /// <summary>Reconferir/copy limitado dos bytes que serão entregues ao Android. Nunca confia no resultado antigo do download.</summary>
    public static async Task CopyVerifiedAsync(Stream input, Stream output, long expectedBytes, string expectedSha256,
        CancellationToken ct = default)
    {
        if (expectedBytes <= 0 || expectedBytes > ArtifactDownloader.DefaultMaxBytes ||
            expectedSha256.Length != 64 || !expectedSha256.All(Uri.IsHexDigit)) throw new InvalidDataException("Metadados inválidos.");
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[65536];
        long bytes = 0;
        while (true)
        {
            var read = await input.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, expectedBytes - bytes + 1)), ct);
            if (read == 0) break;
            bytes += read;
            if (bytes > expectedBytes) throw new InvalidDataException("Tamanho do APK mudou.");
            hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
        }
        if (bytes != expectedBytes || !CryptographicOperations.FixedTimeEquals(hash.GetHashAndReset(), Convert.FromHexString(expectedSha256)))
            throw new InvalidDataException("Bytes do APK mudaram; sessão abandonada.");
        await output.FlushAsync(ct);
    }
}

public static class InstallationResultPolicy
{
    public static bool Matches(int expectedSession, string token, int actualSession, string? actualToken) =>
        expectedSession >= 0 && !string.IsNullOrWhiteSpace(token) && expectedSession == actualSession && token == actualToken;

    public static bool Confirmed(string packageId, long versionCode, string certificate, AndroidPackageEvidence? actual) =>
        actual is not null && versionCode > 0 && actual.PackageId == packageId && actual.VersionCode == versionCode &&
        actual.CurrentSigners is { Count: 1 } &&
        InstallationPolicy.NormalizeFingerprint(actual.CurrentSigners[0]) == InstallationPolicy.NormalizeFingerprint(certificate);
}
