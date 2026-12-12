using System.Net;
using System.Security.Cryptography;
using System.Text;
using Ecosystem.Identity.Client;

namespace Ecosystem.Sync.Tests;

/// <summary>TEST-ONLY protector (AES-GCM with a key held in memory), standing in for a platform keystore.</summary>
internal sealed class TestProtector : ISecretProtector
{
    private readonly byte[] _key = RandomNumberGenerator.GetBytes(32);
    public byte[] Protect(byte[] plain)
    {
        var nonce = RandomNumberGenerator.GetBytes(12);
        var cipher = new byte[plain.Length];
        var tag = new byte[16];
        using var aes = new AesGcm(_key, 16);
        aes.Encrypt(nonce, plain, cipher, tag);
        return [.. nonce, .. tag, .. cipher];
    }
    public byte[]? Unprotect(byte[] sealedBytes)
    {
        if (sealedBytes.Length < 28) return null;
        var plain = new byte[sealedBytes.Length - 28];
        using var aes = new AesGcm(_key, 16);
        try { aes.Decrypt(sealedBytes.AsSpan(0, 12), sealedBytes.AsSpan(28), sealedBytes.AsSpan(12, 16), plain); }
        catch (AuthenticationTagMismatchException) { return null; }
        return plain;
    }
}

/// <summary>P11 (#1113), laboratory: the refresh token survives a restart sealed on disk, and anything it cannot open reads as signed out.</summary>
public sealed class FileRefreshTokenStoreTests
{
    private static string NewPath() => Path.Combine(Directory.CreateTempSubdirectory("eco-rt-").FullName, "conta", "refresh.token");

    [Fact]
    public void Survives_A_Restart_IsSealed_OwnerOnly_AndSavingNullRemovesIt()
    {
        var path = NewPath();
        var protector = new TestProtector();
        Assert.Null(new FileRefreshTokenStore(path, protector).Load());

        new FileRefreshTokenStore(path, protector).Save("rt-segredo-123");
        var reopened = new FileRefreshTokenStore(path, protector);                       // a new instance, as after a restart
        Assert.Equal("rt-segredo-123", reopened.Load());
        Assert.Null(reopened.LastProblem);
        Assert.DoesNotContain("rt-segredo-123", Encoding.UTF8.GetString(File.ReadAllBytes(path)));
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));

        reopened.Save("rt-rotacionado-456");
        Assert.Equal("rt-rotacionado-456", new FileRefreshTokenStore(path, protector).Load());
        Assert.Single(Directory.GetFiles(Path.GetDirectoryName(path)!));                 // no temporary file left behind

        reopened.Save(null);
        Assert.False(File.Exists(path));
        Assert.Null(reopened.Load());
        Assert.Null(reopened.LastProblem);
    }

    [Fact]
    public void ForeignTamperedOrStrangeFiles_ReadAsSignedOut_WithAReason()
    {
        var path = NewPath();
        new FileRefreshTokenStore(path, new TestProtector()).Save("rt-de-outro-aparelho");

        var elsewhere = new FileRefreshTokenStore(path, new TestProtector());           // another key: another device or user
        Assert.Null(elsewhere.Load());
        Assert.Equal("cannot be opened here", elsewhere.LastProblem);
        Assert.Equal(SessionState.SignedOut, new AccountSession(new HttpClient(), Endpoints, elsewhere).State);

        var protector = new TestProtector();
        var store = new FileRefreshTokenStore(path, protector);
        store.Save("rt-valido");
        var bytes = File.ReadAllBytes(path); bytes[^1] ^= 0x01; File.WriteAllBytes(path, bytes);
        Assert.Null(store.Load());
        Assert.Equal("cannot be opened here", store.LastProblem);

        File.WriteAllText(path, "rt-em-texto-puro");
        Assert.Null(store.Load());
        Assert.Equal("not a token file", store.LastProblem);
    }

    private static IssuerEndpoints Endpoints => new(new Uri("https://issuer.invalid/authorize"), new Uri("https://issuer.invalid/token"),
        new Uri("https://issuer.invalid/revoke"), "cliente", new Uri("http://127.0.0.1/callback"));
}
