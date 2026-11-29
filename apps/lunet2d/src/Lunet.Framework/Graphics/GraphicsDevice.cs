using System.Numerics;

namespace Lunet.Graphics;

/// <summary>
/// Dispositivo gráfico do jogo. Desenha numa resolução virtual fixa, escalada em Fit (barras) ou Fill (recorte),
/// ou num <see cref="RenderTarget2D"/> (espaço em pixels do alvo).
/// </summary>
/// <example>
/// <code>
/// device.Clear(Color.Black);
/// device.PixelPerfect = true;
/// Vector2 virtualPoint = device.SurfaceToVirtual(new Vector2(540, 960));
/// </code>
/// </example>
public sealed partial class GraphicsDevice
{
    private int _surfaceWidth = 1;
    private int _surfaceHeight = 1;
    private float _scale = 1f;
    private float _offsetX;
    private float _offsetY;
    private bool _pixelPerfect;
    private ViewportScalingMode _viewportScaling;
    private RectI _insets;
    private Texture2D? _white;
    private readonly List<SpriteBatch> _openBatches = new();
    private readonly HashSet<Mesh3D> _meshes = [];
    private SpriteBatch? _defaultBatch;

    // Resolve only unambiguous passes. Legacy explicit callers may still overlap batches.
    internal SpriteBatch ContextualBatch => _openBatches.Count switch
    {
        0 => _defaultBatch ??= new SpriteBatch(this),
        1 => _openBatches[0],
        _ => throw new InvalidOperationException("Lunet.Context.Batch: há vários lotes abertos; use a instância explícita.")
    };
    private bool _sortedOpen;
    private Shader? _sortedShader;

    internal void OpenBatch(SpriteBatch batch, bool sorted, Shader? shader)
    {
        if (_sortedOpen || (sorted && _openBatches.Count != 0))
            throw new InvalidOperationException("Uma passagem ordenada exige exclusividade do dispositivo.");
        _openBatches.Add(batch);
        if (sorted) { _sortedOpen = true; _sortedShader = shader; }
    }

    internal void CloseBatch(SpriteBatch batch, bool sorted)
    {
        _openBatches.Remove(batch);
        if (sorted) { _sortedOpen = false; _sortedShader = null; }
    }

    internal void GuardSortedState()
    {
        if (_sortedOpen) throw new InvalidOperationException("Encerre a passagem ordenada antes de alterar o estado gráfico.");
    }

    internal void GuardSortedShader(Shader shader)
    {
        if (_sortedOpen && ReferenceEquals(shader, _sortedShader)) GuardSortedState();
    }

    /// <summary>Cria o dispositivo gráfico.</summary>
    /// <param name="backend">API gráfica.</param>
    /// <param name="virtualWidth">Largura virtual.</param>
    /// <param name="virtualHeight">Altura virtual.</param>
    public GraphicsDevice(IGraphicsBackend backend, int virtualWidth, int virtualHeight)
    {
        Backend = backend ?? throw new ArgumentNullException(nameof(backend));
        SetVirtualResolution(virtualWidth, virtualHeight);
    }

    internal IGraphicsBackend Backend { get; }

    /// <summary>Largura da resolução virtual.</summary>
    public int VirtualWidth { get; private set; }
    /// <summary>Altura da resolução virtual.</summary>
    public int VirtualHeight { get; private set; }
    /// <summary>Largura real da tela, em pixels.</summary>
    public int SurfaceWidth => _surfaceWidth;
    /// <summary>Altura real da tela, em pixels.</summary>
    public int SurfaceHeight => _surfaceHeight;

    /// <summary>Alvo de desenho atual; nulo = a tela.</summary>
    public RenderTarget2D? RenderTarget { get; private set; }

    /// <summary>Tamanho do espaço de desenho atual: a resolução virtual na tela, ou o tamanho do alvo.</summary>
    public Vector2 ViewSize => RenderTarget is { } rt ? new Vector2(rt.Width, rt.Height) : new Vector2(VirtualWidth, VirtualHeight);

    /// <summary>Projeção ortográfica: (0,0) no canto superior esquerdo até o tamanho de <see cref="ViewSize"/> no inferior direito.</summary>
    public Matrix4x4 Projection { get; private set; }

