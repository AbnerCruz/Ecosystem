using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Lunet.Core;

/// <summary>
/// Read-only verification of an APK artifact: whole-file SHA-256, APK Signature Scheme v2
/// digests, cryptographic signature, and signer certificate fingerprint. Artifacts are not
/// trusted by default — missing or invalid v2 signing, tampered ZIP payload/central directory,
/// digest mismatch, hash mismatch or fingerprint mismatch all refuse verification.
/// </summary>
public static class ApkArtifactVerifier
{
    private const uint EocdMagic = 0x06054b50;
    private const uint SigIdV2 = 0x7109871a;
    private const uint RsaPkcs1Sha256 = 0x0103;
    private const uint RsaPssSha256 = 0x0101;
    private const uint EcdsaSha256 = 0x0201;
    private static readonly byte[] SigMagic = Encoding.ASCII.GetBytes("APK Sig Block 42");

    public static ApkArtifactVerificationResult Verify(
        byte[] apk,
        string? expectedArtifactSha256 = null,
        string? expectedSignerFingerprintSha256 = null)
    {
        ArgumentNullException.ThrowIfNull(apk);
        string artifactSha256 = Hex(SHA256.HashData(apk));

        if (!string.IsNullOrWhiteSpace(expectedArtifactSha256) &&
            !HexEquals(artifactSha256, expectedArtifactSha256))
        {
            return Fail(artifactSha256, null, "Hash SHA-256 do artefato diverge do valor esperado.");
        }

        if (!TryLocateSigningBlock(apk, out int blockStart, out int blockSize, out int cdOffset, out int cdSize, out int eocd,
                out string? locateError))
        {
            return Fail(artifactSha256, null, locateError ?? "APK sem bloco de assinatura v2 válido.");
        }

        // blockSize is the APK Signing Block size field (excludes the leading u64, includes trailing size+magic).
        if (!TryParseV2Signer(apk.AsSpan(blockStart + 8, blockSize), out byte[] signedData, out byte[] signature,
                out uint algorithmId, out byte[] certificateDer, out byte[] publicKeyDer, out byte[] expectedDigest,
                out string? parseError))
        {
            return Fail(artifactSha256, null, parseError ?? "Bloco APK Signature Scheme v2 inválido.");
        }

        string fingerprint = Hex(SHA256.HashData(certificateDer));
        if (!string.IsNullOrWhiteSpace(expectedSignerFingerprintSha256) &&
            !HexEquals(fingerprint, expectedSignerFingerprintSha256))
        {
            return Fail(artifactSha256, fingerprint, "Fingerprint SHA-256 do certificado diverge do valor esperado.");
        }

        // Digests cover contents before the signing block, the central directory, and EOCD
        // with the CD offset rewritten to the signing-block start (pre-insertion layout).
        var eocdForDigest = apk.AsSpan(eocd, apk.Length - eocd).ToArray();
        W32(eocdForDigest, 16, (uint)blockStart);
        byte[] actualDigest = ApkDigest(
            apk.AsSpan(0, blockStart),
            apk.AsSpan(cdOffset, cdSize),
            eocdForDigest);
        if (!CryptographicOperations.FixedTimeEquals(actualDigest, expectedDigest))
        {
            return Fail(artifactSha256, fingerprint, "Digest APK Signature Scheme v2 não confere (artefato adulterado).");
        }

        if (!VerifySignature(algorithmId, signedData, signature, publicKeyDer, certificateDer, out string? cryptoError))
        {
            return Fail(artifactSha256, fingerprint, cryptoError ?? "Assinatura criptográfica v2 inválida.");
        }

        return new ApkArtifactVerificationResult
        {
            Verified = true,
            ArtifactSha256 = artifactSha256,
            SignerFingerprintSha256 = fingerprint,
            FailureReason = null
        };
    }

    private static ApkArtifactVerificationResult Fail(string artifactSha256, string? fingerprint, string reason) =>
        new()
        {
            Verified = false,
            ArtifactSha256 = artifactSha256,
            SignerFingerprintSha256 = fingerprint,
            FailureReason = reason
        };

