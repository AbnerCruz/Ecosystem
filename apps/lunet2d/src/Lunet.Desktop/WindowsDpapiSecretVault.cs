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
        if (!File.Exists(path)) return null;
        try
        {
            var protectedBytes = Convert.FromBase64String(File.ReadAllText(path));
            var plain = ProtectedData.Unprotect(protectedBytes, optionalEntropy: null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plain);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or IOException or UnauthorizedAccessException)
        {
            throw new InvalidOperationException("Falha ao ler o segredo no cofre DPAPI.", ex);
        }
    }

    public void Set(string name, string value)
    {
        Directory.CreateDirectory(_directory);
        var protectedBytes = ProtectedData.Protect(
            Encoding.UTF8.GetBytes(value),
            optionalEntropy: null,
            DataProtectionScope.CurrentUser);
        var path = PathFor(name);
        var temporary = path + ".tmp";
        File.WriteAllText(temporary, Convert.ToBase64String(protectedBytes));
        File.Move(temporary, path, overwrite: true);
    }

    public void Delete(string name)
    {
        var path = PathFor(name);
        if (File.Exists(path)) File.Delete(path);
    }

    private string PathFor(string name) =>
        Path.Combine(_directory, Convert.ToHexString(Encoding.UTF8.GetBytes(name)).ToLowerInvariant() + ".dpapi");
}