    /// <summary>Viewport em pixels físicos. Em modo Fill, a origem pode ser negativa e a área maior que a superfície: o GL recorta fora da tela.</summary>
    public Viewport Viewport => new((int)MathF.Round(_offsetX), (int)MathF.Round(_offsetY),
        (int)MathF.Round(VirtualWidth * _scale), (int)MathF.Round(VirtualHeight * _scale));

    /// <summary>Como escalar a resolução virtual para a superfície física: Fit preserva todo o jogo;
    /// Fill cobre a tela sem distorcer, mas pode cortar o conteúdo nas bordas.</summary>
    /// <remarks>Alterável em runtime. O padrão Fit mantém os jogos anteriores intactos.</remarks>
    public ViewportScalingMode ViewportScaling
    {
        get => _viewportScaling;
        set
        {
            if (value is not (ViewportScalingMode.Fit or ViewportScalingMode.Fill))
                throw new ArgumentOutOfRangeException(nameof(value));
            if (_viewportScaling == value) return;
            GuardSortedState();
            _viewportScaling = value;
            Recompute();
        }
    }

    /// <summary>Densidade de pixels do aparelho (1 = 160 dpi). Informada pelo host.</summary>
    public float Density { get; private set; } = 1f;

    /// <summary>Quando verdadeiro, a escala é sempre um número inteiro (≥ 1 se couber), mantendo pixel art nítida.</summary>
    public bool PixelPerfect
    {
        get => _pixelPerfect;
        set
        {
            GuardSortedState();
            _pixelPerfect = value;
            Recompute();
        }
    }

    /// <summary>Retângulo, em coordenadas virtuais, livre de recortes de tela, cantos arredondados e barras do sistema.</summary>
    public RectangleF SafeArea { get; private set; }

    /// <summary>Pixels da superfície por unidade virtual.</summary>
    public float Scale => _scale;

    /// <summary>Uma textura branca de 1×1, útil para retângulos e linhas.</summary>
    public Texture2D WhiteTexture => _white ??= Texture2D.CreateSolid(this, 1, 1, Color.White);

    /// <summary>Troca a resolução virtual em que o jogo desenha (largura e altura agrupadas).</summary>
    /// <param name="size">Nova resolução, em unidades virtuais inteiras (positivas).</param>
    public void SetVirtualResolution(System.Drawing.Size size) => SetVirtualResolution(size.Width, size.Height);

    /// <summary>Troca a resolução virtual em que o jogo desenha.</summary>
    /// <param name="width">Nova largura.</param>
    /// <param name="height">Nova altura.</param>
    public void SetVirtualResolution(int width, int height)
    {
        if (width < 1 || height < 1) throw new ArgumentOutOfRangeException(nameof(width), "A resolução virtual deve ser positiva.");
        GuardSortedState();
        VirtualWidth = width;
        VirtualHeight = height;
        Recompute();
    }

    /// <summary>Informa o tamanho real da superfície em pixels e ajusta o viewport.</summary>
    /// <param name="surfaceWidth">Largura da superfície de desenho, em pixels.</param>
    /// <param name="surfaceHeight">Altura da superfície de desenho, em pixels.</param>
    public void Resize(int surfaceWidth, int surfaceHeight)
    {
        GuardSortedState();
        _surfaceWidth = Math.Max(1, surfaceWidth);
        _surfaceHeight = Math.Max(1, surfaceHeight);
        Recompute();
    }

    /// <summary>Informa o tamanho agrupado da superfície em pixels.</summary>
    /// <param name="size">Dimensões da superfície de desenho, em pixels.</param>
    public void Resize(System.Drawing.Size size) => Resize(size.Width, size.Height);

    /// <summary>Informa densidade e recuos seguros (em pixels da superfície: esquerda, topo, direita, base).</summary>
    /// <param name="density">Densidade da tela (1 = 160 dpi).</param>
    /// <param name="insetLeft">Recuo seguro à esquerda, em pixels da superfície.</param>
    /// <param name="insetTop">Recuo seguro no topo, em pixels da superfície.</param>
    /// <param name="insetRight">Recuo seguro à direita, em pixels da superfície.</param>
    /// <param name="insetBottom">Recuo seguro embaixo, em pixels da superfície.</param>
    public void SetDisplay(float density, int insetLeft, int insetTop, int insetRight, int insetBottom)
    {
        GuardSortedState();
        Density = density > 0 ? density : 1f;
        _insets = new RectI(Math.Max(0, insetLeft), Math.Max(0, insetTop), Math.Max(0, insetRight), Math.Max(0, insetBottom));
        Recompute();
    }

