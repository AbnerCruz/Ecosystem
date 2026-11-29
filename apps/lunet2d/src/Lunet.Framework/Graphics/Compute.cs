using System.Runtime.InteropServices;

namespace Lunet.Graphics;

/// <summary>Tipo de acesso ao buffer informado no layout da pipeline compute.</summary>
public enum StorageAccess
{
    /// <summary>A pipeline pode ler as células do buffer.</summary>
    ReadOnly,
    /// <summary>A pipeline pode ler e gravar as células do buffer.</summary>
    ReadWrite,
}

/// <summary>Limites de compute do dispositivo ativo.</summary>
/// <example>
/// <code>
/// if (device.ComputeLimits is { } limits) log.Info($"Até {limits.MaxWorkgroupsPerAxis} grupos por eixo.");
/// </code>
/// </example>
public sealed record ComputeLimits
{
    internal ComputeLimits(long bytes, int buffers, int groups)
    {
        MaxBufferBytes = bytes;
        MaxStorageBuffers = buffers;
        MaxWorkgroupsPerAxis = groups;
    }

    /// <summary>Tamanho máximo em bytes de um buffer de storage.</summary>
    public long MaxBufferBytes { get; }
    /// <summary>Número máximo de buffers vinculados a uma pipeline.</summary>
    public int MaxStorageBuffers { get; }
    /// <summary>Número máximo de grupos de trabalho por eixo em um dispatch.</summary>
    public int MaxWorkgroupsPerAxis { get; }
}

/// <summary>Buffer persistente de leitura e escrita por shaders compute.</summary>
/// <example>
/// <code>
/// using var buffer = device.CreateStorageBuffer(16);
/// buffer.Write&lt;float&gt;([1, 2, 3, 4]);
/// </code>
/// </example>
public sealed class StorageBuffer : IDisposable
{
    internal StorageBuffer(GraphicsDevice device, int handle, int bytes)
    {
        Device = device;
        Handle = handle;
        ByteLength = bytes;
    }

    internal GraphicsDevice Device { get; }
    internal int Handle { get; }
    /// <summary>Tamanho em bytes.</summary>
    public int ByteLength { get; }
    /// <summary>Verdadeiro depois do descarte.</summary>
    public bool IsDisposed { get; private set; }

    /// <summary>Envia dados em unidades cujo tamanho total é múltiplo de quatro bytes.</summary>
    /// <param name="data">Elementos de layout compatível com o shader.</param>
    /// <param name="byteOffset">Deslocamento em bytes, múltiplo de quatro.</param>
    public void Write<T>(ReadOnlySpan<T> data, int byteOffset = 0) where T : unmanaged
    {
        var bytes = MemoryMarshal.AsBytes(data);
        CheckRange(byteOffset, bytes.Length);
        if (!bytes.IsEmpty) Device.ComputeBackend.WriteStorage(Handle, byteOffset, bytes);
    }

    /// <summary>Agenda uma cópia dos bytes para memória gerenciada e devolve uma tarefa assíncrona.</summary>
    /// <param name="byteOffset">Deslocamento em bytes, múltiplo de quatro.</param>
    /// <param name="byteCount">Quantidade em bytes, múltiplo de quatro.</param>
    /// <param name="cancellationToken">Cancela a entrega do resultado.</param>
    /// <returns>Bytes copiados após os comandos enviados anteriormente.</returns>
    public Task<byte[]> ReadAsync(int byteOffset, int byteCount, CancellationToken cancellationToken = default)
    {
        CheckRange(byteOffset, byteCount);
        if (cancellationToken.IsCancellationRequested) return Task.FromCanceled<byte[]>(cancellationToken);
        return byteCount == 0 ? Task.FromResult(Array.Empty<byte>()) :
            Device.ComputeBackend.ReadStorage(Handle, byteOffset, byteCount, cancellationToken);
    }

