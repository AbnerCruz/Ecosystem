using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Hub.Core;

// Live binding only. A cached metadata document cannot manufacture a transport or a grant.
internal sealed record AbiRoute(AndroidProductTrust Pin, long Minimum, HttpClient Client, string? Enrollment)
{
    internal string Root => $"{AbiDistribution.Base}{Pin.ProductId}/current/";
    internal string Index => Root + "catalog.json";

    internal bool Eligible(ArtifactChoice choice)
    {
        var a = choice.Asset;
        return !choice.Stale && choice.ProductId == Pin.ProductId &&
            choice.Channel.Repository.FullName == Pin.Repository && choice.Channel.TagPrefix == Pin.TagPrefix &&
            choice.Channel.ReleasesUrl == Index && a.DirectCode is { } code && code >= Minimum && code <= 2100000000 &&
            a.DirectGeneration > 0 && a.Sha256 is { } hash && AbiDistribution.Digest(hash) &&
            a.Name == hash + ".apk" && a.Url == Root + a.Name &&
            choice.Tag.StartsWith(Pin.TagPrefix, StringComparison.Ordinal) &&
            AbiDistribution.VersionOk(choice.Tag[Pin.TagPrefix.Length..]) &&
            AbiDistribution.PublishedLine(Pin.PackageId, code, choice.Tag[Pin.TagPrefix.Length..], a.Size, hash);
    }
}

/// <summary>Transport for the reviewed App Link edition. No repository or cache fallback.</summary>
public sealed class AbiDistribution
{
    internal const string Base = "https://abicruz.com.br/abi/";
    const string Control = Base + "control/current/index.json";
    const string Products = "ecosystem.json";
    const string Catalog = "docs/architecture/hub-android-products.json";
    const string Decisions = "docs/governance/decisions.json";
    const string Profile = DistributionReader.ProfilePath;
    const string Automatic = DistributionReader.AutomaticReleasesPath;
    static readonly string[] Paths = [Products, Profile, Automatic, Catalog, Decisions];
    static readonly JsonDocumentOptions Strict = new() { AllowDuplicateProperties = false };
    readonly HttpClient _client;
    readonly IReadOnlyDictionary<string, AbiRoute> _routes;
    readonly object _clock = new();
    readonly Dictionary<string, (long Generation, string Version, ReleaseAssetInfo Asset)> _latest = new();
    long _latestIssued;
    string? _latestDigest;

    // Resolve a unique private identity through the approval in the embedded registry.
    // The remote profile cannot select the package, minimum code or first catalog.
    static readonly Dictionary<string, (long Minimum, string FirstCatalogSha256)> Enrolled = new(StringComparer.Ordinal)
    {
        ["DEC-0079"] = (2000086, "bb09c5a4dd1e7af7f3621ced3210e64244b563c7acb9648dc2b4bda72fd232cb")
    };
    internal static (AndroidProductTrust Pin, long Minimum, string? Enrollment)[] PilotEnrollments()
    {
        using var stream = typeof(AbiDistribution).Assembly.GetManifestResourceStream("Hub.ApprovedProducts.json")
            ?? throw new InvalidDataException();
        using var reader = new StreamReader(stream);
        var pins = InstallationPolicy.CatalogCandidates(Datum<string>.From(reader.ReadToEnd(), Catalog));
        return Enrolled.Select(row => ResolveEnrollment(pins, row.Key, row.Value.Minimum, row.Value.FirstCatalogSha256)).ToArray();
    }