    private static bool TryLocateSigningBlock(byte[] apk, out int blockStart, out int blockSize, out int cdOffset,
        out int cdSize, out int eocd, out string? error)
    {
        blockStart = blockSize = cdOffset = cdSize = eocd = 0;
        error = null;
        try
        {
            eocd = FindEocd(apk);
            // CheckedOffset must run in this try: ZIP64 0xFFFFFFFF and out-of-range offsets
            // become Fail (not an unhandled InvalidDataException).
            cdSize = CheckedOffset(U32(apk, eocd + 12), apk.Length);
            cdOffset = CheckedOffset(U32(apk, eocd + 16), apk.Length);
        }
        catch (InvalidDataException ex)
        {
            error = ex.Message;
            return false;
        }

        // Exact adjacency: CD must end where EOCD begins (gap or overlap both refuse).
        if (cdOffset + (long)cdSize != eocd)
        {
            error = "Diretório central do APK inválido.";
            return false;
        }

        if (cdOffset < 24 || !apk.AsSpan(cdOffset - 16, 16).SequenceEqual(SigMagic))
        {
            error = "APK sem bloco APK Signature Scheme v2 (artefato não confiável por padrão).";
            return false;
        }

        ulong size = U64(apk, cdOffset - 24);
        if (size < 24 || size > (ulong)(cdOffset - 8))
        {
            error = "Bloco de assinatura APK com tamanho inválido.";
            return false;
        }

        blockSize = checked((int)size);
        blockStart = cdOffset - 8 - blockSize;
        if (blockStart < 0 || blockStart + 8 + blockSize != cdOffset)
        {
            error = "Bloco de assinatura APK mal posicionado.";
            return false;
        }

        ulong leading = U64(apk, blockStart);
        if (leading != size)
        {
            error = "Tamanhos do bloco de assinatura APK inconsistentes.";
            return false;
        }

        return true;
    }

    private static bool TryParseV2Signer(ReadOnlySpan<byte> blockWithoutLeadingSize, out byte[] signedData,
        out byte[] signature, out uint algorithmId, out byte[] certificateDer, out byte[] publicKeyDer,
        out byte[] expectedDigest, out string? error)
    {
        signedData = signature = certificateDer = publicKeyDer = expectedDigest = [];
        algorithmId = 0;
        error = null;

        // blockWithoutLeadingSize is the region after the leading u64 size, through trailing size+magic.
        // Pairs occupy [0 .. length-24); trailing size (8) + magic (16) = 24.
        if (blockWithoutLeadingSize.Length < 24)
        {
            error = "Bloco de assinatura APK truncado.";
            return false;
        }

        var pairs = blockWithoutLeadingSize[..^24];
        byte[]? v2Value = null;
        int pos = 0;
        while (pos + 8 <= pairs.Length)
        {
            ulong pairSize = U64(pairs, pos);
            pos += 8;
            if (pairSize < 4 || pairSize > (ulong)(pairs.Length - pos))
            {
                error = "Par ID-valor do bloco de assinatura inválido.";
                return false;
            }

            uint id = U32(pairs, pos);
            var value = pairs.Slice(pos + 4, checked((int)pairSize - 4)).ToArray();
            pos += checked((int)pairSize);
            if (id == SigIdV2)
            {
                if (v2Value is not null)
                {
                    error = "Mais de um bloco APK Signature Scheme v2.";
                    return false;
                }

                v2Value = value;
            }
        }

        if (pos != pairs.Length)
        {
            error = "Bloco de assinatura APK com preenchimento inválido.";
            return false;
        }

        if (v2Value is null)
        {
            error = "APK sem assinatura Scheme v2 embutida.";
            return false;
        }

        if (!TryReadLengthPrefixed(v2Value, 0, out var signers, out int afterSigners) || afterSigners != v2Value.Length)
        {
            error = "Sequência de signatários v2 inválida.";
            return false;
        }

        if (!TryReadLengthPrefixed(signers, 0, out var signer, out int afterFirstSigner) || afterFirstSigner != signers.Length)
        {
            error = "Signatário v2 único esperado e inválido.";
            return false;
        }

        if (!TryReadLengthPrefixed(signer, 0, out signedData, out int p) ||
            !TryReadLengthPrefixed(signer, p, out var signatures, out p) ||
            !TryReadLengthPrefixed(signer, p, out publicKeyDer, out p) ||
            p != signer.Length)
        {
            error = "Estrutura do signatário v2 inválida.";
            return false;
        }

        if (!TryReadLengthPrefixed(signatures, 0, out var signatureRecord, out int afterSig) || afterSig != signatures.Length)
        {
            error = "Registro de assinatura v2 inválido.";
            return false;
        }

        if (signatureRecord.Length < 4 ||
            !TryReadLengthPrefixed(signatureRecord, 4, out signature, out int afterSignatureBytes) ||
            afterSignatureBytes != signatureRecord.Length)
        {
            error = "Assinatura v2 malformada.";
            return false;
        }

        algorithmId = U32(signatureRecord, 0);

        if (!TryReadLengthPrefixed(signedData, 0, out var digests, out int sd) ||
            !TryReadLengthPrefixed(signedData, sd, out var certificates, out sd) ||
            !TryReadLengthPrefixed(signedData, sd, out _, out sd) ||
            sd != signedData.Length)
        {
            error = "Dados assinados v2 malformados.";
            return false;
        }

        if (!TryReadLengthPrefixed(digests, 0, out var digestRecord, out int afterDigest) || afterDigest != digests.Length)
        {
            error = "Digest v2 malformado.";
            return false;
        }

        if (digestRecord.Length < 4 ||
            U32(digestRecord, 0) != algorithmId ||
            !TryReadLengthPrefixed(digestRecord, 4, out expectedDigest, out int afterDigestBytes) ||
            afterDigestBytes != digestRecord.Length ||
            expectedDigest.Length != 32)
        {
            error = "Digest SHA-256 v2 ausente ou inconsistente com o algoritmo da assinatura.";
            return false;
        }

        if (!TryReadLengthPrefixed(certificates, 0, out certificateDer, out int afterCert) || afterCert != certificates.Length ||
            certificateDer.Length == 0)
        {
            error = "Certificado do signatário v2 ausente.";
            return false;
        }

        return true;
    }

