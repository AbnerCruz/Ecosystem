using Hub.Core;
using System.Security.Cryptography;
using System.Text.Json;

namespace Hub.Tests;

public sealed class InstallationPolicyTests
{
    static readonly string Cert = new('A', 64);
    static readonly byte[] Bytes = Enumerable.Range(0, 160000).Select(i => (byte)(i % 251)).ToArray();
    static readonly string Hash = Convert.ToHexString(SHA256.HashData(Bytes));
    static AndroidProductTrust Trust
    {
        get
        {
            var t = new AndroidProductTrust("alpha", "io.alpha.app", "acme/catalog", "alpha-v", Cert, "DEC-0040", "", "apps/alpha/build", true);
            return t with { ApprovalOption = InstallationPolicy.ApprovalOptionFor(t) };
        }
    }
    static ArtifactChoice Choice => new("alpha", "Alpha", new(new("acme", "catalog"), "https://github.com/acme/catalog/releases", "alpha-v"), "alpha-v2",
        new("alpha.apk", "https://github.com/acme/catalog/releases/download/alpha-v2/alpha.apk", Bytes.Length, Hash), false);
    static AndroidPackageEvidence Package(long version = 20) => new("io.alpha.app", version, "2.0", [Cert]);
    static string Decisions(string status = "decided", string? option = null, string? record = null) => JsonSerializer.Serialize(new
    {
        decisions = new[] { new { id = "DEC-0040", status, record = record ?? "docs/governance/responses/DEC-0040.md",
            decision = "Alternativa A — " + (option ?? Trust.ApprovalOption) + " (escolhida pelo proprietário pelo portal; Issue https://github.com/acme/catalog/issues/1)." } }
    });

