using System.Net;
using System.Text.Json;
using Hub.Core;

namespace Hub.Tests;

public class HubLoaderTests
{
    // Repositório e Products fictícios e neutros: o Hub descobre tudo nos dados (NN-002).
    const string Eco = """
    { "components": {
        "alpha": { "name": "Alpha", "type": "product", "status": "active",
                   "version": { "authority": "version-file", "file": "apps/alpha/VERSION" },
                   "source": { "repository": "https://github.com/acme/alpha-origin" } },
        "beta":  { "name": "Beta", "type": "product", "status": "active",
                   "version": { "authority": "version-file", "file": "apps/beta/package.json" } },
        "hub":   { "name": "Hub", "type": "product", "status": "active" } } }
    """;

    const string Roadmap = "## Fase 1 — Base\n\n- [x] P1-1 — **Feito**.\n  - Depende de: —.\n- [ ] P1-2 — **Falta**.\n  - Depende de: P1-1.\n\n**Gate:** ok.\n*Estado do gate:* **aguardando**\n";
    const string Profile = """
    {"status":"current","entries":[
      {"component":"alpha","channels":[{"kind":"github-release","role":"primary","locationFrom":"source.repository"}]},
      {"component":"beta","channels":[{"kind":"github-pages","role":"primary","locationFrom":"publicUrl"}]}]}
    """;
    const string Decisions = """{ "decisions": [ { "id": "DEC-1", "status": "pending", "title": "Pendente", "blocking": true } ] }""";
    const string HandoffDone = """{ "message_id": "HO-1", "task_id": "P1-1", "state": "done" }""";
    const string HandoffReview = """{ "message_id": "HO-2", "task_id": "P1-2", "state": "review", "verification": [ { "check": "Abrir no aparelho", "kind": "human", "result": "pending" } ] }""";

    sealed class Fake(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<string> Urls { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            lock (Urls) Urls.Add(request.RequestUri!.ToString());
            return Task.FromResult(respond(request));
        }
    }

