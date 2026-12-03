using System.Diagnostics;
using System.Runtime.InteropServices;
using Lunet.Graphics;

namespace Lunet.Runtime.Graphics;

public unsafe partial class WgpuGraphicsBackend
{
    private readonly Dictionary<int, nint> _compute = [];
    private readonly Dictionary<int, nint> _storage = [];
    private ComputeLimits? _computeLimits;

    ComputeLimits IComputeGraphicsBackend.Limits
    {
        get
        {
            Guard();
            if (_computeLimits is not null) return _computeLimits;
            return _computeLimits = Native.ComputeLimits(_surface, out ulong bytes, out int bindings, out int groups) == 0
                ? new ComputeLimits(0, 0, 0) : new ComputeLimits(checked((long)bytes), bindings, groups);
        }
    }

    int IComputeGraphicsBackend.CreateStorage(int bytes)
    {
        Guard();
        int id = checked(_nextHandle++);
        nint storage = Native.StorageOpen(_surface, bytes);
        if (storage == 0) throw new InvalidOperationException("Não foi possível alocar o buffer de storage.");
        _storage.Add(id, storage);
        return id;
    }

    void IComputeGraphicsBackend.DeleteStorage(int handle)
    {
        Guard();
        if (_storage.Remove(handle, out nint storage)) Native.StorageClose(storage);
    }

    void IComputeGraphicsBackend.WriteStorage(int handle, int offset, ReadOnlySpan<byte> data)
    {
        Guard();
        fixed (byte* bytes = data)
            if (Native.StorageWrite(_surface, _storage[handle], offset, bytes, data.Length) == 0)
                throw new InvalidOperationException("Falha ao escrever no buffer de storage.");
    }

    Task<byte[]> IComputeGraphicsBackend.ReadStorage(int handle, int offset, int count, CancellationToken token)
    {
        Guard();
        var result = new byte[count];
        nint readback = Native.StorageRead(_surface, _storage[handle], offset, count);
        if (readback == 0) return Task.FromException<byte[]>(new InvalidOperationException("Falha ao agendar a leitura do buffer."));
        return Task.Run(() =>
        {
            try
            {
                long start = Stopwatch.GetTimestamp();
                fixed (byte* destination = result)
                    while (true)
                    {
                        token.ThrowIfCancellationRequested();
                        int status = Native.ReadbackCopy(readback, destination);
                        if (status > 0) return result;
                        if (status < 0) throw new InvalidOperationException("Falha ao ler o buffer de storage.");
                        if (Stopwatch.GetElapsedTime(start) > TimeSpan.FromSeconds(15))
                            throw new TimeoutException("O dispositivo não respondeu à leitura do buffer.");
                        Thread.Sleep(1);
                    }
            }
            finally { Native.ReadbackClose(readback); }
        });
    }

    int IComputeGraphicsBackend.CreateCompute(string source, string entryPoint, ReadOnlySpan<StorageAccess> bindings)
    {
        Guard();
        int id = checked(_nextHandle++);
        Span<byte> diagnostic = stackalloc byte[4096];
        diagnostic.Clear();
        fixed (StorageAccess* access = bindings)
        fixed (byte* error = diagnostic)
        {
            nint pipeline = Native.ComputeOpen(_surface, source, entryPoint, access, bindings.Length, error, (nuint)diagnostic.Length);
            if (pipeline == 0) throw InvalidShader(diagnostic);
            _compute.Add(id, pipeline);
            return id;
        }
    }

    void IComputeGraphicsBackend.DeleteCompute(int handle)
    {
        Guard();
        if (_compute.Remove(handle, out nint compute)) Native.ComputeClose(compute);
    }

    void IComputeGraphicsBackend.Dispatch(int pipeline, ReadOnlySpan<int> buffers, int x, int y, int z)
    {
        Guard();
        Span<nint> storage = stackalloc nint[buffers.Length];
        for (int i = 0; i < storage.Length; i++) storage[i] = _storage[buffers[i]];
        Span<byte> diagnostic = stackalloc byte[2048];
        diagnostic.Clear();
        fixed (nint* bindings = storage)
        fixed (byte* error = diagnostic)
            if (Native.ComputeDispatch(_surface, _compute[pipeline], bindings, x, y, z, error, (nuint)diagnostic.Length) == 0)
                throw new InvalidOperationException(InvalidShader(diagnostic).Message);
    }

    private void ReleaseCompute()
    {
        foreach (nint pipeline in _compute.Values) Native.ComputeClose(pipeline);
        _compute.Clear();
        foreach (nint storage in _storage.Values) Native.StorageClose(storage);
        _storage.Clear();
    }

    private static partial class Native
    {
        [DllImport(Library, EntryPoint = "lunet_compute_limits")]
        public static extern int ComputeLimits(nint surface, out ulong bytes, out int buffers, out int groups);
        [DllImport(Library, EntryPoint = "lunet_storage_open")] public static extern nint StorageOpen(nint surface, int bytes);
        [DllImport(Library, EntryPoint = "lunet_storage_close")] public static extern void StorageClose(nint storage);
        [DllImport(Library, EntryPoint = "lunet_storage_write")]
        public static extern int StorageWrite(nint surface, nint storage, int offset, byte* data, int bytes);
        [DllImport(Library, EntryPoint = "lunet_storage_read")]
        public static extern nint StorageRead(nint surface, nint storage, int offset, int bytes);
        [DllImport(Library, EntryPoint = "lunet_readback_copy")] public static extern int ReadbackCopy(nint readback, byte* output);
        [DllImport(Library, EntryPoint = "lunet_readback_close")] public static extern void ReadbackClose(nint readback);
        [DllImport(Library, EntryPoint = "lunet_compute_open")]
        public static extern nint ComputeOpen(nint surface, [MarshalAs(UnmanagedType.LPUTF8Str)] string code,
            [MarshalAs(UnmanagedType.LPUTF8Str)] string entry, StorageAccess* access, int count, byte* error, nuint capacity);
        [DllImport(Library, EntryPoint = "lunet_compute_close")] public static extern void ComputeClose(nint compute);
        [DllImport(Library, EntryPoint = "lunet_compute_dispatch")]
        public static extern int ComputeDispatch(nint surface, nint compute, nint* storage, int x, int y, int z, byte* error, nuint capacity);
    }
}
