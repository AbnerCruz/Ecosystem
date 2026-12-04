namespace Lunet.Graphics;

public sealed partial class GraphicsDevice
{
    /// <summary>Verdadeiro quando o backend executa vertex e fragment shaders programáveis.</summary>
    public bool SupportsProgrammableDrawing => Backend is IProgrammableGraphicsBackend;

    internal IProgrammableGraphicsBackend Programmable => Backend as IProgrammableGraphicsBackend
        ?? throw new GraphicsFeatureException("Este backend não oferece pipelines programáveis.");

    private GraphicsPass? _explicitPass;

    /// <summary>Abre uma passagem ordenada no alvo indicado durante um quadro.</summary>
    /// <param name="target">Alvo de cor, ou nulo para desenhar na superfície.</param>
    /// <param name="clearColor">Cor inicial para todo o attachment. Nulo mantém o conteúdo.</param>
    /// <param name="clearDepth">Profundidade inicial de zero a um. Nulo mantém o conteúdo.</param>
    /// <param name="clearStencil">Valor de stencil para todo o attachment. Nulo mantém o conteúdo.</param>
    /// <returns>Escopo que encerra o passe e restaura o alvo anterior.</returns>
    public GraphicsPass BeginRenderPass(RenderTarget2D? target, Color? clearColor = null, float? clearDepth = null, byte? clearStencil = null)
    {
        GuardSpatialState();
        if (_explicitPass is not null) throw new InvalidOperationException("Já existe uma passagem gráfica explícita.");
        if (clearDepth is float depth && !(depth >= 0 && depth <= 1))
            throw new ArgumentOutOfRangeException(nameof(clearDepth));
        var backend = Programmable;
        var previous = RenderTarget;
        SetRenderTarget(target);
        try
        {
            backend.BeginPass(clearColor, clearDepth, clearStencil);
            return _explicitPass = new GraphicsPass(this, previous);
        }
        catch
        {
            SetRenderTarget(previous);
            throw;
        }
    }

    internal void EndRenderPass(GraphicsPass pass, RenderTarget2D? previous)
    {
        if (!ReferenceEquals(pass, _explicitPass)) throw new InvalidOperationException("A passagem não está ativa.");
        GuardSpatialState();
        Programmable.EndPass();
        _explicitPass = null;
        SetRenderTarget(previous is { IsDisposed: false } ? previous : null);
    }

    /// <summary>Aloca um buffer gráfico de uso explícito.</summary>
    /// <param name="kind">Uso do buffer.</param>
    /// <param name="size">Capacidade em bytes, múltipla de quatro.</param>
    /// <returns>Buffer a ser preenchido pelo jogo.</returns>
    public GraphicsBuffer CreateGraphicsBuffer(GraphicsBufferKind kind, int size)
    {
        if (!Enum.IsDefined(kind)) throw new ArgumentOutOfRangeException(nameof(kind));
        if (size < 4 || size % 4 != 0) throw new ArgumentOutOfRangeException(nameof(size));
        return new GraphicsBuffer(this, Programmable.CreateBuffer(size, kind), size, kind);
    }

    /// <summary>Compila um pipeline que recebe coordenadas de recorte do vertex shader.</summary>
    /// <param name="source">Módulo WGSL.</param>
    /// <param name="vertex">Ponto de entrada do vertex shader.</param>
    /// <param name="fragment">Ponto de entrada do fragment shader.</param>
    /// <param name="layouts">Formato dos slots de vértices e instâncias.</param>
    /// <param name="bindings">Tipos dos bindings consecutivos do grupo zero.</param>
    /// <param name="state">Estados de rasterização.</param>
    /// <returns>Pipeline reutilizável no alvo ativo.</returns>
    public RenderPipeline CreateRenderPipeline(string source, string vertex, string fragment,
        ReadOnlySpan<VertexLayout> layouts, ReadOnlySpan<RenderBindingKind> bindings, RasterState state = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(source);
        ArgumentException.ThrowIfNullOrWhiteSpace(vertex);
        ArgumentException.ThrowIfNullOrWhiteSpace(fragment);
        if (source.Contains('\0') || vertex.Contains('\0') || fragment.Contains('\0'))
            throw new ArgumentException("WGSL e pontos de entrada não podem conter bytes nulos.");
        if (!Enum.IsDefined(state.Topology) || !Enum.IsDefined(state.Blend) || !Enum.IsDefined(state.Cull) ||
            !Enum.IsDefined(state.Depth) || (state.DepthWrite && state.Depth == DepthCompare.Disabled) ||
            (state.ColorMask is { } channels && (channels & ~ColorWriteChannels.All) != ColorWriteChannels.None))
            throw new ArgumentException("Estado de rasterização inválido.", nameof(state));
        var locations = new HashSet<int>();
        VertexLayout[] slots = layouts.ToArray();
        for (int i = 0; i < slots.Length; i++)
        {
            VertexLayout slot = slots[i];
            if (slot is null || slot.Stride < 4 || slot.Stride % 4 != 0 || slot.Attributes is not { Count: > 0 })
                throw new ArgumentException("Slot de vértices inválido.", nameof(layouts));
            VertexAttribute[] attributes = slot.Attributes.ToArray();
            foreach (VertexAttribute attribute in attributes)
            {
                int bytes = attribute.Format switch
                {
                    VertexFormat.Float or VertexFormat.UInt or VertexFormat.UNorm8x4 => 4,
                    VertexFormat.Float2 or VertexFormat.UInt2 => 8,
                    VertexFormat.Float3 => 12,
                    VertexFormat.Float4 or VertexFormat.UInt4 => 16,
                    _ => throw new ArgumentException("Formato de vértice inválido.", nameof(layouts))
                };
                if (attribute.Location < 0 || !locations.Add(attribute.Location) || attribute.Offset < 0 ||
                    attribute.Offset % 4 != 0 || attribute.Offset > slot.Stride - bytes)
                    throw new ArgumentException("Atributo de vértice inválido ou repetido.", nameof(layouts));
            }
            slots[i] = new VertexLayout(slot.Stride, slot.PerInstance, attributes);
        }
        var kinds = bindings.ToArray();
        if (kinds.Any(kind => !Enum.IsDefined(kind))) throw new ArgumentException("Binding inválido.", nameof(bindings));
        return new RenderPipeline(this, Programmable.CreatePipeline(source, vertex, fragment, slots, kinds, state), slots, kinds, state);
    }

