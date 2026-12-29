using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using Lunet.Core;

namespace Lunet.Desktop;

/// <summary>
/// LUN-R39 Linux backend: freedesktop Secret Service via libsecret.
/// Returns unavailable quickly when D-Bus or libsecret is missing; never falls back to plaintext.
/// <see cref="Get"/> returns null when absent; throws on Secret Service failure (fail closed).
/// </summary>
[SupportedOSPlatform("linux")]
public sealed class LinuxLibsecretSecretVault : ISecretVault
{
    private const string SchemaName = "io.lunet.studio.Secret";
    private readonly IntPtr _schema;

    private LinuxLibsecretSecretVault(IntPtr schema) => _schema = schema;

    /// <summary>
    /// Opens libsecret when the session bus and library are present. Null when unavailable
    /// (headless CI, no Secret Service). Probe is bounded so startup does not hang.
    /// </summary>
    public static LinuxLibsecretSecretVault? TryCreate()
    {
        if (!OperatingSystem.IsLinux()) return null;
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS")))
            return null;

        try
        {
            if (!NativeLibrary.TryLoad("libsecret-1.so.0", out _))
                return null;
            // g_cancellable_* lives in libgio, not libgobject (Pity B2).
            if (!NativeLibrary.TryLoad("libgio-2.0.so.0", out _))
                return null;
            if (!NativeLibrary.TryLoad("libgobject-2.0.so.0", out _))
                return null;
        }
        catch (Exception)
        {
            return null;
        }

        LinuxLibsecretSecretVault? created = null;
        Exception? fault = null;
        var task = Task.Run(() =>
        {
            try { created = OpenSchema(); }
            catch (Exception ex) { fault = ex; }
        });
        if (!task.Wait(TimeSpan.FromMilliseconds(750)) || fault is not null)
            return null;
        return created;
    }

    private static LinuxLibsecretSecretVault? OpenSchema()
    {
        var name = StringToUtf8(SchemaName);
        var attrKey = StringToUtf8("key");
        var schema = secret_schema_new(name, 0, attrKey, 0 /* SECRET_SCHEMA_ATTRIBUTE_STRING */, IntPtr.Zero);
        if (schema == IntPtr.Zero) return null;

        var cancellable = g_cancellable_new();
        try
        {
            using var timer = new Timer(_ => g_cancellable_cancel(cancellable), null, 600, Timeout.Infinite);
            var error = IntPtr.Zero;
            var service = secret_service_get_sync(0, cancellable, ref error);
            if (error != IntPtr.Zero || service == IntPtr.Zero)
            {
                secret_schema_unref(schema);
                return null;
            }
            g_object_unref(service);
        }
        finally
        {
            g_object_unref(cancellable);
        }

        return new LinuxLibsecretSecretVault(schema);
    }

    public string? Get(string name)
    {
        var key = StringToUtf8(name);
        var error = IntPtr.Zero;
        var ptr = secret_password_lookup_sync(_schema, IntPtr.Zero, ref error, StringToUtf8("key"), key, IntPtr.Zero);
        if (error != IntPtr.Zero)
            throw new InvalidOperationException("Falha ao ler o segredo no Secret Service.");
        if (ptr == IntPtr.Zero) return null;
        try { return Marshal.PtrToStringUTF8(ptr); }
        finally { secret_password_free(ptr); }
    }

    public void Set(string name, string value)
    {
        var key = StringToUtf8(name);
        var label = StringToUtf8("Lunet · " + name);
        var password = StringToUtf8(value);
        var error = IntPtr.Zero;
        var ok = secret_password_store_sync(
            _schema, "default", label, password, IntPtr.Zero, ref error,
            StringToUtf8("key"), key, IntPtr.Zero);
        if (!ok || error != IntPtr.Zero)
            throw new InvalidOperationException("Secret Service recusou gravar o segredo.");
    }

    public void Delete(string name)
    {
        var key = StringToUtf8(name);
        var error = IntPtr.Zero;
        var ok = secret_password_clear_sync(_schema, IntPtr.Zero, ref error, StringToUtf8("key"), key, IntPtr.Zero);
        if (error != IntPtr.Zero)
            throw new InvalidOperationException("Secret Service recusou apagar o segredo.");
        _ = ok; // false can mean "not found" — treat as success for Delete
    }

    private static byte[] StringToUtf8(string value) => Encoding.UTF8.GetBytes(value + "\0");

    [DllImport("libsecret-1.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr secret_schema_new(byte[] name, int flags, byte[] attributeName, int attributeType, IntPtr end);

    [DllImport("libsecret-1.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern void secret_schema_unref(IntPtr schema);

    [DllImport("libsecret-1.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr secret_service_get_sync(int flags, IntPtr cancellable, ref IntPtr error);

    [DllImport("libsecret-1.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr secret_password_lookup_sync(
        IntPtr schema, IntPtr cancellable, ref IntPtr error, byte[] attributeName, byte[] attributeValue, IntPtr end);

    [DllImport("libsecret-1.so.0", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool secret_password_store_sync(
        IntPtr schema, [MarshalAs(UnmanagedType.LPUTF8Str)] string collection, byte[] label, byte[] password,
        IntPtr cancellable, ref IntPtr error, byte[] attributeName, byte[] attributeValue, IntPtr end);

    [DllImport("libsecret-1.so.0", CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.I1)]
    private static extern bool secret_password_clear_sync(
        IntPtr schema, IntPtr cancellable, ref IntPtr error, byte[] attributeName, byte[] attributeValue, IntPtr end);

    [DllImport("libsecret-1.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern void secret_password_free(IntPtr password);

    // g_cancellable_* is in libgio-2.0 (not libgobject) — B2 / Pity.
    [DllImport("libgio-2.0.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern IntPtr g_cancellable_new();

    [DllImport("libgio-2.0.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern void g_cancellable_cancel(IntPtr cancellable);

    [DllImport("libgobject-2.0.so.0", CallingConvention = CallingConvention.Cdecl)]
    private static extern void g_object_unref(IntPtr obj);
}
