using System.Security.Cryptography;
using System.Text;
using Ecosystem.Identity.Client;

namespace Urbe.AndroidHost;

// The caller supplies the approved Numa profile. No token is stored in the document vault.
internal abstract class NumaRefreshStore : IRefreshTokenStore
{
    private static readonly object Gate = new();
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private const int Limit = 32768;
    protected const int Nonce = 12, Tag = 16;
    protected readonly string Alias;
    protected readonly byte[] Binding;
    private readonly string _path;

    protected NumaRefreshStore(string directory, string package, Uri issuer, string clientId)
    {
        if (!Path.IsPathFullyQualified(directory) || string.IsNullOrWhiteSpace(package) ||
            !issuer.IsAbsoluteUri || issuer.Scheme != Uri.UriSchemeHttps || issuer.UserInfo.Length != 0 ||
            issuer.Query.Length != 0 || issuer.Fragment.Length != 0 || string.IsNullOrWhiteSpace(clientId))
            throw new SessionException("invalid_numa_profile");
        Binding = SHA256.HashData(Utf8.GetBytes(FormattableString.Invariant(
            $"numa.eco.refresh.v1:{package.Length}:{package}{issuer.AbsoluteUri.Length}:{issuer.AbsoluteUri}{clientId}")));
        Alias = "numa.eco.refresh.v1." + Convert.ToHexString(Binding);
        _path = Path.Combine(directory, Alias);
    }

    // Non-secret, scoped to this app/issuer/client in NoBackupFilesDir. A logout or an
    // expired session must not immediately sign the user back in from the SSO browser.
    internal bool MayStartBrowser => !File.Exists(_path + ".visited");

    internal void RememberBrowserVisit()
    {
        try
        {
            using var marker = new FileStream(_path + ".visited", FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
            marker.Flush(true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { throw new SessionException("numa_store_write_failed"); }
    }

    protected abstract byte[] Encrypt(byte[] clear, bool allowCreate);
    protected abstract byte[] Decrypt(byte[] envelope);
    protected abstract void DeleteKey();

    public string? Load()
    {
        lock (Gate)
        {
            try
            {
                FileStream input;
                try { input = File.OpenRead(_path); }
                catch (FileNotFoundException) { return null; }
                using (input)
                {
                    if (input.Length is <= Nonce + Tag or > Limit + Nonce + Tag) throw new InvalidDataException();
                    var envelope = new byte[(int)input.Length];
                    input.ReadExactly(envelope);
                    var clear = Decrypt(envelope);
                    try { return Utf8.GetString(clear); }
                    finally { CryptographicOperations.ZeroMemory(clear); }
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            { throw new SessionException("numa_store_read_failed"); }
        }
    }

    public void Save(string? refreshToken)
    {
        lock (Gate)
        {
            try
            {
                if (refreshToken is null)
                {
                    try { DeleteKey(); }
                    finally { File.Delete(_path); }
                    return;
                }
                if (Utf8.GetByteCount(refreshToken) is 0 or > Limit) throw new InvalidDataException();
                var clear = Utf8.GetBytes(refreshToken);
                byte[] envelope;
                try { envelope = Encrypt(clear, !File.Exists(_path)); }
                finally { CryptographicOperations.ZeroMemory(clear); }
                var temp = _path + "." + Guid.NewGuid().ToString("N");
                try
                {
                    using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    {
                        output.Write(envelope);
                        output.Flush(true);
                    }
                    File.Move(temp, _path, overwrite: true);
                }
                finally { File.Delete(temp); }
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            { throw new SessionException("numa_store_write_failed"); }
        }
    }
}
