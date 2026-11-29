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
        bool spatial, bool glslSprite, ComputeLimits? compute)
    {
        Backend = backend;
        Adapter = adapter;
        Acceleration = acceleration;
        MaxTextureDimension2D = textureSize;
        SpatialDrawing = spatial;
        GlslSpriteShaders = glslSprite;
        Compute = compute;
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
    /// <summary>Limites de compute, ou nulo quando indisponível.</summary>
    public ComputeLimits? Compute { get; }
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
