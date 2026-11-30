namespace Lunet.Graphics;

/// <summary>Uso de um buffer de desenho.</summary>
public enum GraphicsBufferKind
{
    /// <summary>Entrada de vértices ou instâncias.</summary>
    Vertex,
    /// <summary>Sequência de índices.</summary>
    Index,
    /// <summary>Parâmetros uniformes do shader.</summary>
    Uniform,
}

/// <summary>Representação de um atributo de vértice na memória.</summary>
public enum VertexFormat
{
    /// <summary>Um float de 32 bits.</summary>
    Float,
    /// <summary>Dois floats de 32 bits.</summary>
    Float2,
    /// <summary>Três floats de 32 bits.</summary>
    Float3,
    /// <summary>Quatro floats de 32 bits.</summary>
    Float4,
    /// <summary>Quatro bytes sem sinal normalizados entre zero e um.</summary>
    UNorm8x4,
    /// <summary>Um inteiro sem sinal de 32 bits.</summary>
    UInt,
    /// <summary>Dois inteiros sem sinal de 32 bits.</summary>
    UInt2,
    /// <summary>Quatro inteiros sem sinal de 32 bits.</summary>
    UInt4,
}

/// <summary>Organização dos elementos de uma primitiva.</summary>
public enum PrimitiveTopology
{
    /// <summary>Triângulos independentes.</summary>
    Triangles,
    /// <summary>Segmentos independentes.</summary>
    Lines,
    /// <summary>Pontos independentes.</summary>
    Points,
    /// <summary>Faixa de triângulos conectados.</summary>
    TriangleStrip,
    /// <summary>Faixa de segmentos conectados.</summary>
    LineStrip,
}

/// <summary>Comparação com a profundidade armazenada no alvo.</summary>
public enum DepthCompare
{
    /// <summary>Sem buffer de profundidade.</summary>
    Disabled,
    /// <summary>Rejeita todos os fragmentos.</summary>
    Never,
    /// <summary>Aceita profundidade menor.</summary>
    Less,
    /// <summary>Aceita profundidade igual.</summary>
    Equal,
    /// <summary>Aceita profundidade menor ou igual.</summary>
    LessEqual,
    /// <summary>Aceita profundidade maior.</summary>
    Greater,
    /// <summary>Aceita profundidade diferente.</summary>
    NotEqual,
    /// <summary>Aceita profundidade maior ou igual.</summary>
    GreaterEqual,
    /// <summary>Aceita qualquer profundidade.</summary>
    Always,
}

/// <summary>Tipo esperado de um binding no grupo zero do shader.</summary>
public enum RenderBindingKind
{
    /// <summary>Buffer uniforme.</summary>
    Uniform,
    /// <summary>Textura 2D amostrável.</summary>
    Texture,
    /// <summary>Configuração de amostragem.</summary>
    Sampler,
    /// <summary>Buffer de storage acessado em modo somente leitura.</summary>
    Storage,
}

/// <summary>Atributo lido pelo vertex shader.</summary>
/// <example><code>var position = new VertexAttribute(0, VertexFormat.Float3, 0);</code></example>
public readonly struct VertexAttribute
{
    /// <summary>Define o layout de um atributo.</summary>
    /// <param name="location">Localização WGSL.</param>
    /// <param name="format">Formato armazenado.</param>
    /// <param name="offset">Deslocamento em bytes.</param>
    public VertexAttribute(int location, VertexFormat format, int offset) => (Location, Format, Offset) = (location, format, offset);
    /// <summary>Localização WGSL.</summary>
    public int Location { get; }
    /// <summary>Formato armazenado.</summary>
    public VertexFormat Format { get; }
    /// <summary>Deslocamento em bytes.</summary>
    public int Offset { get; }
}

/// <summary>Formato de um slot de buffer de vértices.</summary>
/// <example><code>var layout = new VertexLayout(12, false, [new(0, VertexFormat.Float3, 0)]);</code></example>
public sealed class VertexLayout
{
    /// <summary>Define o layout de um slot.</summary>
    /// <param name="stride">Distância em bytes entre elementos.</param>
    /// <param name="perInstance">Avança por instância quando verdadeiro.</param>
    /// <param name="attributes">Atributos fornecidos pelo slot.</param>
    public VertexLayout(int stride, bool perInstance, IReadOnlyList<VertexAttribute> attributes)
        => (Stride, PerInstance, Attributes) = (stride, perInstance, attributes);
    /// <summary>Distância em bytes entre elementos.</summary>
    public int Stride { get; }
    /// <summary>Avança por instância quando verdadeiro.</summary>
    public bool PerInstance { get; }
    /// <summary>Atributos fornecidos pelo slot.</summary>
    public IReadOnlyList<VertexAttribute> Attributes { get; }
}

