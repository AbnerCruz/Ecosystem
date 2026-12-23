using System.Net;
using System.Text.Json;
using Hub.Core;

namespace Hub.Tests;

public sealed class AccountChannelTests
{
    const string Beta = "urbe-csharp-v";
    const string Account = "urbe-account-v";
    const string Package = "com.abicruz.numa";
    const string Certificate = "043ECC64A4B8A71F60DAB70392C8F49C236DC6A2F2111E0D26AFC221E1C94A2E";
    const string Repository = "AbnerCruz/Ecosystem";
    const string Digest = "B477F4762343E64EE044880EB739F7B36A4CF97C4A1D0340F1C1D9DEC801AB0B";
    static readonly HubOptions Options = new(new RepositoryRef("AbnerCruz", "Ecosystem"));
    static CancellationToken T => TestContext.Current.CancellationToken;
    static readonly HashSet<string> Visible = [Package];

    static AndroidProductTrust Pin(string migration = Beta)
    {
        var candidate = new AndroidProductTrust("urbe", Package, Repository, Account, Certificate,
            "DEC-0079", "", "apps/urbe/csharp/src/Urbe.Android/Urbe.Android.csproj", false, migration);
        return candidate with { ApprovalOption = InstallationPolicy.ApprovalOptionFor(candidate) };
    }

    // Synthetic decision fixtures only; no actual approval is created in repository data.
    static object Decision(AndroidProductTrust pin, string status = "decided", string? option = null) => new
    {
        id = pin.ApprovalDecision, status,
        record = $"docs/governance/responses/{pin.ApprovalDecision}.md",
        decision = $"Alternativa A — {option ?? pin.ApprovalOption} (escolhida pelo proprietário pelo portal; Issue fixture)."
    };
    static object Release(string prefix) => new
    {
        tag_name = prefix + "1",
        assets = new[] { new { name = "candidate.apk", size = 42, digest = "sha256:" + new string('a', 64),
            browser_download_url = $"https://github.com/{Repository}/releases/download/{prefix}1/candidate.apk" } }
    };

