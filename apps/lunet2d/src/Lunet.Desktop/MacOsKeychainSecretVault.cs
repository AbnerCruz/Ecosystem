using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Lunet.Ai;

namespace Lunet.Desktop;

/// <summary>
/// LUN-R39 macOS backend: generic passwords in the login Keychain via Security.framework.
/// </summary>
[SupportedOSPlatform("macos")]
public sealed class MacOsKeychainSecretVault : ISecretVault
{
    private const string Service = "io.lunet.studio";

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
            if (status != 0 || data == IntPtr.Zero || length == 0) return null;
            var bytes = new byte[length];
            Marshal.Copy(data, bytes, 0, (int)length);
            return Encoding.UTF8.GetString(bytes);
        }
        finally
        {
            if (data != IntPtr.Zero) SecKeychainItemFreeContent(IntPtr.Zero, data);
            if (item != IntPtr.Zero) CFRelease(item);
        }
    }

    public void Set(string name, string value)
    {
        Delete(name);
        var account = ToUtf8(name);
        var service = ToUtf8(Service);
        var password = ToUtf8(value);
        var status = SecKeychainAddGenericPassword(
            IntPtr.Zero, (uint)service.Length, service, (uint)account.Length, account,
            (uint)password.Length, password, IntPtr.Zero);
        if (status != 0)
            throw new InvalidOperationException("Keychain recusou gravar o segredo (status " + status + ").");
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
            if (status == 0 && item != IntPtr.Zero)
                SecKeychainItemDelete(item);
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
    private static extern int SecKeychainItemDelete(IntPtr itemRef);

    [DllImport("/System/Library/Frameworks/Security.framework/Security")]
    private static extern int SecKeychainItemFreeContent(IntPtr attrList, IntPtr data);

    [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
    private static extern void CFRelease(IntPtr cf);
}