    private void CheckRange(int offset, int count)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (offset < 0 || offset % 4 != 0) throw new ArgumentOutOfRangeException(nameof(offset));
        if (count < 0 || count % 4 != 0 || offset > ByteLength - count)
            throw new ArgumentOutOfRangeException(nameof(count));
    }

    /// <summary>Libera o buffer. Cópias assíncronas previamente agendadas terminam de forma independente.</summary>
    public void Dispose()
    {
        if (IsDisposed) return;
        Device.Remove(this);
        IsDisposed = true;
    }
}

/// <summary>Shader WGSL validado e layout de buffers compute.</summary>
/// <example>
/// <code>
/// using var compute = device.CreateComputePipeline(
///     "@group(0) @binding(0) var&lt;storage, read_write&gt; values: array&lt;u32&gt;; @compute @workgroup_size(1) fn main() { values[0] = 3u; }",
///     [StorageAccess.ReadWrite]);
/// using var buffer = device.CreateStorageBuffer(4);
/// device.Dispatch(compute, [buffer], 1);
/// </code>
/// </example>
public sealed class ComputePipeline : IDisposable
{
    internal ComputePipeline(GraphicsDevice device, int handle, StorageAccess[] access)
    {
        Device = device;
        Handle = handle;
        Access = access;
    }
    internal GraphicsDevice Device { get; }
    internal int Handle { get; }
    internal StorageAccess[] Access { get; }
    /// <summary>Quantidade de buffers a vincular em um dispatch.</summary>
    public int BindingCount => Access.Length;
    /// <summary>Verdadeiro depois de liberar a pipeline.</summary>
    public bool IsDisposed { get; private set; }
    /// <summary>Libera a pipeline compute.</summary>
    public void Dispose()
    {
        if (IsDisposed) return;
        Device.Remove(this);
        IsDisposed = true;
    }
}

internal interface IComputeGraphicsBackend
{
    ComputeLimits Limits { get; }
    int CreateStorage(int bytes);
    void DeleteStorage(int handle);
    void WriteStorage(int handle, int offset, ReadOnlySpan<byte> data);
    Task<byte[]> ReadStorage(int handle, int offset, int count, CancellationToken token);
    int CreateCompute(string source, string entryPoint, ReadOnlySpan<StorageAccess> bindings);
    void DeleteCompute(int handle);
    void Dispatch(int pipeline, ReadOnlySpan<int> buffers, int x, int y, int z);
}

public sealed partial class GraphicsDevice
{
    private readonly HashSet<StorageBuffer> _storageBuffers = [];
    private readonly HashSet<ComputePipeline> _computePipelines = [];

    /// <summary>Limites consultados no dispositivo quando o backend suporta compute.</summary>
    public ComputeLimits? ComputeLimits => (Backend as IComputeGraphicsBackend)?.Limits is { MaxWorkgroupsPerAxis: > 0 } limits
        ? limits : null;
    internal IComputeGraphicsBackend ComputeBackend => Backend as IComputeGraphicsBackend ??
        throw new GraphicsFeatureException("Este backend não oferece compute.");

    /// <summary>Cria um buffer GPU alinhado a quatro bytes e inicializado em zero.</summary>
    /// <param name="byteLength">Quantidade em bytes, múltiplo de quatro e dentro dos limites do dispositivo.</param>
    /// <returns>Buffer pertencente ao dispositivo.</returns>
    public StorageBuffer CreateStorageBuffer(int byteLength)
    {
        var backend = ComputeBackend;
        if (byteLength <= 0 || byteLength % 4 != 0 || byteLength > backend.Limits.MaxBufferBytes)
            throw new ArgumentOutOfRangeException(nameof(byteLength));
        var buffer = new StorageBuffer(this, backend.CreateStorage(byteLength), byteLength);
        _storageBuffers.Add(buffer);
        return buffer;
    }