    private void Recompute()
    {
        var sx = (float)_surfaceWidth / VirtualWidth;
        var sy = (float)_surfaceHeight / VirtualHeight;
        var raw = _viewportScaling == ViewportScalingMode.Fill ? MathF.Max(sx, sy) : MathF.Min(sx, sy);
        _scale = _pixelPerfect && raw >= 1f
            ? _viewportScaling == ViewportScalingMode.Fill ? MathF.Ceiling(raw) : MathF.Floor(raw)
            : raw;
        var width = VirtualWidth * _scale;
        var height = VirtualHeight * _scale;
        _offsetX = (_surfaceWidth - width) * 0.5f;
        _offsetY = (_surfaceHeight - height) * 0.5f;

        // Recuos: pixels da superfície → coordenadas virtuais, limitados à área virtual.
        var left = Math.Clamp((_insets.X - _offsetX) / _scale, 0f, VirtualWidth);
        var top = Math.Clamp((_insets.Y - _offsetY) / _scale, 0f, VirtualHeight);
        var right = Math.Clamp((_insets.Width - (_surfaceWidth - _offsetX - width)) / _scale, 0f, VirtualWidth);
        var bottom = Math.Clamp((_insets.Height - (_surfaceHeight - _offsetY - height)) / _scale, 0f, VirtualHeight);
        SafeArea = new RectangleF(left, top, Math.Max(0f, VirtualWidth - left - right), Math.Max(0f, VirtualHeight - top - bottom));

        UpdateProjection();
    }

    private void UpdateProjection()
    {
        Projection = RenderTarget is { } rt
            // Dentro de um alvo o eixo Y é invertido: assim a textura resultante sai "em pé" ao ser amostrada.
            ? Matrix4x4.CreateOrthographicOffCenter(0, rt.Width, 0, rt.Height, -1, 1)
            : Matrix4x4.CreateOrthographicOffCenter(0, VirtualWidth, VirtualHeight, 0, -1, 1);
    }

    internal void ReleaseResources()
    {
        foreach (var mesh in _meshes.ToArray()) mesh.Dispose();
        ReleaseComputeResources();
        _white?.Dispose();
        _white = null;
        _defaultBatch = null;
        _openBatches.Clear();
        _sortedOpen = false;
        _sortedShader = null;
    }

    /// <summary>Passa a desenhar no alvo (ou volta à tela com <c>null</c>).</summary>
    /// <param name="target">Alvo de desenho, ou nulo para voltar à tela.</param>
    public void SetRenderTarget(RenderTarget2D? target)
    {
        if (_explicitPass is not null) throw new InvalidOperationException("Encerre a passagem antes de trocar o alvo.");
        if (target is { IsDisposed: true }) throw new ObjectDisposedException(nameof(RenderTarget2D));
        if (target is not null && !ReferenceEquals(target.Device, this))
            throw new ArgumentException("Alvo de outro dispositivo.", nameof(target));
        GuardSortedState();
        Backend.SetRenderTarget(target?.Handle ?? 0, target?.Width ?? _surfaceWidth, target?.Height ?? _surfaceHeight);
        RenderTarget = target;
        if (target is null)
        {
            // Ao sair do render target, restaura o viewport Fit ou Fill real;
            // não voltar ao viewport físico integral (isso distorceria o desenho até o próximo Clear).
            var v = Viewport;
            Backend.SetViewport(v.X, v.Y, v.Width, v.Height);
        }
        else Backend.SetViewport(0, 0, target.Width, target.Height);
        UpdateProjection();
    }

    /// <summary>Limpa o alvo com a cor fornecida. Em Fit, as barras ficam pretas; em Fill, o desenho cobre toda a superfície.</summary>
    /// <param name="color">Cor de preenchimento do alvo atual.</param>
    public void Clear(Color color)
    {
        GuardSortedState();
        if (RenderTarget is { } rt)
        {
            Backend.SetViewport(0, 0, rt.Width, rt.Height);
            Backend.Clear(color);
            return;
        }
        Backend.SetViewport(0, 0, _surfaceWidth, _surfaceHeight);
        Backend.Clear(Color.Black);
        var v = Viewport;
        Backend.SetViewport(v.X, v.Y, v.Width, v.Height);
        Backend.Clear(color);
    }

