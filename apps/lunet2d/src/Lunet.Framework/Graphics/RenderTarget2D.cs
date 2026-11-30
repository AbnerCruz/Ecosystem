namespace Lunet.Graphics;

/// <summary>Formato das amostras de cor do alvo.</summary>
public enum RenderTargetFormat
{
    /// <summary>Canais RGBA lineares, oito bits normalizados por canal.</summary>
    Rgba8,
    /// <summary>Canais RGB em sRGB e alfa linear, oito bits por canal.</summary>
    Rgba8Srgb,
    /// <summary>Quatro valores de ponto flutuante binário de 16 bits por pixel.</summary>
    Rgba16Float
}

/// <summary>
/// Textura em que se pode desenhar (minimapa, efeitos, iluminação). Dentro do alvo o espaço de desenho
/// é em pixels do próprio alvo, com (0,0) no canto superior esquerdo.
/// </summary>
/// <example>
/// <code>
/// var target = new RenderTarget2D(device, 180, 320);
/// device.SetRenderTarget(target);
/// device.Clear(Color.Black);
/// device.SetRenderTarget(null);
/// batch.Begin();
/// batch.Draw(target.Texture, position, Color.White);
/// batch.End();
/// </code>
/// </example>
public sealed class RenderTarget2D : IDisposable
{
    private readonly GraphicsDevice _device;

    /// <summary>Cria um alvo de desenho com as dimensões agrupadas.</summary>
    /// <param name="device">Dispositivo gráfico.</param>
    /// <param name="size">Largura e altura em pixels (1 a 4096).</param>
    /// <param name="filter">Filtro da textura resultante.</param>
    public RenderTarget2D(GraphicsDevice device, System.Drawing.Size size, TextureFilter filter = TextureFilter.Linear)
        : this(device, size.Width, size.Height, filter) { }

    /// <summary>Cria um alvo de desenho.</summary>
    /// <param name="device">Dispositivo gráfico.</param>
    /// <param name="width">Largura em pixels (1 a 4096).</param>
    /// <param name="height">Altura em pixels (1 a 4096).</param>
    /// <param name="filter">Filtro da textura resultante.</param>
    public RenderTarget2D(GraphicsDevice device, int width, int height, TextureFilter filter = TextureFilter.Linear)
        : this(device, width, height, RenderTargetFormat.Rgba8, filter) { }

    /// <summary>Cria um alvo com formato de cor explícito.</summary>
    /// <param name="device">Dispositivo gráfico.</param>
    /// <param name="width">Largura em pixels de 1 a 4096.</param>
    /// <param name="height">Altura em pixels de 1 a 4096.</param>
    /// <param name="format">Formato consultável nas capabilities do dispositivo.</param>
    /// <param name="filter">Filtro da textura resultante.</param>
    public RenderTarget2D(GraphicsDevice device, int width, int height, RenderTargetFormat format, TextureFilter filter = TextureFilter.Linear)
    {
        _device = device ?? throw new ArgumentNullException(nameof(device));
        if (width < 1 || height < 1 || width > 4096 || height > 4096) throw new ArgumentOutOfRangeException(nameof(width), "Tamanho entre 1 e 4096.");
        if (!Enum.IsDefined(format)) throw new ArgumentOutOfRangeException(nameof(format));
        int textureHandle;
        Handle = format == RenderTargetFormat.Rgba8
            ? device.Backend.CreateRenderTarget(width, height, filter, out textureHandle)
            : Advanced(device).CreateTarget(width, height, format, filter, out textureHandle);
        Format = format;
        Texture = new Texture2D(device, textureHandle, width, height, filter, ownsHandle: false);
        Width = width;
        Height = height;
    }

    internal int Handle { get; }
    internal GraphicsDevice Device => _device;

    /// <summary>Conteúdo desenhado, para usar com <see cref="SpriteBatch"/> após trocar o alvo ativo.</summary>
    public Texture2D Texture { get; }

    /// <summary>Largura, em pixels.</summary>
    public int Width { get; }
    /// <summary>Altura, em pixels.</summary>
    public int Height { get; }
    /// <summary>Formato das amostras de cor armazenadas.</summary>
    public RenderTargetFormat Format { get; }

    /// <summary>Quantidade de bytes por pixel armazenado.</summary>
    public int BytesPerPixel => Format == RenderTargetFormat.Rgba16Float ? 8 : 4;

    /// <summary>Copia o attachment de cor na sua representação nativa, em linhas contíguas.</summary>
    /// <param name="destination">Buffer de pelo menos Width × Height × BytesPerPixel bytes.</param>
    /// <remarks>Espera pelo dispositivo. Use para exportação ou diagnóstico, fora do caminho principal do jogo.</remarks>
    public void CopyPixels(Span<byte> destination)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        if (destination.Length < checked(Width * Height * BytesPerPixel))
            throw new ArgumentException("Buffer pequeno demais para o alvo.", nameof(destination));
        Advanced(_device).ReadTarget(Handle, destination);
    }

    private static IAdvancedTargetBackend Advanced(GraphicsDevice device) => device.Backend as IAdvancedTargetBackend ??
        throw new GraphicsFeatureException("O backend não oferece formatos avançados ou leitura de attachments.");

    /// <summary>Verdadeiro depois de liberado.</summary>
    public bool IsDisposed { get; private set; }

    /// <summary>Libera o alvo e a textura.</summary>
    public void Dispose()
    {
        if (IsDisposed) return;
        if (ReferenceEquals(_device.RenderTarget, this)) _device.SetRenderTarget(null);
        _device.Backend.DeleteRenderTarget(Handle);
        IsDisposed = true;
        Texture.MarkDisposed();
    }
}


internal interface IAdvancedTargetBackend
{
    int CreateTarget(int width, int height, RenderTargetFormat format, TextureFilter filter, out int texture);
    void ReadTarget(int handle, Span<byte> destination);
}