    static HttpResponseMessage Ok(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body) };
    static HttpResponseMessage Status(HttpStatusCode c) => new(c);

    static HttpResponseMessage Route(HttpRequestMessage r)
    {
        var u = r.RequestUri!;
        if (u.Host == "raw.githubusercontent.com")
            return u.AbsolutePath switch
            {
                "/acme/hubrepo/main/ecosystem.json" => Ok(Eco),
                "/acme/hubrepo/main/docs/distribution/current.profile.json" => Ok(Profile),
                "/acme/hubrepo/main/ROADMAP.md" => Ok(Roadmap),
                "/acme/hubrepo/main/docs/governance/decisions.json" => Ok(Decisions),
                "/acme/hubrepo/main/apps/alpha/VERSION" => Ok("1.2.3\n"),
                "/acme/hubrepo/main/apps/beta/package.json" => Ok("""{ "version": "4.5.6" }"""),
                "/acme/hubrepo/main/docs/governance/handoffs/HO-1.json" => Ok(HandoffDone),
                "/acme/hubrepo/main/docs/governance/handoffs/HO-2.json" => Ok(HandoffReview),
                _ => Status(HttpStatusCode.NotFound),
            };
        return u.AbsolutePath switch
        {
            "/repos/acme/hubrepo/contents/docs/governance/handoffs" => Ok("""[ { "name": "HO-1.json", "type": "file" }, { "name": "HO-2.json", "type": "file" }, { "name": "pasta", "type": "dir" }, { "name": "LEIA.md", "type": "file" } ]"""),
            "/repos/acme/hubrepo/pulls" => Ok("""[ { "number": 5, "title": "PR", "draft": false, "html_url": "u", "head": { "ref": "x" } } ]"""),
            "/repos/acme/hubrepo/branches" => Ok("""[ { "name": "main" } ]"""),
            "/repos/acme/hubrepo/releases" => Ok("[]"),
            "/repos/acme/hubrepo/issues" => Ok("[]"),
            "/repos/acme/hubrepo/actions/runs" => Ok("""{ "workflow_runs": [] }"""),
            "/repos/acme/alpha-origin/releases" => Ok("""[ { "tag_name": "v1.2.3", "html_url": "r" } ]"""),
            _ => Status(HttpStatusCode.NotFound),
        };
    }

    static readonly HubOptions Options = new(new RepositoryRef("acme", "hubrepo"));
    static CancellationToken T => TestContext.Current.CancellationToken;

    static (HubLoader, Fake) Make(Func<HttpRequestMessage, HttpResponseMessage>? respond = null)
    {
        var f = new Fake(respond ?? Route);
        return (new HubLoader(new HttpClient(f), Options), f);
    }

    [Fact]
    public async Task InjectedReleaseProviderReplacesTransportWithoutChangingDomainOrUi()
    {
        var transport = new Fake(Route);
        var provider = new ReleaseFixture();
        var snapshot = await new HubLoader(new HttpClient(transport), Options, _ => provider).LoadAsync(T);
        var history = ReleaseHistoryBuilder.Build(snapshot, "alpha");
        Assert.Equal("source://alpha/releases", history.Source);
        Assert.Equal("## Added\n- Editor", Assert.Single(history.Releases).Release.BodyMarkdown);
        Assert.DoesNotContain(transport.Urls, u => u.Contains("alpha-origin/releases"));
        Assert.Equal(1, provider.Calls);
    }

    [Fact]
    public async Task ProviderExceptionIsIsolatedAndNeverBreaksProductsOrTimeline()
    {
        var snapshot = await new HubLoader(new HttpClient(new Fake(Route)), Options, _ => new FailedReleaseProvider()).LoadAsync(T);
        Assert.Equal(2, snapshot.Products.Count);
        Assert.Contains(snapshot.Timeline.Past, entry => entry.Id == "P1-1");
        Assert.Equal(Availability.NotAvailable, snapshot.ProductReleases["alpha"].Availability);
        Assert.Contains("provider", snapshot.ProductReleases["alpha"].Note);
    }
    sealed class FailedReleaseProvider : IReleaseProvider
    { public Task<Datum<IReadOnlyList<ReleaseInfo>>> ReadReleasesAsync(CancellationToken ct = default) => throw new HttpRequestException("offline"); }

    sealed class ReleaseFixture : IReleaseProvider
    {
        public int Calls;
        public Task<Datum<IReadOnlyList<ReleaseInfo>>> ReadReleasesAsync(CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested(); Calls++;
            return Task.FromResult(Datum<IReadOnlyList<ReleaseInfo>>.From(
                [new("1.0.0", "Release", false, "2026-10-03", "https://example.invalid/release", 0, [], BodyMarkdown: "## Added\n- Editor")],
                "source://alpha/releases"));
        }
    }

    [Fact]
    public async Task LoadsProductsVersionsTimelineAndReleasesFromTheRepository()
    {
        var s = await Make().Item1.LoadAsync(T);

        Assert.False(s.Stale);
        Assert.Equal(["alpha", "beta"], s.Products.Select(p => p.Id));                       // o Hub não se lista
        Assert.Equal("1.2.3", s.Products[0].Version.Value);                                  // versão pela autoridade, lida do arquivo remoto
        Assert.Equal("4.5.6", s.Products[1].Version.Value);

        Assert.Contains(s.Timeline.Past, e => e.Id == "P1-1");
        Assert.Contains(s.Timeline.Now, e => e.Id == "DEC-1");
        Assert.Contains(s.Timeline.Now, e => e.Kind == EntryKind.HumanValidation);           // vem dos handoffs remotos
        Assert.Contains(s.Timeline.Now, e => e.Id == "PR #5");                               // vem do GitHub
        Assert.Contains(s.Timeline.Next, e => e.Id == "P1-2" && e.Detail == "pronta");
        Assert.Empty(s.Timeline.Notes);

        Assert.Equal("v1.2.3", s.ProductReleases["alpha"].Value!.Single().Tag);              // repositório de origem declarado em ecosystem.json
        Assert.Equal(Availability.NotAvailable, s.ProductReleases["beta"].Availability);      // Web não vira GitHub Releases
        Assert.Contains("primário não declarado", s.ProductReleases["beta"].Note);
        Assert.Equal("acme/alpha-origin", s.ReleaseChannels!["alpha"].Value!.Repository.FullName);
    }

    [Fact]
    public async Task InstallationAndOpenRevalidateTheDeclaredLibraryChannel()
    {
        const string prefix = "alpha-native-v";
        const string package = "io.example.alpha";
        var pin = new AndroidProductTrust("alpha", package, Options.Repository.FullName, prefix,
            new string('A', 64), "DEC-FIXTURE", "", "apps/alpha/build", false);
        var visible = new HashSet<string> { package };
        string? currentPrefix = prefix;
        var catalog = pin with { ApprovalOption = InstallationPolicy.ApprovalOptionFor(pin) };
        var release = $$"""
                {"tag_name":"alpha-native-v1","assets":[{"name":"alpha.apk","size":42,
                  "digest":"sha256:{{new string('a', 64)}}",
                  "browser_download_url":"https://github.com/acme/hubrepo/releases/download/alpha-native-v1/alpha.apk"}]}
                """;
        string? releases = "[" + release + "]";
        var (loader, transport) = Make(r => r.RequestUri!.AbsolutePath switch
        {
            "/acme/hubrepo/main/ecosystem.json" => Ok(Eco),
            "/acme/hubrepo/main/docs/distribution/current.profile.json" => Ok("""
                {"status":"current","entries":[{"component":"alpha","channels":[
                {"kind":"github-release","role":"primary","locationFrom":"ecosystem.repository"}]}]}
                """),
            "/acme/hubrepo/main/docs/distribution/automatic-releases.json" when currentPrefix is not null =>
                Ok(JsonSerializer.Serialize(new { products = new { alpha = new { tagPrefix = currentPrefix } } })),
            "/repos/acme/hubrepo/releases" => releases is null ? Status(HttpStatusCode.ServiceUnavailable) : Ok(releases),
            "/acme/hubrepo/main/docs/architecture/hub-android-products.json" => Ok(JsonSerializer.Serialize(new[] { catalog })),
            "/acme/hubrepo/main/docs/governance/decisions.json" => Ok(JsonSerializer.Serialize(new
            {
                decisions = new[] { new { id = pin.ApprovalDecision, status = "decided",
                    record = $"docs/governance/responses/{pin.ApprovalDecision}.md",
                    decision = $"Alternativa A — {catalog.ApprovalOption} (escolhida pelo proprietário pelo portal; Issue fixture)." } }
            })),
            _ => Status(HttpStatusCode.NotFound),
        });

        var choice = Assert.Single(ArtifactCatalog.Choices(await loader.LoadLibraryAsync(T)));
        Assert.Equal(prefix, choice.Channel.TagPrefix);
        var trust = await loader.LoadInstallationTrustAsync(choice, visible, T);
        Assert.Equal(catalog, trust);
        var apk = new AndroidPackageEvidence(package, 1, "1", [pin.CertificateSha256]);
        Assert.True(InstallationPolicy.Evaluate(trust, choice, apk, null, explicitConsent: true).Allowed);
        Assert.True(InstallationPolicy.TrustedPackage(trust!, apk));
        var other = apk with { CurrentSigners = [new string('B', 64)] };
        Assert.False(InstallationPolicy.Evaluate(trust, choice, other, null, explicitConsent: true).Allowed);
        Assert.False(InstallationPolicy.TrustedPackage(trust!, other));

        Assert.Null(await loader.LoadInstallationTrustAsync(choice with { Stale = true }, visible, T));
        Assert.Null(await loader.LoadInstallationTrustAsync(choice with
            { Asset = choice.Asset with { Sha256 = new string('b', 64) } }, visible, T));
        using var releaseJson = JsonDocument.Parse(release);
        var asset = releaseJson.RootElement.GetProperty("assets")[0].GetRawText();
        var duplicateName = release.Replace(asset, asset + "," + asset.Replace(new string('a', 64), new string('b', 64), StringComparison.Ordinal), StringComparison.Ordinal);
        var malformedEntry = release.Replace(asset, asset + ",{}", StringComparison.Ordinal);
        foreach (var changed in new string?[] { null, "[]", "[" + release + "," + release + "]",
                     "[" + duplicateName + "]", "[" + malformedEntry + "]",
                     "[" + release.Replace("42", "43", StringComparison.Ordinal) + "]",
                     "[" + release.Replace(new string('a', 64), new string('b', 64), StringComparison.Ordinal) + "]",
                     "[" + release.Replace("\"assets\":[", "\"draft\":true,\"assets\":[", StringComparison.Ordinal) + "]" })
        {
            releases = changed;
            Assert.Null(await loader.LoadInstallationTrustAsync(choice, visible, T));
        }
        releases = "[" + release + "]";
        Assert.Equal(catalog, await loader.LoadInstallationTrustAsync(choice, visible, T));
        var releaseReads = transport.Urls.Count(url => url.Contains("/repos/acme/hubrepo/releases"));

        Assert.Null(await loader.LoadInstallationTrustAsync(choice, new HashSet<string>(), T));
        Assert.Null(await loader.LoadInstallationTrustAsync(choice with { Tag = "alpha-v1" }, visible, T));
        currentPrefix = "alpha-v";
        Assert.Null(await loader.LoadInstallationTrustAsync(choice, visible, T));
        currentPrefix = null;
        Assert.Null(await loader.LoadInstallationTrustAsync(choice, visible, T));
        currentPrefix = prefix;
        var different = pin with { TagPrefix = "alpha-v" };
        catalog = different with { ApprovalOption = InstallationPolicy.ApprovalOptionFor(different) };
        Assert.Null(await loader.LoadInstallationTrustAsync(choice, visible, T));
        currentPrefix = null;
        var legacy = choice with { Tag = "alpha-v1", Channel = choice.Channel with { TagPrefix = "alpha-v" } };
        Assert.Null(await loader.LoadInstallationTrustAsync(legacy, visible, T));
        Assert.Equal(releaseReads, transport.Urls.Count(url => url.Contains("/repos/acme/hubrepo/releases")));
    }

    [Fact]
    public async Task LibraryUsesOnlyPublicCatalogSourcesAndKeepsExistingApkRules()
    {
        var eco = Eco.Replace("\"name\": \"Alpha\"", "\"publicUrl\":\"https://github.com/acme/hubrepo/releases\",\"name\": \"Alpha\"");
        var profile = Profile.Replace("source.repository", "publicUrl");
        var digest = new string('a', 64);
        var (loader, fake) = Make(r => r.RequestUri!.AbsolutePath switch
        {
            "/acme/hubrepo/main/ecosystem.json" => Ok(eco),
            "/acme/hubrepo/main/docs/distribution/current.profile.json" => Ok(profile),
            "/acme/hubrepo/main/docs/distribution/automatic-releases.json" => Ok("""{"products":{"alpha":{"tagPrefix":"alpha-v"}}}"""),
            "/repos/acme/hubrepo/releases" => Ok($$"""
                [
                  { "tag_name": "alpha-v2.0.0", "draft": true },
                  { "tag_name": "alpha-v1.0.0", "assets": [
                    { "name": "alpha.apk", "browser_download_url": "https://github.com/acme/hubrepo/releases/download/alpha-v1.0.0/alpha.apk",
                      "size": 128, "digest": "sha256:{{digest}}" }
                  ]},
                  { "tag_name": "beta-v9.0.0" }
                ]
                """),
            _ => Status(HttpStatusCode.ServiceUnavailable),
        });

        var snapshot = await loader.LoadLibraryAsync(T);
        Assert.Equal("alpha-v1.0.0", Assert.Single(snapshot.ProductReleases["alpha"].Value!).Tag);
        Assert.Equal(Availability.NotAvailable, snapshot.ProductReleases["beta"].Availability);
        var choice = Assert.Single(ArtifactCatalog.Choices(snapshot));
        Assert.Equal(digest, choice.Asset.Sha256);
        Assert.Null(ArtifactDownloader.Ineligible(choice));
        Assert.False(choice.Stale);
        Assert.Empty(snapshot.Timeline.Notes);
        Assert.Equal(5, fake.Urls.Count);
        Assert.All(fake.Urls, url => Assert.False(url.Contains("governance") || url.Contains("ROADMAP")));
    }

    [Theory]
    [InlineData("native")]
    [InlineData("duplicate-products")]
    [InlineData("duplicate-prefix")]
    [InlineData("duplicate-location")]
    [InlineData("missing")]
    [InlineData("unavailable")]
    public async Task LibraryUsesDeclaredNativeTagNamespaceAndDeniesLegacySubstitution(string publicationSource)
    {
        var digest = new string('a', 64);
        HttpResponseMessage RouteLibrary(HttpRequestMessage r, string source) => r.RequestUri!.AbsolutePath switch
        {
            "/acme/hubrepo/main/ecosystem.json" => Ok("""
              {"components":{"alpha":{"type":"product","status":"active","name":"Alpha"}}}
              """),
            "/acme/hubrepo/main/docs/distribution/current.profile.json" when source == "duplicate-location" => Ok("""
              {"status":"current","entries":[{"component":"alpha","channels":[
               {"kind":"github-release","role":"primary","locationFrom":"source.repository","locationFrom":"ecosystem.repository"}]}]}
              """),
            "/acme/hubrepo/main/docs/distribution/current.profile.json" => Ok("""
              {"status":"current","entries":[{"component":"alpha","channels":[
               {"id":"alpha-ecosystem-release","kind":"github-release","role":"primary","locationFrom":"ecosystem.repository"}]}]}
              """),
            "/acme/hubrepo/main/docs/distribution/automatic-releases.json" => source switch
            {
                "native" or "duplicate-location" => Ok("""{"products":{"alpha":{"tagPrefix":"alpha-native-v"}}}"""),
                "duplicate-products" => Ok("""{"products":{},"products":{"alpha":{"tagPrefix":"alpha-native-v"}}}"""),
                "duplicate-prefix" => Ok("""{"products":{"alpha":{"tagPrefix":"alpha-v","tagPrefix":"alpha-native-v"}}}"""),
                "missing" => Ok("""{"products":{"beta":{"tagPrefix":"beta-v"}}}"""),
                _ => Status(HttpStatusCode.ServiceUnavailable),
            },
            "/repos/acme/hubrepo/releases" => Ok($$"""
              [
                {"tag_name":"alpha-v1.8.3"},
                {"tag_name":"alpha-native-v2.0.0-beta.75","draft":true},
                {"tag_name":"beta-v1.0.0"},
                {"tag_name":"alpha-native-v2.0.0-beta.74","prerelease":true,"assets":[
                  {"name":"Alpha-Native-2.0.0-beta.74-Android.apk","size":48256000,"digest":"sha256:{{digest}}",
                   "browser_download_url":"https://github.com/acme/hubrepo/releases/download/alpha-native-v2.0.0-beta.74/Alpha-Native-2.0.0-beta.74-Android.apk"}]}
              ]
              """),
            _ => Status(HttpStatusCode.NotFound),
        };
        var (loader, transport) = Make(r => RouteLibrary(r, publicationSource));
        var snapshot = await loader.LoadLibraryAsync(T);
        var line = Assert.Single(Assert.Single(HubScreenBuilder.BuildLibrary(snapshot).Sections).Lines);
        var history = ReleaseHistoryBuilder.Build(snapshot, "alpha");
        var choices = ArtifactCatalog.Choices(snapshot);
        if (publicationSource != "native")
        {
            Assert.Equal("Catálogo indisponível.", line.Detail);
            Assert.Equal(ReleaseHistoryState.Unavailable, history.State);
            Assert.Empty(choices);
            Assert.DoesNotContain(transport.Urls, url => url.Contains("/repos/acme/hubrepo/releases"));
            var previous = await Make(r => RouteLibrary(r, "native")).Item1.LoadLibraryAsync(T);
            var cached = SnapshotCache.Serialize(previous);
            var fallback = SnapshotPolicy.Choose(snapshot, cached);
            Assert.Null(fallback.ToCache);
            Assert.Equal(ReleaseHistoryState.Unavailable, ReleaseHistoryBuilder.Build(fallback.Show, "alpha").State);
            Assert.Equal("2.0.0-beta.74",
                Assert.Single(ReleaseHistoryBuilder.Build(SnapshotCache.Load(cached), "alpha").Releases).Version);
            return;
        }

        Assert.Contains("alpha-native-v2.0.0-beta.74", line.Detail);
        Assert.Equal("2.0.0-beta.74", Assert.Single(history.Releases).Version);
        var choice = Assert.Single(choices);
        Assert.Equal("alpha-native-v2.0.0-beta.74", choice.Tag);
        Assert.Null(ArtifactDownloader.Ineligible(choice));
        Assert.False(InstallationPolicy.Evaluate(null, choice, null, null, explicitConsent: true).Allowed);
    }

    [Theory]
    [InlineData("alpha-native", "alpha-native-v", "alpha-native-v")]
    [InlineData("alpha-v-native", "alpha-v", "alpha-v-native-v")]
    public async Task LibraryRefusesOneTagNamespaceForMultipleProducts(string otherId, string firstPrefix, string otherPrefix)
    {
        var (loader, transport) = Make(r => r.RequestUri!.AbsolutePath switch
        {
            "/acme/hubrepo/main/ecosystem.json" => Ok($$"""
                {"components":{
                    "alpha":{"type":"product","status":"active","name":"Alpha"},
                    "{{otherId}}":{"type":"product","status":"active","name":"Other"},
                    "gamma":{"type":"product","status":"active","name":"Gamma","source":{"repository":"https://github.com/acme/gamma"} }
                } }
                """),
            "/acme/hubrepo/main/docs/distribution/current.profile.json" => Ok($$"""
                {"status":"current","entries":[
                    {"component":"alpha","channels":[{"kind":"github-release","role":"primary","locationFrom":"ecosystem.repository"}]},
                    {"component":"{{otherId}}","channels":[{"kind":"github-release","role":"primary","locationFrom":"ecosystem.repository"}]},
                    {"component":"gamma","channels":[{"kind":"github-release","role":"primary","locationFrom":"source.repository"}]}
                ]}
                """),
            "/acme/hubrepo/main/docs/distribution/automatic-releases.json" => Ok($$"""
                {"products":{
                    "alpha":{"tagPrefix":"{{firstPrefix}}"},
                    "{{otherId}}":{"tagPrefix":"{{otherPrefix}}"}
                } }
                """),
            "/repos/acme/hubrepo/releases" => Ok($$"""[{"tag_name":"{{otherPrefix}}1.0.0"}]"""),
            "/repos/acme/gamma/releases" => Ok("""[{"tag_name":"v1.0.0"}]"""),
            _ => Status(HttpStatusCode.NotFound),
        });

        var snapshot = await loader.LoadLibraryAsync(T);
        Assert.True(snapshot.DistributionProfileUnavailable);
        Assert.Equal(Availability.NotAvailable, snapshot.ReleaseChannels!["alpha"].Availability);
        Assert.Equal(Availability.NotAvailable, snapshot.ReleaseChannels[otherId].Availability);
        Assert.Equal(ReleaseHistoryState.Unavailable, ReleaseHistoryBuilder.Build(snapshot, "alpha").State);
        Assert.Equal(ReleaseHistoryState.Unavailable, ReleaseHistoryBuilder.Build(snapshot, otherId).State);
        Assert.Equal("v1.0.0", Assert.Single(snapshot.ProductReleases["gamma"].Value!).Tag);
        Assert.DoesNotContain(transport.Urls, url => url.Contains("/repos/acme/hubrepo/releases"));
        Assert.Contains(transport.Urls, url => url.Contains("/repos/acme/gamma/releases"));
    }

    [Fact]
    public async Task RefreshKeepsCachedHistoryOutOfTheResponseUsedForInstallationTrust()
    {
        var known = await Make().Item1.LoadLibraryAsync(T);
        var current = await Make(r => r.RequestUri!.AbsolutePath.EndsWith("alpha-origin/releases")
            ? Status(HttpStatusCode.ServiceUnavailable) : Route(r)).Item1.LoadLibraryAsync(T);

        var result = await SnapshotPolicy.LoadLibraryAsync(() => SnapshotCache.Serialize(known),
            _ => Task.FromResult(current), null, T);

        Assert.Same(current, result.Fresh);
        Assert.Equal(Availability.NotAvailable, result.Fresh!.ProductReleases["alpha"].Availability);
        Assert.Equal(Availability.Stale, result.Choice.Show!.ProductReleases["alpha"].Availability);
    }

    [Fact]
    public async Task LibraryUsesCacheOnlyAsLastKnownWhenCurrentReleasesCannotBeRead()
    {
        var known = await Make().Item1.LoadLibraryAsync(T);
        var current = await Make(r => r.RequestUri!.AbsolutePath.EndsWith("alpha-origin/releases")
            ? Status(HttpStatusCode.ServiceUnavailable) : Route(r)).Item1.LoadLibraryAsync(T);
        var choice = SnapshotPolicy.Choose(current, SnapshotCache.Serialize(known));

        Assert.Equal(Availability.Stale, choice.Show!.ProductReleases["alpha"].Availability);
        var library = HubScreenBuilder.BuildLibrary(choice.Show);
        var section = Assert.Single(library.Sections);
        Assert.Equal("Biblioteca", section.Title);
        var alpha = Assert.Single(section.Lines, l => l.ProductId == "alpha");
        Assert.Contains("v1.2.3", alpha.Detail);
        Assert.Contains("último estado conhecido", alpha.Detail);
        var beta = Assert.Single(section.Lines, l => l.ProductId == "beta");
        Assert.Equal("Catálogo indisponível.", beta.Detail);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CurrentProfileReadFailureLeavesTheLastGoodCacheIntactWithoutAssumingAChannel(bool malformed)
    {
        var known = await Make().Item1.LoadLibraryAsync(T);
        var cached = SnapshotCache.Serialize(known);
        var current = await Make(r => r.RequestUri!.AbsolutePath.EndsWith(DistributionReader.ProfilePath)
            ? malformed ? Ok("{") : Status(HttpStatusCode.ServiceUnavailable) : Route(r)).Item1.LoadLibraryAsync(T);
        var choice = SnapshotPolicy.Choose(current, cached);

        Assert.Null(choice.ToCache);
        Assert.NotNull(choice.Show);
        Assert.False(choice.Show.Stale);
        Assert.Equal(Availability.NotAvailable, choice.Show.ProductReleases["alpha"].Availability);
        Assert.Empty(ArtifactCatalog.Choices(choice.Show));
        var alpha = Assert.Single(Assert.Single(HubScreenBuilder.BuildLibrary(choice.Show).Sections).Lines, l => l.ProductId == "alpha");
        Assert.Equal("Catálogo indisponível.", alpha.Detail);
        Assert.Equal("v1.2.3", Assert.Single(SnapshotCache.Load(cached)!.ProductReleases["alpha"].Value!).Tag);
    }

    [Fact]
    public async Task ValidCurrentProfileWithNoChannelReplacesOldCatalogWithoutReusingIt()
    {
        var previous = await Make().Item1.LoadLibraryAsync(T);
        var current = await Make(r => r.RequestUri!.AbsolutePath.EndsWith(DistributionReader.ProfilePath)
            ? Ok("""{"status":"current","entries":[]}""") : Route(r)).Item1.LoadLibraryAsync(T);
        var decision = SnapshotPolicy.Choose(current, SnapshotCache.Serialize(previous));

        Assert.NotNull(decision.ToCache);
        Assert.Null(SnapshotCache.Load(decision.ToCache)!.ReleaseChannels!["alpha"].Value);
        Assert.Empty(ArtifactCatalog.Choices(decision.Show));
    }

    [Fact]
    public async Task LibraryNeverExposesDevelopmentTimelineOrSourceVersionEvenFromOldCache()
    {
        var old = await Make().Item1.LoadAsync(T);
        Assert.NotEmpty(old.Timeline.Now);
        var cached = SnapshotCache.Load(SnapshotCache.Serialize(old));
        var library = HubScreenBuilder.BuildLibrary(cached);
        var section = Assert.Single(library.Sections);
        Assert.Equal("Biblioteca", section.Title);
        Assert.All(section.Lines, line => Assert.DoesNotContain("active", line.Text));
        Assert.DoesNotContain(section.Lines, line => line.Text.Contains("4.5.6"));
        Assert.NotNull(library.Banner);
    }

    [Fact]
    public async Task CachedReleaseAndCurrentLocalInstallationAreReportedSeparately()
    {
        var live = await Make().Item1.LoadLibraryAsync(T);
        var cached = SnapshotCache.Load(SnapshotCache.Serialize(live));
        var screen = HubScreenBuilder.BuildLibrary(cached, id => id == "alpha"
            ? new InstalledObservation(InstalledObservationState.Verified, "0.9", 9)
            : new InstalledObservation(InstalledObservationState.NotFoundOrHidden));
        Assert.Equal(HubScreenBuilder.StaleBanner, screen.Banner);
        var lines = Assert.Single(screen.Sections).Lines;
        var alpha = Assert.Single(lines, x => x.ProductId == "alpha");
        Assert.Contains("v1.2.3", alpha.Detail);
        Assert.Contains("último estado conhecido", alpha.Detail);
        Assert.Contains("Instalado: 0.9", alpha.Detail);
        var beta = Assert.Single(lines, x => x.ProductId == "beta");
        Assert.Contains("Não encontrado ou não visível no Android", beta.Detail);
        Assert.DoesNotContain("Instalado:", beta.Detail);
    }

    [Fact]
    public async Task TheReleaseHistoryTracksTheSameCurrentObservationAsTheLibrary()
    {
        var snapshot = await Make().Item1.LoadLibraryAsync(T);
        var local = new InstalledObservation(InstalledObservationState.Verified, "1.0.0", 1);
        var library = HubScreenBuilder.BuildLibrary(snapshot, _ => local);
        var line = Assert.Single(Assert.Single(library.Sections).Lines, x => x.ProductId == "alpha");
        var history = ReleaseHistoryBuilder.Build(snapshot, "alpha", local.AsHistoryVersion());

        Assert.Contains(local.StatusText, line.Detail);
        Assert.Equal(local.StatusText, history.InstalledVersion.Note);
        Assert.Equal("1.0.0", history.InstalledVersion.Value);
        Assert.True(history.Changes.Comparable);

        var unverified = new InstalledObservation(InstalledObservationState.Unverified);
        var after = ReleaseHistoryBuilder.Build(snapshot, "alpha", unverified.AsHistoryVersion());
        Assert.Equal("Instalação não verificada.", after.InstalledVersion.Note);
        Assert.Null(after.InstalledVersion.Value);
        Assert.False(after.Changes.Comparable);
    }

    [Fact]
    public async Task ReadsOnlyJsonFilesOfTheHandoffsFolderAndNeverWrites()
    {
        var (loader, fake) = Make();
        await loader.LoadAsync(T);
        Assert.Contains(fake.Urls, u => u.EndsWith("/handoffs/HO-1.json"));
        Assert.DoesNotContain(fake.Urls, u => u.Contains("LEIA.md") || u.Contains("pasta"));
        Assert.All(fake.Urls, u => Assert.True(u.StartsWith("https://raw.githubusercontent.com/") || u.StartsWith("https://api.github.com/")));
    }

    [Fact]
    public async Task EverythingDownDegradesToNotesNotExceptions()
    {
        var s = await Make(_ => throw new HttpRequestException("sem rede")).Item1.LoadAsync(T);
        Assert.Empty(s.Products);
        Assert.Empty(s.Timeline.Past); Assert.Empty(s.Timeline.Next);
        Assert.Contains(s.Timeline.Notes, n => n.Contains("ecosystem.json indisponível") && n.Contains("falha de rede"));
        Assert.Contains(s.Timeline.Notes, n => n.Contains("ROADMAP.md indisponível"));
        Assert.Contains(s.Timeline.Notes, n => n.Contains("decisions.json indisponível"));
        Assert.Contains(s.Timeline.Notes, n => n.Contains("PRs indisponível"));
    }

    [Fact]
    public async Task ApiRateLimitOnlyHidesWhatNeedsTheApi()
    {
        // Sem token a API pública responde 403 ao exceder o limite; os arquivos (raw) continuam acessíveis.
        var s = await Make(r => r.RequestUri!.Host == "api.github.com" ? Status(HttpStatusCode.Forbidden) : Route(r)).Item1.LoadAsync(T);
        Assert.Equal(["alpha", "beta"], s.Products.Select(p => p.Id));
        Assert.Contains(s.Timeline.Past, e => e.Id == "P1-1");
        Assert.DoesNotContain(s.Timeline.Now, e => e.Kind == EntryKind.HumanValidation);                       // sem a lista de handoffs
        Assert.Contains(s.Timeline.Notes, n => n.Contains("lista de handoffs indisponível") && n.Contains("HTTP 403"));
        Assert.Contains(s.Timeline.Notes, n => n.Contains("PRs indisponível") && n.Contains("HTTP 403"));
    }

    [Fact]
    public async Task AMissingHandoffIsReportedNotHidden()
    {
        var s = await Make(r => r.RequestUri!.AbsolutePath.EndsWith("HO-2.json") ? Status(HttpStatusCode.InternalServerError) : Route(r)).Item1.LoadAsync(T);
        Assert.Contains(s.Timeline.Notes, n => n.Contains("1 handoff(s) indisponível"));
        Assert.Contains(s.Timeline.Past, e => e.Id == "HO-1");
    }

    [Fact]
    public async Task CallerCancellationIsNotSwallowed()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Make().Item1.LoadAsync(cts.Token));
    }

    [Fact]
    public async Task DeclaredPublicUrlChannelUsesMonorepoTagsAndReusesItsRead()
    {
        var eco = Eco.Replace("\"name\": \"Alpha\"", "\"publicUrl\":\"https://github.com/acme/hubrepo/releases\",\"name\": \"Alpha\"");
        var (loader, fake) = Make(r => r.RequestUri!.AbsolutePath switch
        {
            "/acme/hubrepo/main/ecosystem.json" => Ok(eco),
            "/acme/hubrepo/main/docs/distribution/current.profile.json" => Ok(Profile.Replace("source.repository", "publicUrl")),
            "/repos/acme/hubrepo/releases" => Ok("""
            [{"tag_name":"beta-v99","published_at":"2026-10-03T12:00:00Z"},
             {"tag_name":"alpha-v1","published_at":"2026-10-01T12:00:00Z"},
             {"tag_name":"alpha-v3","draft":true,"published_at":"2026-10-04T12:00:00Z"},
             {"tag_name":"alpha-v2","prerelease":true,"published_at":"2026-10-02T12:00:00Z"}]
            """),
            _ => Route(r),
        });
        var s = await loader.LoadAsync(T);
        Assert.Equal(["alpha-v2", "alpha-v1"], s.ProductReleases["alpha"].Value!.Select(x => x.Tag));
        Assert.Equal("alpha-v", s.ReleaseChannels!["alpha"].Value!.TagPrefix);
        Assert.Single(fake.Urls, u => new Uri(u).AbsolutePath == "/repos/acme/hubrepo/releases");
        Assert.DoesNotContain(fake.Urls, u => u.Contains("/repos/acme/alpha-origin/releases"));
    }

    [Fact]
    public async Task MissingProfileDoesNotGuessAChannelFromTheOrigin()
    {
        var (loader, fake) = Make(r => r.RequestUri!.AbsolutePath.EndsWith(DistributionReader.ProfilePath)
            ? Status(HttpStatusCode.NotFound) : Route(r));
        var s = await loader.LoadAsync(T);
        Assert.Equal(Availability.NotAvailable, s.ProductReleases["alpha"].Availability);
        Assert.Contains("HTTP 404", s.ProductReleases["alpha"].Note);
        Assert.DoesNotContain(fake.Urls, u => u.Contains("/repos/acme/alpha-origin/releases"));
        Assert.Contains(s.Timeline.Notes, n => n.Contains("perfil de distribuição indisponível"));
    }

    [Fact]
    public async Task CacheRoundTripComesBackStaleWithTheSameContent()
    {
        var live = await Make().Item1.LoadAsync(T);
        var cached = SnapshotCache.Load(SnapshotCache.Serialize(live));

        Assert.NotNull(cached);
        Assert.True(cached!.Stale);
        Assert.Equal(live.Products.Select(p => p.Id), cached.Products.Select(p => p.Id));
        Assert.All(cached.Products, p => Assert.Equal(Availability.Stale, p.Name.Availability));
        Assert.Equal(live.Timeline.Past.Select(e => e.Id), cached.Timeline.Past.Select(e => e.Id));
        Assert.Equal(live.Timeline.Now.Select(e => e.Kind), cached.Timeline.Now.Select(e => e.Kind));
        Assert.Equal(live.Timeline.Notes, cached.Timeline.Notes);
        Assert.Equal("v1.2.3", cached.ProductReleases["alpha"].Value!.Single().Tag);
        Assert.Equal(Availability.Stale, cached.ProductReleases["alpha"].Availability);
        Assert.Equal(Availability.Stale, cached.ReleaseChannels!["alpha"].Availability);
    }

    [Theory]
    [InlineData("product")]
    [InlineData("name")]
    [InlineData("id")]
    [InlineData("channel")]
    [InlineData("history")]
    [InlineData("release")]
    [InlineData("tag")]
    [InlineData("asset")]
    [InlineData("timeline")]
    public async Task InvalidNestedCacheCannotBlockStartupOrFreshCatalog(string field)
    {
        var live = await Make().Item1.LoadAsync(T);
        var node = System.Text.Json.Nodes.JsonNode.Parse(SnapshotCache.Serialize(live))!;
        var products = node["Products"]!;
        var history = node["ProductReleases"]!;
        var releases = history["alpha"]!["Value"]!;
        switch (field)
        {
            case "product": products[0] = null; break;
            case "name": products[0]!.AsObject().Remove("Name"); break;
            case "id": products[0]!["Id"] = null; break;
            case "channel": node["ReleaseChannels"]!["alpha"] = null; break;
            case "history": history["alpha"] = null; break;
            case "release": releases[0] = null; break;
            case "tag": releases[0]!["Tag"] = null; break;
            case "asset": releases[0]!["Artifacts"] = System.Text.Json.Nodes.JsonNode.Parse("[null]"); break;
            case "timeline": node["Timeline"]!["Past"] = null; break;
        }
        var broken = node.ToJsonString();
        Assert.Null(SnapshotPolicy.Choose(null, broken).Show);
        var refreshed = SnapshotPolicy.Choose(live, broken);
        Assert.Same(live, refreshed.Show);
        Assert.NotNull(SnapshotCache.Load(refreshed.ToCache));
    }

    [Fact]
    public async Task Phase3CacheWithoutChannelOrArtifactFieldsStillLoads()
    {
        var live = await Make().Item1.LoadAsync(T);
        var n = System.Text.Json.Nodes.JsonNode.Parse(SnapshotCache.Serialize(live))!;
        n.AsObject().Remove("ReleaseChannels");
        foreach (var r in n["ProductReleases"]!["alpha"]!["Value"]!.AsArray())
        { r!.AsObject().Remove("Artifacts"); r.AsObject().Remove("ArtifactNote"); }
        var cached = SnapshotCache.Load(n.ToJsonString());
        Assert.NotNull(cached);
        Assert.True(cached.Stale);
        Assert.Null(cached.ReleaseChannels);
        Assert.Null(cached.ProductReleases["alpha"].Value!.Single().Artifacts);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{ quebrado")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("null")]
    public void BrokenOrEmptyCacheMeansNoPreviousState(string? cached) => Assert.Null(SnapshotCache.Load(cached));

    [Fact]
    public async Task FileSourceReadsRawTextAndListsOnlyFiles()
    {
        var files = new RepositoryFileSource(new HttpClient(new Fake(Route)), new RepositoryRef("acme", "hubrepo"));
        var text = await files.ReadTextAsync("ROADMAP.md", T);
        Assert.Equal(Roadmap, text.Value);
        Assert.Equal("https://raw.githubusercontent.com/acme/hubrepo/main/ROADMAP.md", text.Source);

        var list = await files.ListFilesAsync("docs/governance/handoffs", T);
        Assert.Equal(["HO-1.json", "HO-2.json", "LEIA.md"], list.Value);

        var missing = await files.ReadTextAsync("nao-existe.md", T);
        Assert.Equal("HTTP 404", missing.Note);
        Assert.Equal(Availability.NotAvailable, missing.Availability);
    }

    [Fact]
    public void VersionFilesListsTheAuthorityFilesOfProductsExceptTheHub()
    {
        Assert.Equal(["apps/alpha/VERSION", "apps/beta/package.json"], EcosystemReader.VersionFiles(Eco));
        Assert.Empty(EcosystemReader.VersionFiles("não é json"));
        Assert.Empty(EcosystemReader.VersionFiles("[]"));
    }
}
