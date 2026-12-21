using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Lunet.Core;

namespace Lunet.Tests;

public sealed class BuildRecordTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lunet-build-record-" + Guid.NewGuid().ToString("N"));
    private ProjectStore Store => new(Path.Combine(_root, "projects"));
    private string Staging => Path.Combine(_root, "staging");

    public BuildRecordTests() => Directory.CreateDirectory(_root);

    [Fact]
    public void PersistsAndReloadsBuildRecordFromDisk()
    {
        var project = Store.Create("PersistGame");
        var diagnostics = new[]
        {
            new BuildDiagnostic("Warning", "CS0219", "unused", "Game.cs", 3, 9),
        };
        var apk = "apk-bytes-v1"u8.ToArray();
        var record = BuildRecord.Create(
            artifact: apk,
            sourceRevision: "ABC123",
            toolchainVersion: "toolchain-test",
            signerFingerprint: "DEADBEEF",
            gameId: project.Manifest.GameId,
            packageId: project.Manifest.PackageId,
            version: project.Manifest.Version,
            diagnostics: diagnostics,
            reproducible: true,
            builtAtUtc: new DateTimeOffset(2026, 12, 21, 12, 0, 0, TimeSpan.Zero));

        var store = new BuildRecordStore(project);
        store.Save(record);

        var path = Path.Combine(project.Directory, BuildRecordStore.RelativeFilePath.Replace('/', Path.DirectorySeparatorChar));
        Assert.True(File.Exists(path));

        var loaded = store.Load();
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
    }

    [Fact]
    public void TwoReproducibleBuildsOfSameProjectShareCanonicalRecord()
    {
        var project = Store.Create("SameGame");
        project.WriteText("Content/Data/level.json", "{\"n\":1}");
        const string toolchain = "toolchain-repro-1";
        using var cert = CreateTestCertificate();
        var fingerprint = GameBuildPipeline.CertificateFingerprint(cert.RawData);
        var assembly = "game-dll-bytes"u8.ToArray();
        var apkPayload = BuildDeterministicApkProxy(assembly, project);

        var first = RunRecordedBuild(project, assembly, apkPayload, fingerprint, toolchain,
            builtAtUtc: new DateTimeOffset(2026, 12, 21, 10, 0, 0, TimeSpan.Zero));
        // Later wall-clock must not affect the canonical core.
        var second = RunRecordedBuild(project, assembly, apkPayload, fingerprint, toolchain,
            builtAtUtc: new DateTimeOffset(2026, 12, 21, 18, 30, 0, TimeSpan.Zero));

        Assert.NotEqual(first.BuiltAtUtc, second.BuiltAtUtc);
        Assert.Equal(first.ArtifactSha256, second.ArtifactSha256);
        Assert.Equal(first.SourceRevision, second.SourceRevision);
        Assert.Equal(first.SignerFingerprint, second.SignerFingerprint);
        Assert.Equal(first.Diagnostics, second.Diagnostics);
        Assert.True(first.CanonicalEquals(second));
        Assert.Equal(first.CanonicalDigest(), second.CanonicalDigest());

        var reloaded = new BuildRecordStore(project).Load();
        Assert.True(second.CanonicalEquals(reloaded));
        Assert.Equal(second.BuiltAtUtc, reloaded.BuiltAtUtc);
    }

    [Fact]
    public void ProjectChangeAltersSourceRevisionAndArtifactSha256()
    {
        var project = Store.Create("ChangingGame");
        project.WriteText("Content/Data/level.json", "before");
        const string toolchain = "toolchain-change-1";
        using var cert = CreateTestCertificate();
        var fingerprint = GameBuildPipeline.CertificateFingerprint(cert.RawData);

        var assemblyBefore = "dll-before"u8.ToArray();
        var apkBefore = BuildDeterministicApkProxy(assemblyBefore, project);
        var before = RunRecordedBuild(project, assemblyBefore, apkBefore, fingerprint, toolchain);

        project.WriteText("Game.cs", project.ReadText("Game.cs") + "\n// changed for LUN-R16");
        project.WriteText("Content/Data/level.json", "after");
        var assemblyAfter = "dll-after-changed"u8.ToArray();
        var apkAfter = BuildDeterministicApkProxy(assemblyAfter, project);
        var after = RunRecordedBuild(project, assemblyAfter, apkAfter, fingerprint, toolchain);

        Assert.NotEqual(before.SourceRevision, after.SourceRevision);
        Assert.NotEqual(before.ArtifactSha256, after.ArtifactSha256);
        Assert.False(before.CanonicalEquals(after));
        Assert.Equal(fingerprint, after.SignerFingerprint);
    }

    [Fact]
    public void CollectPackageFilesIncludesDllManifestContentAndAssetsOnly()
    {
        var project = Store.Create("PackageInputs");
        project.WriteText("Content/Data/a.json", "[]");
        project.WriteBytes("Assets/sprite.png", [1, 2, 3, 4]);
        project.WriteText("Notes/readme.md", "not packaged");
        var assembly = "dll"u8.ToArray();

        var files = GameBuildPipeline.CollectPackageFiles(project, assembly, TestContext.Current.CancellationToken);

        Assert.Equal(assembly, files["game/Game.dll"]);
        Assert.True(files.ContainsKey("game/lunet.json"));
        Assert.Equal("[]"u8.ToArray(), files["game/Content/Data/a.json"]);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, files["game/Assets/sprite.png"]);
        Assert.DoesNotContain(files.Keys, k => k.Contains("Notes/", StringComparison.Ordinal));
        Assert.DoesNotContain(files.Keys, k => k.EndsWith(".cs", StringComparison.OrdinalIgnoreCase));
    }

    private BuildRecord RunRecordedBuild(
        LunetProject project,
        byte[] assembly,
        byte[] apk,
        string signerFingerprint,
        string toolchain,
        DateTimeOffset? builtAtUtc = null)
    {
        var staging = Path.Combine(Staging, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        var files = GameBuildPipeline.CollectPackageFiles(project, assembly, TestContext.Current.CancellationToken);
        Assert.True(files.ContainsKey("game/Game.dll"));
        var sourceRevision = GameBuildPipeline.CaptureSourceRevision(
            project, toolchain, staging, TestContext.Current.CancellationToken);
        return GameBuildPipeline.CompleteBuild(
            project,
            apk,
            sourceRevision,
            toolchain,
            signerFingerprint,
            diagnostics: [new BuildDiagnostic("Info", "LUNET", "build ok")],
            reproducible: true,
            builtAtUtc: builtAtUtc);
    }

    /// <summary>
    /// Stand-in for OfflineGameApkBuilder output: same package inputs + same assembly
    /// yield the same artifact bytes without requiring the Android runtime template.
    /// </summary>
    private static byte[] BuildDeterministicApkProxy(byte[] assembly, LunetProject project)
    {
        var files = GameBuildPipeline.CollectPackageFiles(project, assembly);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData("lunet-apk-proxy-v1"u8);
        foreach (var (name, data) in files.OrderBy(kv => kv.Key, StringComparer.Ordinal))
        {
            hash.AppendData(System.Text.Encoding.UTF8.GetBytes(name));
            hash.AppendData(data);
        }
        // Expand to a non-trivial "apk" blob while remaining deterministic.
        var digest = hash.GetHashAndReset();
        var apk = new byte[digest.Length + assembly.Length + 16];
        digest.CopyTo(apk, 0);
        assembly.CopyTo(apk, digest.Length);
        return apk;
    }

    private static X509Certificate2 CreateTestCertificate()
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(
            "CN=Lunet BuildRecord Test",
            rsa,
            HashAlgorithmName.SHA256,
            RSASignaturePadding.Pkcs1);
        // Fixed not-before/not-after so fingerprint stays stable across calls in this process.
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
}
