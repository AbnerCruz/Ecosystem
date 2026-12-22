using System.Text.Json;
using Lunet.Core;
using Lunet.Core.Rights;

namespace Lunet.Tests;

/// <summary>
/// LUN-R13 — versioned license vocabulary, publication policy, ledger evaluation.
/// Headless only — not DEVICE (ADD-0035).
/// </summary>
public sealed class StructuredLicenseTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lunet-r13-" + Guid.NewGuid().ToString("N"));
    private ProjectStore Projects => new(Path.Combine(_root, "projects"));
    private string LibraryRoot => Path.Combine(_root, "library");
    private ReusableAssetLibrary Library => new(LibraryRoot);

    public StructuredLicenseTests() => Directory.CreateDirectory(_root);

    public static TheoryData<string> VocabularyV1Ids { get; } = BuildVocabularyIds();

    private static TheoryData<string> BuildVocabularyIds()
    {
        var data = new TheoryData<string>();
        foreach (var entry in LicenseVocabulary.All)
            data.Add(entry.LicenseId);
        return data;
    }

    [Fact]
    public void VocabularyV1_ContainsRequiredCanonicalIds()
    {
        Assert.Equal(1, LicenseVocabulary.CurrentVersion);
        string[] required =
        [
            "CC0-1.0", "CC-BY-4.0", "CC-BY-3.0", "CC-BY-SA-4.0", "CC-BY-NC-4.0",
            "CC-BY-NC-SA-4.0", "CC-BY-ND-4.0", "MIT", "ISC", "Apache-2.0",
            "BSD-2-Clause", "BSD-3-Clause", "OFL-1.1", "MPL-2.0",
            "LGPL-2.1-only", "LGPL-3.0-only", "GPL-2.0-only", "GPL-3.0-only",
            "AGPL-3.0-only", "LicenseRef-Lunet-Private", "LicenseRef-Lunet-Store-Standard",
        ];
        var ids = LicenseVocabulary.All.Select(e => e.LicenseId).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(required.Length, ids.Count);
        foreach (var id in required)
            Assert.Contains(id, ids);
    }

    [Theory]
    [MemberData(nameof(VocabularyV1Ids))]
    public void Resolve_CanonicalId_IsDeterministicAndKnown(string licenseId)
    {
        var a = LicenseVocabulary.Resolve(licenseId);
        var b = LicenseVocabulary.Resolve(licenseId);
        Assert.Equal(LicenseStatus.Known, a.Status);
        Assert.Equal(licenseId, a.LicenseId);
        Assert.Equal(LicenseVocabulary.CurrentVersion, a.VocabularyVersion);
        Assert.Equal(a.LicenseId, b.LicenseId);
        Assert.Equal(a.RequiresAttribution, b.RequiresAttribution);
        Assert.Equal(a.AllowsCommercialUse, b.AllowsCommercialUse);
        Assert.Equal(a.AllowsEmbeddedRedistribution, b.AllowsEmbeddedRedistribution);
        Assert.Equal(a.IsCopyleft, b.IsCopyleft);
    }

    [Theory]
    [InlineData("MIT License", "MIT")]
    [InlineData("Apache License 2.0", "Apache-2.0")]
    [InlineData("SIL Open Font License 1.1", "OFL-1.1")]
    [InlineData("OFL-1.1", "OFL-1.1")]
    [InlineData("Uso próprio", "LicenseRef-Lunet-Private")]
    [InlineData("Creative Commons Attribution 4.0 International", "CC-BY-4.0")]
    [InlineData("BSD 3-Clause", "BSD-3-Clause")]
    [InlineData("GNU General Public License v3.0", "GPL-3.0-only")]
    [InlineData("Mozilla Public License 2.0", "MPL-2.0")]
    [InlineData("ISC License", "ISC")]
    [InlineData("Creative Commons Zero v1.0 Universal", "CC0-1.0")]
    public void Resolve_NormalizesLegacySpellings(string raw, string expectedId)
    {
        var resolved = LicenseVocabulary.Resolve(raw);
        Assert.Equal(LicenseStatus.Known, resolved.Status);
        Assert.Equal(expectedId, resolved.LicenseId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("unknown")]
    [InlineData("totally-made-up-license-xyz")]
    public void Resolve_EmptyOrUnrecognized_IsUnknown(string? raw)
    {
        var resolved = LicenseVocabulary.Resolve(raw);
        Assert.Equal(LicenseStatus.Unknown, resolved.Status);
        Assert.Equal(LicenseVocabulary.UnknownId, resolved.LicenseId);
        Assert.False(resolved.RequiresAttribution);
        Assert.False(resolved.AllowsEmbeddedRedistribution);
    }

    [Fact]
    public void OfL11_RequiresAttribution_True()
    {
        var ofl = LicenseVocabulary.Resolve("OFL-1.1");
        Assert.True(ofl.RequiresAttribution);
        Assert.True(ProvenanceLedger.LicenseRequiresNotice("OFL-1.1"));
        Assert.True(ProvenanceLedger.LicenseRequiresNotice("SIL Open Font License 1.1"));
    }

    [Fact]
    public void OfL11_WithoutNoticeText_BlocksThirdPartyNotices()
    {
        var ledger = new ProvenanceLedger
        {
            SchemaVersion = ProvenanceLedger.FormatVersion,
            Assets =
            [
                new ProvenanceLedgerEntry
                {
                    AssetPath = "Content/Fonts/ui.ttf",
                    AssetId = Guid.NewGuid().ToString("D"),
                    Version = "1",
                    Sha256 = new string('B', 64),
                    License = "OFL-1.1",
                    Origin = "library:font@v1",
                    Attribution = "",
                    NoticeRequired = true,
                    NoticeText = "",
                    LicenseId = "OFL-1.1",
                    LicenseStatus = nameof(LicenseStatus.Known),
                    AllowsEmbeddedRedistribution = true,
                    IsCopyleft = false,
                },
            ],
        };

        var ex = Assert.Throws<ThirdPartyNoticeException>(() =>
            ThirdPartyNotices.GenerateDocument(ledger, runtimeThirdPartyRoot: Path.Combine(_root, "empty-tp")));
        Assert.Equal("Content/Fonts/ui.ttf", ex.AssetPath);
    }

    [Fact]
    public void UnknownLicense_AllowsLocalBuild_ButPublicationReportsLicenseUnknown()
    {
        var game = Projects.Create("UnknownLicenseGame");
        game.WriteText("Content/Data/level.json", "{}");
        // No fork receipt → license unknown; local ledger generation must succeed (DP-LUN-12).
        var ledger = ProvenanceLedger.Generate(game, TestContext.Current.CancellationToken);
        Assert.Single(ledger.Assets);
        Assert.Equal(ProvenanceLedgerEntry.UnknownMarker, ledger.Assets[0].License);
        Assert.Equal(LicenseVocabulary.UnknownId, ledger.Assets[0].LicenseId);
        Assert.Equal(nameof(LicenseStatus.Unknown), ledger.Assets[0].LicenseStatus);
        Assert.False(ledger.Assets[0].NoticeRequired);

        // Local notices still ok (no NoticeRequired).
        string emptyTp = Path.Combine(_root, "empty-tp-unknown");
        Directory.CreateDirectory(emptyTp);
        string document = ThirdPartyNotices.GenerateDocument(ledger, runtimeThirdPartyRoot: emptyTp);
        Assert.False(string.IsNullOrWhiteSpace(document));

        var report = ledger.EvaluateForPublication(PublicationLicensePolicy.StrictDefault);
        Assert.False(report.IsAllowed);
        Assert.Contains(report.Findings, f =>
            f.Code == PublicationLicenseCodes.Unknown &&
            f.AssetPath == "Content/Data/level.json");
    }

    [Theory]
    [InlineData("LicenseRef-Lunet-Private", "Uso próprio")]
    [InlineData("CC-BY-NC-4.0", "CC-BY-NC-4.0")]
    [InlineData("GPL-3.0-only", "GPL-3.0-only")]
    [InlineData("CC-BY-SA-4.0", "CC-BY-SA-4.0")]
    public void StrictDefault_BlocksIncompatibleLicenses(string expectedId, string publishLicense)
    {
        string slug = expectedId.Replace('.', '_').Replace('/', '_').Replace('-', '_');
        var source = Projects.Create("IncompatSrc_" + slug);
        source.WriteBytes("Content/Art/a.png", [1, 2, 3]);
        source.WriteText("Content/Art/a.sprite.json", "{\"frames\":[1]}");
        var published = Library.Publish(
            source,
            "Content/Art/a.sprite.json",
            "Art",
            "Autor",
            publishLicense,
            attribution: "Art © Autor");

        var game = Projects.Create("IncompatGame_" + slug);
        Library.ImportToProject(published.Id, published.Version, game, TestContext.Current.CancellationToken);

        var ledger = ProvenanceLedger.Generate(game, TestContext.Current.CancellationToken);
        Assert.All(ledger.Assets, e => Assert.Equal(expectedId, e.LicenseId));

        var report = ledger.EvaluateForPublication();
        Assert.False(report.IsAllowed);
        Assert.Contains(report.Findings, f =>
            f.Code == PublicationLicenseCodes.Incompatible &&
            f.LicenseId == expectedId);
    }

    [Fact]
    public void StrictDefault_BlocksExpiredLicense()
    {
        var now = new DateTime(2026, 12, 22, 12, 0, 0, DateTimeKind.Utc);
        var ledger = new ProvenanceLedger
        {
            SchemaVersion = ProvenanceLedger.FormatVersion,
            Assets =
            [
                new ProvenanceLedgerEntry
                {
                    AssetPath = "Content/Art/expired.png",
                    AssetId = Guid.NewGuid().ToString("D"),
                    Version = "1",
                    Sha256 = new string('C', 64),
                    License = "MIT",
                    Origin = "library:x@v1",
                    Attribution = "©",
                    NoticeRequired = true,
                    NoticeText = "© Author — MIT",
                    LicenseId = "MIT",
                    LicenseStatus = nameof(LicenseStatus.Known),
                    AllowsEmbeddedRedistribution = true,
                    IsCopyleft = false,
                    ValidUntilUtc = now.AddDays(-1),
                },
            ],
        };

        var report = ledger.EvaluateForPublication(PublicationLicensePolicy.StrictDefault, now);
        Assert.False(report.IsAllowed);
        Assert.Contains(report.Findings, f =>
            f.Code == PublicationLicenseCodes.Incompatible &&
            f.Message.Contains("expirada", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void StrictDefault_BlocksMissingAttributionNotice_EvenWhenLicenseKnown()
    {
        var ledger = new ProvenanceLedger
        {
            SchemaVersion = ProvenanceLedger.FormatVersion,
            Assets =
            [
                new ProvenanceLedgerEntry
                {
                    AssetPath = "Content/Art/no-notice.png",
                    Version = "1",
                    Sha256 = new string('D', 64),
                    License = "CC-BY-4.0",
                    Origin = "library:y@v1",
                    NoticeRequired = true,
                    NoticeText = "  ",
                    LicenseId = "CC-BY-4.0",
                    LicenseStatus = nameof(LicenseStatus.Known),
                    AllowsEmbeddedRedistribution = true,
                    IsCopyleft = false,
                },
            ],
        };

        var report = ledger.EvaluateForPublication();
        Assert.False(report.IsAllowed);
        Assert.Contains(report.Findings, f =>
            f.Code == PublicationLicenseCodes.Incompatible &&
            f.Message.Contains("ausente", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PermissiveOpenSource_AllowsGplWithNotice()
    {
        var ledger = new ProvenanceLedger
        {
            SchemaVersion = ProvenanceLedger.FormatVersion,
            Assets =
            [
                new ProvenanceLedgerEntry
                {
                    AssetPath = "Content/Art/gpl.png",
                    Version = "1",
                    Sha256 = new string('E', 64),
                    License = "GPL-3.0-only",
                    Origin = "library:z@v1",
                    NoticeRequired = true,
                    NoticeText = "GPL art © Author",
                    LicenseId = "GPL-3.0-only",
                    LicenseStatus = nameof(LicenseStatus.Known),
                    AllowsEmbeddedRedistribution = true,
                    IsCopyleft = true,
                },
            ],
        };

        Assert.False(ledger.EvaluateForPublication(PublicationLicensePolicy.StrictDefault).IsAllowed);
        Assert.True(ledger.EvaluateForPublication(PublicationLicensePolicy.PermissiveOpenSource).IsAllowed);
    }

    [Fact]
    public void LegacyForkReceipt_WithoutStructuredFields_DeserializesAndNormalizes()
    {
        var game = Projects.Create("LegacyForkGame");
        game.WriteBytes("Content/Art/legacy.png", [9, 8, 7]);
        game.WriteText("Content/Art/legacy.sprite.json", "{\"frames\":[1]}");

        string forks = Path.Combine(game.Directory, ".lunet", "asset-forks");
        Directory.CreateDirectory(forks);
        string assetId = Guid.NewGuid().ToString("D");
        string pngSha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(game.ReadBytes("Content/Art/legacy.png")));
        string spriteSha = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(game.ReadBytes("Content/Art/legacy.sprite.json")));
        // Pre-R13 receipt shape: no LicenseId / LicenseTerms / ValidUntilUtc.
        string legacyJson = $$"""
            {
              "Id": "{{assetId}}",
              "Version": 1,
              "Title": "Legacy Sprite",
              "Kind": 0,
              "Author": "Old Studio",
              "License": "MIT License",
              "Attribution": "Legacy © Old Studio",
              "Tags": ["legacy"],
              "Files": [
                { "Path": "Content/Art/legacy.png", "Sha256": "{{pngSha}}", "Length": 3 },
                { "Path": "Content/Art/legacy.sprite.json", "Sha256": "{{spriteSha}}", "Length": {{game.ReadBytes("Content/Art/legacy.sprite.json").Length}} }
              ],
              "CreatedUtc": "2025-01-01T00:00:00Z",
              "PrimaryPath": "Content/Art/legacy.sprite.json"
            }
            """;
        File.WriteAllText(Path.Combine(forks, "legacy-receipt.json"), legacyJson);

        // Direct deserialize of the receipt must not throw.
        var receipt = JsonSerializer.Deserialize<LibraryAssetVersion>(legacyJson);
        Assert.NotNull(receipt);
        Assert.Null(receipt!.LicenseId);
        Assert.Null(receipt.LicenseTerms);

        var ledger = ProvenanceLedger.Generate(game, TestContext.Current.CancellationToken);
        Assert.Equal(2, ledger.Assets.Count);
        Assert.All(ledger.Assets, entry =>
        {
            Assert.Equal("MIT License", entry.License);
            Assert.Equal("MIT", entry.LicenseId);
            Assert.Equal(nameof(LicenseStatus.Known), entry.LicenseStatus);
            Assert.True(entry.NoticeRequired);
            Assert.True(entry.AllowsEmbeddedRedistribution);
            Assert.False(entry.IsCopyleft);
        });

        var report = ledger.EvaluateForPublication();
        Assert.True(report.IsAllowed);
    }

    [Fact]
    public void Publish_WritesStructuredLicenseIdOnManifest()
    {
        var source = Projects.Create("PublishStructured");
        source.WriteBytes("Content/Art/p.png", [4, 5, 6]);
        source.WriteText("Content/Art/p.sprite.json", "{}");
        var published = Library.Publish(
            source,
            "Content/Art/p.sprite.json",
            "P",
            "A",
            "OFL-1.1",
            attribution: "Font notice");

        Assert.Equal("OFL-1.1", published.LicenseId);
        Assert.NotNull(published.LicenseTerms);
        Assert.True(published.LicenseTerms!.RequiresAttribution);

        var reloaded = Library.Find(published.Id, published.Version);
        Assert.Equal("OFL-1.1", reloaded.LicenseId);
        Assert.NotNull(reloaded.LicenseTerms);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_root))
                Directory.Delete(_root, recursive: true);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
