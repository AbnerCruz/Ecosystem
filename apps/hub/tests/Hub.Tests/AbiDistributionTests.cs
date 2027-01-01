using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Hub.Core;

namespace Hub.Tests;

// Data only. No APK, live requests, real approvals or credentials.
public sealed class AbiDistributionTests
{
    const string Origin = "https://abicruz.com.br/abi/";
    const string Package = "org.example.fixture";
    const string Product = "demo";
    const string Prefix = "demo-account-v";
    const string Branch = "demo-csharp-v";
    static readonly byte[] Bytes = "example content"u8.ToArray();
    static readonly string Digest = Convert.ToHexStringLower(SHA256.HashData(Bytes));
    static readonly RepositoryRef Repo = new("fixture", "catalog");
    static readonly HashSet<string> Visible = [Package];
    static readonly string Fingerprint = new('a', 64);
    static CancellationToken T => TestContext.Current.CancellationToken;

    static string RecoveryPackage => AbiDistribution.Recoveries!.Values.Single(r => r.Decision == "DEC-0088").PackageId;

    [Theory]
    [InlineData(2000085, "2.0.2", false)]
    [InlineData(2000086, "2.0.2", true)]
    [InlineData(2000086, "2.0.3", false)]
    [InlineData(2000087, "2.0.3", false)]
    [InlineData(2000088, "2.0.3", false)]
    [InlineData(2000089, "2.0.3", true)]
    [InlineData(2000089, "2.0.4", false)]
    [InlineData(2000090, "2.0.3", false)]
    [InlineData(2000090, "2.0.4", true)]
    public void RecoveryCodesAreBoundToTheirRelease(long code, string version, bool eligible)
    {
        const string anchor = "2fdc395eaf7a75a9b02d05f4d732912fe227737336d842b12b7d164aa044abfe";
        Assert.Equal(eligible, AbiDistribution.PublishedLine(RecoveryPackage, code, version, 49494643, code == 2000086 ? anchor : Digest));
        Assert.False(AbiDistribution.PublishedLine(RecoveryPackage, 2000086, "2.0.2", 49494643, Digest));
        Assert.False(AbiDistribution.PublishedLine(RecoveryPackage, 2000086, "2.0.2", 1, anchor));
        Assert.True(AbiDistribution.PublishedLine(Product, code, version, 1, Digest));
    }

    [Theory]
    [InlineData(2000087)]
    [InlineData(2000088)]
    public void LegacySelectionAlsoRejectsAnInterruptedPackage(long code)
    {
        var package = RecoveryPackage;
        const string prefix = "demo-account-v";
        var tag = prefix + "2.0.3";
        var pin = new AndroidProductTrust(Product, package, Repo.FullName, prefix, Fingerprint, "DEC-9000", "", "fixture", false);
        pin = pin with { ApprovalOption = InstallationPolicy.ApprovalOptionFor(pin) };
        var releases = "https://github.com/" + Repo.FullName + "/releases";
        var asset = new ReleaseAssetInfo("Numa-signed.apk", releases + "/download/" + tag + "/Numa-signed.apk", Bytes.Length, Digest);
        var choice = new ArtifactChoice(Product, "Demo", new(Repo, releases, prefix), tag, asset, false);
        var apk = new AndroidPackageEvidence(package, code, "2.0.3", [Fingerprint]);
        Assert.True(InstallationPolicy.Evaluate(pin, choice, apk with { VersionCode = 2000089 }, null, true).Allowed);
        Assert.False(InstallationPolicy.Evaluate(pin, choice, apk, null, true).Allowed);
    }

    sealed class Wire : HttpMessageHandler
    {
        internal string Mode = "";
        internal int Foreign, Controls, Catalogs;
        internal long Stamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 100;
        internal bool HoldStamp;
        internal AndroidProductTrust? Actual;
        internal string? Enrollment;
        internal string? FirstCatalog;
        internal Dictionary<string, string>? Projection;
        internal readonly AndroidProductTrust Pin;
        internal Wire()
        {
            var t = new AndroidProductTrust(Product, Package, Repo.FullName, Prefix, Fingerprint, "DEC-9000", "", "fixture", false, Branch);
            Pin = t with { ApprovalOption = InstallationPolicy.ApprovalOptionFor(t) };
        }

