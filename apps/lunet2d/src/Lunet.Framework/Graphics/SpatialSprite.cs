using System.Numerics;

namespace Lunet.Graphics;

/// <summary>Modo de orientar um plano para uma câmera.</summary>
public enum BillboardMode
{
    /// <summary>Alinha os dois eixos com a câmera.</summary>
    Spherical,
    /// <summary>Gira somente em torno do eixo vertical fornecido.</summary>
    Cylindrical
}

/// <summary>Quad texturizado reutilizável no mesmo espaço de profundidade das malhas.</summary>
/// <example>
/// <code>
/// using var actor = device.CreateSpatialSprite(texture, new Vector2(1, 2), new Vector2(0.5f, 1));
/// var camera = new Camera3D(Matrix4x4.Identity, Matrix4x4.Identity);
/// actor.DrawBillboard(camera, new Vector3(0, 0, -1), Vector2.One);
/// </code>
/// </example>
public sealed class SpatialSprite : IDisposable
{
    private static readonly MeshDrawState Transparent = new() { Blend = BlendState.Alpha, DepthWrite = false };
    private readonly GraphicsDevice _device;
    private readonly Mesh3D _quad;

    internal SpatialSprite(GraphicsDevice device, Mesh3D quad, Texture2D texture)
        => (_device, _quad, Texture) = (device, quad, texture);

    /// <summary>Textura compartilhada. Deve permanecer viva durante o desenho.</summary>
    public Texture2D Texture { get; }

    /// <summary>Desenha o quad com a transformação fornecida pelo jogo.</summary>
    /// <param name="camera">Câmera e projeção.</param>
    /// <param name="world">Orientação, escala e posição no mundo.</param>
    /// <param name="state">Estado de mistura e profundidade. Nulo usa alfa sem gravação de profundidade.</param>
    public void Draw(Camera3D camera, Matrix4x4 world, MeshDrawState? state = null) =>
        _device.DrawMesh(_quad, camera, world, Texture, state ?? Transparent);

    /// <summary>Desenha várias cópias com a mesma textura e estado, na ordem fornecida.</summary>
    /// <param name="camera">Câmera para todas as instâncias.</param>
    /// <param name="worlds">Transformações de mundo.</param>
    /// <param name="state">Estado comum. Nulo usa alfa sem gravação de profundidade.</param>
    public void DrawInstances(Camera3D camera, ReadOnlySpan<Matrix4x4> worlds, MeshDrawState? state = null) =>
        _device.DrawMeshInstances(_quad, camera, worlds, Texture, state ?? Transparent);

    /// <summary>Alinha o quad à câmera usando uma política de orientação explícita.</summary>
    /// <param name="camera">Câmera para alinhamento e desenho.</param>
    /// <param name="position">Posição do pivô no mundo.</param>
    /// <param name="scale">Fatores de escala no plano original.</param>
    /// <param name="mode">Política de orientação.</param>
    /// <param name="up">Eixo do modo cilíndrico. Nulo usa +Y.</param>
    /// <param name="state">Estado de mistura e profundidade. Nulo usa alfa sem gravação de profundidade.</param>
    public void DrawBillboard(Camera3D camera, Vector3 position, Vector2 scale,
        BillboardMode mode = BillboardMode.Spherical, Vector3? up = null, MeshDrawState? state = null)
    {
        ArgumentNullException.ThrowIfNull(camera);
        Draw(camera, Matrix4x4.CreateScale(scale.X, scale.Y, 1) * camera.Billboard(position, mode, up), state);
    }

    /// <summary>Libera a geometria. A textura permanece com seu proprietário.</summary>
    public void Dispose() => _quad.Dispose();
}

public sealed partial class GraphicsDevice
{
    /// <summary>Cria um sprite no plano XY, com eixo Y positivo para cima.</summary>
    /// <param name="texture">Textura do dispositivo.</param>
    /// <param name="size">Dimensões em unidades do mundo.</param>
    /// <param name="pivot">Ponto de origem normalizado a partir do canto superior esquerdo.</param>
    /// <param name="source">Região em pixels da textura. Nulo usa toda a imagem.</param>
    /// <param name="tint">Cor multiplicada pela textura. Nulo usa branco.</param>
    /// <returns>Sprite com geometria reutilizável.</returns>
    public SpatialSprite CreateSpatialSprite(Texture2D texture, Vector2 size, Vector2 pivot,
        RectangleF? source = null, Color? tint = null)
    {
        if (!(size.X > 0 && size.Y > 0) || !float.IsFinite(size.X) || !float.IsFinite(size.Y))
            throw new ArgumentOutOfRangeException(nameof(size));
        float left = -size.X * pivot.X, right = left + size.X;
        float top = size.Y * pivot.Y, bottom = top - size.Y;
        return CreateSpatialQuad(texture, [new(left, top, 0), new(right, top, 0), new(right, bottom, 0), new(left, bottom, 0)],
            source, tint);
    }

    /// <summary>Cria um quad texturizado definido por quatro posições completas.</summary>
    /// <param name="texture">Textura do dispositivo.</param>
    /// <param name="corners">Posições de cima à esquerda, cima à direita, baixo à direita e baixo à esquerda.</param>
    /// <param name="source">Região em pixels da textura. Nulo usa toda a imagem.</param>
    /// <param name="tint">Cor multiplicada pela textura. Nulo usa branco.</param>
    /// <returns>Quad com geometria reutilizável.</returns>
    public SpatialSprite CreateSpatialQuad(Texture2D texture, ReadOnlySpan<Vector3> corners,
        RectangleF? source = null, Color? tint = null)
    {
        ArgumentNullException.ThrowIfNull(texture);
        ObjectDisposedException.ThrowIf(texture.IsDisposed, texture);
        if (texture.Device != this) throw new ArgumentException("Textura de outro dispositivo.", nameof(texture));
        if (corners.Length != 4) throw new ArgumentException("Um quad precisa de quatro posições.", nameof(corners));
        var region = source ?? new RectangleF(0, 0, texture.Width, texture.Height);
        if (!(region.X >= 0 && region.Y >= 0 && region.Width > 0 && region.Height > 0 &&
            (double)region.X + region.Width <= texture.Width && (double)region.Y + region.Height <= texture.Height))
            throw new ArgumentOutOfRangeException(nameof(source));
        float u0 = region.X / texture.Width, u1 = (region.X + region.Width) / texture.Width;
        float v0 = region.Y / texture.Height, v1 = (region.Y + region.Height) / texture.Height;
        uint color = (tint ?? Color.White).PackedRgba;
        var mesh = CreateMesh(
            [new(corners[0], new(u0, v0), color), new(corners[1], new(u1, v0), color),
             new(corners[2], new(u1, v1), color), new(corners[3], new(u0, v1), color)],
            [0u, 3u, 2u, 0u, 2u, 1u]);
        return new SpatialSprite(this, mesh, texture);
    }
}
