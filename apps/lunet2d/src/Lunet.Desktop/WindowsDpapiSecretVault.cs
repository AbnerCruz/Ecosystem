using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Lunet.Core;

namespace Lunet.Desktop;

/// <summary>
/// LUN-R39 Windows backend: each secret is a DPAPI blob (<see cref="ProtectedData"/>,
/// <see cref="DataProtectionScope.CurrentUser"/>) under an app-private directory. Never plaintext.
/// <see cref="Get"/> returns null when absent; throws on decrypt/IO failure (fail closed).
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsDpapiSecretVault : ISecretVault
{
    private readonly string _directory;

    public WindowsDpapiSecretVault(string directory)
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("DPAPI ProtectedData is only available on Windows.");
        _directory = directory ?? throw new ArgumentNullException(nameof(directory));
    }

    public string? Get(string name)
    {
        var path = PathFor(name);
        try
        {
            var protectedBytes = Convert.FromBase64String(File.ReadAllText(path));
            var plain = ProtectedData.Unprotect(protectedBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
            try { return Encoding.UTF8.GetString(plain); }
            finally { CryptographicOperations.ZeroMemory(plain); }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("Falha ao ler o segredo no cofre DPAPI.", ex);
        }
    }

    public void Set(string name, string value)
    {
        Directory.CreateDirectory(_directory);
        var plain = Encoding.UTF8.GetBytes(value);
        byte[] protectedBytes;
        try { protectedBytes = ProtectedData.Protect(plain, optionalEntropy: null, DataProtectionScope.CurrentUser); }
        catch (CryptographicException ex) { throw new InvalidOperationException("O cofre DPAPI recusou gravar o segredo.", ex); }
        finally { CryptographicOperations.ZeroMemory(plain); }
        var path = PathFor(name);
        var temporary = path + ".tmp";
        try
        {
            File.WriteAllText(temporary, Convert.ToBase64String(protectedBytes));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("O cofre DPAPI recusou gravar o segredo.", ex);
        }
    }

    public void Delete(string name)
    {
        var path = PathFor(name);
        try { File.Delete(path); }
        catch (DirectoryNotFoundException) { }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("O cofre DPAPI recusou apagar o segredo.", ex);
        }
    }

    private string PathFor(string name) =>
        Path.Combine(_directory, Convert.ToHexString(Encoding.UTF8.GetBytes(name)).ToLowerInvariant() + ".dpapi");
}