        string Envelope()
        {
            var pin = Mode == "changed-pin" ? Pin with { CertificateSha256 = new string('d', 64) } : Pin;
            pin = pin with { ApprovalOption = InstallationPolicy.ApprovalOptionFor(pin) };
            var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var decision = new
            {
                id = pin.ApprovalDecision,
                status = Mode == "revoked" ? "withdrawn" : "decided",
                record = "docs/governance/responses/DEC-9000.md",
                decision = $"Alternativa A — {pin.ApprovalOption} (escolhida pelo proprietário pelo portal; Issue fixture)."
            };
            var files = new Dictionary<string, string>
            {
                ["ecosystem.json"] = """{"components":{"demo":{"name":"Demo","type":"product","status":"active"}}}""",
                ["docs/distribution/current.profile.json"] = """{"status":"current","entries":[{"component":"demo","availability":"bundled","visibility":"public","channels":[{"kind":"github-release","role":"primary","locationFrom":"ecosystem.repository","artifacts":["android-apk"]}]}]}""",
                ["docs/distribution/automatic-releases.json"] = """{"products":{"demo":{"publication":"manual","tagPrefix":"demo-csharp-v"}}}""",
                ["docs/architecture/hub-android-products.json"] = JsonSerializer.Serialize(new[] { pin }),
                ["docs/governance/decisions.json"] = JsonSerializer.Serialize(new { decisions = new[] { decision } })
            };
            if (Projection is not null) files = Projection;
            if (Mode == "missing-custody") files["docs/architecture/hub-android-products.json"] =
                files["docs/architecture/hub-android-products.json"].Replace(",\"PublicDevelopmentKey\":false", "");
            if (Mode == "different-files") files["ecosystem.json"] += " ";
            if (Mode == "malformed") files["ecosystem.json"] = "{";
            if (Mode == "extra-file") files["other"] = "{}";
            if (Mode == "missing-file") files.Remove("ecosystem.json");
            if (Mode == "bad-profile") files["docs/distribution/current.profile.json"] = files["docs/distribution/current.profile.json"].Replace("current", "target");
            if (Mode == "wrong-prefix") files["docs/distribution/automatic-releases.json"] = files["docs/distribution/automatic-releases.json"].Replace(Branch, "other-v");
            if (Mode == "shared-key") files["docs/architecture/hub-android-products.json"] = JsonSerializer.Serialize(new[] { pin, pin with { ProductId = "other", PackageId = "org.example.other" } });
            return JsonSerializer.Serialize(new
            {
                schema = 1,
                commit = new string('b', 40),
                issued = Mode == "future" ? now + 360 : HoldStamp ? Stamp : ++Stamp,
                expires = Mode switch { "expired" => now - 1, "too-long" => now + 86400, "different-expiration" => Stamp + 3600, _ => Stamp + 1200 },
                files
            });
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            var url = r.RequestUri!.AbsoluteUri;
            if (!url.StartsWith(Origin, StringComparison.Ordinal) || r.Method != HttpMethod.Get ||
                r.Headers.Authorization != null || r.Headers.Contains("Cookie") || r.Headers.Contains("Proxy-Authorization"))
            { Foreign++; throw new InvalidOperationException("unexpected request"); }
            var ok = new HttpResponseMessage(HttpStatusCode.OK) { RequestMessage = r };
            if (url == Origin + "control/current/index.json")
            {
                Controls++;
                var body = Envelope();
                if (Mode == "duplicated-schema") body = body.Replace("\"schema\":1", "\"schema\":2,\"schema\":1");
                if (Mode == "oversized") body = new string(' ', 1024 * 1024 + 1);
                ok.Content = new StringContent(body, Encoding.UTF8, "application/json");
            }
            else if (url == Origin + (Actual?.ProductId ?? Product) + "/current/catalog.json")
            {
                Catalogs++;
                var body = JsonSerializer.Serialize(new
                {
                    product = Actual?.ProductId ?? Product,
                    package = Actual?.PackageId ?? Package,
                    certificate = Actual?.CertificateSha256.ToLowerInvariant() ?? Fingerprint,
                    version = Actual?.PackageId == RecoveryPackage ? "2.0.3" : "1.2.3",
                    sha256 = Digest,
                    size = Bytes.Length,
                    code = Actual?.PackageId == RecoveryPackage
                        ? Mode switch { "interrupted1" => 2000087, "interrupted2" => 2000088, _ => 2000089 }
                        : Mode == "small" ? 9 : 10,
                    generation = Mode is "changed" or "successor" or "interrupted1" or "interrupted2" ? 2 : 1
                });
                if (FirstCatalog is not null && Mode is not ("interrupted1" or "interrupted2" or "successor"))
                    body = Mode == "changed-bytes" ? FirstCatalog + " " : FirstCatalog;
                if (Mode == "substitution") body = body.Replace(Digest, new string('e', 64));
                if (Mode == "duplicated-code") body = body.Replace("\"code\":10", "\"code\":11,\"code\":10");
                if (Mode == "injected-url") body = body[..^1] + ",\"url\":\"https://invalid.invalid\"}";
                if (Mode == "wrong-certificate") body = body.Replace(Fingerprint, new string('d', 64));
                if (Mode == "wrong-product") body = body.Replace("demo", "another");
                if (Mode == "redirect") ok.StatusCode = HttpStatusCode.Found;
                if (Mode == "gone") ok.StatusCode = HttpStatusCode.NotFound;
                if (Mode == "moved") ok.RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://example.invalid/catalog.json");
                ok.Content = new StringContent(body, Encoding.UTF8, Mode == "wrong-type" ? "text/plain" : "application/json");
                if (Mode == "encoded") ok.Content.Headers.ContentEncoding.Add("gzip");
            }
            else if (url == Origin + "demo/current/" + Digest + ".apk")
            {
                ok.Content = new ByteArrayContent(Mode == "corrupt" ? new byte[Bytes.Length] : Bytes);
                ok.Content.Headers.ContentType = new(Mode == "apk-type" ? "text/plain" : "application/vnd.android.package-archive");
                if (Mode == "moved-apk") ok.RequestMessage = new HttpRequestMessage(HttpMethod.Get, "https://example.invalid/apk");
            }
            else { Foreign++; throw new InvalidOperationException("unexpected route"); }
            if (Mode != "cached" && !(Mode == "cached-apk" && url.EndsWith(".apk", StringComparison.Ordinal)))
                ok.Headers.CacheControl = new() { NoStore = true };
            if (Mode == "partial") ok.Content.Headers.ContentRange = new(0, 1, 100);
            if (Mode == "location") ok.Headers.Location = new Uri(Origin);
            if (Mode == "chunked") ok.Headers.TransferEncodingChunked = true;
            if (Mode == "no-size") ok.Content.Headers.ContentLength = null;
            return Task.FromResult(ok);
        }