/// <summary>Canais de cor que um pipeline pode modificar.</summary>
[Flags]
public enum ColorWriteChannels
{
    /// <summary>Preserva todos os canais.</summary>
    None = 0,
    /// <summary>Canal vermelho.</summary>
    Red = 1,
    /// <summary>Canal verde.</summary>
    Green = 2,
    /// <summary>Canal azul.</summary>
    Blue = 4,
    /// <summary>Canal alfa.</summary>
    Alpha = 8,
    /// <summary>Todos os canais.</summary>
    All = Red | Green | Blue | Alpha
}

/// <summary>Configuração da rasterização programável.</summary>
/// <example><code>var state = new RasterState(depth: DepthCompare.Less, depthWrite: true);</code></example>
public readonly struct RasterState
{
    /// <summary>Define os estados de rasterização de um pipeline.</summary>
    /// <param name="topology">Tipo das primitivas.</param>
    /// <param name="blend">Composição da saída de cor.</param>
    /// <param name="cull">Faces descartadas.</param>
    /// <param name="depth">Comparação de profundidade.</param>
    /// <param name="depthWrite">Ativa escrita de profundidade.</param>
    public RasterState(PrimitiveTopology topology = PrimitiveTopology.Triangles,
        BlendMode blend = BlendMode.Alpha, MeshCullMode cull = MeshCullMode.None,
        DepthCompare depth = DepthCompare.Disabled, bool depthWrite = false) =>
        (Topology, Blend, Cull, Depth, DepthWrite) = (topology, blend, cull, depth, depthWrite);
    /// <summary>Tipo das primitivas.</summary>
    public PrimitiveTopology Topology { get; }
    /// <summary>Composição da saída de cor.</summary>
    public BlendMode Blend { get; }
    /// <summary>Faces descartadas.</summary>
    public MeshCullMode Cull { get; }
    /// <summary>Comparação de profundidade.</summary>
    public DepthCompare Depth { get; }
    /// <summary>Ativa escrita de profundidade.</summary>
    public bool DepthWrite { get; }
    /// <summary>Configuração do stencil. Nulo desativa o teste.</summary>
    public StencilState? Stencil { get; init; }
    /// <summary>Máscara de gravação de cor. Nulo grava todos os canais.</summary>
    public ColorWriteChannels? ColorMask { get; init; }
    /// <summary>Trata vértices em sentido horário como a frente da primitiva.</summary>
    public bool ClockwiseFront { get; init; }
}

/// <summary>Recurso gráfico persistente com conteúdo binário atualizável.</summary>
/// <example><code>using var vertices = device.CreateGraphicsBuffer(GraphicsBufferKind.Vertex, 36);</code></example>
public sealed class GraphicsBuffer : IDisposable
{
    internal GraphicsBuffer(GraphicsDevice device, int handle, int size, GraphicsBufferKind kind)
        => (Device, Handle, Size, Kind) = (device, handle, size, kind);

    internal GraphicsDevice Device { get; }
    internal int Handle { get; private set; }
    /// <summary>Capacidade em bytes.</summary>
    public int Size { get; }
    /// <summary>Uso para o qual o buffer foi criado.</summary>
    public GraphicsBufferKind Kind { get; }

    /// <summary>Copia bytes para o buffer. O deslocamento e o tamanho devem ser múltiplos de quatro.</summary>
    /// <param name="offset">Deslocamento em bytes.</param>
    /// <param name="bytes">Dados de origem.</param>
    public void Write(int offset, ReadOnlySpan<byte> bytes)
    {
        Require(Device, Kind);
        if (offset < 0 || offset > Size || bytes.Length > Size - offset || (offset | bytes.Length) % 4 != 0)
            throw new ArgumentOutOfRangeException(nameof(offset));
        if (!bytes.IsEmpty) Device.Programmable.WriteBuffer(Handle, offset, bytes);
    }

    internal void Require(GraphicsDevice device, GraphicsBufferKind kind)
    {
        ObjectDisposedException.ThrowIf(Handle == 0, this);
        if (Device != device || Kind != kind) throw new ArgumentException("Dispositivo ou uso incompatível com o buffer.");
    }

