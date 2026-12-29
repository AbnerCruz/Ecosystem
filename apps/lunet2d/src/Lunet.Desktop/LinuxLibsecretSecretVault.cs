using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using Lunet.Core;

namespace Lunet.Desktop;

/// <summary>
/// LUN-R39 Linux backend: freedesktop Secret Service via libsecret. Only non-variadic entry points are imported,
/// so the calling convention holds on x64 and arm64. <see cref="Get"/> returns null when absent and throws on a
/// Secret Service failure (fail closed).
/// </summary>
[SupportedOSPlatform("linux")]
public sealed class LinuxLibsecretSecretVault : ISecretVault
{
    private const string Libsecret = "libsecret-1.so.0";
    private const string Gio = "libgio-2.0.so.0";
    private const string GObject = "libgobject-2.0.so.0";
    private const string GLib = "libglib-2.0.so.0";
    private const string SchemaName = "io.lunet.studio.Secret";
    private const int OpenSession = 1 << 1; // SECRET_SERVICE_OPEN_SESSION
    private static readonly TimeSpan OpenTimeout = TimeSpan.FromSeconds(3);
    /// <summary>Separate budget for unlocking a locked default keyring (does not share <see cref="OpenTimeout"/>).</summary>
    private static readonly TimeSpan UnlockTimeout = TimeSpan.FromSeconds(15);

    private readonly IntPtr _schema;
    private readonly IntPtr _strHash;
    private readonly IntPtr _strEqual;
    private readonly Lock _gate = new();

    /// <summary>True when the last <see cref="TryCreate"/> saw a locked default keyring that did not unlock in time.</summary>
    public static bool LastFailureWasLocked { get; set; }

    private LinuxLibsecretSecretVault(IntPtr schema, IntPtr strHash, IntPtr strEqual)
    {
        _schema = schema;
        _strHash = strHash;
        _strEqual = strEqual;
    }

