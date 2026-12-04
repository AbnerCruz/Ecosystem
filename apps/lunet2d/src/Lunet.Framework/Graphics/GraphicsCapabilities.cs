namespace Lunet.Graphics;

/// <summary>Indica de onde vêm os pixels ou comandos de um backend.</summary>
public enum GraphicsAcceleration
{
    /// <summary>O host não declarou o tipo de dispositivo.</summary>
    Unknown,
    /// <summary>Backend com adaptador gráfico de hardware.</summary>
    Hardware,
    /// <summary>Rasterização ou emulação em software.</summary>
    Software,
    /// <summary>Validação sem gerar pixels.</summary>
    Headless,
}

/// <summary>Recursos e limites do backend ativo que o host oferece ao jogo.</summary>
/// <example>
/// <code>
/// var caps = device.Capabilities;
/// log.Info($"{caps.Backend} · {caps.Adapter}");
/// if (caps.SpatialDrawing) device.ClearDepth();
/// </code>
/// </example>
public sealed class GraphicsCapabilities
{
    internal GraphicsCapabilities(string backend, string adapter, GraphicsAcceleration acceleration, int textureSize,
        bool spatial, bool glslSprite, ComputeLimits? compute, GraphicsPipelineLimits? renderLimits = null)
    {
        Backend = backend;
        Adapter = adapter;
        Acceleration = acceleration;
        MaxTextureDimension2D = textureSize;
        SpatialDrawing = spatial;
        GlslSpriteShaders = glslSprite;
        Compute = compute;
        Render = renderLimits;
    }

    /// <summary>Nome do backend ativo.</summary>
    public string Backend { get; }
    /// <summary>Descrição do adaptador, quando fornecida pelo driver.</summary>
    public string Adapter { get; }
    /// <summary>Tipo do dispositivo que executa a renderização.</summary>
    public GraphicsAcceleration Acceleration { get; }
    /// <summary>Tamanho máximo em pixels por eixo de uma textura 2D. Zero indica limite não declarado.</summary>
    public int MaxTextureDimension2D { get; }
    /// <summary>Verdadeiro quando há desenho espacial com profundidade.</summary>
    public bool SpatialDrawing { get; }
    /// <summary>Verdadeiro quando a GPU executa shaders GLSL de fragmento para sprites.</summary>
    public bool GlslSpriteShaders { get; }
    /// <summary>Limites do dispositivo para desenho programável, ou nulo quando indisponível.</summary>
    public GraphicsPipelineLimits? Render { get; }
    /// <summary>Verdadeiro quando este backend oferece vertex e fragment shaders WGSL.</summary>
    public bool WgslDrawing => Render is not null;
    /// <summary>Verdadeiro quando há attachment de profundidade e stencil de oito bits.</summary>
    public bool Stencil => Render is not null;
    /// <summary>Verdadeiro quando o backend pode desenhar várias instâncias de uma malha.</summary>
    public bool Instancing => SpatialDrawing;
    /// <summary>Formatos de cor disponíveis para alvos de desenho.</summary>
    public IReadOnlyList<RenderTargetFormat> ColorFormats => WgslDrawing ? ExtendedFormats : StandardFormats;
    /// <summary>Verdadeiro quando a API permite copiar amostras de um alvo para CPU.</summary>
    public bool TargetReadback => WgslDrawing;

    private static readonly IReadOnlyList<RenderTargetFormat> StandardFormats = Array.AsReadOnly(new[] { RenderTargetFormat.Rgba8 });
    private static readonly IReadOnlyList<RenderTargetFormat> ExtendedFormats = Array.AsReadOnly(Enum.GetValues<RenderTargetFormat>());

    /// <summary>Limites de compute, ou nulo quando indisponível.</summary>
    public ComputeLimits? Compute { get; }
}

/// <summary>Limites negociados com o dispositivo. O pipeline atual usa o grupo zero e um attachment de cor.</summary>
/// <example>
/// <code>
/// if (device.Capabilities.Render is { } limits)
///     log.Info($"Buffer máximo: {limits.MaxBufferBytes} bytes");
/// </code>
/// </example>
public sealed class GraphicsPipelineLimits
{
    internal GraphicsPipelineLimits(long bytes, long uniformBytes, int slots, int attributes, int stride, int groups, int colorAttachments)
        => (MaxBufferBytes, MaxUniformBytes, MaxVertexSlots, MaxVertexAttributes, MaxVertexStride, DeviceBindGroups, DeviceColorAttachments)
            = (bytes, uniformBytes, slots, attributes, stride, groups, colorAttachments);

    /// <summary>Capacidade máxima em bytes para um buffer do dispositivo.</summary>
    public long MaxBufferBytes { get; }
    /// <summary>Capacidade máxima em bytes para um binding uniforme.</summary>
    public long MaxUniformBytes { get; }
    /// <summary>Quantidade máxima de slots de vértices da pipeline.</summary>
    public int MaxVertexSlots { get; }
    /// <summary>Quantidade máxima de atributos de vértices da pipeline.</summary>
    public int MaxVertexAttributes { get; }
    /// <summary>Distância máxima em bytes entre elementos do mesmo slot.</summary>
    public int MaxVertexStride { get; }
    /// <summary>Quantidade máxima de grupos de bindings negociada com o dispositivo.</summary>
    public int DeviceBindGroups { get; }
    /// <summary>Quantidade máxima de attachments de cor negociada com o dispositivo.</summary>
    public int DeviceColorAttachments { get; }
}

internal interface IGraphicsCapabilitiesProvider
{
    GraphicsCapabilities Capabilities { get; }
}

public sealed partial class GraphicsDevice
{
    private GraphicsCapabilities? _capabilities;

    /// <summary>Identificação, recursos e limites do dispositivo ativo.</summary>
    public GraphicsCapabilities Capabilities => _capabilities ??= (Backend as IGraphicsCapabilitiesProvider)?.Capabilities ??
        new GraphicsCapabilities(Backend.GetType().Name, "", Backend is HeadlessGraphicsBackend
            ? GraphicsAcceleration.Headless : GraphicsAcceleration.Unknown, 0, SupportsSpatialDrawing, false, ComputeLimits);
}