    private static bool VerifySignature(uint algorithmId, byte[] signedData, byte[] signature, byte[] publicKeyDer,
        byte[] certificateDer, out string? error)
    {
        error = null;
        try
        {
            return algorithmId switch
            {
                RsaPkcs1Sha256 => VerifyRsa(signedData, signature, publicKeyDer, certificateDer, RSASignaturePadding.Pkcs1, out error),
                RsaPssSha256 => VerifyRsa(signedData, signature, publicKeyDer, certificateDer, RSASignaturePadding.Pss, out error),
                EcdsaSha256 => VerifyEcdsa(signedData, signature, publicKeyDer, certificateDer, out error),
                _ => FailCrypto($"Algoritmo de assinatura APK v2 não suportado: 0x{algorithmId:x4}.", out error)
            };
        }
        catch (CryptographicException ex)
        {
            error = "Falha ao verificar a assinatura criptográfica: " + ex.Message;
            return false;
        }
    }

    private static bool VerifyRsa(byte[] signedData, byte[] signature, byte[] publicKeyDer, byte[] certificateDer,
        RSASignaturePadding padding, out string? error)
    {
        error = null;
        using var rsa = RSA.Create();
        rsa.ImportSubjectPublicKeyInfo(publicKeyDer, out _);
        if (!PublicKeyMatchesCertificate(rsa, certificateDer, asymmetric: "RSA"))
        {
            error = "Chave pública RSA do bloco v2 não corresponde ao certificado embutido.";
            return false;
        }

        if (!rsa.VerifyData(signedData, signature, HashAlgorithmName.SHA256, padding))
        {
            error = "Assinatura RSA do bloco APK v2 não confere com a chave pública.";
            return false;
        }

        return true;
    }

    private static bool VerifyEcdsa(byte[] signedData, byte[] signature, byte[] publicKeyDer, byte[] certificateDer,
        out string? error)
    {
        error = null;
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportSubjectPublicKeyInfo(publicKeyDer, out _);
        if (!PublicKeyMatchesCertificate(ecdsa, certificateDer, asymmetric: "ECDSA"))
        {
            error = "Chave pública ECDSA do bloco v2 não corresponde ao certificado embutido.";
            return false;
        }

        if (!ecdsa.VerifyData(signedData, signature, HashAlgorithmName.SHA256))
        {
            error = "Assinatura ECDSA do bloco APK v2 não confere com a chave pública.";
            return false;
        }

        return true;
    }

    private static bool PublicKeyMatchesCertificate(AsymmetricAlgorithm key, byte[] certificateDer, string asymmetric)
    {
        using var cert = X509CertificateLoader.LoadCertificate(certificateDer);
        byte[] fromBlock = key.ExportSubjectPublicKeyInfo();
        byte[] fromCert = asymmetric switch
        {
            "RSA" => cert.GetRSAPublicKey()?.ExportSubjectPublicKeyInfo()
                     ?? throw new CryptographicException("Certificado sem chave RSA."),
            "ECDSA" => cert.GetECDsaPublicKey()?.ExportSubjectPublicKeyInfo()
                       ?? throw new CryptographicException("Certificado sem chave ECDSA."),
            _ => throw new CryptographicException("Tipo de chave não suportado.")
        };
        return CryptographicOperations.FixedTimeEquals(fromBlock, fromCert);
    }

