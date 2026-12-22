using System.Buffers.Binary;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Lunet.Compiler;
using Lunet.Core;

namespace Lunet.Tests;

public sealed class BuildRecordTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lunet-build-record-" + Guid.NewGuid().ToString("N"));
    private ProjectStore Store => new(Path.Combine(_root, "projects"));
    private string Staging => Path.Combine(_root, "staging");

    public BuildRecordTests() => Directory.CreateDirectory(_root);

    [Fact]
    public void PersistsAndReloadsBuildRecordKeyedByPlayableRevision()
    {
        var project = Store.Create("PersistGame");
        const string toolchain = "toolchain-persist";
        var staging = Path.Combine(Staging, "persist");
        Directory.CreateDirectory(staging);
        var sourceRevision = GameBuildPipeline.CaptureSourceRevision(
            project, toolchain, staging, TestContext.Current.CancellationToken);

        var diagnostics = new[]
        {
            new BuildDiagnostic("Warning", "CS0219", "unused", "Game.cs", 3, 9),
        };
        var apk = "apk-bytes-v1"u8.ToArray();
        var record = BuildRecord.Create(
            artifact: apk,
            sourceRevision: sourceRevision,
            toolchainVersion: toolchain,
            signerFingerprint: "DEADBEEF",
            gameId: project.Manifest.GameId,
            packageId: project.Manifest.PackageId,
            version: project.Manifest.Version,
            diagnostics: diagnostics,
            reproducible: true,
            builtAtUtc: new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));

        var store = new BuildRecordStore(project);
        store.Save(record);

        var keyed = Path.Combine(project.Directory,
            BuildRecordStore.RelativePathFor(sourceRevision).Replace('/', Path.DirectorySeparatorChar));
        var latest = Path.Combine(project.Directory,
            BuildRecordStore.LatestRelativePath.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(keyed));
        Assert.True(File.Exists(latest));
        Assert.Contains(Path.Combine(".lunet", "builds"), keyed, StringComparison.Ordinal);
        Assert.Contains(sourceRevision, keyed, StringComparison.OrdinalIgnoreCase);

        var loaded = store.Load(sourceRevision);
        Assert.Equal(record.ArtifactSha256, loaded.ArtifactSha256);
        Assert.Equal(record.SourceRevision, loaded.SourceRevision);
        Assert.Equal(record.ToolchainVersion, loaded.ToolchainVersion);
        Assert.Equal(record.SignerFingerprint, loaded.SignerFingerprint);
        Assert.Equal(record.GameId, loaded.GameId);
        Assert.Equal(record.PackageId, loaded.PackageId);
        Assert.Equal(record.Version, loaded.Version);
        Assert.Equal(record.Reproducible, loaded.Reproducible);
        Assert.Equal(record.BuiltAtUtc, loaded.BuiltAtUtc);
        Assert.Equal(record.Diagnostics, loaded.Diagnostics);
        Assert.True(record.CanonicalEquals(loaded));
        Assert.True(record.CanonicalEquals(store.Load()));
    }

    [Fact]
    public void TwoReproducibleBuildsOfSameProjectShareCanonicalRecord()
    {
        var project = Store.Create("SameGame");
        project.WriteText("Content/Data/level.json", "{\"n\":1}");
        project.Manifest.PackageId = "com.lunet.games.reprotest";
        project.WriteText(ProjectStore.ManifestFileName, project.Manifest.ToJson());
        const string toolchain = "toolchain-repro-1";

        using var rsa = RSA.Create(2048);
        using var cert = CreateTestCertificate(rsa);
        var signer = new FixedTestSigner(rsa, cert);
        var fingerprint = GameBuildPipeline.CertificateFingerprint(signer);
        var template = MinimalApkTemplate.Create();

        var first = RunFullOfflineBuild(project, signer, template, toolchain,
            builtAtUtc: new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero));
        var second = RunFullOfflineBuild(project, signer, template, toolchain,
            builtAtUtc: new DateTimeOffset(2026, 12, 21, 18, 30, 0, TimeSpan.Zero));

        Assert.NotEqual(first.Record.BuiltAtUtc, second.Record.BuiltAtUtc);
        Assert.Equal(first.Apk, second.Apk);
        Assert.Equal(first.Record.ArtifactSha256, second.Record.ArtifactSha256);
        Assert.Equal(first.Record.SourceRevision, second.Record.SourceRevision);
        Assert.Equal(first.Record.SignerFingerprint, second.Record.SignerFingerprint);
        Assert.Equal(fingerprint, first.Record.SignerFingerprint);
        Assert.Equal(first.Record.Diagnostics, second.Record.Diagnostics);
        Assert.True(first.Record.CanonicalEquals(second.Record));
        Assert.Equal(first.Record.CanonicalDigest(), second.Record.CanonicalDigest());

        var store = new BuildRecordStore(project);
        Assert.True(second.Record.CanonicalEquals(store.Load(second.Record.SourceRevision)));
        Assert.True(File.Exists(Path.Combine(project.Directory,
            BuildRecordStore.RelativePathFor(second.Record.SourceRevision).Replace('/', Path.DirectorySeparatorChar))));
    }

    [Fact]
    public void ProjectChangeAltersSourceRevisionAndArtifactSha256()
    {
        var project = Store.Create("ChangingGame");
        project.WriteText("Content/Data/level.json", "before");
        project.Manifest.PackageId = "com.lunet.games.changetest";
        project.WriteText(ProjectStore.ManifestFileName, project.Manifest.ToJson());
        const string toolchain = "toolchain-change-1";

        using var rsa = RSA.Create(2048);
        using var cert = CreateTestCertificate(rsa);
        var signer = new FixedTestSigner(rsa, cert);
        var fingerprint = GameBuildPipeline.CertificateFingerprint(signer);
        var template = MinimalApkTemplate.Create();

        var before = RunFullOfflineBuild(project, signer, template, toolchain);

        project.WriteText("Game.cs", project.ReadText("Game.cs") + "\n// changed for LUN-R16");
        project.WriteText("Content/Data/level.json", "after");
        var after = RunFullOfflineBuild(project, signer, template, toolchain);

        Assert.NotEqual(before.Record.SourceRevision, after.Record.SourceRevision);
        Assert.NotEqual(before.Record.ArtifactSha256, after.Record.ArtifactSha256);
        Assert.NotEqual(before.Apk, after.Apk);
        Assert.False(before.Record.CanonicalEquals(after.Record));
        Assert.Equal(fingerprint, after.Record.SignerFingerprint);
    }

    [Fact]
    public void CollectPackageFilesIncludesDllManifestContentAndAssetsOnly()
    {
        var project = Store.Create("PackageInputs");
        project.WriteText("Content/Data/a.json", "[]");
        project.WriteBytes("Assets/sprite.png", [1, 2, 3, 4]);
        project.WriteText("Notes/readme.md", "not packaged");
        var assembly = "dll"u8.ToArray();

        var files = GameBuildPipeline.CollectPackageFiles(
            project, assembly, TestContext.Current.CancellationToken,
            runtimeThirdPartyRoot: Path.Combine(_root, "empty-tp-collect"));

        Assert.Equal(assembly, files["game/Game.dll"]);
        Assert.True(files.ContainsKey("game/lunet.json"));
        Assert.Equal("[]"u8.ToArray(), files["game/Content/Data/a.json"]);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, files["game/Assets/sprite.png"]);
        Assert.True(files.ContainsKey(ThirdPartyNotices.PackageEntryPath));
        Assert.DoesNotContain(files.Keys, k => k.Contains("Notes/", StringComparison.Ordinal));
        Assert.DoesNotContain(files.Keys, k => k.EndsWith(".cs", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GameCompilerEmitIsByteIdenticalForSameNameAndSources()
    {
        var project = Store.Create("DeterministicCompiler");
        var sources = project.LoadSources().Select(s => new SourceFile(s.Path, s.Text)).ToArray();
        var name = GameBuildPipeline.StableAssemblyName(project);
        var compiler = new GameCompiler(new LoadedAssembliesReferenceProvider(typeof(Lunet.Game).Assembly));
        var a = compiler.Compile(name, sources);
        var b = new GameCompiler(new LoadedAssembliesReferenceProvider(typeof(Lunet.Game).Assembly)).Compile(name, sources);
        Assert.True(a.Success, string.Join("\n", a.Diagnostics));
        Assert.True(b.Success, string.Join("\n", b.Diagnostics));
        Assert.Equal(a.Assembly, b.Assembly);
    }

    [Fact]
    public void StableAssemblyNameUnifiesWorkspaceAndPackagePaths()
    {
        var project = Store.Create("NameUnify");
        var expected = GameBuildPipeline.StableAssemblyName(project);
        Assert.Equal(expected, GameBuildPipeline.StableAssemblyName(project.Manifest.GameId));
        Assert.StartsWith("LunetGame_", expected, StringComparison.Ordinal);
        Assert.DoesNotContain("desktop_", expected, StringComparison.Ordinal);

        // WorkspaceSession must compile under the same deterministic name as MainActivity.GameBuild.
        var workspace = new Lunet.Host.WorkspaceSession(Store, Path.Combine(_root, "ws-app"));
        workspace.Open(project.Name);
        var viaWorkspace = workspace.Compile(project);
        var viaPackageName = new GameCompiler(new LoadedAssembliesReferenceProvider(
            typeof(Lunet.Game).Assembly, typeof(Lunet.Networking.NetworkSession).Assembly))
            .Compile(expected, project.LoadSources().Select(s => new SourceFile(s.Path, s.Text)).ToArray());
        Assert.True(viaWorkspace.Success, string.Join("\n", viaWorkspace.Diagnostics));
        Assert.True(viaPackageName.Success, string.Join("\n", viaPackageName.Diagnostics));
        Assert.Equal(viaWorkspace.Assembly, viaPackageName.Assembly);
    }

    [Fact]
    public void WriteStoredEntryUsesFixedDosTimestamps()
    {
        MethodInfo writeStored = typeof(OfflineGameApkBuilder).GetMethod(
            "WriteStoredEntry", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("WriteStoredEntry missing.");
        using var stream = new MemoryStream();
        var central = (byte[])(writeStored.Invoke(null, [stream, "assets/game/Game.dll", new byte[] { 1, 2, 3, 4 }])
            ?? throw new InvalidOperationException("central missing"));
        var local = stream.ToArray();
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(local.AsSpan(10))); // DOS time
        Assert.Equal(0x0021, BinaryPrimitives.ReadUInt16LittleEndian(local.AsSpan(12))); // DOS date 1980-01-01
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(central.AsSpan(12)));
        Assert.Equal(0x0021, BinaryPrimitives.ReadUInt16LittleEndian(central.AsSpan(14)));
    }

    [Fact]
    public void PreservedTemplateEntriesNormalizeLocalAndCentralTimestamps()
    {
        using var rsa = RSA.Create(2048);
        using var cert = CreateTestCertificate(rsa);
        var signer = new FixedTestSigner(rsa, cert);
        var template = MinimalApkTemplate.CreateWithNonCanonicalHostTimestamps();
        Assert.NotEqual(0x0021, BinaryPrimitives.ReadUInt16LittleEndian(FindLocalHeader(template, "assets/host.txt").AsSpan(12)));

        var project = Store.Create("LocalTs");
        project.Manifest.PackageId = "com.lunet.games.localts";
        project.WriteText(ProjectStore.ManifestFileName, project.Manifest.ToJson());
        var sources = project.LoadSources().Select(s => new SourceFile(s.Path, s.Text)).ToArray();
        var compiled = new GameCompiler(new LoadedAssembliesReferenceProvider(typeof(Lunet.Game).Assembly))
            .Compile(GameBuildPipeline.StableAssemblyName(project), sources);
        Assert.True(compiled.Success, string.Join("\n", compiled.Diagnostics));
        var files = GameBuildPipeline.CollectPackageFiles(
            project, compiled.Assembly!, TestContext.Current.CancellationToken,
            runtimeThirdPartyRoot: Path.Combine(_root, "empty-tp-ts"));
        var apk = OfflineGameApkBuilder.Build(
            template, files, project.Manifest.PackageId, project.Name, signer, project.Manifest.Orientation);

        var local = FindLocalHeader(apk, "assets/host.txt");
        var central = FindCentralHeader(apk, "assets/host.txt");
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(local.AsSpan(10)));
        Assert.Equal(0x0021, BinaryPrimitives.ReadUInt16LittleEndian(local.AsSpan(12)));
        Assert.Equal(0, BinaryPrimitives.ReadUInt16LittleEndian(central.AsSpan(12)));
        Assert.Equal(0x0021, BinaryPrimitives.ReadUInt16LittleEndian(central.AsSpan(14)));
    }

    [Fact]
    public void OrphanReplacedTemplateLocalHeadersNormalizeTimestamps()
    {
        using var rsa = RSA.Create(2048);
        using var cert = CreateTestCertificate(rsa);
        var signer = new FixedTestSigner(rsa, cert);
        // Manifest + resources.arsc carry non-canonical DOS timestamps; after Build they are
        // replaced in the CD but their orphan LFHs remain in the locals span and must normalize.
        var template = MinimalApkTemplate.CreateWithNonCanonicalReplacedEntryTimestamps();
        Assert.NotEqual(0x0021, BinaryPrimitives.ReadUInt16LittleEndian(FindLocalHeader(template, "AndroidManifest.xml").AsSpan(12)));
        Assert.NotEqual(0x0021, BinaryPrimitives.ReadUInt16LittleEndian(FindLocalHeader(template, "resources.arsc").AsSpan(12)));

        var project = Store.Create("OrphanLfh");
        project.Manifest.PackageId = "com.lunet.games.orphanlfh";
        project.WriteText(ProjectStore.ManifestFileName, project.Manifest.ToJson());
        var sources = project.LoadSources().Select(s => new SourceFile(s.Path, s.Text)).ToArray();
        var compiled = new GameCompiler(new LoadedAssembliesReferenceProvider(typeof(Lunet.Game).Assembly))
            .Compile(GameBuildPipeline.StableAssemblyName(project), sources);
        Assert.True(compiled.Success, string.Join("\n", compiled.Diagnostics));
        var files = GameBuildPipeline.CollectPackageFiles(
            project, compiled.Assembly!, TestContext.Current.CancellationToken,
            runtimeThirdPartyRoot: Path.Combine(_root, "empty-tp-orphan"));
        var apk = OfflineGameApkBuilder.Build(
            template, files, project.Manifest.PackageId, project.Name, signer, project.Manifest.Orientation);

        // Orphan LFHs (old template bytes still in locals) must use fixed DOS date/time.
        AssertAllLocalHeadersNamed(apk, "AndroidManifest.xml", dosTime: 0, dosDate: 0x0021);
        AssertAllLocalHeadersNamed(apk, "resources.arsc", dosTime: 0, dosDate: 0x0021);
    }

    private static void AssertAllLocalHeadersNamed(byte[] apk, string entryName, ushort dosTime, ushort dosDate)
    {
        var name = Encoding.UTF8.GetBytes(entryName);
        int found = 0;
        for (int i = 0; i + 30 + name.Length <= apk.Length; i++)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(apk.AsSpan(i)) != 0x04034b50) continue;
            int n = BinaryPrimitives.ReadUInt16LittleEndian(apk.AsSpan(i + 26));
            if (n != name.Length) continue;
            if (!apk.AsSpan(i + 30, n).SequenceEqual(name)) continue;
            Assert.Equal(dosTime, BinaryPrimitives.ReadUInt16LittleEndian(apk.AsSpan(i + 10)));
            Assert.Equal(dosDate, BinaryPrimitives.ReadUInt16LittleEndian(apk.AsSpan(i + 12)));
            found++;
        }
        Assert.True(found >= 1, "Expected at least one local header for " + entryName);
    }

    private static byte[] FindLocalHeader(byte[] apk, string entryName)
    {
        var name = Encoding.UTF8.GetBytes(entryName);
        for (int i = 0; i + 30 + name.Length <= apk.Length; i++)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(apk.AsSpan(i)) != 0x04034b50) continue;
            int n = BinaryPrimitives.ReadUInt16LittleEndian(apk.AsSpan(i + 26));
            if (n != name.Length) continue;
            if (!apk.AsSpan(i + 30, n).SequenceEqual(name)) continue;
            return apk.AsSpan(i, 30 + n).ToArray();
        }
        throw new InvalidOperationException("Local header not found: " + entryName);
    }

    private static byte[] FindCentralHeader(byte[] apk, string entryName)
    {
        var name = Encoding.UTF8.GetBytes(entryName);
        for (int i = 0; i + 46 + name.Length <= apk.Length; i++)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(apk.AsSpan(i)) != 0x02014b50) continue;
            int n = BinaryPrimitives.ReadUInt16LittleEndian(apk.AsSpan(i + 28));
            if (n != name.Length) continue;
            if (!apk.AsSpan(i + 46, n).SequenceEqual(name)) continue;
            return apk.AsSpan(i, 46 + n).ToArray();
        }
        throw new InvalidOperationException("Central header not found: " + entryName);
    }

    private (byte[] Apk, BuildRecord Record) RunFullOfflineBuild(
        LunetProject project,
        IGameApkSigner signer,
        byte[] template,
        string toolchain,
        DateTimeOffset? builtAtUtc = null)
    {
        var staging = Path.Combine(Staging, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        var sources = project.LoadSources().Select(s => new SourceFile(s.Path, s.Text)).ToArray();
        var compiled = new GameCompiler(new LoadedAssembliesReferenceProvider(typeof(Lunet.Game).Assembly))
            .Compile(GameBuildPipeline.StableAssemblyName(project), sources);
        Assert.True(compiled.Success, string.Join("\n", compiled.Diagnostics));
        Assert.NotNull(compiled.Assembly);

        var files = GameBuildPipeline.CollectPackageFiles(
            project, compiled.Assembly!, TestContext.Current.CancellationToken,
            runtimeThirdPartyRoot: Path.Combine(_root, "empty-tp-build"));
        var apk = OfflineGameApkBuilder.Build(
            template, files, project.Manifest.PackageId, project.Name, signer, project.Manifest.Orientation);
        var sourceRevision = GameBuildPipeline.CaptureSourceRevision(
            project, toolchain, staging, TestContext.Current.CancellationToken);
        var diagnostics = compiled.Diagnostics
            .Select(d => new BuildDiagnostic(d.Severity.ToString(), d.Id, d.Message, d.FilePath, d.Line, d.Column))
            .ToArray();
        var record = GameBuildPipeline.CompleteBuild(
            project, apk, sourceRevision, toolchain,
            GameBuildPipeline.CertificateFingerprint(signer),
            diagnostics, reproducible: true, builtAtUtc: builtAtUtc);
        return (apk, record);
    }

    private static X509Certificate2 CreateTestCertificate(RSA rsa)
    {
        var request = new CertificateRequest(
            "CN=Lunet BuildRecord Test",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(
            new DateTimeOffset(2020, 1, 1, 0, 0, 0, TimeSpan.Zero),
            new DateTimeOffset(2040, 1, 1, 0, 0, 0, TimeSpan.Zero));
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

    private sealed class FixedTestSigner(RSA rsa, X509Certificate2 certificate) : IGameApkSigner
    {
        public byte[] CertificateDer => certificate.RawData;
        public byte[] PublicKeyDer => rsa.ExportSubjectPublicKeyInfo();
        public byte[] Sign(byte[] signedData) =>
            rsa.SignData(signedData, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
    }
}

/// <summary>
/// Tiny offline APK template with binary AXML + resources.arsc that OfflineGameApkBuilder can patch.
/// </summary>
internal static class MinimalApkTemplate
{
    public static byte[] Create() => CreateInternal(hostDos: null, replacedDos: null);

    /// <summary>
    /// Same template as <see cref="Create"/>, but <c>assets/host.txt</c> carries a non-canonical
    /// DOS timestamp in both Local File Header and Central Directory (Pity LUN-R16 check).
    /// </summary>
    public static byte[] CreateWithNonCanonicalHostTimestamps() =>
        CreateInternal(hostDos: (0x1234, 0x5678), replacedDos: null);

    /// <summary>
    /// Template where replaced entries (<c>AndroidManifest.xml</c>, <c>resources.arsc</c>) carry
    /// non-canonical DOS timestamps — their orphan LFHs must still normalize after Build.
    /// </summary>
    public static byte[] CreateWithNonCanonicalReplacedEntryTimestamps() =>
        CreateInternal(hostDos: null, replacedDos: (0x2345, 0x6789));

    private static byte[] CreateInternal((ushort Time, ushort Date)? hostDos, (ushort Time, ushort Date)? replacedDos)
    {
        var manifest = BuildManifestAxml();
        var resources = BuildResourcesArsc();
        using var ms = new MemoryStream();
        var centrals = new List<byte[]>();
        centrals.Add(replacedDos is { } rdManifest
            ? WriteStoredWithDos(ms, "AndroidManifest.xml", manifest, rdManifest.Time, rdManifest.Date)
            : WriteStored(ms, "AndroidManifest.xml", manifest));
        centrals.Add(replacedDos is { } rdArsc
            ? WriteStoredWithDos(ms, "resources.arsc", resources, rdArsc.Time, rdArsc.Date)
            : WriteStored(ms, "resources.arsc", resources));
        // Keep one non-replaced entry so oldCentral is exercised and still timestamp-normalized.
        centrals.Add(hostDos is { } hd
            ? WriteStoredWithDos(ms, "assets/host.txt", "lunet-host"u8.ToArray(), hd.Time, hd.Date)
            : WriteStored(ms, "assets/host.txt", "lunet-host"u8.ToArray()));
        int cdOffset = checked((int)ms.Position);
        foreach (var c in centrals) ms.Write(c);
        int cdSize = checked((int)ms.Position - cdOffset);
        var eocd = new byte[22];
        BinaryPrimitives.WriteUInt32LittleEndian(eocd.AsSpan(0), 0x06054b50);
        BinaryPrimitives.WriteUInt16LittleEndian(eocd.AsSpan(8), (ushort)centrals.Count);
        BinaryPrimitives.WriteUInt16LittleEndian(eocd.AsSpan(10), (ushort)centrals.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(eocd.AsSpan(12), (uint)cdSize);
        BinaryPrimitives.WriteUInt32LittleEndian(eocd.AsSpan(16), (uint)cdOffset);
        ms.Write(eocd);
        return ms.ToArray();
    }

    private static byte[] WriteStored(Stream output, string name, byte[] data)
    {
        MethodInfo writeStored = typeof(OfflineGameApkBuilder).GetMethod(
            "WriteStoredEntry", BindingFlags.Static | BindingFlags.NonPublic)
            ?? throw new InvalidOperationException("WriteStoredEntry missing.");
        return (byte[])(writeStored.Invoke(null, [output, name, data])
            ?? throw new InvalidOperationException("central missing"));
    }

    /// <summary>STORED local+central with caller-chosen DOS timestamps (no 4-byte align padding).</summary>
    private static byte[] WriteStoredWithDos(Stream output, string name, byte[] data, ushort dosTime, ushort dosDate)
    {
        var encoded = Encoding.UTF8.GetBytes(name);
        uint crc = ZipCrc32(data);
        int offset = checked((int)output.Position);
        var local = new byte[30 + encoded.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(local.AsSpan(0), 0x04034b50);
        BinaryPrimitives.WriteUInt16LittleEndian(local.AsSpan(4), 20);
        BinaryPrimitives.WriteUInt16LittleEndian(local.AsSpan(6), 0x800);
        BinaryPrimitives.WriteUInt16LittleEndian(local.AsSpan(8), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(local.AsSpan(10), dosTime);
        BinaryPrimitives.WriteUInt16LittleEndian(local.AsSpan(12), dosDate);
        BinaryPrimitives.WriteUInt32LittleEndian(local.AsSpan(14), crc);
        BinaryPrimitives.WriteUInt32LittleEndian(local.AsSpan(18), (uint)data.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(local.AsSpan(22), (uint)data.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(local.AsSpan(26), (ushort)encoded.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(local.AsSpan(28), 0);
        encoded.CopyTo(local.AsSpan(30));
        output.Write(local);
        output.Write(data);

        var central = new byte[46 + encoded.Length];
        BinaryPrimitives.WriteUInt32LittleEndian(central.AsSpan(0), 0x02014b50);
        BinaryPrimitives.WriteUInt16LittleEndian(central.AsSpan(4), 20);
        BinaryPrimitives.WriteUInt16LittleEndian(central.AsSpan(6), 20);
        BinaryPrimitives.WriteUInt16LittleEndian(central.AsSpan(8), 0x800);
        BinaryPrimitives.WriteUInt16LittleEndian(central.AsSpan(10), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(central.AsSpan(12), dosTime);
        BinaryPrimitives.WriteUInt16LittleEndian(central.AsSpan(14), dosDate);
        BinaryPrimitives.WriteUInt32LittleEndian(central.AsSpan(16), crc);
        BinaryPrimitives.WriteUInt32LittleEndian(central.AsSpan(20), (uint)data.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(central.AsSpan(24), (uint)data.Length);
        BinaryPrimitives.WriteUInt16LittleEndian(central.AsSpan(28), (ushort)encoded.Length);
        BinaryPrimitives.WriteUInt32LittleEndian(central.AsSpan(42), (uint)offset);
        encoded.CopyTo(central.AsSpan(46));
        return central;
    }

    private static uint ZipCrc32(ReadOnlySpan<byte> data)
    {
        uint crc = ~0u;
        foreach (byte b in data)
        {
            crc ^= b;
            for (int n = 0; n < 8; n++) crc = (crc >> 1) ^ ((crc & 1) != 0 ? 0xEDB88320u : 0u);
        }
        return ~crc;
    }

    private static byte[] BuildResourcesArsc()
    {
        var arsc = new byte[512];
        const int nameAt = 128;
        BinaryPrimitives.WriteUInt16LittleEndian(arsc.AsSpan(nameAt - 12), 0x0200);
        Encoding.Unicode.GetBytes("io.lunet.game.smoke").CopyTo(arsc.AsSpan(nameAt));
        return arsc;
    }

    private static byte[] BuildManifestAxml()
    {
        // Strings required by OfflineGameApkBuilder patchers + orientation patcher.
        string[] strings =
        [
            "io.lunet.game.smoke",
            "io.lunet.game.smoke.mono.MonoRuntimeProvider.__mono_init__",
            "Lunet Game",
            "activity",
            "screenOrientation",
        ];
        var stringData = new MemoryStream();
        var offsets = new uint[strings.Length];
        for (int i = 0; i < strings.Length; i++)
        {
            offsets[i] = (uint)stringData.Position;
            WriteUtf16String(stringData, strings[i]);
        }
        while ((stringData.Length & 3) != 0) stringData.WriteByte(0);

        const int poolHeaderSize = 28;
        int offsetsBytes = 4 * strings.Length;
        int stringsStart = poolHeaderSize + offsetsBytes;
        int poolSize = stringsStart + (int)stringData.Length;

        // activity start element with one screenOrientation int attribute.
        const int attrSize = 20;
        const int elementHeader = 16;
        const int attributeStart = 20;
        int elementSize = 16 + attributeStart + attrSize; // 56
        var element = new byte[elementSize];
        BinaryPrimitives.WriteUInt16LittleEndian(element.AsSpan(0), 0x0102); // START_ELEMENT
        BinaryPrimitives.WriteUInt16LittleEndian(element.AsSpan(2), (ushort)elementHeader);
        BinaryPrimitives.WriteInt32LittleEndian(element.AsSpan(4), elementSize);
        BinaryPrimitives.WriteInt32LittleEndian(element.AsSpan(8), 1); // line
        BinaryPrimitives.WriteInt32LittleEndian(element.AsSpan(12), -1); // comment
        BinaryPrimitives.WriteInt32LittleEndian(element.AsSpan(16), -1); // ns
        BinaryPrimitives.WriteInt32LittleEndian(element.AsSpan(20), 3); // name = activity
        BinaryPrimitives.WriteUInt16LittleEndian(element.AsSpan(24), (ushort)attributeStart);
        BinaryPrimitives.WriteUInt16LittleEndian(element.AsSpan(26), (ushort)attrSize);
        BinaryPrimitives.WriteUInt16LittleEndian(element.AsSpan(28), 1); // attributeCount
        BinaryPrimitives.WriteUInt16LittleEndian(element.AsSpan(30), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(element.AsSpan(32), 0);
        BinaryPrimitives.WriteUInt16LittleEndian(element.AsSpan(34), 0);
        int a = 16 + attributeStart;
        BinaryPrimitives.WriteInt32LittleEndian(element.AsSpan(a), -1); // attr ns
        BinaryPrimitives.WriteInt32LittleEndian(element.AsSpan(a + 4), 4); // screenOrientation
        BinaryPrimitives.WriteInt32LittleEndian(element.AsSpan(a + 8), -1); // raw
        BinaryPrimitives.WriteUInt16LittleEndian(element.AsSpan(a + 12), 8); // size
        element[a + 14] = 0;
        element[a + 15] = 0x10; // TYPE_INT_DEC
        BinaryPrimitives.WriteInt32LittleEndian(element.AsSpan(a + 16), 1); // portrait

        int total = 8 + poolSize + elementSize;
        var axml = new byte[total];
        BinaryPrimitives.WriteUInt16LittleEndian(axml.AsSpan(0), 0x0003); // RES_XML_TYPE
        BinaryPrimitives.WriteUInt16LittleEndian(axml.AsSpan(2), 8);
        BinaryPrimitives.WriteInt32LittleEndian(axml.AsSpan(4), total);

        int pool = 8;
        BinaryPrimitives.WriteUInt16LittleEndian(axml.AsSpan(pool), 0x0001); // string pool
        BinaryPrimitives.WriteUInt16LittleEndian(axml.AsSpan(pool + 2), (ushort)poolHeaderSize);
        BinaryPrimitives.WriteInt32LittleEndian(axml.AsSpan(pool + 4), poolSize);
        BinaryPrimitives.WriteInt32LittleEndian(axml.AsSpan(pool + 8), strings.Length);
        BinaryPrimitives.WriteInt32LittleEndian(axml.AsSpan(pool + 12), 0); // styles
        BinaryPrimitives.WriteInt32LittleEndian(axml.AsSpan(pool + 16), 0); // flags (UTF-16)
        BinaryPrimitives.WriteInt32LittleEndian(axml.AsSpan(pool + 20), stringsStart);
        BinaryPrimitives.WriteInt32LittleEndian(axml.AsSpan(pool + 24), 0); // stylesStart
        for (int i = 0; i < offsets.Length; i++)
            BinaryPrimitives.WriteUInt32LittleEndian(axml.AsSpan(pool + poolHeaderSize + 4 * i), offsets[i]);
        stringData.ToArray().CopyTo(axml.AsSpan(pool + stringsStart));
        element.CopyTo(axml.AsSpan(pool + poolSize));
        return axml;
    }

    private static void WriteUtf16String(Stream s, string value)
    {
        // char count (u16 LE) + UTF-16LE chars + 0x0000 terminator
        s.WriteByte((byte)value.Length);
        s.WriteByte((byte)(value.Length >> 8));
        var bytes = Encoding.Unicode.GetBytes(value);
        s.Write(bytes);
        s.WriteByte(0);
        s.WriteByte(0);
    }
}