    /// <summary>
    /// Opens libsecret when a session bus exists. A locked default keyring is unlocked once with a short timeout;
    /// if unlock fails, returns null and sets <see cref="LastFailureWasLocked"/> so the UI can say so.
    /// </summary>
    public static LinuxLibsecretSecretVault? TryCreate()
    {
        LastFailureWasLocked = false;
        if (!OperatingSystem.IsLinux() || !HasSessionBus()) return null;
        try
        {
            foreach (var library in new[] { Libsecret, Gio, GObject })
                if (!NativeLibrary.TryLoad(library, out _)) return null;
            if (!NativeLibrary.TryLoad(GLib, out var glib)) return null;
            return Open(NativeLibrary.GetExport(glib, "g_str_hash"), NativeLibrary.GetExport(glib, "g_str_equal"));
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        {
            return null;
        }
    }

    private static bool HasSessionBus()
    {
        if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DBUS_SESSION_BUS_ADDRESS"))) return true;
        var runtime = Environment.GetEnvironmentVariable("XDG_RUNTIME_DIR");
        return !string.IsNullOrEmpty(runtime) && File.Exists(Path.Combine(runtime, "bus"));
    }

    private static LinuxLibsecretSecretVault? Open(IntPtr strHash, IntPtr strEqual)
    {
        IntPtr service;
        using (var open = new CancellableTimeout(OpenTimeout))
        {
            var error = IntPtr.Zero;
            service = secret_service_get_sync(OpenSession, open.Handle, ref error);
            if (TakeError(error) || service == IntPtr.Zero) return null;
            error = IntPtr.Zero;
            var collection = secret_collection_for_alias_sync(service, "default", 0, open.Handle, ref error);
            if (TakeError(error) || collection == IntPtr.Zero)
            {
                g_object_unref(service);
                return null;
            }
            try
            {
                if (secret_collection_get_locked(collection))
                {
                    // Unlock gets its own timeout so typing the keyring password is not racing the open budget.
                    using var unlock = new CancellableTimeout(UnlockTimeout);
                    if (!TryUnlock(service, collection, unlock.Handle))
                    {
                        LastFailureWasLocked = true;
                        g_object_unref(service);
                        return null;
                    }
                }
            }
            finally { g_object_unref(collection); }
        }
        try
        {
            var key = Marshal.StringToCoTaskMemUTF8("key");
            var types = g_hash_table_new(strHash, strEqual);
            try
            {
                g_hash_table_insert(types, key, IntPtr.Zero); // SECRET_SCHEMA_ATTRIBUTE_STRING = 0
                var schema = secret_schema_newv(SchemaName, 0, types);
                return schema == IntPtr.Zero ? null : new LinuxLibsecretSecretVault(schema, strHash, strEqual);
            }
            finally
            {
                g_hash_table_unref(types);
                Marshal.FreeCoTaskMem(key);
            }
        }
        finally { g_object_unref(service); }
    }

    /// <summary>GCancellable that cancels itself after a timeout.</summary>
    private sealed class CancellableTimeout : IDisposable
    {
        private readonly Lock _gate = new();
        private bool _finished;
        private readonly Timer _timer;

        public IntPtr Handle { get; }

        public CancellableTimeout(TimeSpan timeout)
        {
            Handle = g_cancellable_new();
            _timer = new Timer(_ =>
            {
                lock (_gate) if (!_finished) g_cancellable_cancel(Handle);
            }, null, timeout, Timeout.InfiniteTimeSpan);
        }

        public void Dispose()
        {
            lock (_gate) _finished = true;
            _timer.Dispose();
            g_object_unref(Handle);
        }
    }

    public string? Get(string name)
    {
        lock (_gate)
        {
            return WithAttributes(name, attributes =>
            {
                var error = IntPtr.Zero;
                var ptr = secret_password_lookupv_sync(_schema, attributes, IntPtr.Zero, ref error);
                if (TakeError(error))
                    throw new InvalidOperationException("Falha ao ler o segredo no Secret Service.");
                if (ptr == IntPtr.Zero) return null;
                try { return Marshal.PtrToStringUTF8(ptr); }
                finally { secret_password_free(ptr); }
            });
        }
    }

    public void Set(string name, string value)
    {
        if (value.Contains('\0')) throw new ArgumentException("O segredo contém um caractere inválido.", nameof(value));
        lock (_gate)
        {
            var password = Encoding.UTF8.GetBytes(value + "\0");
            try
            {
                WithAttributes(name, attributes =>
                {
                    var error = IntPtr.Zero;
                    var ok = secret_password_storev_sync(_schema, attributes, "default", "Lunet · " + name, password, IntPtr.Zero, ref error);
                    if (TakeError(error) || !ok)
                        throw new InvalidOperationException("Secret Service recusou gravar o segredo.");
                    return ok;
                });
            }
            finally { CryptographicOperations.ZeroMemory(password); }
        }
    }

    public void Delete(string name)
    {
        lock (_gate)
        {
            WithAttributes(name, attributes =>
            {
                var error = IntPtr.Zero;
                // false without an error means there was nothing to remove.
                var removed = secret_password_clearv_sync(_schema, attributes, IntPtr.Zero, ref error);
                if (TakeError(error))
                    throw new InvalidOperationException("Secret Service recusou apagar o segredo.");
                return removed;
            });
        }
    }

    private T WithAttributes<T>(string name, Func<IntPtr, T> call)
    {
        var key = Marshal.StringToCoTaskMemUTF8("key");
        var value = Marshal.StringToCoTaskMemUTF8(name);
        var table = g_hash_table_new(_strHash, _strEqual);
        try
        {
            g_hash_table_insert(table, key, value);
            return call(table);
        }
        finally
        {
            g_hash_table_unref(table);
            Marshal.FreeCoTaskMem(value);
            Marshal.FreeCoTaskMem(key);
        }
    }

    private static bool TryUnlock(IntPtr service, IntPtr collection, IntPtr cancellable)
    {
        var objects = g_list_append(IntPtr.Zero, collection);
        try
        {
            var error = IntPtr.Zero;
            var unlocked = IntPtr.Zero;
            var count = secret_service_unlock_sync(service, objects, cancellable, ref unlocked, ref error);
            if (unlocked != IntPtr.Zero) g_list_free(unlocked);
            if (TakeError(error)) return false;
            return count > 0 || !secret_collection_get_locked(collection);
        }
        finally { g_list_free(objects); }
    }

    private static bool TakeError(IntPtr error)
    {
        if (error == IntPtr.Zero) return false;
        g_error_free(error);
        return true;
    }

    [DllImport(Libsecret)]
    private static extern IntPtr secret_schema_newv([MarshalAs(UnmanagedType.LPUTF8Str)] string name, int flags, IntPtr attributeNamesAndTypes);

    [DllImport(Libsecret)]
    private static extern IntPtr secret_service_get_sync(int flags, IntPtr cancellable, ref IntPtr error);

    [DllImport(Libsecret)]
    private static extern IntPtr secret_collection_for_alias_sync(IntPtr service, [MarshalAs(UnmanagedType.LPUTF8Str)] string alias, int flags, IntPtr cancellable, ref IntPtr error);

    [DllImport(Libsecret)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool secret_collection_get_locked(IntPtr collection);

    [DllImport(Libsecret)]
    private static extern int secret_service_unlock_sync(IntPtr service, IntPtr objects, IntPtr cancellable, ref IntPtr unlocked, ref IntPtr error);

    [DllImport(Libsecret)]
    private static extern IntPtr secret_password_lookupv_sync(IntPtr schema, IntPtr attributes, IntPtr cancellable, ref IntPtr error);

    [DllImport(Libsecret)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool secret_password_storev_sync(IntPtr schema, IntPtr attributes,
        [MarshalAs(UnmanagedType.LPUTF8Str)] string collection, [MarshalAs(UnmanagedType.LPUTF8Str)] string label,
        byte[] password, IntPtr cancellable, ref IntPtr error);

    [DllImport(Libsecret)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool secret_password_clearv_sync(IntPtr schema, IntPtr attributes, IntPtr cancellable, ref IntPtr error);

    [DllImport(Libsecret)]
    private static extern void secret_password_free(IntPtr password);

    [DllImport(Gio)]
    private static extern IntPtr g_cancellable_new();

    [DllImport(Gio)]
    private static extern void g_cancellable_cancel(IntPtr cancellable);

    [DllImport(GObject)]
    private static extern void g_object_unref(IntPtr obj);

    [DllImport(GLib)]
    private static extern void g_error_free(IntPtr error);

    [DllImport(GLib)]
    private static extern IntPtr g_hash_table_new(IntPtr hash, IntPtr equal);

    [DllImport(GLib)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool g_hash_table_insert(IntPtr table, IntPtr key, IntPtr value);

    [DllImport(GLib)]
    private static extern void g_hash_table_unref(IntPtr table);

    [DllImport(GLib)]
    private static extern IntPtr g_list_append(IntPtr list, IntPtr data);

    [DllImport(GLib)]
    private static extern void g_list_free(IntPtr list);
}