    private static bool FailCrypto(string message, out string? error)
    {
        error = message;
        return false;
    }

    private static byte[] ApkDigest(ReadOnlySpan<byte> locals, ReadOnlySpan<byte> directory, ReadOnlySpan<byte> eocd)
    {
        var chunks = new List<byte[]>();
        static void Include(ReadOnlySpan<byte> bytes, List<byte[]> output)
        {
            for (int offset = 0; offset < bytes.Length; offset += 1024 * 1024)
            {
                var chunk = bytes.Slice(offset, Math.Min(1024 * 1024, bytes.Length - offset));
                var temp = new byte[5 + chunk.Length];
                temp[0] = 0xa5;
                W32(temp, 1, (uint)chunk.Length);
                chunk.CopyTo(temp.AsSpan(5));
                output.Add(SHA256.HashData(temp));
            }
        }

        Include(locals, chunks);
        Include(directory, chunks);
        Include(eocd, chunks);
        var aggregate = new byte[checked(5 + chunks.Count * 32)];
        aggregate[0] = 0x5a;
        W32(aggregate, 1, (uint)chunks.Count);
        for (int i = 0; i < chunks.Count; i++) chunks[i].CopyTo(aggregate, 5 + i * 32);
        return SHA256.HashData(aggregate);
    }

    private static bool TryReadLengthPrefixed(byte[] data, int offset, out byte[] value, out int next)
    {
        value = [];
        next = offset;
        if (offset < 0 || offset + 4 > data.Length) return false;
        int length = checked((int)U32(data, offset));
        if (length < 0 || offset + 4L + length > data.Length) return false;
        value = data.AsSpan(offset + 4, length).ToArray();
        next = offset + 4 + length;
        return true;
    }

    private static int FindEocd(byte[] zip)
    {
        for (int i = zip.Length - 22; i >= Math.Max(0, zip.Length - 65557); i--)
            if (U32(zip, i) == EocdMagic && i + 22 + U16(zip, i + 20) == zip.Length) return i;
        throw new InvalidDataException("APK sem EOCD ZIP válido.");
    }

    private static int CheckedOffset(uint value, int length)
    {
        if (value == 0xFFFFFFFFu)
            throw new InvalidDataException("Offset ZIP64 (0xFFFFFFFF) não suportado neste verificador.");
        if (value > (uint)length)
            throw new InvalidDataException("Offset APK inválido.");
        return (int)value;
    }

    private static string Hex(byte[] bytes) => Convert.ToHexStringLower(bytes);

    private static bool HexEquals(string actual, string expected)
    {
        static string Normalize(string value)
        {
            Span<char> buffer = stackalloc char[value.Length];
            int n = 0;
            foreach (char c in value)
            {
                if (c is ':' or ' ' or '-') continue;
                buffer[n++] = char.ToLowerInvariant(c);
            }

            return new string(buffer[..n]);
        }

        string a = Normalize(actual);
        string b = Normalize(expected);
        if (a.Length != b.Length || a.Length == 0 || a.Any(c => c is < '0' or > '9' and (< 'a' or > 'f')))
            return false;
        return CryptographicOperations.FixedTimeEquals(
            Convert.FromHexString(a),
            Convert.FromHexString(b));
    }

    private static ushort U16(byte[] b, int offset) => BinaryPrimitives.ReadUInt16LittleEndian(b.AsSpan(offset, 2));
    private static uint U32(byte[] b, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(offset, 4));
    private static ulong U64(byte[] b, int offset) => BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(offset, 8));
    private static uint U32(ReadOnlySpan<byte> b, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(b.Slice(offset, 4));
    private static ulong U64(ReadOnlySpan<byte> b, int offset) => BinaryPrimitives.ReadUInt64LittleEndian(b.Slice(offset, 8));
    private static void W32(byte[] b, int offset, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(offset, 4), v);
}

/// <summary>Structured outcome of <see cref="ApkArtifactVerifier.Verify"/> — never implied trust.</summary>
public sealed class ApkArtifactVerificationResult
{
    public required bool Verified { get; init; }
    public required string ArtifactSha256 { get; init; }
    public string? SignerFingerprintSha256 { get; init; }
    public string? FailureReason { get; init; }
}
