using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Lunet.Core;

namespace Lunet.Desktop;

/// <summary>
/// LUN-R39 macOS backend: generic passwords in the login Keychain via Security.framework.
/// <see cref="Get"/> returns null when absent; throws on Keychain failure (fail closed).
/// </summary>
[SupportedOSPlatform("macos")]
public sealed class MacOsKeychainSecretVault : ISecretVault
{
    private const string Service = "io.lunet.studio";
    private const int ErrSecItemNotFound = -25300;

    public MacOsKeychainSecretVault()
    {
        if (!OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException("Keychain is only available on macOS.");
    }

    public string? Get(string name)
    {
        var account = ToUtf8(name);
        var service = ToUtf8(Service);
        IntPtr data = IntPtr.Zero;
        IntPtr item = IntPtr.Zero;
        try
        {
            var status = SecKeychainFindGenericPassword(
                IntPtr.Zero, (uint)service.Length, service, (uint)account.Length, account,
                out var length, out data, out item);
            if (status == ErrSecItemNotFound) return null;
            if (status != 0)
                throw new InvalidOperationException("Falha ao ler o segredo no Keychain (status " + status + ").");
            if (length == 0) return "";
            if (data == IntPtr.Zero) throw new InvalidOperationException("O Keychain não devolveu o segredo.");
            var bytes = new byte[length];
            Marshal.Copy(data, bytes, 0, (int)length);
            try { return Encoding.UTF8.GetString(bytes); }
            finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(bytes); }
        }
        finally
        {
            if (data != IntPtr.Zero) SecKeychainItemFreeContent(IntPtr.Zero, data);
            if (item != IntPtr.Zero) CFRelease(item);
        }
    }

    public void Set(string name, string value)
    {
        var account = ToUtf8(name);
        var service = ToUtf8(Service);
        var password = ToUtf8(value);
        IntPtr item = IntPtr.Zero;
        try
        {
            var found = SecKeychainFindGenericPassword(
                IntPtr.Zero, (uint)service.Length, service, (uint)account.Length, account,
                IntPtr.Zero, IntPtr.Zero, out item);
            int status;
            if (found == 0 && item != IntPtr.Zero)
                status = SecKeychainItemModifyAttributesAndData(item, IntPtr.Zero, (uint)password.Length, password);
            else if (found == ErrSecItemNotFound)
                status = SecKeychainAddGenericPassword(
                    IntPtr.Zero, (uint)service.Length, service, (uint)account.Length, account,
                    (uint)password.Length, password, IntPtr.Zero);
            else
                status = found;
            if (status != 0)
                throw new InvalidOperationException("Keychain recusou gravar o segredo (status " + status + ").");
        }
        finally
        {
            System.Security.Cryptography.CryptographicOperations.ZeroMemory(password);
            if (item != IntPtr.Zero) CFRelease(item);
        }
    }

    public void Delete(string name)
    {
        var account = ToUtf8(name);
        var service = ToUtf8(Service);
        IntPtr data = IntPtr.Zero;
        IntPtr item = IntPtr.Zero;
        try
        {
            var status = SecKeychainFindGenericPassword(
                IntPtr.Zero, (uint)service.Length, service, (uint)account.Length, account,
                out _, out data, out item);
            if (status == ErrSecItemNotFound) return;
            if (status != 0)
                throw new InvalidOperationException("Falha ao localizar o segredo no Keychain (status " + status + ").");
            if (item != IntPtr.Zero)
            {
                var deleted = SecKeychainItemDelete(item);
                if (deleted != 0)
                    throw new InvalidOperationException("Keychain recusou apagar o segredo (status " + deleted + ").");
            }
        }
        finally
        {
            if (data != IntPtr.Zero) SecKeychainItemFreeContent(IntPtr.Zero, data);
            if (item != IntPtr.Zero) CFRelease(item);
        }
    }

    private static byte[] ToUtf8(string value) => Encoding.UTF8.GetBytes(value);

    [DllImport("/System/Library/Frameworks/Security.framework/Security")]
    private static extern int SecKeychainAddGenericPassword(
        IntPtr keychain, uint serviceLength, byte[] service, uint accountLength, byte[] account,
        uint passwordLength, byte[] password, IntPtr itemRef);

    [DllImport("/System/Library/Frameworks/Security.framework/Security")]
    private static extern int SecKeychainFindGenericPassword(
        IntPtr keychain, uint serviceLength, byte[] service, uint accountLength, byte[] account,
        out uint passwordLength, out IntPtr passwordData, out IntPtr itemRef);

    [DllImport("/System/Library/Frameworks/Security.framework/Security")]
    private static extern int SecKeychainFindGenericPassword(
        IntPtr keychain, uint serviceLength, byte[] service, uint accountLength, byte[] account,
        IntPtr passwordLength, IntPtr passwordData, out IntPtr itemRef);

    [DllImport("/System/Library/Frameworks/Security.framework/Security")]
    private static extern int SecKeychainItemModifyAttributesAndData(IntPtr itemRef, IntPtr attrList, uint length, byte[] data);

    [DllImport("/System/Library/Frameworks/Security.framework/Security")]
    private static extern int SecKeychainItemDelete(IntPtr itemRef);

    [DllImport("/System/Library/Frameworks/Security.framework/Security")]
    private static extern int SecKeychainItemFreeContent(IntPtr attrList, IntPtr data);

    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern void CFRelease(IntPtr cf);
}