    /// <summary>Cria uma pipeline compute WGSL, com bindings numerados consecutivamente no grupo zero.</summary>
    /// <param name="wgsl">Fonte WGSL com função marcada como compute.</param>
    /// <param name="bindings">Acesso de cada buffer. O índice do vetor equivale ao número do binding.</param>
    /// <param name="entryPoint">Nome da função de entrada.</param>
    /// <returns>Pipeline pertencente ao dispositivo.</returns>
    public ComputePipeline CreateComputePipeline(string wgsl, ReadOnlySpan<StorageAccess> bindings, string entryPoint = "main")
    {
        var backend = ComputeBackend;
        ArgumentException.ThrowIfNullOrWhiteSpace(wgsl);
        ArgumentException.ThrowIfNullOrWhiteSpace(entryPoint);
        if (bindings.Length > backend.Limits.MaxStorageBuffers) throw new ArgumentOutOfRangeException(nameof(bindings));
        foreach (var access in bindings)
            if (!Enum.IsDefined(access)) throw new ArgumentOutOfRangeException(nameof(bindings));
        var pipeline = new ComputePipeline(this, backend.CreateCompute(wgsl, entryPoint, bindings), bindings.ToArray());
        _computePipelines.Add(pipeline);
        return pipeline;
    }

    /// <summary>Executa a pipeline, após os comandos GPU anteriores deste dispositivo.</summary>
    /// <param name="pipeline">Pipeline deste dispositivo.</param>
    /// <param name="buffers">Um buffer por binding do shader.</param>
    /// <param name="groupsX">Número de grupos no eixo X.</param>
    /// <param name="groupsY">Número de grupos no eixo Y.</param>
    /// <param name="groupsZ">Número de grupos no eixo Z.</param>
    public void Dispatch(ComputePipeline pipeline, ReadOnlySpan<StorageBuffer> buffers, int groupsX, int groupsY = 1, int groupsZ = 1)
    {
        ArgumentNullException.ThrowIfNull(pipeline);
        if (_openBatches.Count > 0) throw new InvalidOperationException("Encerre o SpriteBatch antes de executar compute.");
        ObjectDisposedException.ThrowIf(pipeline.IsDisposed, pipeline);
        if (!ReferenceEquals(this, pipeline.Device)) throw new ArgumentException("Pipeline de outro dispositivo.", nameof(pipeline));
        int limit = ComputeBackend.Limits.MaxWorkgroupsPerAxis;
        if (groupsX <= 0 || groupsX > limit) throw new ArgumentOutOfRangeException(nameof(groupsX));
        if (groupsY <= 0 || groupsY > limit) throw new ArgumentOutOfRangeException(nameof(groupsY));
        if (groupsZ <= 0 || groupsZ > limit) throw new ArgumentOutOfRangeException(nameof(groupsZ));
        if (buffers.Length != pipeline.BindingCount) throw new ArgumentException("O número de buffers diverge do layout da pipeline.", nameof(buffers));
        Span<int> handles = stackalloc int[buffers.Length];
        for (int i = 0; i < buffers.Length; i++)
        {
            var buffer = buffers[i];
            ArgumentNullException.ThrowIfNull(buffer);
            ObjectDisposedException.ThrowIf(buffer.IsDisposed, buffer);
            if (!ReferenceEquals(this, buffer.Device)) throw new ArgumentException("Buffer de outro dispositivo.", nameof(buffers));
            handles[i] = buffer.Handle;
        }
        ComputeBackend.Dispatch(pipeline.Handle, handles, groupsX, groupsY, groupsZ);
    }

    internal void Remove(StorageBuffer buffer)
    {
        ComputeBackend.DeleteStorage(buffer.Handle);
        _storageBuffers.Remove(buffer);
    }

    internal void Remove(ComputePipeline pipeline)
    {
        ComputeBackend.DeleteCompute(pipeline.Handle);
        _computePipelines.Remove(pipeline);
    }

    private void ReleaseComputeResources()
    {
        foreach (var pipeline in _computePipelines.ToArray()) pipeline.Dispose();
        foreach (var buffer in _storageBuffers.ToArray()) buffer.Dispose();
    }
}
