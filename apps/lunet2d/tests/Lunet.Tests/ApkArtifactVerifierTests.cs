using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Lunet.Core;

namespace Lunet.Tests;

/// <summary>
/// LUN-R19: artifact is untrusted by default. Hash, APK Signature Scheme v2 digests/signature
/// and certificate fingerprint must all agree. Ephemeral in-memory RSA only — no keystores on disk.
/// </summary>
public sealed class ApkArtifactVerifierTests
{
    [Fact]
    public void ValidOfflineBuiltApk_PassesHashSignatureAndFingerprint()
    {
        using var keys = EphemeralRsaSigner.Create();
        byte[] apk = BuildSignedApk(keys);
        string hash = Convert.ToHexStringLower(SHA256.HashData(apk));
        string fingerprint = Convert.ToHexStringLower(SHA256.HashData(keys.CertificateDer));

        var result = ApkArtifactVerifier.Verify(apk, hash, fingerprint);

        Assert.True(result.Verified, result.FailureReason);
        Assert.Equal(hash, result.ArtifactSha256);
        Assert.Equal(fingerprint, result.SignerFingerprintSha256);
        Assert.Null(result.FailureReason);
    }

    [Fact]
    public void TamperingOneByteInPayload_IsRefused()
    {
        using var keys = EphemeralRsaSigner.Create();
        byte[] apk = BuildSignedApk(keys);
        FlipByteBeforeSigningBlock(apk);

        var result = ApkArtifactVerifier.Verify(apk);

        Assert.False(result.Verified);
        Assert.Contains("adulterado", result.FailureReason!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TamperingOneByteInCentralDirectory_IsRefused()
    {
        using var keys = EphemeralRsaSigner.Create();
        byte[] apk = BuildSignedApk(keys);
        FlipByteInCentralDirectory(apk);

        var result = ApkArtifactVerifier.Verify(apk);

        Assert.False(result.Verified);
        Assert.Contains("adulterado", result.FailureReason!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TamperingOneByteInSigningBlock_IsRefused()
    {
        using var keys = EphemeralRsaSigner.Create();
        byte[] apk = BuildSignedApk(keys);
        FlipByteInSigningBlock(apk);

        var result = ApkArtifactVerifier.Verify(apk);

        Assert.False(result.Verified);
        Assert.False(string.IsNullOrWhiteSpace(result.FailureReason));
    }

    [Fact]
    public void DivergentExpectedHash_IsRefused()
    {
        using var keys = EphemeralRsaSigner.Create();
        byte[] apk = BuildSignedApk(keys);
        string wrong = new string('a', 64);

        var result = ApkArtifactVerifier.Verify(apk, expectedArtifactSha256: wrong);

        Assert.False(result.Verified);
        Assert.Contains("Hash", result.FailureReason!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(apk)), result.ArtifactSha256);
    }

    [Fact]
    public void DivergentExpectedFingerprint_IsRefused()
    {
        using var keys = EphemeralRsaSigner.Create();
        byte[] apk = BuildSignedApk(keys);
        string wrong = new string('b', 64);

        var result = ApkArtifactVerifier.Verify(apk, expectedSignerFingerprintSha256: wrong);

        Assert.False(result.Verified);
        Assert.Contains("Fingerprint", result.FailureReason!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(keys.CertificateDer)), result.SignerFingerprintSha256);
    }

    [Fact]
    public void PlainZipWithoutV2Block_IsRefusedByDefault()
    {
        byte[] zip = BuildPlainZip();

        var result = ApkArtifactVerifier.Verify(zip);

        Assert.False(result.Verified);
        Assert.Contains("v2", result.FailureReason!, StringComparison.OrdinalIgnoreCase);
        Assert.Null(result.SignerFingerprintSha256);
    }

    [Fact]
    public void CentralDirectoryNotAdjacentToEocd_IsRefused()
    {
        byte[] zip = BuildPlainZipWithGapBeforeEocd();

        var result = ApkArtifactVerifier.Verify(zip);

        Assert.False(result.Verified);
        Assert.Contains("central", result.FailureReason!, StringComparison.OrdinalIgnoreCase);
        Assert.Null(result.SignerFingerprintSha256);
    }

    [Fact]
    public void Zip64OffsetMarker_IsRefusedWithoutThrowing()
    {
        byte[] zip = BuildPlainZip();
        int eocd = FindEocd(zip);
        // EOCD CD offset → ZIP64 sentinel; CheckedOffset must Fail, not throw out of Verify.
        BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(eocd + 16, 4), 0xFFFFFFFFu);

        var result = ApkArtifactVerifier.Verify(zip);

        Assert.False(result.Verified);
        Assert.Contains("ZIP64", result.FailureReason!, StringComparison.OrdinalIgnoreCase);
        Assert.Null(result.SignerFingerprintSha256);
    }

    [Fact]
    public void Zip64SizeMarker_IsRefusedWithoutThrowing()
    {
        byte[] zip = BuildPlainZip();
        int eocd = FindEocd(zip);
        BinaryPrimitives.WriteUInt32LittleEndian(zip.AsSpan(eocd + 12, 4), 0xFFFFFFFFu);

        var result = ApkArtifactVerifier.Verify(zip);

        Assert.False(result.Verified);
        Assert.Contains("ZIP64", result.FailureReason!, StringComparison.OrdinalIgnoreCase);
    }

    private static byte[] BuildSignedApk(EphemeralRsaSigner signer)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["game/Game.dll"] = Encoding.UTF8.GetBytes("fake-game-assembly"),
            ["game/Content/Data/check.txt"] = "lun-r19"u8.ToArray()
        };
        return OfflineGameApkBuilder.Build(
            BuildMinimalTemplate(),
            files,
            "io.lunet.game.r19test",
            "R19 Probe",
            signer);
    }

    /// <summary>
    /// Minimal APK-shaped ZIP that OfflineGameApkBuilder can patch and re-sign:
    /// binary AXML with the smoke package strings + one activity screenOrientation,
    /// and a tiny resources.arsc placeholder.
    /// </summary>
    private static byte[] BuildMinimalTemplate()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(zip, "AndroidManifest.xml", BuildSmokeManifest());
            WriteEntry(zip, "resources.arsc", new byte[] { 0x02, 0x00, 0x0C, 0x00, 0x08, 0x00, 0x00, 0x00 });
        }

        return stream.ToArray();
    }

    private static byte[] BuildPlainZip()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
            WriteEntry(zip, "readme.txt", "not an apk signature block"u8.ToArray());
        return stream.ToArray();
    }

    /// <summary>
    /// Well-formed EOCD with a deliberate gap between central directory end and EOCD
    /// (cdOffset + cdSize != eocd) so the adjacency check refuses.
    /// </summary>
    private static byte[] BuildPlainZipWithGapBeforeEocd()
    {
        byte[] zip = BuildPlainZip();
        int eocd = FindEocd(zip);
        const int gap = 7;
        var padded = new byte[zip.Length + gap];
        Buffer.BlockCopy(zip, 0, padded, 0, eocd);
        // gap bytes stay zero between CD and EOCD
        Buffer.BlockCopy(zip, eocd, padded, eocd + gap, zip.Length - eocd);
        return padded;
    }

    private static void WriteEntry(ZipArchive zip, string name, byte[] data)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
        using var output = entry.Open();
        output.Write(data);
    }

    private static byte[] BuildSmokeManifest()
    {
        // Mirrors GameApkOrientationTests binary AXML shape, with the strings Offline
        // packaging rewrites and the activity/screenOrientation pair orientation patching needs.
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
        W32(b, pool + 16, 0x100); // UTF-8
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
        W32(b, tag + 20, 0); // element: activity
        W16(b, tag + 24, 20);
        W16(b, tag + 26, 20);
        W16(b, tag + 28, 1);
        int a = tag + 36;
        W32(b, a, -1);
        W32(b, a + 4, 1); // screenOrientation
        W32(b, a + 8, -1);
        W16(b, a + 12, 8);
        b[a + 15] = 0x10;
        W32(b, a + 16, 1); // portrait
        return b;
    }

    private static void FlipByteBeforeSigningBlock(byte[] apk)
    {
        Locate(apk, out int blockStart, out _, out _, out _, out _);
        Assert.True(blockStart > 0);
        apk[blockStart / 2] ^= 0x01;
    }

    private static void FlipByteInCentralDirectory(byte[] apk)
    {
        Locate(apk, out _, out _, out int cdOffset, out int cdSize, out _);
        Assert.True(cdSize > 0);
        apk[cdOffset + Math.Min(10, cdSize - 1)] ^= 0x01;
    }

    private static void FlipByteInSigningBlock(byte[] apk)
    {
        Locate(apk, out int blockStart, out int blockSize, out _, out _, out _);
        // Flip a byte inside the v2 value pairs (after leading size, before trailing size+magic).
        int target = blockStart + 8 + Math.Min(20, Math.Max(0, blockSize - 25));
        apk[target] ^= 0x01;
    }

    private static void Locate(byte[] apk, out int blockStart, out int blockSize, out int cdOffset, out int cdSize,
        out int eocd)
    {
        eocd = FindEocd(apk);
        cdSize = (int)BinaryPrimitives.ReadUInt32LittleEndian(apk.AsSpan(eocd + 12, 4));
        cdOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(apk.AsSpan(eocd + 16, 4));
        Assert.True(cdOffset >= 24);
        Assert.True(apk.AsSpan(cdOffset - 16, 16).SequenceEqual(Encoding.ASCII.GetBytes("APK Sig Block 42")));
        blockSize = (int)BinaryPrimitives.ReadUInt64LittleEndian(apk.AsSpan(cdOffset - 24, 8));
        blockStart = cdOffset - 8 - blockSize;
    }

    private static int FindEocd(byte[] zip)
    {
        for (int i = zip.Length - 22; i >= Math.Max(0, zip.Length - 65557); i--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(i, 4)) == 0x06054b50u &&
                i + 22 + BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(i + 20, 2)) == zip.Length)
                return i;
        }

        throw new InvalidDataException("EOCD missing in test APK.");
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
                "CN=Lunet LUN-R19 Ephemeral",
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