    /// <summary>Desenha vértices ou índices com o pipeline associado ao grupo de bindings.</summary>
    /// <param name="bindings">Grupo de recursos do pipeline.</param>
    /// <param name="vertices">Buffers na ordem dos slots do pipeline.</param>
    /// <param name="count">Quantidade de vértices ou índices.</param>
    /// <param name="first">Primeiro vértice ou índice.</param>
    /// <param name="instances">Quantidade de instâncias.</param>
    /// <param name="indices">Buffer opcional de índices.</param>
    /// <param name="index32">Usa índices de 32 bits quando verdadeiro, ou 16 bits quando falso.</param>
    /// <param name="baseVertex">Deslocamento aplicado aos índices antes de acessar os vértices.</param>
    /// <param name="firstInstance">Primeira instância usada pelo vertex shader.</param>
    /// <param name="clip">Área de recorte em coordenadas do alvo atual.</param>
    /// <param name="stencilReference">Referência de oito bits usada pelo teste e pela operação Replace.</param>
    public void DrawPrimitives(RenderBindings bindings, ReadOnlySpan<GraphicsBuffer> vertices, int count,
        int first = 0, int instances = 1, GraphicsBuffer? indices = null, bool index32 = false,
        int baseVertex = 0, int firstInstance = 0, RectangleF? clip = null, byte stencilReference = 0)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        RenderPipeline pipeline = bindings.Pipeline;
        ObjectDisposedException.ThrowIf(bindings.Handle == 0, bindings);
        ObjectDisposedException.ThrowIf(pipeline.Handle == 0, pipeline);
        if (pipeline.Device != this || pipeline.Slots.Length != vertices.Length)
            throw new ArgumentException("Dispositivo ou número de buffers incompatível.");
        if (first < 0 || count < 0 || instances < 0 || firstInstance < 0) throw new ArgumentOutOfRangeException(nameof(count));
        if (indices is null && baseVertex != 0) throw new ArgumentException("Base vertex exige um buffer de índices.", nameof(baseVertex));
        long end = (long)first + count;
        long endInstance = (long)firstInstance + instances;
        if (indices is not null)
        {
            indices.Require(this, GraphicsBufferKind.Index);
            if (end * (index32 ? 4 : 2) > indices.Size) throw new ArgumentOutOfRangeException(nameof(count));
        }
        for (int i = 0; i < vertices.Length; i++)
        {
            var buffer = vertices[i] ?? throw new ArgumentException("Buffer de vértices ausente.", nameof(vertices));
            var slot = pipeline.Slots[i];
            buffer.Require(this, GraphicsBufferKind.Vertex);
            long elements = slot.PerInstance ? endInstance : indices is null ? end : 1;
            if (elements * slot.Stride > buffer.Size) throw new ArgumentOutOfRangeException(nameof(vertices));
        }
        foreach (var entry in bindings.Entries)
        {
            entry.Buffer?.Require(this, GraphicsBufferKind.Uniform);
            if (entry.SharedStorage is { } storage) ObjectDisposedException.ThrowIf(storage.IsDisposed, storage);
            if (entry.Texture is not { } texture) continue;
            ObjectDisposedException.ThrowIf(texture.IsDisposed, texture);
            if (RenderTarget?.Texture.Handle == texture.Handle)
                throw new InvalidOperationException("O pipeline não pode amostrar o alvo que está sendo desenhado.");
        }
        GuardSpatialState();
        if (count != 0 && instances != 0)
            Programmable.DrawProgram(bindings, vertices, indices, index32, first, count, instances, baseVertex, firstInstance,
                clip is { } rect ? ToScissor(rect) : null, stencilReference);
    }
}