    /// <summary>Libera o buffer.</summary>
    public void Dispose()
    {
        if (Handle == 0) return;
        Device.Programmable.DeleteBuffer(Handle);
        Handle = 0;
    }
}

/// <summary>Recurso associado a uma entrada do grupo de bindings do pipeline.</summary>
/// <example><code>var sampled = RenderBinding.Sampled(texture);</code></example>
public readonly struct RenderBinding
{
    internal RenderBindingKind Kind { get; }
    internal GraphicsBuffer? Buffer { get; }
    internal StorageBuffer? SharedStorage { get; }
    internal Texture2D? Texture { get; }
    internal TextureFilter Filter { get; }
    internal TextureWrap Wrap { get; }

    private RenderBinding(RenderBindingKind kind, GraphicsBuffer? buffer, Texture2D? texture, TextureFilter filter, TextureWrap wrap,
        StorageBuffer? storage = null)
        => (Kind, Buffer, Texture, Filter, Wrap, SharedStorage) = (kind, buffer, texture, filter, wrap, storage);

    /// <summary>Associa um buffer uniforme.</summary>
    /// <param name="buffer">Buffer com o layout declarado no shader.</param>
    /// <returns>Binding uniforme.</returns>
    public static RenderBinding Uniform(GraphicsBuffer buffer) =>
        new(RenderBindingKind.Uniform, buffer ?? throw new ArgumentNullException(nameof(buffer)), null, default, default);

    /// <summary>Associa um buffer compartilhado com compute para leitura durante o desenho.</summary>
    /// <param name="buffer">Buffer com o layout WGSL declarado como storage de leitura.</param>
    /// <returns>Binding de storage.</returns>
    public static RenderBinding Storage(StorageBuffer buffer) =>
        new(RenderBindingKind.Storage, null, null, default, default, buffer ?? throw new ArgumentNullException(nameof(buffer)));

    /// <summary>Associa uma textura amostrada.</summary>
    /// <param name="texture">Textura, inclusive a cor de um render target.</param>
    /// <returns>Binding de textura.</returns>
    public static RenderBinding Sampled(Texture2D texture) =>
        new(RenderBindingKind.Texture, null, texture ?? throw new ArgumentNullException(nameof(texture)), default, default);

    /// <summary>Define como ler e endereçar a textura no shader.</summary>
    /// <param name="filter">Filtragem de amostragem.</param>
    /// <param name="wrap">Tratamento de coordenadas fora dos limites.</param>
    /// <returns>Binding de sampler.</returns>
    public static RenderBinding Sampler(TextureFilter filter, TextureWrap wrap) =>
        new(RenderBindingKind.Sampler, null, null, filter, wrap);
}

/// <summary>Vertex e fragment shaders WGSL compilados com layout e estados explícitos.</summary>
/// <example><code>
/// const string wgsl = """
///     @vertex fn vs(@builtin(vertex_index) i: u32) -> @builtin(position) vec4f {
///         let corners = array(vec2f(-1, -1), vec2f(3, -1), vec2f(-1, 3));
///         return vec4f(corners[i], 0, 1);
///     }
///     @fragment fn fs() -> @location(0) vec4f { return vec4f(0.0, 0.7, 1.0, 1.0); }
///     """;
/// using var pipeline = device.CreateRenderPipeline(wgsl, "vs", "fs", [], []);
/// using var group = pipeline.Bind([]);
/// device.DrawPrimitives(group, [], 3);
/// </code></example>
public sealed class RenderPipeline : IDisposable
{
    internal RenderPipeline(GraphicsDevice device, int handle, VertexLayout[] slots, RenderBindingKind[] kinds, RasterState state)
        => (Device, Handle, Slots, Kinds, State) = (device, handle, slots, kinds, state);

    internal GraphicsDevice Device { get; }
    internal int Handle { get; private set; }
    internal VertexLayout[] Slots { get; }
    internal RenderBindingKind[] Kinds { get; }
    internal RasterState State { get; }

