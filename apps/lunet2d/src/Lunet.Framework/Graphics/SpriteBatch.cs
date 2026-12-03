using System.Numerics;

namespace Lunet.Graphics;

/// <summary>Agrupa quads com a mesma textura e os envia ao backend. Sem alocações por quadro.</summary>
/// <example>
/// <code>
/// batch.Begin();
/// batch.Draw(texture, position, Color.White);
/// batch.DrawString(font, "Pontos: 10", new Vector2(8, 8), Color.White);
/// batch.End();
/// </code>
/// </example>
public sealed class SpriteBatch
{
    /// <summary>Máximo de quads por chamada de desenho ao backend.</summary>
    public const int MaxQuads = 2048;
    private readonly GraphicsDevice _device;
    private readonly SpriteVertex[] _vertices = new SpriteVertex[MaxQuads * 4];
    private int _quads;
    private Texture2D? _texture;
    private bool _begun;
    private DrawState _state = DrawState.Default;
    private Shader? _shader;
    private Matrix3x2 _view = Matrix3x2.Identity;
    private bool _hasView;
    private bool _sorted;
    private float _order;
    private SpriteSortDirection _direction;
    private List<SortedQuad>? _pending;
    private List<OrderEntry>? _orders;

    private readonly record struct SortedQuad(Texture2D Texture, SpriteVertex A, SpriteVertex B, SpriteVertex C, SpriteVertex D);
    private readonly record struct OrderEntry(float Order, int Ordinal);
    private static readonly Comparison<OrderEntry> Ascending = static (a, b) => Compare(a, b, false);
    private static readonly Comparison<OrderEntry> Descending = static (a, b) => Compare(a, b, true);
    private static int Compare(OrderEntry a, OrderEntry b, bool descending)
    {
        int key = descending ? b.Order.CompareTo(a.Order) : a.Order.CompareTo(b.Order);
        return key != 0 ? key : a.Ordinal.CompareTo(b.Ordinal);
    }

    /// <summary>Cria um lote de sprites.</summary>
    /// <param name="device">Dispositivo gráfico.</param>
    public SpriteBatch(GraphicsDevice device) => _device = device ?? throw new ArgumentNullException(nameof(device));

    /// <summary>O dispositivo em que este lote desenha.</summary>
    public GraphicsDevice GraphicsDevice => _device;

    /// <summary>Começa um lote.</summary>
    /// <param name="blend">Mistura; nulo = <see cref="BlendState.Alpha"/>.</param>
    /// <param name="sampler">Filtro e repetição de textura; nulo = os da própria textura.</param>
    /// <param name="shader">Shader de fragmento; nulo = o padrão.</param>
    /// <param name="clip">Área (no espaço de desenho atual) fora da qual nada é desenhado.</param>
    public void Begin(BlendState? blend = null, SamplerState? sampler = null, Shader? shader = null, RectangleF? clip = null)
    {
        if (_begun) throw new InvalidOperationException("End() deve ser chamado antes de outro Begin().");
        if (shader is { IsDisposed: true }) throw new ObjectDisposedException(nameof(Shader));
        if (shader is not null && !ReferenceEquals(shader.Device, _device)) throw new ArgumentException("Shader de outro dispositivo.", nameof(shader));
        _device.OpenBatch(this, false, shader);
        _begun = true;
        _shader = shader;
        _view = Matrix3x2.Identity;
        _hasView = false;
        _state = new DrawState(
            (blend ?? BlendState.Alpha).Mode,
            sampler,
            clip is { } area ? _device.ToScissor(area) : null,
            shader?.Handle ?? 0,
            null);
    }

    /// <summary>Começa um lote em coordenadas do mundo usando uma câmera.</summary>
    /// <param name="camera">Câmera a capturar; mudanças nela afetam somente o próximo Begin.</param>
    /// <param name="blend">Mistura; nulo usa Alpha.</param>
    /// <param name="sampler">Filtro e repetição; nulo usa o estado da textura.</param>
    /// <param name="shader">Shader de fragmento; nulo usa o padrão.</param>
    /// <param name="clip">Recorte em coordenadas virtuais da vista, independente da câmera.</param>
    /// <remarks>Usa GraphicsDevice.ViewSize, inclusive em render targets. Transformação aplicada a sprites,
    /// texto e DebugDraw sem mudar o backend. Para HUD, encerre o lote e use Begin() sem câmera.</remarks>
    public void Begin(Camera2D camera, BlendState? blend = null, SamplerState? sampler = null, Shader? shader = null, RectangleF? clip = null)
    {
        ArgumentNullException.ThrowIfNull(camera);
        var view = camera.GetViewMatrix(_device.ViewSize);
        Begin(blend, sampler, shader, clip);
        _view = view;
        _hasView = view != Matrix3x2.Identity;
    }