    /// <summary>Verdadeiro quando o backend atual executa malhas espaciais e profundidade.</summary>
    public bool SupportsSpatialDrawing => Backend is ISpatialGraphicsBackend;

    /// <summary>Cria uma malha de triângulos. Cada conjunto de três índices define um triângulo.</summary>
    /// <param name="vertices">Vértices finitos enviados ao dispositivo antes do retorno.</param>
    /// <param name="indices">Índices zero-based referenciando os vértices.</param>
    /// <returns>Malha de propriedade deste dispositivo.</returns>
    public Mesh3D CreateMesh(ReadOnlySpan<MeshVertex> vertices, ReadOnlySpan<uint> indices)
    {
        var backend = SpatialBackend();
        if (vertices.Length < 3) throw new ArgumentException("São necessários pelo menos três vértices.", nameof(vertices));
        if (indices.IsEmpty || indices.Length % 3 != 0) throw new ArgumentException("São esperados índices em grupos de três.", nameof(indices));
        foreach (var vertex in vertices)
        {
            var p = vertex.Position;
            var uv = vertex.TexCoord;
            if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z) ||
                !float.IsFinite(uv.X) || !float.IsFinite(uv.Y))
                throw new ArgumentException("Posições e coordenadas UV devem ser finitas.", nameof(vertices));
        }
        foreach (uint index in indices)
            if (index >= vertices.Length) throw new ArgumentOutOfRangeException(nameof(indices), "Índice fora da malha.");
        int handle = backend.CreateMesh(vertices, indices);
        var mesh = new Mesh3D(this, handle, vertices.Length, indices.Length);
        _meshes.Add(mesh);
        return mesh;
    }

    internal void ReleaseMesh(Mesh3D mesh)
    {
        SpatialBackend().DeleteMesh(mesh.Handle);
        _meshes.Remove(mesh);
    }

    /// <summary>Limpa somente a profundidade do alvo atual, no intervalo de zero a um.</summary>
    /// <param name="depth">Valor de profundidade, um por padrão.</param>
    public void ClearDepth(float depth = 1)
    {
        GuardSpatialState();
        if (!(depth >= 0 && depth <= 1)) throw new ArgumentOutOfRangeException(nameof(depth));
        SpatialBackend().ClearDepth(depth);
    }

    /// <summary>Desenha uma malha no alvo atual, usando o viewport do dispositivo e a projeção da câmera.</summary>
    /// <param name="mesh">Malha deste dispositivo.</param>
    /// <param name="camera">Câmera que define vista e projeção.</param>
    /// <param name="world">Transformação da malha para o mundo.</param>
    /// <param name="texture">Textura deste dispositivo. Nulo usa branco.</param>
    /// <param name="state">Estado de mistura e profundidade. Nulo usa o padrão.</param>
    /// <param name="clip">Área opcional de recorte em coordenadas do alvo de desenho.</param>
    public void DrawMesh(Mesh3D mesh, Camera3D camera, Matrix4x4 world, Texture2D? texture = null,
        MeshDrawState? state = null, RectangleF? clip = null) =>
        DrawMeshInstances(mesh, camera, [world], texture, state, clip);

    /// <summary>Desenha várias instâncias de uma mesma malha com o mesmo estado e textura.</summary>
    /// <param name="mesh">Malha pertencente a este dispositivo.</param>
    /// <param name="camera">Vista e projeção compartilhadas pelas instâncias.</param>
    /// <param name="worlds">Transformações de mundo na ordem de desenho.</param>
    /// <param name="texture">Textura compartilhada. Nulo usa branco.</param>
    /// <param name="state">Estado comum de desenho.</param>
    /// <param name="clip">Área de recorte opcional no alvo de desenho.</param>
    public void DrawMeshInstances(Mesh3D mesh, Camera3D camera, ReadOnlySpan<Matrix4x4> worlds, Texture2D? texture = null,
        MeshDrawState? state = null, RectangleF? clip = null)
    {
        ArgumentNullException.ThrowIfNull(mesh);
        ArgumentNullException.ThrowIfNull(camera);
        GuardSpatialState();
        var backend = SpatialBackend();
        ObjectDisposedException.ThrowIf(mesh.IsDisposed, mesh);
        if (!ReferenceEquals(mesh.Device, this)) throw new ArgumentException("Malha de outro dispositivo.", nameof(mesh));
        texture ??= WhiteTexture;
        ObjectDisposedException.ThrowIf(texture.IsDisposed, texture);
        if (!ReferenceEquals(texture.Device, this)) throw new ArgumentException("Textura de outro dispositivo.", nameof(texture));
        if (ReferenceEquals(RenderTarget?.Texture, texture))
            throw new InvalidOperationException("A textura do alvo atual só pode ser amostrada depois de trocar o alvo.");
        state ??= MeshDrawState.Default;
        ArgumentNullException.ThrowIfNull(state.Blend);
        if (!Enum.IsDefined(state.Cull) || (state.AlphaCutoff is float cutoff && !(cutoff >= 0 && cutoff <= 1)))
            throw new ArgumentOutOfRangeException(nameof(state));
        var matrix = camera.ViewProjection;
        if (worlds.IsEmpty) return;
        foreach (var world in worlds)
            if (!Camera3D.IsFinite(world * matrix)) throw new ArgumentException("Transformação da malha deve ser finita.", nameof(worlds));
        if (RenderTarget is { } rt) Backend.SetViewport(0, 0, rt.Width, rt.Height);
        else
        {
            var view = Viewport;
            Backend.SetViewport(view.X, view.Y, view.Width, view.Height);
        }
        backend.DrawMeshInstances(mesh.Handle, texture.Handle, worlds, in matrix, state, clip is { } rect ? ToScissor(rect) : null);
    }

    private void GuardSpatialState()
    {
        if (_openBatches.Count != 0) throw new InvalidOperationException("Encerre o SpriteBatch antes de começar a desenhar malhas.");
    }

    private ISpatialGraphicsBackend SpatialBackend() => Backend as ISpatialGraphicsBackend ??
        throw new GraphicsFeatureException("Este backend não oferece desenho espacial. Selecione um backend compatível.");

    /// <summary>Converte pixels da superfície (ex.: toque) para coordenadas virtuais.</summary>
    /// <param name="surfacePoint">Ponto em pixels da superfície de desenho.</param>
    /// <returns>O mesmo ponto em coordenadas virtuais.</returns>
    public Vector2 SurfaceToVirtual(Vector2 surfacePoint) =>
        new((surfacePoint.X - _offsetX) / _scale, (surfacePoint.Y - _offsetY) / _scale);

    /// <summary>Converte coordenadas virtuais para pixels da superfície.</summary>
    /// <param name="virtualPoint">Ponto em coordenadas virtuais.</param>
    /// <returns>O mesmo ponto em pixels da superfície.</returns>
    public Vector2 VirtualToSurface(Vector2 virtualPoint) =>
        new(virtualPoint.X * _scale + _offsetX, virtualPoint.Y * _scale + _offsetY);

    /// <summary>Retângulo de recorte do GL (origem embaixo à esquerda, pixels do alvo) para uma área do espaço de desenho atual.</summary>
    internal RectI ToScissor(RectangleF area)
    {
        if (RenderTarget is { } rt)
        {
            // Projeção invertida no alvo: (0,0) do desenho já é a origem do GL.
            var x0 = Math.Clamp((int)MathF.Floor(area.X), 0, rt.Width);
            var y0 = Math.Clamp((int)MathF.Floor(area.Y), 0, rt.Height);
            var x1 = Math.Clamp((int)MathF.Ceiling(area.Right), 0, rt.Width);
            var y1 = Math.Clamp((int)MathF.Ceiling(area.Bottom), 0, rt.Height);
            return new RectI(x0, y0, Math.Max(0, x1 - x0), Math.Max(0, y1 - y0));
        }
        var topLeft = VirtualToSurface(area.Position);
        var bottomRight = VirtualToSurface(new Vector2(area.Right, area.Bottom));
        var sx0 = Math.Clamp((int)MathF.Floor(topLeft.X), 0, _surfaceWidth);
        var sx1 = Math.Clamp((int)MathF.Ceiling(bottomRight.X), 0, _surfaceWidth);
        var sy0 = Math.Clamp((int)MathF.Floor(topLeft.Y), 0, _surfaceHeight);
        var sy1 = Math.Clamp((int)MathF.Ceiling(bottomRight.Y), 0, _surfaceHeight);
        return new RectI(sx0, _surfaceHeight - sy1, Math.Max(0, sx1 - sx0), Math.Max(0, sy1 - sy0));
    }
}