    sealed class Transport : HttpMessageHandler
    {
        public string Catalog = JsonSerializer.Serialize(new[] { Pin() });
        public string? Decisions = JsonSerializer.Serialize(new { decisions = new[] { Decision(Pin()) } });
        public string Automatic = """{"products":{"urbe":{"tagPrefix":"urbe-csharp-v"},"lunet2d":{"tagPrefix":"lunet2d-v"}}}""";
        public bool IncludeAccountRelease = true;

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
        {
            string? text = r.RequestUri!.AbsolutePath switch
            {
                "/AbnerCruz/Ecosystem/main/ecosystem.json" =>
                    """{"components":{"urbe":{"type":"product","status":"active","name":"Numa"},"lunet2d":{"type":"product","status":"active","name":"Lunet"}}}""",
                "/AbnerCruz/Ecosystem/main/docs/distribution/current.profile.json" =>
                    """{"status":"current","entries":[{"component":"urbe","channels":[{"kind":"github-release","role":"primary","locationFrom":"ecosystem.repository"}]},{"component":"lunet2d","channels":[{"kind":"github-release","role":"primary","locationFrom":"ecosystem.repository"}]}]}""",
                "/AbnerCruz/Ecosystem/main/docs/distribution/automatic-releases.json" => Automatic,
                "/AbnerCruz/Ecosystem/main/docs/architecture/hub-android-products.json" => Catalog,
                "/AbnerCruz/Ecosystem/main/docs/governance/decisions.json" => Decisions,
                "/repos/AbnerCruz/Ecosystem/releases" => JsonSerializer.Serialize(IncludeAccountRelease
                    ? new[] { Release(Beta), Release(Account), Release("lunet2d-v") }
                    : new[] { Release(Beta), Release("lunet2d-v") }),
                _ => null,
            };
            return Task.FromResult(text is null ? new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(text) });
        }
    }

    [Fact]
    public async Task CurrentExactApprovalSelectsOnlyAccountChannelAndRetainsBetaForMigration()
    {
        var transport = new Transport();
        var loader = new HubLoader(new HttpClient(transport), Options);
        var snapshot = await loader.LoadLibraryAsync(T);
        Assert.False(snapshot.DistributionProfileUnavailable);
        Assert.Equal(["urbe", "lunet2d"], snapshot.Products.Select(p => p.Id));
        Assert.Equal(Account, snapshot.ReleaseChannels!["urbe"].Value!.TagPrefix);
        Assert.Equal(Beta, snapshot.MigrationReleaseChannels!["urbe"].Value!.TagPrefix);
        Assert.Equal("lunet2d-v", snapshot.ReleaseChannels["lunet2d"].Value!.TagPrefix);
        var line = Assert.Single(Assert.Single(HubScreenBuilder.BuildLibrary(snapshot).Sections).Lines, l => l.ProductId == "urbe");
        Assert.Contains("Canal anterior para migração: urbe-csharp-v", line.Detail);
        Assert.EndsWith(Digest, Pin().ApprovalOption);
        var choice = Assert.Single(ArtifactCatalog.Choices(snapshot), c => c.ProductId == "urbe");
        Assert.Equal(Account + "1", choice.Tag);
        var trust = await loader.LoadInstallationTrustAsync(choice, Visible, T);
        Assert.Equal(Pin(), trust);
        var account = new AndroidPackageEvidence(Package, 100, "1", [Certificate]);
        var beta = account with { PackageId = "app.urbe.csharp" };
        Assert.True(InstallationPolicy.Evaluate(trust, choice, account, null, true).Allowed);
        Assert.False(InstallationPolicy.Evaluate(trust, choice, beta, null, true).Allowed);
        Assert.False(InstallationPolicy.Evaluate(trust, choice, account, beta, true).Allowed);
        Assert.Null(await loader.LoadInstallationTrustAsync(choice with { Tag = Beta + "1",
            Channel = choice.Channel with { TagPrefix = Beta } }, Visible, T));
        var cached = SnapshotCache.Load(SnapshotCache.Serialize(snapshot));
        Assert.Equal(Availability.Stale, cached!.MigrationReleaseChannels!["urbe"].Availability);
        transport.Decisions = JsonSerializer.Serialize(new { decisions = new[] { Decision(Pin(), "revoked") } });
        Assert.Null(await loader.LoadInstallationTrustAsync(choice, Visible, T));
        var after = await loader.LoadLibraryAsync(T);
        Assert.Equal(Beta, after.ReleaseChannels!["urbe"].Value!.TagPrefix);
    }

    [Theory]
    [InlineData("pending")]
    [InlineData("missing")]
    [InlineData("wrong-digest")]
    [InlineData("direct-no-portal")]
    [InlineData("duplicate-decision")]
    [InlineData("duplicate-product")]
    [InlineData("duplicate-property")]
    [InlineData("wrong-migration")]
    [InlineData("namespace-overlap")]
    [InlineData("public-key")]
    [InlineData("wrong-repository")]
    public async Task AccountIsNotSelectedOrInstallableWithoutUnambiguousCurrentAuthority(string mode)
    {
        var transport = new Transport();
        var pin = Pin();
        switch (mode)
        {
            case "pending": transport.Decisions = JsonSerializer.Serialize(new { decisions = new[] { Decision(pin,"pending") } }); break;
            case "missing": transport.Decisions = null; break;
            case "wrong-digest": transport.Decisions = JsonSerializer.Serialize(new { decisions = new[] { Decision(pin, option: pin.ApprovalOption.Replace(Digest, new string('F',64))) } }); break;
            case "direct-no-portal": transport.Decisions = JsonSerializer.Serialize(new { decisions = new[] { new { id=pin.ApprovalDecision, status="decided", record="docs/governance/responses/DEC-0079.md", decision=pin.ApprovalOption } } }); break;
            case "duplicate-decision": transport.Decisions = JsonSerializer.Serialize(new { decisions = new[] { Decision(pin), Decision(pin) } }); break;
            case "duplicate-product": transport.Catalog = JsonSerializer.Serialize(new[] { pin, pin }); break;
            case "duplicate-property": transport.Catalog = transport.Catalog.Replace("\"ProductId\":", "\"ProductId\":\"urbe\",\"ProductId\":"); break;
            case "wrong-migration": transport.Catalog = JsonSerializer.Serialize(new[] { Pin("urbe-old-v") }); break;
            case "namespace-overlap": transport.Automatic = """{"products":{"urbe":{"tagPrefix":"urbe-csharp-v"},"urbe-account":{"tagPrefix":"urbe-account-v"}}}"""; break;
            case "public-key":
                pin = pin with { PublicDevelopmentKey = true };
                pin = pin with { ApprovalOption = InstallationPolicy.ApprovalOptionFor(pin) };
                transport.Catalog = JsonSerializer.Serialize(new[] { pin });
                transport.Decisions = JsonSerializer.Serialize(new { decisions = new[] { Decision(pin) } }); break;
            case "wrong-repository":
                pin = pin with { Repository = "example/foreign" };
                pin = pin with { ApprovalOption = InstallationPolicy.ApprovalOptionFor(pin) };
                transport.Catalog = JsonSerializer.Serialize(new[] { pin });
                transport.Decisions = JsonSerializer.Serialize(new { decisions = new[] { Decision(pin) } }); break;
        }
        var loader = new HubLoader(new HttpClient(transport), Options);
        var snapshot = await loader.LoadLibraryAsync(T);
        Assert.Equal(Beta, snapshot.ReleaseChannels!["urbe"].Value!.TagPrefix);
        Assert.Empty(snapshot.MigrationReleaseChannels!);
        var beta = Assert.Single(ArtifactCatalog.Choices(snapshot), c => c.ProductId == "urbe");
        Assert.Equal(Beta + "1", beta.Tag);
        Assert.Null(await loader.LoadInstallationTrustAsync(beta, Visible, T));
        Assert.Null(await loader.LoadInstallationTrustAsync(beta with { Tag = Account + "1",
            Channel = beta.Channel with { TagPrefix = Account } }, Visible, T));
    }

    [Fact]
    public async Task ApprovedAccountChannelNeverPretendsBetaIsTheNewAppWhenNoAccountArtifactExists()
    {
        var transport = new Transport { IncludeAccountRelease = false };
        var snapshot = await new HubLoader(new HttpClient(transport), Options).LoadLibraryAsync(T);
        Assert.Equal(Account, snapshot.ReleaseChannels!["urbe"].Value!.TagPrefix);
        Assert.Equal(Beta, snapshot.MigrationReleaseChannels!["urbe"].Value!.TagPrefix);
        Assert.DoesNotContain(ArtifactCatalog.Choices(snapshot), c => c.ProductId == "urbe");
    }
}