    /// <summary>
    /// Começa um lote que desenha a vista da câmera dentro de uma região da tela (tela dividida): a câmera centraliza o
    /// mundo no meio de <paramref name="region"/> e nada sai dela. Use uma câmera por jogador com <see cref="SplitScreen"/>.
    /// </summary>
    /// <param name="camera">Câmera do jogador.</param>
    /// <param name="region">Região da vista em coordenadas virtuais (por exemplo, de <see cref="SplitScreen.Layout"/>).</param>
    /// <param name="blend">Mistura; nulo usa Alpha.</param>
    /// <param name="sampler">Filtro e repetição; nulo usa o estado da textura.</param>
    /// <param name="shader">Shader de fragmento; nulo usa o padrão.</param>
    public void Begin(Camera2D camera, RectangleF region, BlendState? blend = null, SamplerState? sampler = null, Shader? shader = null)
    {
        ArgumentNullException.ThrowIfNull(camera);
        if (!(region.Width > 0 && region.Height > 0)) throw new ArgumentOutOfRangeException(nameof(region), "A região precisa ter largura e altura positivas.");
        var view = camera.GetViewMatrix(new Vector2(region.Width, region.Height)) * Matrix3x2.CreateTranslation(region.X, region.Y);
        Begin(blend, sampler, shader, region);
        _view = view;
        _hasView = view != Matrix3x2.Identity;
    }

    /// <summary>Começa um lote usando o estado do material.</summary>
    /// <param name="material">Shader, mistura e amostragem.</param>
    public void Begin(Material material)
    {
        ArgumentNullException.ThrowIfNull(material);
        Begin(material.Blend, material.Sampler, material.Shader);
    }

    /// <summary>Abre uma passagem ordenada por chave finita; empates preservam a submissão.</summary>
    /// <param name="blend">Estado de mistura; nulo usa Alpha.</param>
    /// <param name="sampler">Estado de amostragem; nulo usa o da textura.</param>
    /// <param name="shader">Shader de fragmento; nulo usa o padrão.</param>
    /// <param name="clip">Área de recorte em coordenadas virtuais.</param>
    /// <param name="direction">Sentido de ordenação da chave.</param>
    public void BeginSorted(BlendState? blend = null, SamplerState? sampler = null, Shader? shader = null, RectangleF? clip = null, SpriteSortDirection direction = SpriteSortDirection.Ascending)
    {
        if (_begun) throw new InvalidOperationException("End() deve ser chamado antes de outro Begin().");
        if (direction is not (SpriteSortDirection.Ascending or SpriteSortDirection.Descending)) throw new ArgumentOutOfRangeException(nameof(direction));
        if (shader is { IsDisposed: true }) throw new ObjectDisposedException(nameof(Shader));
        if (shader is not null && !ReferenceEquals(shader.Device, _device)) throw new ArgumentException("Shader de outro dispositivo.", nameof(shader));
        var target = _device.RenderTarget;
        if (target is { IsDisposed: true }) throw new ObjectDisposedException(nameof(RenderTarget2D));
        if (target is not null && !ReferenceEquals(target.Device, _device)) throw new InvalidOperationException("Alvo de outro dispositivo.");
        var state = new DrawState((blend ?? BlendState.Alpha).Mode, sampler, clip is { } area ? _device.ToScissor(area) : null, shader?.Handle ?? 0, null);
        _pending ??= new List<SortedQuad>();
        _orders ??= new List<OrderEntry>();
        _device.OpenBatch(this, true, shader);
        _state = state;
        _shader = shader;
        _direction = direction;
        _order = 0;
        _view = Matrix3x2.Identity;
        _hasView = false;
        _sorted = _begun = true;
    }