    // The caller in PilotEnrollments supplies only data built into this signed pilot.
    // The live decision and matching remote identity remain mandatory on every read.
    internal static (AndroidProductTrust Pin, long Minimum, string? Enrollment) ResolveEnrollment(
        IReadOnlyList<AndroidProductTrust> pins, string decision, long minimum, string enrollment)
    {
        if (Recoveries is null || minimum is <= 0 or > 2100000000 || !Digest(enrollment) ||
            !Regex.IsMatch(decision, @"\ADEC-[0-9]{4}\z") ||
            pins.Where(p => p.ApprovalDecision == decision).Take(2).ToArray() is not [var pin] ||
            pin.PublicDevelopmentKey || pin.ApprovalOption != InstallationPolicy.ApprovalOptionFor(pin) ||
            !AccountEdition.MatchesIdentity(pin) ||
            !Digest(InstallationPolicy.NormalizeFingerprint(pin.CertificateSha256).ToLowerInvariant()) ||
            pins.Any(other => other.ApprovalDecision != decision && (other.ProductId == pin.ProductId ||
                other.PackageId == pin.PackageId || other.TagPrefix == pin.TagPrefix ||
                InstallationPolicy.NormalizeFingerprint(other.CertificateSha256) ==
                    InstallationPolicy.NormalizeFingerprint(pin.CertificateSha256))))
            throw new InvalidDataException();

        if (AccountEdition.For(pin.ProductId) is not null)
        {
            // An account-only edition has no previous APK or migration namespace.
            if (Recoveries.ContainsKey(pin.PackageId) || Recoveries.Values.Any(r => r.Decision == decision) ||
                decision == "DEC-0079")
                throw new InvalidDataException();
        }
        else if (decision != "DEC-0079" || !Recoveries.TryGetValue(pin.PackageId, out var prior) ||
            prior.Decision != "DEC-0088" || prior.PriorCode != minimum)
            throw new InvalidDataException();
        return (pin, minimum, enrollment);
    }

    public static AbiDistribution? Pilot()
    {
        if (Enrolled.Count == 0) return null;
        var client = new HttpClient(new HttpClientHandler
        { AllowAutoRedirect = false, UseCookies = false, AutomaticDecompression = DecompressionMethods.None })
        { Timeout = Timeout.InfiniteTimeSpan };
        try
        {
            return new AbiDistribution(client, PilotEnrollments());
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            // A defective direct build must neither fall through to a legacy catalog nor crash on startup.
            return new AbiDistribution(client, []);
        }
    }

    internal AbiDistribution(HttpClient client, IEnumerable<(AndroidProductTrust Pin, long Minimum, string? Enrollment)> enrolled)
    {
        _client = client;
        _routes = enrolled.ToDictionary(row => row.Pin.ProductId, row => new AbiRoute(row.Pin, row.Minimum, client, row.Enrollment),
            StringComparer.Ordinal);
        if (_routes.Values.Any(r => r.Minimum is <= 0 or > 2100000000 ||
            r.Enrollment is not null && !Digest(r.Enrollment) ||
            r.Pin.PublicDevelopmentKey || !Regex.IsMatch(r.Pin.ProductId, @"\A[a-z][a-z0-9-]{0,47}\z") ||
            r.Pin.TagPrefix != r.Pin.ProductId + "-account-v" ||
            !Digest(InstallationPolicy.NormalizeFingerprint(r.Pin.CertificateSha256).ToLowerInvariant()) ||
            r.Pin.ApprovalOption != InstallationPolicy.ApprovalOptionFor(r.Pin)))
            throw new InvalidDataException("Invalid local Android publishing identity.");
    }

    internal static bool Digest(string s) => Regex.IsMatch(s, @"\A[a-f0-9]{64}\z") && s.Any(c => c != '0');
    internal static bool VersionOk(string s) => Regex.IsMatch(s, @"\A(0|[1-9][0-9]{0,8})(\.(0|[1-9][0-9]{0,8})){2}\z");

    // Local recovery intervals can only restrict an otherwise approved identity.
    internal sealed record Recovery(string Decision, string PackageId, long PriorCode, string PriorVersion,
        long PriorSize, string PriorSha256, long NextCode, string NextVersion);
    internal static readonly IReadOnlyDictionary<string, Recovery>? Recoveries = LoadRecoveries();

