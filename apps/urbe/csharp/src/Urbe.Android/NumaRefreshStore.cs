using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Ecosystem.Identity.Client;
using Urbe.Client;

namespace Urbe.AndroidHost;

// The caller supplies the approved Numa profile. No token is stored in the document vault.
internal abstract class NumaRefreshStore : IRefreshTokenStore, INumaLocalSelection
{
    private static readonly object Gate = new();
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private const int TokenLimit = 32768, SelectionLimit = 4096, HeaderSize = 6;
    // An invalid UTF-8 leading byte separates structured records from every valid v1 token.
    private const byte RecordMarker = 0xFF, RecordVersion = 1;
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

    public string? Load() => LoadRecord()?.RefreshToken;

    public string? LoadSelection() => LoadRecord()?.Selection;

    private sealed record StoredSession(string RefreshToken, string? Selection);

    private StoredSession? LoadRecord()
    {
        lock (Gate)
        {
            try { return ReadRecord(); }
            catch (Exception e) when (e is not OutOfMemoryException)
            { throw new SessionException("numa_store_read_failed"); }
        }
    }

    private StoredSession? ReadRecord()
    {
        FileStream input;
        try { input = File.OpenRead(_path); }
        catch (FileNotFoundException) { return null; }
        using (input)
        {
            if (input.Length is <= Nonce + Tag or > TokenLimit + SelectionLimit + HeaderSize + Nonce + Tag)
                throw new InvalidDataException();
            var envelope = new byte[(int)input.Length];
            input.ReadExactly(envelope);
            var clear = Decrypt(envelope);
            try
            {
                if (clear[0] != RecordMarker)
                {
                    if (clear.Length > TokenLimit) throw new InvalidDataException();
                    return new(Utf8.GetString(clear), null);
                }
                if (clear.Length < HeaderSize || clear[1] != RecordVersion)
                    throw new InvalidDataException();
                var tokenLength = BinaryPrimitives.ReadInt32LittleEndian(clear.AsSpan(2, 4));
                var payloadLength = clear.Length - HeaderSize;
                if (tokenLength is < 1 or > TokenLimit || tokenLength > payloadLength ||
                    payloadLength - tokenLength > SelectionLimit)
                    throw new InvalidDataException();
                var selection = clear.AsSpan(HeaderSize + tokenLength);
                return new(Utf8.GetString(clear.AsSpan(HeaderSize, tokenLength)),
                    selection.IsEmpty ? null : Utf8.GetString(selection));
            }
            finally { CryptographicOperations.ZeroMemory(clear); }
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
                var record = ReadRecord();
                var next = new StoredSession(refreshToken, record?.Selection);
                try { WriteRecord(next, allowCreate: record == null); }
                catch (IOException) when (record != null && record.RefreshToken != refreshToken)
                {
                    // The issuer already consumed the old refresh. Only retry the local
                    // write, once, with the same key and the same vault selection.
                    var persisted = ReadRecord();
                    if (persisted == next) return;
                    if (persisted != record) throw;
                    WriteRecord(next, allowCreate: false);
                }
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            { throw new SessionException("numa_store_write_failed"); }
        }
    }

    public void SaveSelection(string? value)
    {
        lock (Gate)
        {
            try
            {
                var record = ReadRecord();
                // A delayed selection after logout cannot create a session or a KeyStore entry.
                if (record == null || record.Selection == value) return;
                if (value != null && Utf8.GetByteCount(value) == 0) throw new InvalidDataException();
                WriteRecord(record with { Selection = value }, allowCreate: false);
            }
            catch (Exception e) when (e is not OutOfMemoryException)
            { throw new SessionException("numa_store_write_failed"); }
        }
    }

    private void WriteRecord(StoredSession record, bool allowCreate)
    {
        var tokenLength = Utf8.GetByteCount(record.RefreshToken);
        var selectionLength = record.Selection == null ? 0 : Utf8.GetByteCount(record.Selection);
        if (tokenLength is < 1 or > TokenLimit || selectionLength > SelectionLimit)
            throw new InvalidDataException();
        var clear = new byte[HeaderSize + tokenLength + selectionLength];
        byte[] envelope;
        try
        {
            clear[0] = RecordMarker;
            clear[1] = RecordVersion;
            BinaryPrimitives.WriteInt32LittleEndian(clear.AsSpan(2, 4), tokenLength);
            Utf8.GetBytes(record.RefreshToken, clear.AsSpan(HeaderSize, tokenLength));
            if (record.Selection != null)
                Utf8.GetBytes(record.Selection, clear.AsSpan(HeaderSize + tokenLength));
            envelope = Encrypt(clear, allowCreate);
        }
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
}