    /// <summary>Abre passagem ordenada com snapshot da câmera.</summary>
    /// <param name="camera">Câmera capturada no início da passagem.</param>
    /// <param name="blend">Estado de mistura; nulo usa Alpha.</param>
    /// <param name="sampler">Estado de amostragem; nulo usa o da textura.</param>
    /// <param name="shader">Shader de fragmento; nulo usa o padrão.</param>
    /// <param name="clip">Área de recorte em coordenadas virtuais.</param>
    /// <param name="direction">Sentido de ordenação da chave.</param>
    public void BeginSorted(Camera2D camera, BlendState? blend = null, SamplerState? sampler = null, Shader? shader = null, RectangleF? clip = null, SpriteSortDirection direction = SpriteSortDirection.Ascending)
    {
        ArgumentNullException.ThrowIfNull(camera);
        var view = camera.GetViewMatrix(_device.ViewSize);
        BeginSorted(blend, sampler, shader, clip, direction);
        _view = view;
        _hasView = view != Matrix3x2.Identity;
    }

    /// <summary>Abre passagem ordenada em uma região da tela dividida.</summary>
    /// <param name="camera">Câmera capturada no início da passagem.</param>
    /// <param name="region">Região da vista em coordenadas virtuais.</param>
    /// <param name="blend">Estado de mistura; nulo usa Alpha.</param>
    /// <param name="sampler">Estado de amostragem; nulo usa o da textura.</param>
    /// <param name="shader">Shader de fragmento; nulo usa o padrão.</param>
    /// <param name="direction">Sentido de ordenação da chave.</param>
    public void BeginSorted(Camera2D camera, RectangleF region, BlendState? blend = null, SamplerState? sampler = null, Shader? shader = null, SpriteSortDirection direction = SpriteSortDirection.Ascending)
    {
        ArgumentNullException.ThrowIfNull(camera);
        if (!(region.Width > 0 && region.Height > 0)) throw new ArgumentOutOfRangeException(nameof(region));
        var view = camera.GetViewMatrix(new Vector2(region.Width, region.Height)) * Matrix3x2.CreateTranslation(region.X, region.Y);
        BeginSorted(blend, sampler, shader, region, direction);
        _view = view;
        _hasView = view != Matrix3x2.Identity;
    }

    /// <summary>Abre passagem ordenada com o estado do material.</summary>
    /// <param name="material">Material da passagem.</param>
    /// <param name="direction">Sentido de ordenação da chave.</param>
    public void BeginSorted(Material material, SpriteSortDirection direction = SpriteSortDirection.Ascending)
    {
        ArgumentNullException.ThrowIfNull(material);
        BeginSorted(material.Blend, material.Sampler, material.Shader, direction: direction);
    }

    private void RequireSorted()
    {
        if (!_begun || !_sorted) throw new InvalidOperationException("Chame BeginSorted() antes desta operação.");
    }

    private static void ValidateOrder(float order)
    {
        if (!float.IsFinite(order)) throw new ArgumentOutOfRangeException(nameof(order), "A chave deve ser finita.");
    }

    /// <summary>Define a chave para as próximas operações do lote ordenado.</summary>
    /// <param name="order">Chave de ordenação finita.</param>
    public void SetOrder(float order)
    {
        RequireSorted();
        ValidateOrder(order);
        _order = order;
    }

    /// <summary>Desenha com chave explícita sem alterar a chave corrente.</summary>
    /// <param name="texture">Textura a desenhar.</param>
    /// <param name="position">Posição em coordenadas virtuais.</param>
    /// <param name="color">Cor de multiplicação.</param>
    /// <param name="order">Chave de ordenação finita.</param>
    [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]
    public void Draw(Texture2D texture, Vector2 position, Color color, float order)
    {
        RequireSorted();
        ValidateOrder(order);
        ArgumentNullException.ThrowIfNull(texture);
        Emit(texture, new RectangleF(position.X, position.Y, texture.Width, texture.Height), null, color, 0f, Vector2.Zero, order);
    }

    /// <summary>Desenha um recorte com chave explícita sem alterar a chave corrente.</summary>
    /// <param name="texture">Textura a desenhar.</param>
    /// <param name="destination">Retângulo de destino.</param>
    /// <param name="source">Recorte em pixels; nulo usa a textura inteira.</param>
    /// <param name="color">Cor de multiplicação.</param>
    /// <param name="rotation">Rotação em radianos.</param>
    /// <param name="origin">Origem em pixels da textura.</param>
    /// <param name="order">Chave de ordenação finita.</param>
    public void Draw(Texture2D texture, RectangleF destination, RectangleF? source, Color color, float rotation, Vector2 origin, float order)
    {
        RequireSorted();
        ValidateOrder(order);
        Emit(texture, destination, source, color, rotation, origin, order);
    }