    /// <summary>Cria bindings reutilizáveis para este pipeline.</summary>
    /// <param name="entries">Recursos na ordem de seus números de binding.</param>
    /// <returns>Grupo de recursos para um desenho.</returns>
    public RenderBindings Bind(ReadOnlySpan<RenderBinding> entries)
    {
        ObjectDisposedException.ThrowIf(Handle == 0, this);
        if (entries.Length != Kinds.Length) throw new ArgumentException("Quantidade de bindings incompatível.", nameof(entries));
        for (int i = 0; i < entries.Length; i++)
        {
            var entry = entries[i];
            if (entry.Kind != Kinds[i]) throw new ArgumentException("Tipo de binding incompatível.", nameof(entries));
            switch (entry.Kind)
            {
                case RenderBindingKind.Uniform:
                    if (entry.Buffer is null) throw new ArgumentException("Buffer uniforme obrigatório.", nameof(entries));
                    entry.Buffer.Require(Device, GraphicsBufferKind.Uniform);
                    break;
                case RenderBindingKind.Texture:
                    if (entry.Texture is not { IsDisposed: false } texture || texture.Device != Device)
                        throw new ArgumentException("Textura inválida para este dispositivo.", nameof(entries));
                    break;
                case RenderBindingKind.Storage:
                    if (entry.SharedStorage is not { IsDisposed: false } storage || storage.Device != Device)
                        throw new ArgumentException("Storage inválido para este dispositivo.", nameof(entries));
                    break;
                case RenderBindingKind.Sampler:
                    if (!Enum.IsDefined(entry.Wrap) || !Enum.IsDefined(entry.Filter))
                        throw new ArgumentException("Sampler inválido.", nameof(entries));
                    break;
            }
        }
        return new RenderBindings(this, Device.Programmable.CreateBindings(Handle, entries), entries.ToArray());
    }

    /// <summary>Libera o pipeline.</summary>
    public void Dispose()
    {
        if (Handle == 0) return;
        Device.Programmable.DeletePipeline(Handle);
        Handle = 0;
    }
}

/// <summary>Grupo persistente de recursos de um pipeline programável.</summary>
/// <example><code>
/// void Draw(RenderPipeline pipeline, GraphicsBuffer parameters, GraphicsBuffer vertices)
/// {
///     using var bindings = pipeline.Bind([RenderBinding.Uniform(parameters)]);
///     device.DrawPrimitives(bindings, [vertices], 3);
/// }
/// </code></example>
public sealed class RenderBindings : IDisposable
{
    internal RenderBindings(RenderPipeline pipeline, int handle, RenderBinding[] entries)
        => (Pipeline, Handle, Entries) = (pipeline, handle, entries);

    internal RenderPipeline Pipeline { get; }
    internal int Handle { get; private set; }
    internal RenderBinding[] Entries { get; }

    /// <summary>Libera o grupo de recursos.</summary>
    public void Dispose()
    {
        if (Handle == 0) return;
        Pipeline.Device.Programmable.DeleteBindings(Handle);
        Handle = 0;
    }
}

/// <summary>Escopo de uma passagem de renderização explícita.</summary>
/// <example>
/// <code>
/// using (device.BeginRenderPass(null, Color.Black))
/// {
///     device.ClearDepth();
/// }
/// </code>
/// </example>
public sealed class GraphicsPass : IDisposable
{
    private GraphicsDevice? _device;
    private readonly RenderTarget2D? _previous;
    internal GraphicsPass(GraphicsDevice device, RenderTarget2D? previous) => (_device, _previous) = (device, previous);

    /// <summary>Encerra a passagem e restaura o alvo anterior.</summary>
    public void Dispose()
    {
        if (_device is not { } device) return;
        device.EndRenderPass(this, _previous);
        _device = null;
    }
}

internal interface IProgrammableGraphicsBackend
{
    void BeginPass(Color? color, float? depth, byte? stencil);
    void EndPass();
    int CreateBuffer(int bytes, GraphicsBufferKind kind);
    void DeleteBuffer(int handle);
    void WriteBuffer(int handle, int offset, ReadOnlySpan<byte> data);
    int CreatePipeline(string source, string vertex, string fragment, VertexLayout[] slots, RenderBindingKind[] kinds, RasterState state);
    void DeletePipeline(int handle);
    int CreateBindings(int program, ReadOnlySpan<RenderBinding> entries);
    void DeleteBindings(int handle);
    void DrawProgram(RenderBindings bindings, ReadOnlySpan<GraphicsBuffer> vertices, GraphicsBuffer? indices,
        bool index32, int first, int count, int instances, int baseVertex, int firstInstance, RectI? clip, byte stencilReference);
}
