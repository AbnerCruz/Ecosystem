#if HUB_IDENTITY_LAB || HUB_IDENTITY_PILOT
using System.Security.Cryptography;
using System.Text;
using Android.Content;
using Android.Security.Keystore;
using Ecosystem.Identity.Client;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;

namespace HubApp;

// Prepared for a future private pilot; deliberately not wired to the synthetic login.
// Identity-specific alias and file name: changing issuer/client requires an explicit migration.
internal sealed class AndroidKeystoreRefreshTokenStore : IRefreshTokenStore
{
    private const string Label = "io.ecosystem.hub.pilot.refresh.v1";
    private const string Provider = "AndroidKeyStore";
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int MaxTokenBytes = 32 * 1024;
    private static readonly object Sync = new();
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly string _path;
    private readonly string _alias;
    private readonly byte[] _aad;

    public AndroidKeystoreRefreshTokenStore(Context context, Uri issuer, string clientId)
    {
        var dir = context.NoBackupFilesDir?.AbsolutePath
            ?? throw new SessionException("local_session_storage_unavailable");
        if (!issuer.IsAbsoluteUri || issuer.Scheme != Uri.UriSchemeHttps || issuer.UserInfo.Length != 0 ||
            issuer.Query.Length != 0 || issuer.Fragment.Length != 0 || string.IsNullOrWhiteSpace(clientId) ||
            clientId.Any(char.IsControl) || clientId.Length > 256)
            throw new SessionException("local_session_binding_invalid");
        var binding = Utf8.GetBytes(issuer.AbsoluteUri.TrimEnd('/') + "\n" + clientId);
        _alias = Label + "." + Convert.ToHexString(SHA256.HashData(binding));
        _path = Path.Combine(dir, _alias);
        _aad = Utf8.GetBytes(_alias);
    }

    public string? Load()
    {
        lock (Sync)
        {
            try
            {
                // Missing file is the only normal absent-session outcome; IO denial/corruption is not.
                FileStream file;
                try { file = File.OpenRead(_path); }
                catch (FileNotFoundException) { return null; }
                using (file)
                {
                    if (file.Length < 1 + NonceSize + TagSize + 1 || file.Length > 1 + NonceSize + TagSize + MaxTokenBytes)
                        throw new InvalidDataException();
                    var envelope = new byte[(int)file.Length];
                    file.ReadExactly(envelope);
                    if (envelope[0] != 1) throw new InvalidDataException();
                    using var keys = Open();
                    using var key = keys.GetKey(_alias, null)
                        ?? throw new InvalidDataException();
                    using var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
                    using var iv = new GCMParameterSpec(TagSize * 8, envelope[1..(1 + NonceSize)]);
                    cipher.Init(Javax.Crypto.CipherMode.DecryptMode, key, iv);
                    cipher.UpdateAAD(_aad);
                    var bytes = cipher.DoFinal(envelope[(1 + NonceSize)..]) ?? throw new InvalidDataException();
                    try { return Utf8.GetString(bytes); }
                    finally { CryptographicOperations.ZeroMemory(bytes); }
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            { throw new SessionException("local_session_read_failed"); }
        }
    }

    public void Save(string? refreshToken)
    {
        lock (Sync)
        {
            try
            {
                using var keys = Open();
                if (refreshToken is null)
                {
                    // Key deletion is attempted even if file deletion fails, and vice versa.
                    try { keys.DeleteEntry(_alias); }
                    finally { File.Delete(_path); }
                    return;
                }

                var bytes = Utf8.GetBytes(refreshToken);
                try
                {
                    if (bytes.Length == 0 || bytes.Length > MaxTokenBytes) throw new InvalidDataException();
                    using var generated = GetOrCreate(keys);
                    using var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
                    cipher.Init(Javax.Crypto.CipherMode.EncryptMode, generated);
                    cipher.UpdateAAD(_aad);
                    var encrypted = cipher.DoFinal(bytes) ?? throw new InvalidDataException();
                    var nonce = cipher.GetIV() ?? throw new InvalidDataException();
                    if (nonce.Length != NonceSize || encrypted.Length != bytes.Length + TagSize)
                        throw new InvalidDataException();
                    var temporary = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            file.WriteByte(1);
                            file.Write(nonce);
                            file.Write(encrypted);
                            file.Flush(flushToDisk: true);
                        }
                        File.Move(temporary, _path, overwrite: true);
                    }
                    finally { File.Delete(temporary); }
                }
                finally { CryptographicOperations.ZeroMemory(bytes); }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            { throw new SessionException("local_session_write_failed"); }
        }
    }

    private static KeyStore Open()
    {
        var keys = KeyStore.GetInstance(Provider) ?? throw new InvalidOperationException();
        try { keys.Load(null, null); return keys; }
        catch { keys.Dispose(); throw; }
    }

    private IKey GetOrCreate(KeyStore keys)
    {
        var existing = keys.GetKey(_alias, null);
        if (existing is not null) return existing;
        // Never silently replace a lost key while a record is present.
        if (File.Exists(_path)) throw new InvalidDataException();
        using var builder = new KeyGenParameterSpec.Builder(_alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt);
        using var parameters = builder.SetBlockModes(KeyProperties.BlockModeGcm)!
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)!
            .SetKeySize(256)!
            .SetRandomizedEncryptionRequired(true)!
            .Build()!;
        using var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Provider)!;
        generator.Init(parameters);
        return generator.GenerateKey() ?? throw new InvalidOperationException();
    }
}
#endif