    /// <summary>Desenha a textura inteira com o canto superior esquerdo na posição.</summary>
    /// <param name="texture">Textura.</param>
    /// <param name="position">Onde desenhar.</param>
    /// <param name="color">Cor de multiplicação.</param>
    public void Draw(Texture2D texture, Vector2 position, Color color) =>
        Draw(texture, new RectangleF(position.X, position.Y, texture.Width, texture.Height), null, color, 0f, Vector2.Zero);

    /// <summary>Desenha a textura inteira esticada em <paramref name="destination"/>.</summary>
    /// <param name="texture">Textura.</param>
    /// <param name="destination">Retângulo de destino, em coordenadas virtuais.</param>
    /// <param name="color">Cor de tinta (multiplica as cores da imagem).</param>
    /// <remarks>Prioridade menor: <c>Draw(textura, new(x, y), cor)</c> escrito antes desta sobrecarga continua sendo
    /// a posição <see cref="Vector2"/> (o <c>new(...)</c> sem tipo combinaria com as duas).</remarks>
    [System.Runtime.CompilerServices.OverloadResolutionPriority(-1)]
    public void Draw(Texture2D texture, RectangleF destination, Color color) =>
        Draw(texture, destination, null, color, 0f, Vector2.Zero);

    /// <summary>
    /// Desenha um retângulo <b>preenchido</b> com a cor (o mesmo que <c>FillRect</c>; contornos continuam em
    /// <c>DebugDraw.Rect</c>). Usa o pixel branco compartilhado do dispositivo: nenhuma textura é criada.
    /// </summary>
    /// <param name="rectangle">Retângulo, em coordenadas virtuais.</param>
    /// <param name="color">Cor.</param>
    public void Draw(RectangleF rectangle, Color color) =>
        Draw(GraphicsDevice.WhiteTexture, rectangle, null, color, 0f, Vector2.Zero);

    /// <summary>Desenha um recorte (<paramref name="source"/>, em pixels) na posição dada, sem escala.</summary>
    /// <param name="texture">Textura a desenhar.</param>
    /// <param name="position">Posição, em coordenadas virtuais.</param>
    /// <param name="source">Trecho da textura a desenhar, em pixels; nulo desenha a textura toda.</param>
    /// <param name="color">Cor de tinta (multiplica as cores da imagem).</param>
    public void Draw(Texture2D texture, Vector2 position, RectangleF source, Color color) =>
        Draw(texture, new RectangleF(position.X, position.Y, source.Width, source.Height), source, color, 0f, Vector2.Zero);

    /// <summary>Desenha <paramref name="source"/> (em pixels; nulo = textura inteira) em <paramref name="destination"/>.</summary>
    /// <param name="rotation">Radianos, em torno de <paramref name="origin"/> (em pixels do retângulo de origem).</param>
    /// <param name="texture">Textura a desenhar.</param>
    /// <param name="destination">Retângulo de destino, em coordenadas virtuais.</param>
    /// <param name="source">Trecho da textura a desenhar, em pixels; nulo desenha a textura toda.</param>
    /// <param name="color">Cor de tinta (multiplica as cores da imagem).</param>
    /// <param name="origin">Ponto de rotação, em pixels da textura.</param>
    public void Draw(Texture2D texture, RectangleF destination, RectangleF? source, Color color, float rotation, Vector2 origin) =>
        Emit(texture, destination, source, color, rotation, origin, _order);