    static IReadOnlyDictionary<string, Recovery>? LoadRecoveries()
    {
        try
        {
            using var stream = typeof(AbiDistribution).Assembly.GetManifestResourceStream("Hub.Recovery.json");
            using var pins = typeof(AbiDistribution).Assembly.GetManifestResourceStream("Hub.ApprovedProducts.json");
            if (stream is null || pins is null) return null;
            using var doc = JsonDocument.Parse(stream, Strict);
            var items = doc.RootElement.Deserialize<Recovery[]>();
            var known = JsonSerializer.Deserialize<AndroidProductTrust[]>(pins);
            if (items is not { Length: > 0 } || known is null || items.Any(r =>
                known.Count(p => p.PackageId == r.PackageId && !p.PublicDevelopmentKey) != 1 ||
                string.IsNullOrWhiteSpace(r.Decision) || r.PriorSize <= 0 || !Digest(r.PriorSha256) ||
                r.PriorCode <= 0 || r.PriorCode >= r.NextCode || r.NextCode > 2100000000 ||
                !VersionOk(r.PriorVersion) || !VersionOk(r.NextVersion) ||
                Version.Parse(r.PriorVersion) >= Version.Parse(r.NextVersion))) return null;
            return items.ToDictionary(r => r.PackageId, StringComparer.Ordinal);
        }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    internal static bool Interrupted(string package, long code) =>
        Recoveries is null || Recoveries.TryGetValue(package, out var r) && code > r.PriorCode && code < r.NextCode;

    internal static bool PublishedLine(string package, long code, string version, long size, string digest)
    {
        if (Recoveries is null) return false;
        if (!Recoveries.TryGetValue(package, out var r)) return true;
        if (digest == r.PriorSha256) return code == r.PriorCode && version == r.PriorVersion && size == r.PriorSize;
        if (code == r.NextCode) return version == r.NextVersion;
        return code > r.NextCode && Version.TryParse(version, out var parsed) && parsed > Version.Parse(r.NextVersion);
    }

    internal static bool DirectResponse(HttpResponseMessage response, string url, string mediaType)
    {
        var h = response.Content.Headers;
        return response.RequestMessage?.RequestUri?.AbsoluteUri == url && h.ContentLength is > 0 &&
            h.ContentType?.MediaType == mediaType && !h.ContentEncoding.Any() && !h.Contains("Content-Range") &&
            response.Headers.CacheControl?.NoStore == true && !response.Headers.Contains("Transfer-Encoding") &&
            !response.Headers.Contains("Location");
    }

    async Task<(JsonDocument Document, string Digest)> ReadAsync(string url, int limit, CancellationToken ct)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.CacheControl = new() { NoCache = true, NoStore = true };
        request.Headers.AcceptEncoding.ParseAdd("identity");
        using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token)
            .ConfigureAwait(false);
        var headers = response.Content.Headers;
        if (response.StatusCode != HttpStatusCode.OK || !DirectResponse(response, url, "application/json") ||
            headers.ContentLength > limit)
            throw new InvalidDataException();
        await using var input = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
        var bytes = new byte[limit + 1];
        var count = await input.ReadAtLeastAsync(bytes, bytes.Length, false, deadline.Token).ConfigureAwait(false);
        if (count > limit || headers.ContentLength is { } length && length != count) throw new InvalidDataException();
        return (JsonDocument.Parse(bytes.AsMemory(0, count), Strict), Convert.ToHexStringLower(SHA256.HashData(bytes.AsSpan(0, count))));
    }

    static string Text(JsonElement item, string key) => item.GetProperty(key).GetString() ?? throw new InvalidDataException();

    bool Current(long issued, long expires, string digest, bool remember = false)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        lock (_clock)
        {
            if (issued < _latestIssued || issued <= 0 || issued > now + 300 || now >= expires ||
                expires <= issued || expires - issued > 86400 ||
                issued == _latestIssued && digest != _latestDigest) return false;
            if (remember)
            {
                _latestIssued = issued;
                _latestDigest = digest;
            }
            return true;
        }
    }

    internal async Task<HubSnapshot> ReadLibraryAsync(RepositoryRef repo, IReadOnlySet<string>? visible, CancellationToken ct,
        string? only = null)
    {
        var empty = new HubSnapshot([], new PastNowNext([], [], []), new Dictionary<string, Datum<IReadOnlyList<ReleaseInfo>>>(),
            false, DistributionProfileUnavailable: true);
        if (visible is null || _routes.Count == 0) return empty;
        try
        {
            var envelope = await ReadAsync(Control, 1024 * 1024, ct).ConfigureAwait(false);
            using var index = envelope.Document;
            var root = index.RootElement;
            var issued = root.GetProperty("issued").GetInt64();
            var expires = root.GetProperty("expires").GetInt64();
            var commit = Text(root, "commit");
            var files = root.GetProperty("files");
            if (root.GetProperty("schema").GetInt32() != 1 || root.EnumerateObject().Count() != 5 ||
                !Regex.IsMatch(commit, @"\A[a-f0-9]{40}\z") || !commit.Any(c => c != '0') ||
                files.EnumerateObject().Count() != Paths.Length || !Current(issued, expires, envelope.Digest)) return empty;
            var sources = new Dictionary<string, Datum<string>>();
            foreach (var path in Paths)
            {
                var value = Text(files, path);
                using var valid = JsonDocument.Parse(value, Strict);
                sources[path] = Datum<string>.From(value, $"{Control}#{commit}/{path}");
            }
            var products = EcosystemReader.ReadProducts(sources[Products].Value!, _ => null, sources[Products].Source);
            using var identities = JsonDocument.Parse(sources[Catalog].Value!, Strict);
            if (identities.RootElement.EnumerateArray().Any(p => !p.TryGetProperty(nameof(AndroidProductTrust.PublicDevelopmentKey), out _)))
                return empty;
            var pins = InstallationPolicy.CatalogCandidates(sources[Catalog]);
            var prefixes = DistributionReader.ReadAutomaticTagPrefixes(sources[Automatic]);
            using var profile = JsonDocument.Parse(sources[Profile].Value!, Strict);
            using var automatic = JsonDocument.Parse(sources[Automatic].Value!, Strict);
            using var decisions = JsonDocument.Parse(sources[Decisions].Value!, Strict);
            using var registry = JsonDocument.Parse(sources[Products].Value!, Strict);
            if (registry.RootElement.GetProperty("components").ValueKind != JsonValueKind.Object ||
                decisions.RootElement.GetProperty("decisions").ValueKind != JsonValueKind.Array ||
                pins.Count != identities.RootElement.GetArrayLength() ||
                prefixes is null || !DistributionReader.IsCurrentProfile(sources[Profile])) return empty;
            var channels = new Dictionary<string, Datum<ReleaseChannel>>();
            var history = new Dictionary<string, Datum<IReadOnlyList<ReleaseInfo>>>();
            var migration = new Dictionary<string, Datum<ReleaseChannel>>();
            var selected = new List<ProductSummary>();
            foreach (var (id, route) in _routes)
            {
                ct.ThrowIfCancellationRequested();
                var pin = route.Pin;
                if (only is not null && id != only || !visible.Contains(pin.PackageId) || pin.Repository != repo.FullName ||
                    products.SingleOrDefault(p => p.Id == id) is not { Status.Value: "active" } product ||
                    pins.Where(t => t.ProductId == id).Take(2).ToArray() is not [var remote] || remote != pin ||
                    pins.Any(p => p.ProductId != id && (p.PackageId == pin.PackageId || p.TagPrefix == pin.TagPrefix ||
                        p.CertificateSha256 != null && InstallationPolicy.NormalizeFingerprint(p.CertificateSha256) ==
                            InstallationPolicy.NormalizeFingerprint(pin.CertificateSha256))) ||
                    InstallationPolicy.Approved(pin, sources[Decisions]) is null ||
                    !prefixes.TryGetValue(id, out var sourcePrefix) ||
                    Text(automatic.RootElement.GetProperty("products").GetProperty(id), "publication") != "manual" ||
                    sourcePrefix != (pin.MigrationTagPrefix ?? pin.TagPrefix) ||
                    prefixes.Any(p => p.Key != id && (p.Value.StartsWith(pin.TagPrefix, StringComparison.Ordinal) ||
                        pin.TagPrefix.StartsWith(p.Value, StringComparison.Ordinal))) ||
                    !HasAndroidChannel(profile.RootElement, registry.RootElement, id, route)) continue;

                var channel = new ReleaseChannel(repo, route.Index, pin.TagPrefix);
                var edition = AccountEdition.For(id);
                if (edition is not null && !edition.Approved(channel, pins, sources[Decisions])) continue;
                // Use the product label instead of the historical registry name
                // only after matching the private identity approved for the direct client.
                var displayName = edition?.Name ?? (pin.ApprovalDecision == "DEC-0079" ? "Numa" : null);
                if (displayName is not null) product = product with { Name = Datum<string>.From(displayName, route.Index) };
                var release = await Offer(route, ct).ConfigureAwait(false);
                if (release is null || edition is not null && !edition.Eligible(release, channel)) continue;
                if (pin.MigrationTagPrefix is { } previous)
                    migration[id] = Datum<ReleaseChannel>.From(new ReleaseChannel(repo, $"https://github.com/{repo.FullName}/releases", previous),
                        sources[Automatic].Source);
                channels[id] = Datum<ReleaseChannel>.From(channel, route.Index);
                history[id] = Datum<IReadOnlyList<ReleaseInfo>>.From([release], route.Index);
                selected.Add(product);
            }
            // Keep eligible product information when only part of the Android catalog has migrated.
            // A missing route never delegates an APK to a legacy download provider.
            if (only is null)
                foreach (var product in products.Where(p => p.Status.Value == "active" && !channels.ContainsKey(p.Id) &&
                    AccountEdition.For(p.Id) is null && HasAndroidChannel(profile.RootElement, registry.RootElement, p.Id, null)))
                {
                    if (pins.Where(p => p.ProductId == product.Id).Take(2).ToArray() is not [var pin] ||
                        !visible.Contains(pin.PackageId) || InstallationPolicy.Approved(pin, sources[Decisions]) is null) continue;
                    selected.Add(product);
                    channels[product.Id] = Datum<ReleaseChannel>.Missing(Control, "Canal direto indisponível.");
                    history[product.Id] = Datum<IReadOnlyList<ReleaseInfo>>.Missing(Control);
                }
            ct.ThrowIfCancellationRequested();
            if (!Current(issued, expires, envelope.Digest, remember: true)) return empty;
            return new HubSnapshot(selected, new PastNowNext([], [], []), history, false, channels, MigrationReleaseChannels: migration);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is not OutOfMemoryException) { return empty; }
    }

    // During migration the public repository still names the legacy technical source.
    // The reviewed transport is fixed in the signed pilot. Profile entries never supply URLs.
    static bool HasAndroidChannel(JsonElement profile, JsonElement registry, string id, AbiRoute? route)
    {
        // Routes are built from identities and enrollment digests embedded in the signed pilot.
        if (route is not null && route.Pin.ProductId != id) return false;
        var enrollment = route?.Enrollment;
        var entry = profile.GetProperty("entries").EnumerateArray().SingleOrDefault(e => Text(e, "component") == id);
        if (entry.ValueKind != JsonValueKind.Object || Text(entry, "availability") != "bundled" ||
            Text(entry, "visibility") != "public") return false;
        var primary = entry.GetProperty("channels").EnumerateArray().Where(c => Text(c, "role") == "primary" &&
            c.TryGetProperty("artifacts", out var assets) && assets.EnumerateArray().Any(a => a.GetString() == "android-apk")).ToArray();
        if (primary is not [var channel]) return false;
        if (Text(channel, "kind") == "github-release")
            return enrollment is null && AccountEdition.For(id) is null && Text(channel, "locationFrom") == "ecosystem.repository"
                && !channel.TryGetProperty("enrollmentSha256", out _);
        return enrollment is not null && Digest(enrollment) &&
            registry.TryGetProperty("ecosystem", out var root) && Text(root, "abiAndroidOrigin") == Base &&
            Text(entry, "distribution") == "first-party" && channel.EnumerateObject().Count() == 7 &&
            Text(channel, "kind") == "abi-android-https" && Text(channel, "id") == id + "-abi-android" &&
            Text(channel, "locationFrom") == "ecosystem.abiAndroidOrigin" && Text(channel, "updateMechanism") == "abi-catalog" &&
            Text(channel, "enrollmentSha256") == enrollment && channel.GetProperty("artifacts").GetArrayLength() == 1 &&
            entry.GetProperty("channels").EnumerateArray().Count(c => c.TryGetProperty("artifacts", out var artifacts) &&
                artifacts.EnumerateArray().Any(a => a.GetString() == "android-apk")) == 1;
    }

    async Task<ReleaseInfo?> Offer(AbiRoute route, CancellationToken ct)
    {
        try
        {
            var catalog = await ReadAsync(route.Index, 4096, ct).ConfigureAwait(false);
            using var doc = catalog.Document;
            var m = doc.RootElement;
            var pin = route.Pin;
            var version = Text(m, "version");
            var hash = Text(m, "sha256");
            var size = m.GetProperty("size").GetInt64();
            var code = m.GetProperty("code").GetInt64();
            var generation = m.GetProperty("generation").GetInt64();
            if (m.EnumerateObject().Count() != 8 || Text(m, "product") != pin.ProductId || Text(m, "package") != pin.PackageId ||
                Text(m, "certificate") != InstallationPolicy.NormalizeFingerprint(pin.CertificateSha256).ToLowerInvariant() ||
                !Digest(hash) || !VersionOk(version) || size is <= 0 or > ArtifactDownloader.DefaultMaxBytes ||
                generation == 1 && route.Enrollment is not null && (route.Enrollment != catalog.Digest || code != route.Minimum) ||
                generation <= 0 || code < route.Minimum || code > 2100000000 ||
                !PublishedLine(pin.PackageId, code, version, size, hash)) return null;
            var apk = new ReleaseAssetInfo(hash + ".apk", route.Root + hash + ".apk", size, hash)
            { DirectCode = code, DirectGeneration = generation, Route = route };
            lock (_clock)
            {
                if (_latest.TryGetValue(pin.ProductId, out var seen) && (generation < seen.Generation ||
                    generation == seen.Generation && (version != seen.Version || seen.Asset != apk))) return null;
                _latest[pin.ProductId] = (generation, version, apk);
            }
            return new ReleaseInfo(pin.TagPrefix + version, version, false, null, route.Index, 1, [apk]);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e) when (e is not OutOfMemoryException) { return null; }
    }

    internal async Task<AndroidProductTrust?> TrustAsync(RepositoryRef repo, ArtifactChoice choice,
        IReadOnlySet<string> visible, CancellationToken ct)
    {
        if (!_routes.TryGetValue(choice.ProductId, out var route) || choice.Asset.Route != route) return null;
        var current = await ReadLibraryAsync(repo, visible, ct, choice.ProductId).ConfigureAwait(false);
        return ArtifactCatalog.Choices(current).Count(item => item == choice) == 1 ? route.Pin : null;
    }
}
