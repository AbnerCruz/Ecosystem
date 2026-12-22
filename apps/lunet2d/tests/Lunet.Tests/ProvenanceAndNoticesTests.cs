using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Lunet.Client;
using Lunet.Core;

namespace Lunet.Tests;

/// <summary>
/// LUN-R14 (provenance ledger) + LUN-R15 (THIRD-PARTY notices). Headless only — not DEVICE.
/// </summary>
public sealed class ProvenanceAndNoticesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lunet-provenance-" + Guid.NewGuid().ToString("N"));
    private ProjectStore Projects => new(Path.Combine(_root, "projects"));
    private string LibraryRoot => Path.Combine(_root, "library");
    private ReusableAssetLibrary Library => new(LibraryRoot);

    public ProvenanceAndNoticesTests() => Directory.CreateDirectory(_root);

    [Fact]
    public void ThreePackagedAssets_ProduceExactLedgerIncludingForkReceipt()
    {
        var source = Projects.Create("LedgerSource");
        source.WriteBytes("Content/Art/hero.png", [137, 80, 78, 71, 1, 2, 3]);
        source.WriteText("Content/Art/hero.sprite.json", "{\"frames\":[1]}");
        var published = Library.Publish(
            source,
            "Content/Art/hero.sprite.json",
            "Hero Sprite",
            "Artista",
            "CC-BY-4.0",
            attribution: "Hero © Artista — CC-BY-4.0",
            tags: ["personagem"]);

        var game = Projects.Create("ThreeAssetsGame");
        Library.ImportToProject(published.Id, published.Version, game, TestContext.Current.CancellationToken);
        // One additional local packaged asset (no fork receipt) → 3 files total with the fork pair.
        game.WriteText("Content/Data/level.json", "{\"rooms\":1}");

        Assert.Single(Directory.GetFiles(Path.Combine(game.Directory, ".lunet", "asset-forks"), "*.json"));

        var ledger = ProvenanceLedger.Generate(game, TestContext.Current.CancellationToken);

        Assert.Equal(3, ledger.Assets.Count);
        Assert.Equal(
            new[]
            {
                "Content/Art/hero.png",
                "Content/Art/hero.sprite.json",
                "Content/Data/level.json",
            },
            ledger.Assets.Select(a => a.AssetPath).ToArray());

        var sprite = ledger.Assets.Single(a => a.AssetPath == "Content/Art/hero.sprite.json");
        Assert.Equal(published.Id, sprite.AssetId);
        Assert.Equal("1", sprite.Version);
        Assert.Equal("CC-BY-4.0", sprite.License);
        Assert.Equal($"library:{published.Id}@v1", sprite.Origin);
        Assert.Equal("Hero © Artista — CC-BY-4.0", sprite.Attribution);
        Assert.True(sprite.NoticeRequired);
        Assert.Contains("Hero © Artista", sprite.NoticeText, StringComparison.Ordinal);
        Assert.Equal(
            Convert.ToHexString(SHA256.HashData(game.ReadBytes("Content/Art/hero.sprite.json"))),
            sprite.Sha256);

        var png = ledger.Assets.Single(a => a.AssetPath == "Content/Art/hero.png");
        Assert.Equal(published.Id, png.AssetId);
        Assert.Equal("CC-BY-4.0", png.License);
        Assert.True(png.NoticeRequired);

        var local = ledger.Assets.Single(a => a.AssetPath == "Content/Data/level.json");
        Assert.Equal("", local.AssetId);
        Assert.Equal(ProvenanceLedgerEntry.UnknownMarker, local.Version);
        Assert.Equal(ProvenanceLedgerEntry.UnknownMarker, local.License);
        Assert.Equal("project-local", local.Origin);
        Assert.False(local.NoticeRequired);
        Assert.Equal(
            Convert.ToHexString(SHA256.HashData(game.ReadBytes("Content/Data/level.json"))),
            local.Sha256);

        // Round-trip JSON preserves the three entries.
        var reloaded = ProvenanceLedger.Parse(ledger.ToJson());
        Assert.Equal(ledger.Assets.Count, reloaded.Assets.Count);
        Assert.Equal(ledger.Assets[0].Sha256, reloaded.Assets[0].Sha256);
    }

    [Fact]
    public void RemovingOneAsset_DropsItFromRegeneratedLedger()
    {
        var game = Projects.Create("RemoveAssetGame");
        game.WriteText("Content/Data/a.json", "a");
        game.WriteText("Content/Data/b.json", "b");
        game.WriteText("Content/Data/c.json", "c");

        var before = ProvenanceLedger.Generate(game, TestContext.Current.CancellationToken);
        Assert.Equal(3, before.Assets.Count);
        Assert.Contains(before.Assets, a => a.AssetPath == "Content/Data/b.json");

        game.DeleteFile("Content/Data/b.json");
        var after = ProvenanceLedger.Generate(game, TestContext.Current.CancellationToken);

        Assert.Equal(2, after.Assets.Count);
        Assert.DoesNotContain(after.Assets, a => a.AssetPath == "Content/Data/b.json");
        Assert.Equal(
            new[] { "Content/Data/a.json", "Content/Data/c.json" },
            after.Assets.Select(a => a.AssetPath).ToArray());
        Assert.Equal(
            before.Assets.Single(a => a.AssetPath == "Content/Data/a.json").Sha256,
            after.Assets.Single(a => a.AssetPath == "Content/Data/a.json").Sha256);
    }

    [Fact]
    public void NoticeRequiredWithoutText_RefusesGenerationNamingAsset()
    {
        var ledger = new ProvenanceLedger
        {
            SchemaVersion = ProvenanceLedger.FormatVersion,
            Assets =
            [
                new ProvenanceLedgerEntry
                {
                    AssetPath = "Content/Art/missing-notice.png",
                    AssetId = Guid.NewGuid().ToString("D"),
                    Version = "2",
                    Sha256 = new string('A', 64),
                    License = "CC-BY-4.0",
                    Origin = "library:test@v2",
                    Attribution = "",
                    NoticeRequired = true,
                    NoticeText = "   ",
                },
            ],
        };

        var ex = Assert.Throws<ThirdPartyNoticeException>(() =>
            ThirdPartyNotices.GenerateDocument(ledger, runtimeThirdPartyRoot: Path.Combine(_root, "empty-tp")));
        Assert.Equal("Content/Art/missing-notice.png", ex.AssetPath);
        Assert.Contains("Content/Art/missing-notice.png", ex.Message, StringComparison.Ordinal);
        Assert.Contains("ausente", ex.Message, StringComparison.OrdinalIgnoreCase);

        Assert.Throws<ThirdPartyNoticeException>(() =>
            ThirdPartyNotices.CreatePackageEntry(ledger, runtimeThirdPartyRoot: Path.Combine(_root, "empty-tp")));
    }

    [Fact]
    public void LicenseRequiresNotice_RecognizesFreeFormSpellings()
    {
        Assert.True(ProvenanceLedger.LicenseRequiresNotice("MIT License"));
        Assert.True(ProvenanceLedger.LicenseRequiresNotice("Apache License 2.0"));
        Assert.True(ProvenanceLedger.LicenseRequiresNotice("Creative Commons Attribution 4.0 International"));
        Assert.True(ProvenanceLedger.LicenseRequiresNotice("BSD 3-Clause"));
        Assert.True(ProvenanceLedger.LicenseRequiresNotice("GNU General Public License v3.0"));
        Assert.True(ProvenanceLedger.LicenseRequiresNotice("Mozilla Public License 2.0"));
        Assert.True(ProvenanceLedger.LicenseRequiresNotice("ISC License"));
        Assert.True(ProvenanceLedger.LicenseRequiresNotice("OFL-1.1"));
        Assert.True(ProvenanceLedger.LicenseRequiresNotice("SIL Open Font License 1.1"));
        Assert.False(ProvenanceLedger.LicenseRequiresNotice("Creative Commons Zero v1.0 Universal"));
        Assert.False(ProvenanceLedger.LicenseRequiresNotice("CC0 1.0 Universal"));
        // "proprietary" / private use maps to LicenseRef-Lunet-Private (no attribution required).
        Assert.False(ProvenanceLedger.LicenseRequiresNotice("proprietary"));
        Assert.False(ProvenanceLedger.LicenseRequiresNotice("Uso próprio"));
    }

    [Fact]
    public void GeneratedLedger_FillsStructuredLicenseFields_AndUnknownDoesNotBlockLocalNotices()
    {
        var source = Projects.Create("StructuredLedgerSource");
        source.WriteBytes("Content/Art/s.png", [1]);
        source.WriteText("Content/Art/s.sprite.json", "{}");
        var published = Library.Publish(
            source,
            "Content/Art/s.sprite.json",
            "S",
            "A",
            "MIT",
            attribution: "S © A");

        var game = Projects.Create("StructuredLedgerGame");
        Library.ImportToProject(published.Id, published.Version, game, TestContext.Current.CancellationToken);
        game.WriteText("Content/Data/local-only.json", "{}");

        var ledger = ProvenanceLedger.Generate(game, TestContext.Current.CancellationToken);
        var mit = ledger.Assets.Where(a => a.AssetPath.StartsWith("Content/Art/", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(mit);
        Assert.All(mit, e =>
        {
            Assert.Equal("MIT", e.LicenseId);
            Assert.Equal("Known", e.LicenseStatus);
            Assert.True(e.AllowsEmbeddedRedistribution);
            Assert.False(e.IsCopyleft);
            Assert.True(e.NoticeRequired);
        });

        var local = ledger.Assets.Single(a => a.AssetPath == "Content/Data/local-only.json");
        Assert.Equal("unknown", local.LicenseId);
        Assert.Equal("Unknown", local.LicenseStatus);
        Assert.False(local.NoticeRequired);

        // Local notices succeed despite unknown project-local license (DP-LUN-12).
        string emptyTp = Path.Combine(_root, "empty-tp-structured");
        Directory.CreateDirectory(emptyTp);
        _ = ThirdPartyNotices.GenerateDocument(ledger, runtimeThirdPartyRoot: emptyTp);

        var report = ledger.EvaluateForPublication();
        Assert.False(report.IsAllowed);
        Assert.Contains(report.Findings, f =>
            f.Code == "LICENSE_UNKNOWN" && f.AssetPath == "Content/Data/local-only.json");
    }

    [Fact]
    public void CcByWithoutAttribution_SetsNoticeRequiredAndDocumentRefuses()
    {
        Assert.True(ProvenanceLedger.LicenseRequiresNotice("CC-BY-4.0"));
        Assert.True(ProvenanceLedger.LicenseRequiresNotice("MIT"));
        Assert.False(ProvenanceLedger.LicenseRequiresNotice("CC0"));
        Assert.False(ProvenanceLedger.LicenseRequiresNotice(ProvenanceLedgerEntry.UnknownMarker));

        var source = Projects.Create("CcBySource");
        source.WriteBytes("Content/Art/crest.png", [10, 20, 30]);
        source.WriteText("Content/Art/crest.sprite.json", "{\"frames\":[1]}");
        var published = Library.Publish(
            source,
            "Content/Art/crest.sprite.json",
            "Crest",
            "Autor",
            "CC-BY-4.0",
            attribution: "");

        var game = Projects.Create("CcByGame");
        Library.ImportToProject(published.Id, published.Version, game, TestContext.Current.CancellationToken);

        var ledger = ProvenanceLedger.Generate(game, TestContext.Current.CancellationToken);
        Assert.All(ledger.Assets, entry =>
        {
            Assert.Equal("CC-BY-4.0", entry.License);
            Assert.True(entry.NoticeRequired);
            Assert.True(string.IsNullOrWhiteSpace(entry.Attribution));
            Assert.True(string.IsNullOrWhiteSpace(entry.NoticeText));
        });

        var ex = Assert.Throws<ThirdPartyNoticeException>(() =>
            ThirdPartyNotices.GenerateDocument(ledger, runtimeThirdPartyRoot: Path.Combine(_root, "empty-tp")));
        Assert.Contains(ex.AssetPath, ledger.Assets.Select(a => a.AssetPath));
        Assert.Contains(ex.AssetPath, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void CorruptForkReceipt_FailsNamingTheFile()
    {
        var game = Projects.Create("CorruptForkGame");
        game.WriteText("Content/Data/ok.json", "{}");
        string forks = Path.Combine(game.Directory, ".lunet", "asset-forks");
        Directory.CreateDirectory(forks);
        const string corruptName = "broken-receipt.json";
        File.WriteAllText(Path.Combine(forks, corruptName), "{ not-valid-json :::");

        var ex = Assert.Throws<InvalidDataException>(() =>
            ProvenanceLedger.Generate(game, TestContext.Current.CancellationToken));
        Assert.Contains(corruptName, ex.Message, StringComparison.Ordinal);
        Assert.Contains("corrompido", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("null-receipt.json", "null")]
    [InlineData("empty-object-receipt.json", "{}")]
    public void EmptyOrNullForkReceipt_FailsNamingTheFile(string fileName, string contents)
    {
        var game = Projects.Create("EmptyFork-" + Path.GetFileNameWithoutExtension(fileName));
        game.WriteText("Content/Data/ok.json", "{}");
        string forks = Path.Combine(game.Directory, ".lunet", "asset-forks");
        Directory.CreateDirectory(forks);
        File.WriteAllText(Path.Combine(forks, fileName), contents);

        var ex = Assert.Throws<InvalidDataException>(() =>
            ProvenanceLedger.Generate(game, TestContext.Current.CancellationToken));
        Assert.Contains(fileName, ex.Message, StringComparison.Ordinal);
        Assert.Contains("vazio ou inválido", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void CollectPackageFiles_InjectsThirdPartyTxt_EndToEnd()
    {
        var source = Projects.Create("PipelineSource");
        source.WriteBytes("Content/Art/mark.png", [1, 2, 3]);
        source.WriteText("Content/Art/mark.sprite.json", "{\"frames\":[1]}");
        var published = Library.Publish(
            source,
            "Content/Art/mark.sprite.json",
            "Mark",
            "Studio",
            "MIT",
            attribution: "Mark © Studio");

        var game = Projects.Create("PipelineGame");
        Library.ImportToProject(published.Id, published.Version, game, TestContext.Current.CancellationToken);
        game.WriteText("Content/Data/local.json", "{}");

        string runtimeRoot = Path.Combine(_root, "pipeline-tp");
        Directory.CreateDirectory(Path.Combine(runtimeRoot, "sharpgltf"));
        File.WriteAllText(Path.Combine(runtimeRoot, "sharpgltf", "LICENSE.txt"), "MIT License\nfixture\n");

        var files = GameBuildPipeline.CollectPackageFiles(
            game,
            Encoding.UTF8.GetBytes("fake-pipeline-dll"),
            TestContext.Current.CancellationToken,
            runtimeThirdPartyRoot: runtimeRoot);

        Assert.True(files.ContainsKey(ThirdPartyNotices.PackageEntryPath));
        string document = Encoding.UTF8.GetString(files[ThirdPartyNotices.PackageEntryPath]);
        Assert.Contains("Mark © Studio", document, StringComparison.Ordinal);
        Assert.Contains("Content/Art/mark.sprite.json", document, StringComparison.Ordinal);

        using var signer = EphemeralRsaSigner.Create();
        byte[] apk = OfflineGameApkBuilder.Build(
            BuildMinimalTemplate(),
            files,
            "io.lunet.game.pipeline",
            "Pipeline Probe",
            signer);
        using var zip = new ZipArchive(new MemoryStream(apk), ZipArchiveMode.Read);
        Assert.NotNull(zip.GetEntry(ThirdPartyNotices.ApkAssetPath));
    }

    [Fact]
    public void GamePackageToolchain_Identity_IsStableAcrossCallSites()
    {
        string a = GamePackageToolchain.Identity();
        string b = GamePackageToolchain.Identity();
        string viaPipeline = GameBuildPipeline.PackageToolchainIdentity(
            typeof(Lunet.Compiler.GameCompiler).Assembly,
            typeof(Lunet.Game).Assembly);
        Assert.Equal(a, b);
        Assert.Equal(a, viaPipeline);
        Assert.Contains('|', a);
    }

    [Fact]
    public void CollectPackageFiles_NoticeRequiredMissing_Refuses()
    {
        var source = Projects.Create("PipelineRefuseSource");
        source.WriteBytes("Content/Art/x.png", [9]);
        source.WriteText("Content/Art/x.sprite.json", "{}");
        var published = Library.Publish(
            source,
            "Content/Art/x.sprite.json",
            "X",
            "A",
            "CC-BY-4.0",
            attribution: "");

        var game = Projects.Create("PipelineRefuseGame");
        Library.ImportToProject(published.Id, published.Version, game, TestContext.Current.CancellationToken);

        var ex = Assert.Throws<ThirdPartyNoticeException>(() =>
            GameBuildPipeline.CollectPackageFiles(
                game,
                Encoding.UTF8.GetBytes("dll"),
                TestContext.Current.CancellationToken,
                runtimeThirdPartyRoot: Path.Combine(_root, "empty-tp-pipeline")));
        Assert.False(string.IsNullOrWhiteSpace(ex.AssetPath));
        Assert.Contains(ex.AssetPath, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AndroidPackagedSharpGltfLicense_IncludedViaInjectableOpener()
    {
        string androidAssetsRoot = Path.Combine(_root, "android-assets");
        string licenseDir = Path.Combine(androidAssetsRoot, "licenses", "SharpGLTF");
        Directory.CreateDirectory(licenseDir);
        const string androidNotice = "MIT License\nCopyright (c) Android-packaged SharpGLTF\n";
        File.WriteAllText(
            Path.Combine(licenseDir, "LICENSE.txt"),
            androidNotice);

        var emptyLedger = new ProvenanceLedger { Assets = [] };
        // No filesystem third-party root: only the Android packaged asset path.
        string emptyFs = Path.Combine(_root, "no-third-party-fs");
        Directory.CreateDirectory(emptyFs);
        string document = ThirdPartyNotices.GenerateDocument(
            emptyLedger,
            runtimeThirdPartyRoot: emptyFs,
            androidAssets: ThirdPartyNotices.DirectoryAssetOpener(androidAssetsRoot));

        Assert.Contains(ThirdPartyNotices.AndroidSharpGltfLicensePath, document, StringComparison.Ordinal);
        Assert.Contains("Android-packaged SharpGLTF", document, StringComparison.Ordinal);
    }

    [Fact]
    public void ThirdPartyTxt_ContainsAssetAndRuntimeNotices_AndSurvivesOfflineApkBuild()
    {
        var source = Projects.Create("NoticesSource");
        source.WriteBytes("Content/Art/badge.png", [9, 8, 7, 6]);
        source.WriteText("Content/Art/badge.sprite.json", "{\"frames\":[1]}");
        var published = Library.Publish(
            source,
            "Content/Art/badge.sprite.json",
            "Badge",
            "Studio",
            "MIT",
            attribution: "Badge art by Studio");

        var game = Projects.Create("NoticesGame");
        Library.ImportToProject(published.Id, published.Version, game, TestContext.Current.CancellationToken);
        game.WriteText("Content/Data/only-local.json", "{}");

        var ledger = ProvenanceLedger.Generate(game, TestContext.Current.CancellationToken);
        Assert.Equal(3, ledger.Assets.Count);

        string runtimeRoot = Path.Combine(_root, "third-party-fixture");
        Directory.CreateDirectory(Path.Combine(runtimeRoot, "sharpgltf"));
        const string runtimeNotice = "MIT License\nCopyright (c) fixture SharpGLTF\n";
        File.WriteAllText(Path.Combine(runtimeRoot, "sharpgltf", "LICENSE.txt"), runtimeNotice);

        var packageEntry = ThirdPartyNotices.CreatePackageEntry(ledger, runtimeThirdPartyRoot: runtimeRoot);
        Assert.Equal(ThirdPartyNotices.PackageEntryPath, packageEntry.Key);
        string document = Encoding.UTF8.GetString(packageEntry.Value);
        Assert.Contains("Badge art by Studio", document, StringComparison.Ordinal);
        Assert.Contains("Content/Art/badge.sprite.json", document, StringComparison.Ordinal);
        Assert.Contains("sharpgltf/LICENSE.txt", document, StringComparison.Ordinal);
        Assert.Contains("Copyright (c) fixture SharpGLTF", document, StringComparison.Ordinal);
        Assert.Contains("MIT", document, StringComparison.Ordinal);

        using var signer = EphemeralRsaSigner.Create();
        var gameFiles = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["game/Game.dll"] = Encoding.UTF8.GetBytes("fake-game-assembly-r14"),
            ["game/Content/Data/only-local.json"] = game.ReadBytes("Content/Data/only-local.json"),
            [packageEntry.Key] = packageEntry.Value,
        };
        byte[] apk = OfflineGameApkBuilder.Build(
            BuildMinimalTemplate(),
            gameFiles,
            "io.lunet.game.r14r15test",
            "Provenance Probe",
            signer);

        using var zip = new ZipArchive(new MemoryStream(apk), ZipArchiveMode.Read);
        var entry = zip.GetEntry(ThirdPartyNotices.ApkAssetPath);
        Assert.NotNull(entry);
        using var stream = entry.Open();
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        byte[] packed = memory.ToArray();
        Assert.Equal(packageEntry.Value, packed);
        string packedText = Encoding.UTF8.GetString(packed);
        Assert.Contains("Badge art by Studio", packedText, StringComparison.Ordinal);
        Assert.Contains("Copyright (c) fixture SharpGLTF", packedText, StringComparison.Ordinal);
    }

    [Fact]
    public void DefaultThirdPartyRoot_ResolvesRepoSharpGltfLicense()
    {
        string root = ThirdPartyNotices.ResolveDefaultThirdPartyRoot();
        Assert.True(Directory.Exists(root));
        Assert.True(File.Exists(Path.Combine(root, "sharpgltf", "LICENSE.txt")));

        var emptyLedger = new ProvenanceLedger { Assets = [] };
        string document = ThirdPartyNotices.GenerateDocument(emptyLedger);
        Assert.Contains("sharpgltf/LICENSE.txt", document, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Vicente Penades", document, StringComparison.Ordinal);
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

    /// <summary>
    /// Minimal APK-shaped ZIP that OfflineGameApkBuilder can patch and re-sign
    /// (same shape as LUN-R19 tests).
    /// </summary>
    private static byte[] BuildMinimalTemplate()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(zip, "AndroidManifest.xml", BuildSmokeManifest());
            WriteEntry(zip, "resources.arsc", [0x02, 0x00, 0x0C, 0x00, 0x08, 0x00, 0x00, 0x00]);
        }
        return stream.ToArray();
    }

    private static void WriteEntry(ZipArchive zip, string name, byte[] data)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
        using var output = entry.Open();
        output.Write(data);
    }

    private static byte[] BuildSmokeManifest()
    {
        string[] strings =
        [
            "activity",
            "screenOrientation",
            "io.lunet.game.smoke",
            "io.lunet.game.smoke.mono.MonoRuntimeProvider.__mono_init__",
            "Lunet Game"
        ];
        using var data = new MemoryStream();
        var offsets = new List<int>();
        foreach (var name in strings)
        {
            offsets.Add((int)data.Position);
            var bytes = Encoding.UTF8.GetBytes(name);
            data.WriteByte((byte)name.Length);
            data.WriteByte((byte)bytes.Length);
            data.Write(bytes);
            data.WriteByte(0);
        }
        while (data.Length % 4 != 0) data.WriteByte(0);
        int poolSize = 28 + strings.Length * 4 + (int)data.Length;
        int startTagSize = 56;
        var b = new byte[8 + poolSize + startTagSize];
        W16(b, 0, 3);
        W16(b, 2, 8);
        W32(b, 4, b.Length);
        int pool = 8;
        W16(b, pool, 1);
        W16(b, pool + 2, 28);
        W32(b, pool + 4, poolSize);
        W32(b, pool + 8, strings.Length);
        W32(b, pool + 16, 0x100);
        W32(b, pool + 20, 28 + strings.Length * 4);
        for (int i = 0; i < offsets.Count; i++)
            W32(b, pool + 28 + i * 4, offsets[i]);
        data.ToArray().CopyTo(b, pool + 28 + strings.Length * 4);

        int tag = pool + poolSize;
        W16(b, tag, 0x0102);
        W16(b, tag + 2, 16);
        W32(b, tag + 4, startTagSize);
        W32(b, tag + 12, -1);
        W32(b, tag + 16, -1);
        W32(b, tag + 20, 0);
        W16(b, tag + 24, 20);
        W16(b, tag + 26, 20);
        W16(b, tag + 28, 1);
        int a = tag + 36;
        W32(b, a, -1);
        W32(b, a + 4, 1);
        W32(b, a + 8, -1);
        W16(b, a + 12, 8);
        b[a + 15] = 0x10;
        W32(b, a + 16, 1);
        return b;
    }

    private static void W16(byte[] b, int p, int value) =>
        BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(p, 2), checked((ushort)value));

    private static void W32(byte[] b, int p, int value) =>
        BinaryPrimitives.WriteInt32LittleEndian(b.AsSpan(p, 4), value);

    private sealed class EphemeralRsaSigner : IGameApkSigner, IDisposable
    {
        private readonly RSA _rsa;
        private readonly X509Certificate2 _certificate;

        private EphemeralRsaSigner(RSA rsa, X509Certificate2 certificate)
        {
            _rsa = rsa;
            _certificate = certificate;
        }

        public static EphemeralRsaSigner Create()
        {
            var rsa = RSA.Create(2048);
            var request = new CertificateRequest(
                "CN=Lunet LUN-R14/R15 Ephemeral",
                rsa,
                HashAlgorithmName.SHA256,
                RSASignaturePadding.Pkcs1);
            var certificate = request.CreateSelfSigned(
                DateTimeOffset.UtcNow.AddDays(-1),
                DateTimeOffset.UtcNow.AddYears(1));
            return new EphemeralRsaSigner(rsa, certificate);
        }

        public byte[] CertificateDer => _certificate.RawData;
        public byte[] PublicKeyDer => _rsa.ExportSubjectPublicKeyInfo();
        public byte[] Sign(byte[] signedData) =>
            _rsa.SignData(signedData, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

        public void Dispose()
        {
            _certificate.Dispose();
            _rsa.Dispose();
        }
    }
}
