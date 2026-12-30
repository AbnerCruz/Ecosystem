using System.Net;
using System.Security.Cryptography;
using System.Text.Json;
using Hub.Core;

namespace Hub.Tests;

// All metadata, decisions and payloads here are in-memory fixtures. No APK or live request.
public sealed class AccountOnlyTests
{
    static readonly HubOptions Options = new(new RepositoryRef("fixture", "catalog"));
    static CancellationToken T => TestContext.Current.CancellationToken;
    static readonly byte[] Bytes = "synthetic contents"u8.ToArray();

    sealed class Transport : HttpMessageHandler
    {
        public AndroidProductTrust Pin;
        public string Mode = "";
        public Transport()
        {
            using var stream = typeof(AndroidQueries).Assembly.GetManifestResourceStream("Hub.AndroidQueries.json")!;
            using var doc = JsonDocument.Parse(stream);
            var scope = doc.RootElement.GetProperty("appLinkAccountOnly").EnumerateArray()
                .Single(e => e.GetProperty("package").GetString() == "com.abicruz.mai");
            Pin = new(scope.GetProperty("product").GetString()!, scope.GetProperty("package").GetString()!,
                Options.Repository.FullName, scope.GetProperty("prefix").GetString()!, new string('A', 64),
                "DEC-9001", "", scope.GetProperty("source").GetString()!, false);
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var pin = Mode switch
            {
                "public" => Pin with { PublicDevelopmentKey = true },
                "legacy" => Pin with { PackageId = "invalid.legacy" },
                "migration" => Pin with { MigrationTagPrefix = Pin.ProductId + "-v" },
                _ => Pin
            };
            pin = pin with { ApprovalOption = InstallationPolicy.ApprovalOptionFor(pin) };
            var option = Mode == "configuration" ? pin.ApprovalOption + "-changed" : pin.ApprovalOption;
            var decision = new { id = pin.ApprovalDecision, status = Mode == "pending" ? "pending" : "decided",
                record = $"docs/governance/responses/{pin.ApprovalDecision}.md",
                decision = $"Alternativa A — {option} (escolhida pelo proprietário pelo portal; Issue fixture)." };
            var id = pin.ProductId;
            var primary = new { kind = "github-release", role = "primary", locationFrom = "ecosystem.repository",
                artifacts = new[] { Mode == "no-apk-channel" ? "other" : "android-apk" } };
            var entry = new { component = id, availability = "bundled", visibility = "public", channels = new[] { primary } };
            var tag = pin.TagPrefix + "1.2.3";
            var asset = new { name = "fixture.apk", size = Bytes.Length,
                digest = Mode == "no-digest" ? null : "sha256:" + Convert.ToHexString(SHA256.HashData(Bytes)),
                browser_download_url = $"https://github.com/{pin.Repository}/releases/download/{tag}/fixture.apk" };
            var release = new { tag_name = tag, draft = Mode == "draft",
                assets = Mode == "ambiguous" ? new[] { asset, asset } : new[] { asset } };
            object? body = request.RequestUri!.AbsolutePath switch
            {
                "/fixture/catalog/main/ecosystem.json" => new { components = new Dictionary<string, object> {
                    [id] = new { type="product", status="active", name="Legacy" } } },
                "/fixture/catalog/main/docs/distribution/current.profile.json" when Mode != "absent" =>
                    new { status="current", entries=new[] { entry } },
                "/fixture/catalog/main/docs/distribution/automatic-releases.json" =>
                    new { products = new Dictionary<string, object> { [id] = new {
                        publication = Mode == "auto" ? "automatic" : "manual",
                        tagPrefix = Mode == "legacy-channel" ? id + "-v" : pin.TagPrefix } } },
                "/fixture/catalog/main/docs/architecture/hub-android-products.json" when Mode == "shared" =>
                    new[] { pin, pin with { ProductId = "other", PackageId = "invalid.other" } },
                "/fixture/catalog/main/docs/architecture/hub-android-products.json" when Mode == "unspecified" =>
                    new[] { new { pin.ProductId, pin.PackageId, pin.Repository, pin.TagPrefix, pin.CertificateSha256,
                        pin.ApprovalDecision, pin.ApprovalOption, pin.IdentitySource } },
                "/fixture/catalog/main/docs/architecture/hub-android-products.json" => new[] { pin },
                "/fixture/catalog/main/docs/governance/decisions.json" => new { decisions = new[] { decision } },
                "/repos/fixture/catalog/releases" => new[] { release },
                _ => null
            };
            return Task.FromResult(body == null ? new HttpResponseMessage(HttpStatusCode.NotFound) :
                new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body)) });
        }
    }

    [Fact]
    public async Task AppLinkRequiresCurrentApprovalAndOneEligibleAssetThroughRevalidation()
    {
        using var wire = new Transport();
        using var http = new HttpClient(wire);
        var loader = new HubLoader(http, Options);
        var scope = AndroidQueries.AppLink;
        var snapshot = await loader.LoadLibraryAsync(T, scope);
        var choice = Assert.Single(ArtifactCatalog.Choices(snapshot));
        Assert.Equal("Mai", Assert.Single(Assert.Single(HubScreenBuilder.BuildLibrary(snapshot).Sections).Lines).Text);
        Assert.Empty(ArtifactCatalog.Choices(await loader.LoadLibraryAsync(T, AndroidQueries.Standard)));
        Assert.Empty(ArtifactCatalog.Choices(SnapshotCache.Load(SnapshotCache.Serialize(snapshot))));
        var trust = Assert.IsType<AndroidProductTrust>(await loader.LoadInstallationTrustAsync(choice, scope, T));
        var apk = new AndroidPackageEvidence(trust.PackageId, 2, "1.2.3", [trust.CertificateSha256]);
        bool Accept(AndroidPackageEvidence candidate, AndroidPackageEvidence? previous = null, bool consent = true) =>
            InstallationPolicy.Evaluate(trust, choice, candidate, previous, consent).Allowed;
        Assert.True(Accept(apk));
        Assert.True(Accept(apk, apk with { VersionCode = 1 }));
        Assert.False(Accept(apk, apk));
        Assert.False(Accept(apk, consent:false));
        Assert.False(Accept(apk with { VersionName = "1.2.2" }));
        Assert.False(Accept(apk with { CurrentSigners = [new string('B',64)] }));
        Assert.False(Accept(apk with { PackageId = "invalid.legacy" }));
        using var output = new MemoryStream();
        await InstallationPolicy.CopyVerifiedAsync(new MemoryStream(Bytes), output, choice.Asset.Size, choice.Asset.Sha256!, T);
        Assert.Equal(Bytes, output.ToArray());

        foreach (var mode in new[] { "absent", "pending", "configuration", "public", "legacy", "migration",
                     "auto", "shared", "unspecified", "legacy-channel", "no-apk-channel", "draft", "no-digest", "ambiguous" })
        {
            wire.Mode = mode;
            var denied = await loader.LoadLibraryAsync(T, scope);
            Assert.True(denied.Products.Count == 0 && ArtifactCatalog.Choices(denied).Count == 0, mode);
            Assert.Null(await loader.LoadInstallationTrustAsync(choice, scope, T));
        }
    }
}
