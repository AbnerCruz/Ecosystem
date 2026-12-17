using System.Text;

namespace Ecosystem.Identity.Client;

/// <summary>
/// Seals and opens the stored refresh token with a key the platform keeps (Android Keystore, Windows DPAPI, macOS Keychain...).
/// <see cref="Unprotect"/> returns null when the bytes cannot be opened (another device, another user, a rotated key, tampering):
/// the store then reads as signed out, so the person signs in again instead of the client trusting unknown bytes.
/// This library ships no protector: each client supplies its platform's, and tests use their own.
/// </summary>
public interface ISecretProtector
{
    byte[] Protect(byte[] plain);
    byte[]? Unprotect(byte[] sealedBytes);
}

/// <summary>
/// P11 (#1113), LABORATORY: refresh token kept in one file between runs, sealed by an <see cref="ISecretProtector"/>.
/// Writes are atomic (temporary file in the same folder, flushed, then moved over), so a crash leaves the old token or the new
/// one, never half of each; on Unix the file is created readable by its owner only. A missing, foreign or damaged file reads as
/// no session (fail closed); <see cref="LastProblem"/> says why. Saving null removes the file.
/// </summary>
public sealed class FileRefreshTokenStore : IRefreshTokenStore
{
    private static readonly byte[] Magic = "ECO-RT1\n"u8.ToArray();
    private readonly string _path;
    private readonly ISecretProtector _protector;
    private readonly Lock _lock = new();

    public FileRefreshTokenStore(string path, ISecretProtector protector)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(protector);
        _path = Path.GetFullPath(path);
        _protector = protector;
    }

    /// <summary>Why the last <see cref="Load"/> found no usable token although a file was there; null when there was no problem.</summary>
    public string? LastProblem { get; private set; }

    public string? Load()
    {
        lock (_lock)
        {
            LastProblem = null;
            byte[] bytes;
            try { bytes = File.ReadAllBytes(_path); }
            catch (FileNotFoundException) { return null; }
            catch (DirectoryNotFoundException) { return null; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { LastProblem = "unreadable: " + e.GetType().Name; return null; }

            if (bytes.Length <= Magic.Length || !bytes.AsSpan(0, Magic.Length).SequenceEqual(Magic)) { LastProblem = "not a token file"; return null; }
            byte[]? plain;
            try { plain = _protector.Unprotect(bytes[Magic.Length..]); }
            catch (Exception e) when (e is not OutOfMemoryException) { LastProblem = "cannot be opened: " + e.GetType().Name; return null; }
            if (plain is null) { LastProblem = "cannot be opened here"; return null; }
            try { return plain.Length == 0 ? null : new UTF8Encoding(false, true).GetString(plain); }
            catch (DecoderFallbackException) { LastProblem = "damaged"; return null; }
            finally { Array.Clear(plain); }
        }
    }

    public void Save(string? refreshToken)
    {
        lock (_lock)
        {
            if (string.IsNullOrEmpty(refreshToken))
            {
                if (File.Exists(_path)) File.Delete(_path);
                return;
            }

            var dir = Path.GetDirectoryName(_path)!;
            Directory.CreateDirectory(dir);
            var plain = Encoding.UTF8.GetBytes(refreshToken);
            byte[] sealedBytes;
            try { sealedBytes = _protector.Protect(plain); }
            finally { Array.Clear(plain); }

            var tmp = Path.Combine(dir, "." + Path.GetFileName(_path) + "." + Guid.NewGuid().ToString("N") + ".tmp");
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            try
            {
                using (var f = new FileStream(tmp, options))
                {
                    f.Write(Magic);
                    f.Write(sealedBytes);
                    f.Flush(flushToDisk: true);
                }
                File.Move(tmp, _path, overwrite: true);
            }
            catch
            {
                try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                throw;
            }
        }
    }
}
