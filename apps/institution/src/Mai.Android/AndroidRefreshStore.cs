using CryptographicOperations = System.Security.Cryptography.CryptographicOperations;
using SHA256 = System.Security.Cryptography.SHA256;
using System.Text;
using Android.Content;
using Android.Security.Keystore;
using Ecosystem.Identity.Client;
using Java.Security;
using Javax.Crypto;
using Javax.Crypto.Spec;
using Mai.Client;

namespace Mai.AndroidHost;

// Only the bound refresh record and unsent drafts survive process death. Never back up the
// ciphertext or share a key, token, or cookie with any other application.
internal sealed class AndroidRefreshStore : IRefreshTokenStore, IPrivateDraftStore
{
    private const int MaxBytes = 65536, Nonce = 12, Tag = 16;
    private const string Provider = "AndroidKeyStore";
    private static readonly object Gate = new();
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private readonly byte[] _binding, _draftBinding;
    private readonly string _alias, _path;

    internal AndroidRefreshStore(global::Android.Content.Context context, Installation profile)
    {
        _binding = SHA256.HashData(Utf8.GetBytes(string.Join("\n", "mai.refresh.v1", profile.Package,
            profile.CertificateSha256, profile.Instance, MaiProfile.Issuer, MaiProfile.Client, MaiProfile.Audience)));
        _draftBinding = SHA256.HashData(Utf8.GetBytes("mai.drafts.v1." + Convert.ToHexString(_binding)));
        _alias = "mai.refresh.v1." + Convert.ToHexString(_binding);
        _path = Path.Combine(context.NoBackupFilesDir?.AbsolutePath ?? throw new SessionException("no_private_storage"), _alias);
    }

    private static KeyStore Open()
    {
        var keys = KeyStore.GetInstance(Provider) ?? throw new InvalidOperationException();
        try { keys.Load(null, null); return keys; }
        catch { keys.Dispose(); throw; }
    }

    private IKey Generate()
    {
        using var builder = new KeyGenParameterSpec.Builder(_alias, KeyStorePurpose.Encrypt | KeyStorePurpose.Decrypt);
        using var spec = builder.SetBlockModes(KeyProperties.BlockModeGcm)!
            .SetEncryptionPaddings(KeyProperties.EncryptionPaddingNone)!
            .SetRandomizedEncryptionRequired(true)!.SetKeySize(256)!.Build()!;
        using var generator = KeyGenerator.GetInstance(KeyProperties.KeyAlgorithmAes, Provider)!;
        generator.Init(spec);
        return generator.GenerateKey() ?? throw new InvalidOperationException();
    }

    private const int DraftLimit = 2 * 1024 * 1024;
    public string? Load() => Read(_path,_binding,MaxBytes);
    public string? ReadDrafts() => Read(_path+".drafts",_draftBinding,DraftLimit);
    public void WriteDrafts(string? json) => Write(_path+".drafts",_draftBinding,DraftLimit,json,true);
    public void Save(string? value) => Write(_path,_binding,MaxBytes,value,false);

    private string? Read(string path,byte[] binding,int limit)
    {
        lock (Gate)
        {
            try
            {
                if (!File.Exists(path)) return null;
                using var input = File.OpenRead(path);
                if (input.Length <= Nonce + Tag || input.Length > Nonce + Tag + limit) throw new InvalidDataException();
                var nonce = new byte[Nonce];
                var payload = new byte[input.Length - Nonce];
                input.ReadExactly(nonce);
                input.ReadExactly(payload);
                using var keys = Open();
                using var key = keys.GetKey(_alias, null) ?? throw new InvalidDataException();
                using var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
                using var spec = new GCMParameterSpec(Tag * 8, nonce);
                cipher.Init(CipherMode.DecryptMode, key, spec);
                cipher.UpdateAAD(binding);
                var clear = cipher.DoFinal(payload) ?? throw new InvalidDataException();
                try { return Utf8.GetString(clear); }
                finally { CryptographicOperations.ZeroMemory(clear); }
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            { throw new SessionException("mai_store_read_failed"); }
        }
    }

    private void Write(string path,byte[] binding,int limit,string? value,bool drafts)
    {
        lock (Gate)
        {
            try
            {
                using var keys = Open();
                if (value == null)
                {
                    if (drafts) { File.Delete(path); return; }
                    try { keys.DeleteEntry(_alias); File.Delete(path + ".drafts"); }
                    finally { File.Delete(path); }
                    return;
                }
                var size = Utf8.GetByteCount(value);
                if (size < 1 || size > limit) throw new InvalidDataException();
                using var key = keys.GetKey(_alias, null) ??
                    (!drafts && !File.Exists(path) && !keys.ContainsAlias(_alias) ? Generate() : throw new InvalidDataException());
                using var cipher = Cipher.GetInstance("AES/GCM/NoPadding")!;
                cipher.Init(CipherMode.EncryptMode, key);
                cipher.UpdateAAD(binding);
                var clear = Utf8.GetBytes(value);
                byte[]? payload;
                try { payload = cipher.DoFinal(clear); }
                finally { CryptographicOperations.ZeroMemory(clear); }
                if (cipher.GetIV() is not { Length: Nonce } nonce || payload?.Length != clear.Length + Tag)
                    throw new InvalidDataException();
                var temp = path + ".new";
                try
                {
                    using (var output = File.Create(temp))
                    {
                        output.Write(nonce);
                        output.Write(payload);
                        output.Flush(true);
                    }
                    File.Move(temp, path, overwrite: true);
                }
                finally { File.Delete(temp); }
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            { throw new SessionException("mai_store_write_failed"); }
        }
    }
}