    [Fact] public void Published_metadata_matches_the_runtime_approval_binding()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "ecosystem.json"))) root = root.Parent;
        Assert.NotNull(root);
        var candidates = JsonSerializer.Deserialize<AndroidProductTrust[]>(File.ReadAllText(Path.Combine(root.FullName, "docs/architecture/hub-android-products.json")));
        Assert.NotNull(candidates);
        Assert.NotEmpty(candidates);
        foreach (var t in candidates)
        {
            Assert.Equal(InstallationPolicy.ApprovalOptionFor(t), t.ApprovalOption);
            Assert.True(File.Exists(Path.Combine(root.FullName, t.IdentitySource)));
        }
    }
    [Fact] public void Library_local_status_requires_current_trust_and_actual_package_evidence()
    {
        Assert.Equal(new(InstalledObservationState.Unverified), InstallationPolicy.ObserveInstalled(null, Package()));
        Assert.Equal(new(InstalledObservationState.NotFoundOrHidden), InstallationPolicy.ObserveInstalled(Trust, null));
        Assert.Equal(new(InstalledObservationState.Untrusted),
            InstallationPolicy.ObserveInstalled(Trust, Package() with { CurrentSigners = [] }));
        Assert.Equal(new(InstalledObservationState.Verified, "2.0", 20), InstallationPolicy.ObserveInstalled(Trust, Package()));
        Assert.Equal(new(InstalledObservationState.Verified, null, 20),
            InstallationPolicy.ObserveInstalled(Trust, Package() with { VersionName = null }));
    }

    [Fact] public void InstallerAndHistoryDoNotConfirmAnUntrustedPackageOrItsVersion()
    {
        var differentSigner = Package() with { CurrentSigners = [], VersionName = "não-confirmada" };
        var current = InstallationPolicy.ObserveInstalled(Trust, differentSigner);
        var historyVersion = current.AsHistoryVersion();

        Assert.Equal("Conferir pacote", current.ActionText);
        Assert.Equal("Pacote encontrado; identidade não confirmada.", current.StatusText);
        Assert.Equal(current.StatusText, historyVersion.Note);
        Assert.Equal(Availability.NotAvailable, historyVersion.Availability);
        Assert.Null(historyVersion.Value);
        Assert.DoesNotContain("não-confirmada", historyVersion.Note);

        var unnamed = InstallationPolicy.ObserveInstalled(Trust, Package() with { VersionName = null });
        Assert.Equal("Atualizar", unnamed.ActionText);
        Assert.Equal("Instalado. Versão não informada.", unnamed.AsHistoryVersion().Note);
        Assert.Null(unnamed.AsHistoryVersion().Value);
    }

    static readonly IReadOnlySet<string> Visible = new HashSet<string> { "io.alpha.app" };
    static Datum<string> Catalog(params AndroidProductTrust[] values) => Datum<string>.From(JsonSerializer.Serialize(values), "catalog");
    static Datum<string> Decision => Datum<string>.From(Decisions(), "decisions");

    static Datum<string> DecisionFor(AndroidProductTrust trust) => Datum<string>.From(JsonSerializer.Serialize(new
    {
        decisions = new[] { new { id = trust.ApprovalDecision, status = "decided",
            record = $"docs/governance/responses/{trust.ApprovalDecision}.md",
            decision = "Alternativa A — " + trust.ApprovalOption
                + " (escolhida pelo proprietário pelo portal; Issue https://github.com/acme/catalog/issues/1)." } }
    }), "decisions");

    static HubSnapshot CurrentLibrary(ReleaseChannel? channel = null)
    {
        var missing = Datum<string>.Missing("ecosystem.json");
        var product = new ProductSummary("alpha", Datum<string>.From("Alpha", "ecosystem.json"),
            Datum<string>.From("product", "ecosystem.json"), Datum<string>.From("active", "ecosystem.json"),
            missing, missing, missing);
        return new HubSnapshot([product], new PastNowNext([], [], []),
            new Dictionary<string, Datum<IReadOnlyList<ReleaseInfo>>> { ["alpha"] = Datum<IReadOnlyList<ReleaseInfo>>.From([], "releases") },
            Stale: false, new Dictionary<string, Datum<ReleaseChannel>>
            { ["alpha"] = Datum<ReleaseChannel>.From(channel ?? Choice.Channel, DistributionReader.ProfilePath) });
    }

    static HubSnapshot CurrentLibraryWith(params ArtifactChoice[] choices)
    {
        var first = choices[0];
        var missing = Datum<string>.Missing("ecosystem.json");
        var product = new ProductSummary(first.ProductId, Datum<string>.From(first.ProductName, "ecosystem.json"),
            Datum<string>.From("product", "ecosystem.json"), Datum<string>.From("active", "ecosystem.json"),
            missing, missing, missing);
        var releases = choices.Select(c => new ReleaseInfo(c.Tag, null, true, "2026-12-21", "release", 1, [c.Asset])).ToArray();
        return new HubSnapshot([product], new PastNowNext([], [], []),
            new Dictionary<string, Datum<IReadOnlyList<ReleaseInfo>>>
            { [first.ProductId] = Datum<IReadOnlyList<ReleaseInfo>>.From(releases, "api") },
            Stale: false, new Dictionary<string, Datum<ReleaseChannel>>
            { [first.ProductId] = Datum<ReleaseChannel>.From(first.Channel, "automatic-releases") });
    }

    [Fact]
    public void ActionRevalidationUsesTheSameNativeNamespaceAndExactSelectionAsTheLibrary()
    {
        var native = Trust with { TagPrefix = "alpha-native-v", ApprovalOption = "" };
        native = native with { ApprovalOption = InstallationPolicy.ApprovalOptionFor(native) };
        var selected = Choice with
        {
            Channel = Choice.Channel with { TagPrefix = native.TagPrefix },
            Tag = "alpha-native-v2",
            Asset = Choice.Asset with
            {
                Url = "https://github.com/acme/catalog/releases/download/alpha-native-v2/alpha.apk"
            }
        };
        var current = CurrentLibraryWith(selected);

        var approved = LibraryInstallationBinding.ResolveForAction(current, Catalog(native),
            DecisionFor(native), Visible, selected);

        Assert.Equal(native, approved);
        Assert.True(InstallationPolicy.Evaluate(approved, selected, Package(), null, explicitConsent: true).Allowed);
        Assert.False(InstallationPolicy.Evaluate(approved, selected,
            Package() with { CurrentSigners = [new string('B', 64)] }, null, explicitConsent: true).Allowed);

        var reconstructedLegacy = selected with
        {
            Channel = selected.Channel with { TagPrefix = "alpha-v" },
            Tag = "alpha-v2",
            Asset = selected.Asset with { Url = "https://github.com/acme/catalog/releases/download/alpha-v2/alpha.apk" }
        };
        Assert.Null(LibraryInstallationBinding.ResolveForAction(current, Catalog(native),
            DecisionFor(native), Visible, reconstructedLegacy));
    }

    [Fact]
    public void ActionRevalidationDeniesStaleChangedDuplicatedOrUnapprovedSelection()
    {
        var current = CurrentLibraryWith(Choice);
        Assert.Null(LibraryInstallationBinding.ResolveForAction(current with { Stale = true }, Catalog(Trust), Decision, Visible, Choice));
        Assert.Null(LibraryInstallationBinding.ResolveForAction(current, Catalog(Trust), Decision, Visible,
            Choice with { Asset = Choice.Asset with { Sha256 = new string('B', 64) } }));
        Assert.Null(LibraryInstallationBinding.ResolveForAction(CurrentLibraryWith(Choice, Choice), Catalog(Trust), Decision, Visible, Choice));
        Assert.Null(LibraryInstallationBinding.ResolveForAction(current, Catalog(Trust),
            Datum<string>.From(Decisions("pending"), "decisions"), Visible, Choice));
        Assert.Null(LibraryInstallationBinding.ResolveForAction(current, Catalog(Trust with { TagPrefix = "other-v" }), Decision, Visible, Choice));
    }

    [Fact] public void IndependentlyApprovedPackageIsObservedWithoutAnApkChoice()
    {
        var snapshot = CurrentLibrary();
        var choices = ArtifactCatalog.Choices(snapshot);
        Assert.Empty(choices);
        var binding = Assert.Single(LibraryInstallationBinding.Resolve(snapshot, Catalog(Trust), Decision, Visible, choices)).Value;
        Assert.Equal(new InstalledObservation(InstalledObservationState.Verified, "2.0", 20),
            binding.Observe(packageId => { Assert.Equal(Trust.PackageId, packageId); return Package(); }));
        Assert.Equal(InstalledObservationState.NotFoundOrHidden, binding.Observe(_ => null).State);
        Assert.Equal(InstalledObservationState.Untrusted, binding.Observe(_ => Package() with { CurrentSigners = [] }).State);
        Assert.Empty(ArtifactCatalog.Choices(snapshot));
    }

    [Fact] public void UnusableOrStaleApkDoesNotDefineLocalPresence()
    {
        var snapshot = CurrentLibrary();
        Assert.Empty(LibraryInstallationBinding.Resolve(snapshot, Catalog(Trust), Decision, Visible, [Choice]));
        Assert.Single(LibraryInstallationBinding.Resolve(snapshot, Catalog(Trust), Decision, Visible,
            [Choice with { Asset = Choice.Asset with { Sha256 = null } }]));
        Assert.Single(LibraryInstallationBinding.Resolve(snapshot, Catalog(Trust), Decision, Visible, [Choice with { Stale = true }]));
    }

    [Fact] public void OfflineAmbiguousOrRevokedSourcesNeverPermitAPackageLookup()
    {
        var live = CurrentLibrary();
        var catalog = Catalog(Trust);
        var staleChannel = live with { ReleaseChannels = live.ReleaseChannels!.ToDictionary(x => x.Key, x => x.Value.AsStale()) };
        var cached = SnapshotCache.Load(SnapshotCache.Serialize(live));
        Assert.True(cached!.Stale);
        Assert.Empty(LibraryInstallationBinding.Resolve(cached, catalog, Decision, Visible, []));
        Assert.Empty(LibraryInstallationBinding.Resolve(live with { DistributionProfileUnavailable = true }, catalog, Decision, Visible, []));
        Assert.Empty(LibraryInstallationBinding.Resolve(staleChannel, catalog, Decision, Visible, []));
        Assert.Empty(LibraryInstallationBinding.Resolve(live, catalog.AsStale(), Decision, Visible, []));
        Assert.Empty(LibraryInstallationBinding.Resolve(live, catalog, Decision.AsStale(), Visible, []));
        Assert.Empty(LibraryInstallationBinding.Resolve(live, catalog, Datum<string>.Missing("decisions"), Visible, []));
        Assert.Empty(LibraryInstallationBinding.Resolve(live, catalog, Datum<string>.From(Decisions("pending"), "decisions"), Visible, []));
        Assert.Empty(LibraryInstallationBinding.Resolve(live, Catalog(Trust, Trust), Decision, Visible, []));
        Assert.Empty(LibraryInstallationBinding.Resolve(live, Datum<string>.From("[null,{}]", "catalog"), Decision, Visible, []));
    }

    [Fact] public void ReadOnlyObservationRequiresExistingVisibilityAndExactCurrentChannelBinding()
    {
        Assert.Empty(LibraryInstallationBinding.Resolve(CurrentLibrary(), Catalog(Trust), Decision, new HashSet<string>(), []));
        Assert.Empty(LibraryInstallationBinding.Resolve(CurrentLibrary(Choice.Channel with { TagPrefix = "beta-v" }), Catalog(Trust), Decision, Visible, []));
        Assert.Empty(LibraryInstallationBinding.Resolve(CurrentLibrary(Choice.Channel with { Repository = new("another", "catalog") }), Catalog(Trust), Decision, Visible, []));
        Assert.Empty(LibraryInstallationBinding.Resolve(CurrentLibrary() with { Products = [] }, Catalog(Trust), Decision, Visible, []));
    }

    [Fact] public void Exact_current_canonical_approval_is_required()
    {
        Assert.Equal(Trust, InstallationPolicy.Approved(Trust, Datum<string>.From(Decisions(), "decisions")));
        Assert.Null(InstallationPolicy.Approved(Trust, Datum<string>.From(Decisions(), "decisions").AsStale()));
        Assert.Null(InstallationPolicy.Approved(Trust, Datum<string>.Missing("decisions")));
    }
    [Theory] [InlineData("pending")] [InlineData("withdrawn")] [InlineData("bad")]
    public void Pending_or_revoked_is_not_permission(string state) => Assert.Null(InstallationPolicy.Approved(Trust, Datum<string>.From(Decisions(state), "decisions")));
    [Theory] [InlineData("")] [InlineData("{}")] [InlineData("[]")] [InlineData("{broken")]
    public void Malformed_approval_denies(string json) => Assert.Null(InstallationPolicy.Approved(Trust, Datum<string>.From(json, "decisions")));
    [Fact] public void Approval_cannot_be_reused_for_other_package_certificate_channel_or_option()
    {
        var source = Datum<string>.From(Decisions(), "decisions");
        Assert.Null(InstallationPolicy.Approved(Trust with { PackageId = "io.other.app" }, source));
        Assert.Null(InstallationPolicy.Approved(Trust with { CertificateSha256 = new('B',64) }, source));
        Assert.Null(InstallationPolicy.Approved(Trust with { Repository = "other/catalog" }, source));
        Assert.Null(InstallationPolicy.Approved(Trust with { TagPrefix = "beta-v" }, source));
        Assert.Null(InstallationPolicy.Approved(Trust, Datum<string>.From(Decisions(option: "B — Adiar"), "decisions")));
        Assert.Null(InstallationPolicy.Approved(Trust, Datum<string>.From(Decisions(record: "unrelated.md"), "decisions")));
    }
    [Fact] public void Approval_binds_public_key_warning_identity_source_and_product_identity()
    {
        var source = Datum<string>.From(Decisions(), "decisions");
        Assert.Null(InstallationPolicy.Approved(Trust with { PublicDevelopmentKey = false }, source));
        Assert.Null(InstallationPolicy.Approved(Trust with { IdentitySource = "another/build" }, source));
        Assert.Null(InstallationPolicy.Approved(Trust with { ProductId = "beta" }, source));
    }
    [Fact] public void Ambiguous_decision_denies()
    {
        using var doc = JsonDocument.Parse(Decisions());
        var one = doc.RootElement.GetProperty("decisions")[0].GetRawText();
        Assert.Null(InstallationPolicy.Approved(Trust, Datum<string>.From("{\"decisions\":["+one+","+one+"]}","decisions")));
    }
    [Fact] public void First_install_and_monotonic_update_allowed()
    {
        Assert.True(InstallationPolicy.Evaluate(Trust, Choice, Package(), null, true).Allowed);
        Assert.True(InstallationPolicy.Evaluate(Trust, Choice, Package(), Package(19), true).Allowed);
    }
    [Fact] public void Missing_trust_and_consent_deny()
    {
        Assert.False(InstallationPolicy.Evaluate(null, Choice, Package(), null, true).Allowed);
        Assert.False(InstallationPolicy.Evaluate(Trust, Choice, Package(), null, false).Allowed);
    }
    [Fact] public void Wrong_product_repo_prefix_or_hash_denies()
    {
        Assert.False(InstallationPolicy.Evaluate(Trust, Choice with { ProductId="beta" }, Package(), null, true).Allowed);
        Assert.False(InstallationPolicy.Evaluate(Trust, Choice with { Channel=new(new("bad","repo"),"https://github.com/bad/repo/releases","alpha-v") }, Package(), null, true).Allowed);
        Assert.False(InstallationPolicy.Evaluate(Trust, Choice with { Channel=Choice.Channel with { TagPrefix="v" } }, Package(), null, true).Allowed);
        Assert.False(InstallationPolicy.Evaluate(Trust, Choice with { Asset=Choice.Asset with { Sha256=null } }, Package(), null, true).Allowed);
    }
    [Fact] public void Wrong_or_missing_apk_metadata_denies()
    {
        Assert.False(InstallationPolicy.Evaluate(Trust, Choice, null, null, true).Allowed);
        Assert.False(InstallationPolicy.Evaluate(Trust, Choice, Package() with { PackageId="io.other.app" }, null, true).Allowed);
        Assert.False(InstallationPolicy.Evaluate(Trust, Choice, Package(0), null, true).Allowed);
        Assert.False(InstallationPolicy.Evaluate(Trust, Choice, Package() with { CurrentSigners=[] }, null, true).Allowed);
        Assert.False(InstallationPolicy.Evaluate(Trust, Choice, Package() with { CurrentSigners=[new('B',64)] }, null, true).Allowed);
        Assert.False(InstallationPolicy.Evaluate(Trust, Choice, Package() with { CurrentSigners=[Cert,new('B',64)] }, null, true).Allowed);
    }
    [Theory] [InlineData(20)] [InlineData(21)]
    public void Same_version_or_downgrade_is_denied(long installed) => Assert.False(InstallationPolicy.Evaluate(Trust,Choice,Package(),Package(installed),true).Allowed);
    [Fact] public void Incompatible_installed_signer_is_never_removed_or_ignored() => Assert.False(InstallationPolicy.Evaluate(Trust, Choice, Package(), Package(19) with { CurrentSigners=[new('B',64)] }, true).Allowed);
    [Fact] public void Colon_separated_fingerprint_is_normalized() => Assert.True(InstallationPolicy.TrustedPackage(Trust,Package() with { CurrentSigners=[string.Join(":",Enumerable.Repeat("aa",32))] }));
    [Fact] public async Task Verified_copy_equals_exact_original_bytes()
    {
        using var input = new MemoryStream(Bytes); using var output = new MemoryStream();
        await InstallationPolicy.CopyVerifiedAsync(input,output,Bytes.Length,Hash,TestContext.Current.CancellationToken);
        Assert.Equal(Bytes,output.ToArray());
    }
    [Theory] [InlineData(-1)] [InlineData(1)]
    public async Task Changed_length_rejects(int difference)
    {
        using var input=new MemoryStream(Bytes);using var output=new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(()=>InstallationPolicy.CopyVerifiedAsync(input,output,Bytes.Length+difference,Hash,TestContext.Current.CancellationToken));
    }
    [Fact] public async Task Changed_bytes_reject_even_when_prior_download_was_verified()
    {
        var altered=Bytes.ToArray();altered[80000]^=1;
        using var input=new MemoryStream(altered);using var output=new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(()=>InstallationPolicy.CopyVerifiedAsync(input,output,Bytes.Length,Hash,TestContext.Current.CancellationToken));
    }
    [Fact] public async Task Cancellation_before_copy_writes_nothing()
    {
        using var ct=new CancellationTokenSource();ct.Cancel();using var input=new MemoryStream(Bytes);using var output=new MemoryStream();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>InstallationPolicy.CopyVerifiedAsync(input,output,Bytes.Length,Hash,ct.Token));Assert.Equal(0,output.Length);
    }
    [Fact] public void Old_duplicate_or_foreign_session_result_does_not_match_current_operation()
    {
        Assert.True(InstallationResultPolicy.Matches(1,"one",1,"one"));
        Assert.False(InstallationResultPolicy.Matches(2,"two",1,"one"));
        Assert.False(InstallationResultPolicy.Matches(1,"one",1,"two"));
        Assert.False(InstallationResultPolicy.Matches(-1,"one",-1,"one"));
        Assert.False(InstallationResultPolicy.Matches(1,"",1,""));
    }
    [Fact] public void Callback_success_is_not_proof_without_installed_package_evidence()
    {
        Assert.True(InstallationResultPolicy.Confirmed(Trust.PackageId,20,Cert,Package()));
        Assert.False(InstallationResultPolicy.Confirmed(Trust.PackageId,20,Cert,null));
        Assert.False(InstallationResultPolicy.Confirmed(Trust.PackageId,20,Cert,Package(19)));
        Assert.False(InstallationResultPolicy.Confirmed(Trust.PackageId,20,Cert,Package() with { PackageId="io.other.app" }));
        Assert.False(InstallationResultPolicy.Confirmed(Trust.PackageId,20,Cert,Package() with { CurrentSigners=[new('B',64)] }));
    }
}
