using Android.Content;
using Android.Security.Keystore;
using Ecosystem.Identity.Client;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;

namespace Urbe.AndroidHost;

internal sealed class AndroidRefreshStore(Context context, Uri issuer, string clientId)
    : NumaRefreshStore(context.NoBackupFilesDir?.AbsolutePath ?? throw new SessionException("no_private_storage"),
        context.PackageName ?? throw new SessionException("no_package"), issuer, clientId)
{
    private const string Provider = "AndroidKeyStore";
    private static KeyStore Open()
    {
        var keys = KeyStore.GetInstance(Provider) ?? throw new InvalidOperationException();
        try { keys.Load(null, null); return keys; }
        catch { keys.Dispose(); throw; }
    }

    private IKey Generate()
    {
        using var builder = new KeyGenParameterSpec.Builder(Alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt);
        using var spec = builder.SetBlockModes(KeyProperties.BlockModeGcm)!
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)!
            .SetRandomizedEncryptionRequired(true)!.SetKeySize(256)!.Build()!;
        using var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Provider)!;
        generator.Init(spec);
        return generator.GenerateKey() ?? throw new InvalidOperationException();
    }

    protected override byte[] Encrypt(byte[] clear, bool allowCreate)
    {
        using var keys = Open();
        using var key = keys.GetKey(Alias, null) ??
            (allowCreate && !keys.ContainsAlias(Alias) ? Generate() : throw new InvalidDataException());
        using var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
        cipher.Init(CipherMode.EncryptMode, key);
        cipher.UpdateAAD(Binding);
        var iv = cipher.GetIV();
        var sealedBytes = cipher.DoFinal(clear);
        if (iv is not { Length: Nonce } || sealedBytes?.Length != clear.Length + Tag)
            throw new InvalidDataException();
        return [.. iv, .. sealedBytes];
    }

    protected override byte[] Decrypt(byte[] envelope)
    {
        using var keys = Open();
        using var key = keys.GetKey(Alias, null) ?? throw new InvalidDataException();
        using var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
        using var spec = new GCMParameterSpec(Tag * 8, envelope[..Nonce]);
        cipher.Init(CipherMode.DecryptMode, key, spec);
        cipher.UpdateAAD(Binding);
        return cipher.DoFinal(envelope[Nonce..]) ?? throw new InvalidDataException();
    }

    protected override void DeleteKey()
    {
        using var keys = Open();
        keys.DeleteEntry(Alias);
    }
}