    private void Emit(Texture2D texture, RectangleF destination, RectangleF? source, Color color, float rotation, Vector2 origin, float order)
    {
        if (!_begun) throw new InvalidOperationException("Chame Begin() antes de Draw().");
        ArgumentNullException.ThrowIfNull(texture);
        if (!ReferenceEquals(texture.Device, _device)) throw new ArgumentException("Textura de outro dispositivo.", nameof(texture));
        ValidateSampledTexture(texture);
        if (!_sorted)
        {
            if (_texture is not null && !ReferenceEquals(_texture, texture)) Flush();
            if (_quads == MaxQuads) Flush();
            _texture = texture;
        }

        var src = source ?? new RectangleF(0, 0, texture.Width, texture.Height);
        var u0 = src.X / texture.Width;
        var v0 = src.Y / texture.Height;
        var u1 = src.Right / texture.Width;
        var v1 = src.Bottom / texture.Height;

        var scaleX = src.Width == 0 ? 0 : destination.Width / src.Width;
        var scaleY = src.Height == 0 ? 0 : destination.Height / src.Height;
        var ox = origin.X * scaleX;
        var oy = origin.Y * scaleY;
        var cos = MathF.Cos(rotation);
        var sin = MathF.Sin(rotation);
        var packed = color.PackedRgba;

        var i = _sorted ? 0 : _quads * 4;
        // Explicit arguments eliminate captured local-function state from the hot path.
        // The JIT must not rely on escape analysis to keep per-quad work allocation-free.
        Corner(ref _vertices[i], 0, 0, u0, v0, destination, ox, oy, cos, sin, packed, _hasView, _view);
        Corner(ref _vertices[i + 1], destination.Width, 0, u1, v0, destination, ox, oy, cos, sin, packed, _hasView, _view);
        Corner(ref _vertices[i + 2], destination.Width, destination.Height, u1, v1, destination, ox, oy, cos, sin, packed, _hasView, _view);
        Corner(ref _vertices[i + 3], 0, destination.Height, u0, v1, destination, ox, oy, cos, sin, packed, _hasView, _view);
        if (_sorted)
        {
            var pending = _pending!;
            var ordinal = pending.Count;
            pending.Add(new SortedQuad(texture, _vertices[0], _vertices[1], _vertices[2], _vertices[3]));
            try { _orders!.Add(new OrderEntry(order, ordinal)); }
            catch { pending.RemoveAt(ordinal); throw; }
        }
        else _quads++;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private static void Corner(ref SpriteVertex vertex, float x, float y, float u, float v,
        RectangleF destination, float ox, float oy, float cos, float sin, uint packed,
        bool hasView, Matrix3x2 view)
    {
        x -= ox;
        y -= oy;
        vertex.Position = new Vector2(
            destination.X + ox + x * cos - y * sin,
            destination.Y + oy + x * sin + y * cos);
        if (hasView) vertex.Position = Vector2.Transform(vertex.Position, view);
        vertex.TexCoord = new Vector2(u, v);
        vertex.Color = packed;
    }

    /// <summary>Desenha um painel nine-slice, sem alocação, no lote atual.</summary>
    /// <param name="slice">Região e bordas da textura.</param>
    /// <param name="destination">Destino finito com tamanho não negativo; tamanho zero não desenha.</param>
    /// <param name="color">Cor multiplicada em todas as partes.</param>
    /// <param name="borderScale">Escala positiva e finita das bordas; 1 preserva pixels da imagem.</param>
    /// <remarks>Se o destino for menor que a soma das bordas, comprime-as proporcionalmente por eixo
    /// e elimina o centro nesse eixo. Usa câmera, clip, blend e sampler do lote; até nove quads.</remarks>
    public void Draw(NineSlice slice, RectangleF destination, Color color, float borderScale = 1f)
    {
        if (!_begun) throw new InvalidOperationException("Chame Begin() antes de Draw().");
        ArgumentNullException.ThrowIfNull(slice);
        slice.Draw(this, destination, color, borderScale);
    }

    /// <summary>Desenha uma região de um atlas com o pivô da região em <paramref name="position"/>.</summary>
    /// <param name="atlas">Atlas que contém a região.</param>
    /// <param name="region">Nome da região dentro do atlas.</param>
    /// <param name="position">Posição, em coordenadas virtuais.</param>
    /// <param name="color">Cor de tinta (multiplica as cores da imagem).</param>
    /// <param name="scale">Fator de escala (1 = tamanho original).</param>
    /// <param name="rotation">Rotação, em radianos.</param>
    public void Draw(TextureAtlas atlas, string region, Vector2 position, Color color, float scale = 1f, float rotation = 0f)
    {
        ArgumentNullException.ThrowIfNull(atlas);
        var r = atlas[region];
        var origin = new Vector2(r.Bounds.Width * r.PivotX, r.Bounds.Height * r.PivotY);
        var dest = new RectangleF(position.X - origin.X * scale, position.Y - origin.Y * scale, r.Bounds.Width * scale, r.Bounds.Height * scale);
        Draw(atlas.Texture, dest, r.Bounds, color, rotation, origin);
    }

    /// <summary>Desenha o sprite com a origem em <paramref name="position"/>, usando a cor, escala e rotação do próprio sprite.</summary>
    /// <param name="sprite">Sprite a desenhar.</param>
    /// <param name="position">Posição, em coordenadas virtuais.</param>
    public void Draw(Sprite sprite, Vector2 position)
    {
        ArgumentNullException.ThrowIfNull(sprite);
        var size = sprite.Source.Size * sprite.Scale;
        var origin = sprite.Origin * sprite.Scale;
        var dest = new RectangleF(position.X - origin.X, position.Y - origin.Y, size.X, size.Y);
        Draw(sprite.Texture, dest, sprite.Source, sprite.Color, sprite.Rotation, sprite.Origin);
    }

    /// <summary>Escreve texto. Uma quebra de linha (<c>\n</c>) desce uma linha.</summary>
    /// <param name="font">Fonte do texto.</param>
    /// <param name="text">Texto a desenhar.</param>
    /// <param name="position">Posição, em coordenadas virtuais.</param>
    /// <param name="color">Cor de tinta (multiplica as cores da imagem).</param>
    /// <param name="scale">Fator de escala (1 = tamanho original).</param>
    public void DrawString(SpriteFont font, string text, Vector2 position, Color color, float scale = 1f)
    {
        ArgumentNullException.ThrowIfNull(font);
        font.Draw(this, text, position, color, scale);
    }

    /// <summary>Envia o que falta ao dispositivo e encerra o lote.</summary>
    public void End()
    {
        if (!_begun) throw new InvalidOperationException("End() sem Begin().");
        if (!_sorted)
        {
            try { Flush(); }
            finally
            {
                _quads = 0;
                _texture = null;
                _shader = null;
                _begun = false;
                _device.CloseBatch(this, false);
            }
            return;
        }
        try
        {
            var pending = _pending!;
            // Validate every borrowed resource before the first upload.
            if (_shader is { IsDisposed: true }) throw new ObjectDisposedException(nameof(Shader));
            if (_device.RenderTarget is { IsDisposed: true }) throw new ObjectDisposedException(nameof(RenderTarget2D));
            foreach (var quad in pending)
                ValidateSampledTexture(quad.Texture);
            var orders = _orders!;
            orders.Sort(_direction == SpriteSortDirection.Ascending ? Ascending : Descending);
            foreach (var entry in orders)
            {
                var quad = pending[entry.Ordinal];
                if (_texture is not null && !ReferenceEquals(_texture, quad.Texture)) Flush();
                if (_quads == MaxQuads) Flush();
                _texture = quad.Texture;
                int i = _quads * 4;
                _vertices[i] = quad.A;
                _vertices[i + 1] = quad.B;
                _vertices[i + 2] = quad.C;
                _vertices[i + 3] = quad.D;
                _quads++;
            }
            Flush();
        }
        finally { CloseSorted(); }
    }

    /// <summary>Abandona a passagem ordenada sem emitir os quads pendentes.</summary>
    public void CancelSorted()
    {
        RequireSorted();
        CloseSorted();
    }

    private void CloseSorted()
    {
        _pending!.Clear();
        _orders!.Clear();
        _quads = 0;
        _texture = null;
        _shader = null;
        _sorted = _begun = false;
        _device.CloseBatch(this, true);
    }

    private void Flush()
    {
        if (_quads == 0 || _texture is null) return;
        if (_shader is { IsDisposed: true }) throw new ObjectDisposedException(nameof(Shader));
        ValidateSampledTexture(_texture);
        var projection = _device.Projection;
        // Os uniforms do shader são lidos no momento do desenho (o jogo pode mudá-los entre lotes).
        _device.Backend.SetDrawState(_shader is null ? _state : _state with { Uniforms = _shader.Values });
        _device.Backend.DrawQuads(_texture.Handle, _vertices.AsSpan(0, _quads * 4), _quads, in projection);
        _quads = 0;
        _texture = null;
    }

    private void ValidateSampledTexture(Texture2D texture)
    {
        ObjectDisposedException.ThrowIf(texture.IsDisposed, texture);
        if (ReferenceEquals(_device.RenderTarget?.Texture, texture))
            throw new InvalidOperationException("A textura do alvo atual só pode ser amostrada depois de trocar o alvo.");
    }
}