        internal HubLoader Loader(HttpClient http) => new(http, new HubOptions(Actual is null ? Repo : RepositoryRef.TryParse("https://github.com/" + Actual.Repository)!, Token: "not-a-credential")
        { Distribution = new AbiDistribution(http, FirstCatalog is null ? [(Actual ?? Pin, 10L, Enrollment)] :
            AbiDistribution.PilotEnrollments().Where(e => e.Pin == Actual)) });
    }

    [Fact]
    public async Task DirectOnlyChecksCurrentOfferSignerVersionAndConsent()
    {
        using var wire = new Wire();
        using var http = new HttpClient(wire);
        var loader = wire.Loader(http);
        var snapshot = await loader.LoadLibraryAsync(T, Visible);
        var choice = Assert.Single(ArtifactCatalog.Choices(snapshot));
        Assert.Equal(Origin + "demo/current/" + Digest + ".apk", choice.Asset.Url);
        var local = new AndroidPackageEvidence(Package, 10, "1.2.3", [Fingerprint]);
        var pin = await loader.LoadInstallationTrustAsync(choice, Visible, T);
        Assert.Equal(wire.Pin, pin);
        Assert.True(InstallationPolicy.Evaluate(pin, choice, local, local with { VersionCode = 9 }, true).Allowed);
        Assert.False(InstallationPolicy.Evaluate(pin, choice, local, local, true).Allowed);
        Assert.False(InstallationPolicy.Evaluate(pin, choice, local with { VersionCode = 11 }, null, true).Allowed);
        Assert.False(InstallationPolicy.Evaluate(pin, choice, local with { VersionName = "1.2.4" }, null, true).Allowed);
        Assert.False(InstallationPolicy.Evaluate(pin, choice, local, null, false).Allowed);
        Assert.False(InstallationPolicy.Evaluate(pin, choice, local with { CurrentSigners = [new string('d', 64)] }, null, true).Allowed);
        Assert.NotNull(ArtifactDownloader.Ineligible(choice with { Asset = choice.Asset with { Url = "https://example.invalid/app.apk" } }));
        Assert.NotNull(ArtifactDownloader.Ineligible(choice with { Stale = true }));
        Assert.All(ArtifactCatalog.Choices(SnapshotCache.Load(SnapshotCache.Serialize(snapshot))), item => Assert.NotNull(ArtifactDownloader.Ineligible(item)));
        Assert.Empty(ArtifactCatalog.Choices(await loader.LoadLibraryAsync(T, new HashSet<string>())));
        Assert.Contains("Atualização disponível", Assert.Single(Assert.Single(HubScreenBuilder.BuildLibrary(snapshot, _ => new(InstalledObservationState.Verified, "1.2.2", 9)).Sections).Lines).Detail);
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var downloader = new ArtifactDownloader(http, temp.FullName);
            var result = await downloader.DownloadAsync(choice, ct: T);
            Assert.Equal(ArtifactDownloadState.Verified, result.State);
            Assert.Equal(Bytes, File.ReadAllBytes(result.LocalPath!));
            wire.Mode = "corrupt";
            Assert.Equal(ArtifactDownloadError.ChecksumMismatch, (await downloader.DownloadAsync(choice, ct: T)).Error);
            foreach (var invalid in new[] { "moved-apk", "apk-type", "cached-apk", "location", "partial", "chunked", "no-size" })
            {
                wire.Mode = invalid;
                Assert.Equal(ArtifactDownloadError.InvalidMetadata, (await downloader.DownloadAsync(choice, ct: T)).Error);
            }
        }
        finally { temp.Delete(true); }
        wire.Mode = "changed";
        Assert.Null(await loader.LoadInstallationTrustAsync(choice, Visible, T));
        Assert.True(wire.Controls >= 3 && wire.Catalogs >= 3);
        Assert.Equal(0, wire.Foreign);
    }

    // The legacy case must remain testable after the Android channel migrates. Never
    // substitute a URL, identity, certificate or decision in the production projection.
    static void UseHistoricalProfile(Dictionary<string, string> files, string id)
    {
        var profile = JsonNode.Parse(files[DistributionReader.ProfilePath])!;
        var product = profile["entries"]!.AsArray().Single(x => x!["component"]!.GetValue<string>() == id)!;
        var channels = product["channels"]!.AsArray();
        var direct = channels.SingleOrDefault(c => c!["kind"]!.GetValue<string>() == "abi-android-https");
        if (direct is null) return;
        channels.Remove(direct);
        var previous = channels.Single(x => x!["kind"]!.GetValue<string>() == "github-release")!;
        previous["artifacts"]!.AsArray().Insert(0, "android-apk");
        product["distribution"] = "external-channel";
        files[DistributionReader.ProfilePath] = profile.ToJsonString();
    }

    [Fact]
    public async Task ControlProjectionUsesRepositoryIdentityWithoutPublishingAnApk()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "ecosystem.json"))) root = root.Parent;
        Assert.NotNull(root);
        string[] paths = ["ecosystem.json", "docs/distribution/current.profile.json", "docs/distribution/automatic-releases.json",
            "docs/architecture/hub-android-products.json", "docs/governance/decisions.json"];
        using var wire = new Wire { Projection = paths.ToDictionary(p => p, p => File.ReadAllText(Path.Combine(root.FullName, p))) };
        wire.Actual = JsonSerializer.Deserialize<AndroidProductTrust[]>(wire.Projection[paths[3]])!
            .Single(p => !p.PublicDevelopmentKey && p.MigrationTagPrefix is not null);
        UseHistoricalProfile(wire.Projection, wire.Actual.ProductId);
        using var http = new HttpClient(wire);
        var loader = wire.Loader(http);
        var snapshot = await loader.LoadLibraryAsync(T, AndroidQueries.AppLink);
        var choice = Assert.Single(ArtifactCatalog.Choices(snapshot));
        Assert.Contains(snapshot.Products, p => p.Id != wire.Actual.ProductId);
        Assert.Equal(wire.Actual.ProductId, choice.ProductId);
        Assert.Equal(wire.Actual, await loader.LoadInstallationTrustAsync(choice, AndroidQueries.AppLink, T));
        foreach (var interrupted in new[] { "interrupted1", "interrupted2" })
        {
            wire.Mode = interrupted;
            Assert.Empty(ArtifactCatalog.Choices(await wire.Loader(http).LoadLibraryAsync(T, AndroidQueries.AppLink)));
            Assert.Null(await loader.LoadInstallationTrustAsync(choice, AndroidQueries.AppLink, T));
        }
        Assert.Equal(0, wire.Foreign);
    }

    [Fact]
    public async Task NumaFirstCatalogBindsRepositoryIdentityAndRejectsInterruptedCodes()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root != null && !File.Exists(Path.Combine(root.FullName, "ecosystem.json"))) root = root.Parent;
        Assert.NotNull(root);
        string[] paths = ["ecosystem.json", "docs/distribution/current.profile.json", "docs/distribution/automatic-releases.json",
            "docs/architecture/hub-android-products.json", "docs/governance/decisions.json"];
        using var wire = new Wire { Projection = paths.ToDictionary(p => p, p => File.ReadAllText(Path.Combine(root.FullName, p))) };
        var identities = JsonSerializer.Deserialize<AndroidProductTrust[]>(wire.Projection[paths[3]])!;
        var entry = Assert.Single(AbiDistribution.PilotEnrollments(), e => e.Pin.PackageId == RecoveryPackage);
        wire.Actual = identities.Single(p => p.PackageId == RecoveryPackage);
        Assert.Equal(wire.Actual, entry.Pin);
        var prior = AbiDistribution.Recoveries![wire.Actual.PackageId];
        // Canonical order from the observed generation, using existing recovery metadata.
        wire.FirstCatalog = JsonSerializer.Serialize(new
        {
            certificate = wire.Actual.CertificateSha256.ToLowerInvariant(), code = prior.PriorCode,
            generation = 1, package = prior.PackageId, product = wire.Actual.ProductId,
            sha256 = prior.PriorSha256, size = prior.PriorSize, version = prior.PriorVersion
        });
        Assert.Equal(prior.PriorCode, entry.Minimum);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(wire.FirstCatalog))), entry.Enrollment);
        wire.Enrollment = entry.Enrollment;
        using var http = new HttpClient(wire);
        var loader = wire.Loader(http);

        // Reproduce the historical state first. A signed enrollment must reject it even
        // if the manifest already names the Abi origin for another product.
        var original = wire.Projection[paths[1]];
        UseHistoricalProfile(wire.Projection, entry.Pin.ProductId);
        Assert.Empty(ArtifactCatalog.Choices(await loader.LoadLibraryAsync(T, AndroidQueries.AppLink)));
        Assert.Equal(0, wire.Catalogs);
        Assert.Equal(0, wire.Foreign);

        // Exercise the exact repository projection once enrolled. Until then, stage
        // the same Android-only change in memory. The historical exercise is retained.
        if (original != wire.Projection[paths[1]])
            wire.Projection[paths[1]] = original;
        else
        {
            var manifest = JsonNode.Parse(wire.Projection[paths[0]])!;
            var profile = JsonNode.Parse(wire.Projection[paths[1]])!;
            manifest["ecosystem"]!["abiAndroidOrigin"] = Origin;
            var product = profile["entries"]!.AsArray().Single(x => x!["component"]!.GetValue<string>() == entry.Pin.ProductId)!;
            product["distribution"] = "first-party";
            var channels = product["channels"]!.AsArray();
            var previous = channels.Single(x => x!["kind"]!.GetValue<string>() == "github-release")!;
            var assets = previous["artifacts"]!.AsArray();
            assets.Remove(assets.Single(x => x!.GetValue<string>() == "android-apk"));
            channels.Insert(0, new JsonObject
            {
                ["id"] = entry.Pin.ProductId + "-abi-android", ["kind"] = "abi-android-https", ["role"] = "primary",
                ["locationFrom"] = "ecosystem.abiAndroidOrigin", ["artifacts"] = new JsonArray("android-apk"),
                ["updateMechanism"] = "abi-catalog", ["enrollmentSha256"] = entry.Enrollment
            });
            wire.Projection[paths[0]] = manifest.ToJsonString();
            wire.Projection[paths[1]] = profile.ToJsonString();
        }
        var snapshot = await loader.LoadLibraryAsync(T, AndroidQueries.AppLink);
        var choice = Assert.Single(ArtifactCatalog.Choices(snapshot));
        var legacy = Assert.Single(identities, p => p.PublicDevelopmentKey && p.ApprovalDecision == "DEC-0032");
        Assert.Contains(snapshot.Products, p => p.Id == legacy.ProductId);
        var accountOnly = Assert.Single(AndroidQueries.Direct);
        Assert.DoesNotContain(snapshot.Products, p => p.Id == accountOnly.Product);
        Assert.Equal(wire.Actual.ProductId, choice.ProductId);
        Assert.Equal("Numa", choice.ProductName);
        var library = Assert.Single(HubScreenBuilder.BuildLibrary(snapshot).Sections);
        Assert.Equal("Numa", Assert.Single(library.Lines, line => line.ProductId == entry.Pin.ProductId).Text);
        Assert.Equal(prior.PriorSha256, choice.Asset.Sha256);
        Assert.Equal(prior.PriorSize, choice.Asset.Size);
        Assert.Equal(Origin + wire.Actual.ProductId + "/current/" + prior.PriorSha256 + ".apk", choice.Asset.Url);
        Assert.Equal(wire.Actual, await loader.LoadInstallationTrustAsync(choice, AndroidQueries.AppLink, T));
        foreach (var invalid in new[] { "changed-bytes", "interrupted1", "interrupted2" })
        {
            wire.Mode = invalid;
            Assert.Empty(ArtifactCatalog.Choices(await wire.Loader(http).LoadLibraryAsync(T, AndroidQueries.AppLink)));
            Assert.Null(await loader.LoadInstallationTrustAsync(choice, AndroidQueries.AppLink, T));
        }
        // A synthetic next catalog invalidates the old selection. Generation one cannot return.
        wire.Mode = "successor";
        var next = Assert.Single(ArtifactCatalog.Choices(await loader.LoadLibraryAsync(T, AndroidQueries.AppLink)));
        Assert.Equal(Digest, next.Asset.Sha256);
        Assert.Equal(wire.Actual, await loader.LoadInstallationTrustAsync(next, AndroidQueries.AppLink, T));
        Assert.Null(await loader.LoadInstallationTrustAsync(choice, AndroidQueries.AppLink, T));
        wire.Mode = "";
        Assert.Empty(ArtifactCatalog.Choices(await loader.LoadLibraryAsync(T, AndroidQueries.AppLink)));
        Assert.Equal(0, wire.Foreign);
    }

    [Theory]
    [InlineData("different-files")]
    [InlineData("different-expiration")]
    public async Task SameTimestampBindsEveryByteAndMalformedFutureDoesNotAdvanceClock(string mode)
    {
        using var wire = new Wire { HoldStamp = true };
        using var http = new HttpClient(wire);
        var loader = wire.Loader(http);
        var original = Assert.Single(ArtifactCatalog.Choices(await loader.LoadLibraryAsync(T, Visible)));
        wire.Mode = mode;
        Assert.Null(await loader.LoadInstallationTrustAsync(original, Visible, T));
        wire.Stamp += 60;
        wire.Mode = "malformed";
        Assert.Null(await loader.LoadInstallationTrustAsync(original, Visible, T));
        wire.Mode = "";
        wire.Stamp -= 60;
        Assert.Equal(wire.Pin, await loader.LoadInstallationTrustAsync(original, Visible, T));
    }

    [Fact]
    public async Task ChangedSelectionOrRevocationStopsDownloadAfterPermission()
    {
        using var wire = new Wire();
        using var http = new HttpClient(wire);
        var loader = wire.Loader(http);
        var choice = Assert.Single(ArtifactCatalog.Choices(await loader.LoadLibraryAsync(T, Visible)));
        var replacement = choice with { ProductId = "other" };
        Assert.Equal(0, ArtifactCatalog.DirectPosition([replacement], choice));
        Assert.Equal(2, ArtifactCatalog.DirectPosition([replacement, choice], choice));
        Assert.False(ArtifactCatalog.CanQueueDirect(choice, replacement, wire.Pin, wire.Pin));
        Assert.False(ArtifactCatalog.CanQueueDirect(choice, choice, null, wire.Pin));
        Assert.True(ArtifactCatalog.CanQueueDirect(choice, choice, wire.Pin, wire.Pin));
        wire.Mode = "revoked";
        var fresh = await loader.LoadInstallationTrustAsync(choice, Visible, T);
        Assert.False(ArtifactCatalog.CanQueueDirect(choice, choice, wire.Pin, fresh));
    }

    [Fact]
    public async Task AccountOnlyProductRequiresAppLinkAndItsOwnCertificate()
    {
        var edition = Assert.Single(AndroidQueries.Direct);
        var candidate = new AndroidProductTrust(edition.Product, edition.Package, Repo.FullName,
            edition.Prefix, Fingerprint, "DEC-9000", "", edition.Source, false);
        var pin = candidate with { ApprovalOption = InstallationPolicy.ApprovalOptionFor(candidate) };
        var first = JsonSerializer.SerializeToUtf8Bytes(new
        {
            product = pin.ProductId, package = pin.PackageId, certificate = Fingerprint, version = "1.2.3",
            sha256 = Digest, size = Bytes.Length, code = 10, generation = 1
        });
        var enrollment = Convert.ToHexStringLower(SHA256.HashData(first));
        var entry = new
        {
            component = pin.ProductId,
            availability = "bundled",
            visibility = "public",
            distribution = "first-party",
            channels = new[]
            {
                new { id = pin.ProductId + "-abi-android", kind = "abi-android-https", role = "primary",
                    locationFrom = "ecosystem.abiAndroidOrigin", updateMechanism = "abi-catalog",
                    artifacts = new[] { "android-apk" }, enrollmentSha256 = enrollment }
            }
        };
        var decision = new
        {
            id = pin.ApprovalDecision,
            status = "decided",
            record = "docs/governance/responses/DEC-9000.md",
            decision = $"Alternativa A — {pin.ApprovalOption} (escolhida pelo proprietário pelo portal; Issue fixture)."
        };
        var projection = new Dictionary<string, string>
        {
            ["ecosystem.json"] = JsonSerializer.Serialize(new
            {
                ecosystem = new { abiAndroidOrigin = Origin },
                components = new Dictionary<string, object>
                {
                    [pin.ProductId] = new { name = "Legacy", type = "product", status = "active" }
                }
            }),
            ["docs/distribution/current.profile.json"] = JsonSerializer.Serialize(new { status = "current", entries = new[] { entry } }),
            ["docs/distribution/automatic-releases.json"] = JsonSerializer.Serialize(new
            {
                products = new Dictionary<string, object>
                {
                    [pin.ProductId] = new { publication = "manual", tagPrefix = pin.TagPrefix }
                }
            }),
            ["docs/architecture/hub-android-products.json"] = JsonSerializer.Serialize(new[] { pin }),
            ["docs/governance/decisions.json"] = JsonSerializer.Serialize(new { decisions = new[] { decision } })
        };
        using var wire = new Wire { Actual = pin, Projection = projection, Enrollment = enrollment };
        using var http = new HttpClient(wire);
        var loader = wire.Loader(http);
        Assert.Empty(ArtifactCatalog.Choices(await loader.LoadLibraryAsync(T, AndroidQueries.Standard)));
        var choice = Assert.Single(ArtifactCatalog.Choices(await loader.LoadLibraryAsync(T, AndroidQueries.AppLink)));
        Assert.Equal(edition.Name, choice.ProductName);
        Assert.Equal(pin, await loader.LoadInstallationTrustAsync(choice, AndroidQueries.AppLink, T));
        var profile = projection[DistributionReader.ProfilePath];
        foreach (var wrong in new[] { profile.Replace("abi-android-https", "first-party-platform"),
            profile.Replace("abi-android-https", "github-release").Replace("ecosystem.abiAndroidOrigin", "ecosystem.repository"),
            profile.Replace(enrollment, new string('e', 64)), profile.Replace("abi-catalog", "none"),
            profile.Replace("android-apk", "windows-installer") })
        {
            projection[DistributionReader.ProfilePath] = wrong;
            Assert.Null(await loader.LoadInstallationTrustAsync(choice, AndroidQueries.AppLink, T));
        }
        projection[DistributionReader.ProfilePath] = profile;
        wire.Enrollment = null;
        Assert.Empty(ArtifactCatalog.Choices(await wire.Loader(http).LoadLibraryAsync(T, AndroidQueries.AppLink)));
        wire.Enrollment = enrollment;
        wire.Mode = "substitution";
        Assert.Empty(ArtifactCatalog.Choices(await wire.Loader(http).LoadLibraryAsync(T, AndroidQueries.AppLink)));
        wire.Mode = "changed";
        Assert.Single(ArtifactCatalog.Choices(await wire.Loader(http).LoadLibraryAsync(T, AndroidQueries.AppLink)));
        wire.Mode = "";
        var registry = projection["ecosystem.json"];
        projection["ecosystem.json"] = registry.Replace(Origin, "https://example.invalid/");
        Assert.Null(await loader.LoadInstallationTrustAsync(choice, AndroidQueries.AppLink, T));
        projection["ecosystem.json"] = registry;
        projection["docs/architecture/hub-android-products.json"] = JsonSerializer.Serialize(new[] { pin, wire.Pin });
        Assert.Null(await loader.LoadInstallationTrustAsync(choice, AndroidQueries.AppLink, T));
        Assert.Equal(0, wire.Foreign);
    }

    [Theory]
    [InlineData("changed")]
    [InlineData("substitution")]
    public async Task RejectsGenerationRollbackOrSubstitution(string mode)
    {
        using var wire = new Wire();
        using var http = new HttpClient(wire);
        var loader = wire.Loader(http);
        if (mode == "changed") wire.Mode = "changed";
        Assert.Single(ArtifactCatalog.Choices(await loader.LoadLibraryAsync(T, Visible)));
        wire.Mode = mode == "changed" ? "" : "substitution";
        Assert.Empty(ArtifactCatalog.Choices(await loader.LoadLibraryAsync(T, Visible)));
    }

    [Theory]
    [InlineData("missing-custody")]
    [InlineData("changed-pin")]
    [InlineData("revoked")]
    [InlineData("future")]
    [InlineData("expired")]
    [InlineData("extra-file")]
    [InlineData("missing-file")]
    [InlineData("bad-profile")]
    [InlineData("wrong-prefix")]
    [InlineData("shared-key")]
    [InlineData("too-long")]
    [InlineData("oversized")]
    [InlineData("duplicated-schema")]
    [InlineData("small")]
    [InlineData("duplicated-code")]
    [InlineData("injected-url")]
    [InlineData("wrong-certificate")]
    [InlineData("wrong-product")]
    [InlineData("redirect")]
    [InlineData("gone")]
    [InlineData("moved")]
    [InlineData("wrong-type")]
    [InlineData("encoded")]
    [InlineData("partial")]
    [InlineData("no-size")]
    [InlineData("chunked")]
    [InlineData("location")]
    [InlineData("cached")]
    public async Task NeverFallsBackOrReusesTrustWhenControlOrCatalogFails(string mode)
    {
        using var wire = new Wire();
        using var http = new HttpClient(wire);
        var loader = wire.Loader(http);
        var choice = Assert.Single(ArtifactCatalog.Choices(await loader.LoadLibraryAsync(T, Visible)));
        wire.Mode = mode;
        Assert.Empty(ArtifactCatalog.Choices(await loader.LoadLibraryAsync(T, Visible)));
        Assert.Null(await loader.LoadInstallationTrustAsync(choice, Visible, T));
        Assert.Equal(0, wire.Foreign);
    }
}
