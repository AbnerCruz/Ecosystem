using System.Numerics;

namespace Lunet.Graphics;

/// <summary>Raio em coordenadas de mundo para selecionar geometria.</summary>
/// <example>
/// <code>
/// var ray = new Ray3D(Vector3.Zero, -Vector3.UnitZ);
/// var pointAlongRay = ray.Origin + ray.Direction * 5;
/// </code>
/// </example>
public readonly struct Ray3D
{
    /// <summary>Posição inicial do raio.</summary>
    public Vector3 Origin { get; }

    /// <summary>Direção do raio em coordenadas do mundo.</summary>
    public Vector3 Direction { get; }

    /// <summary>Cria um raio com a origem e a direção informadas.</summary>
    /// <param name="origin">Posição inicial em coordenadas do mundo.</param>
    /// <param name="direction">Direção em coordenadas do mundo.</param>
    public Ray3D(Vector3 origin, Vector3 direction)
    {
        Origin = origin;
        Direction = direction;
    }
}

/// <summary>
/// A spatial camera with a caller-supplied view and projection. Uses System.Numerics
/// row vectors and normalized depth from zero at the near plane to one at the far plane.
/// </summary>
/// <example>
/// <code>
/// var viewport = new Viewport(0, 0, 800, 400);
/// var view = Matrix4x4.CreateLookAt(new Vector3(0, 2, 8), Vector3.Zero, Vector3.UnitY);
/// var projection = Matrix4x4.CreatePerspectiveFieldOfView(1, 2, 0.1f, 100);
/// var camera = new Camera3D(view, projection);
/// var ray = camera.PickingRay(new Vector2(400, 200), viewport);
/// </code>
/// </example>
public sealed class Camera3D
{
    private readonly Matrix4x4 _inverseViewProjection;

    /// <summary>Matriz do espaço de mundo para o espaço da câmera.</summary>
    public Matrix4x4 View { get; }
    /// <summary>Matriz do espaço da câmera para o espaço de recorte.</summary>
    public Matrix4x4 Projection { get; }
    /// <summary>Matriz composta do espaço de mundo para o espaço de recorte.</summary>
    public Matrix4x4 ViewProjection { get; }

    /// <summary>Cria uma câmera a partir de duas matrizes fornecidas pelo jogo.</summary>
    /// <param name="view">Matriz de mundo para câmera.</param>
    /// <param name="projection">Matriz de projeção com profundidade normalizada de zero a um.</param>
    public Camera3D(Matrix4x4 view, Matrix4x4 projection)
    {
        View = view;
        Projection = projection;
        ViewProjection = view * projection;
        if (!IsFinite(ViewProjection) ||
            !Matrix4x4.Invert(ViewProjection, out _inverseViewProjection) ||
            !IsFinite(_inverseViewProjection))
        {
            throw new ArgumentException("The view and projection must compose to a finite, invertible matrix.");
        }
    }

    /// <summary>Returns surface pixels with Y down, and normalized depth. Points are not clamped to the viewport.</summary>
    /// <param name="world">Ponto em coordenadas do mundo.</param>
    /// <param name="viewport">Área de destino em pixels de superfície.</param>
    /// <returns>Posição em pixels e profundidade normalizada.</returns>
    public Vector3 Project(Vector3 world, Viewport viewport)
    {
        ValidateViewport(viewport);
        Vector3 ndc = DivideByW(Vector4.Transform(new Vector4(world, 1), ViewProjection));
        return new Vector3(
            viewport.X + (ndc.X + 1) * 0.5f * viewport.Width,
            viewport.Y + (1 - ndc.Y) * 0.5f * viewport.Height,
            ndc.Z);
    }

    /// <summary>Converts surface pixels and normalized depth to world coordinates.</summary>
    /// <param name="surface">Posição em pixels e profundidade normalizada.</param>
    /// <param name="viewport">Área de origem em pixels de superfície.</param>
    /// <returns>Ponto em coordenadas do mundo.</returns>
    public Vector3 Unproject(Vector3 surface, Viewport viewport)
    {
        ValidateViewport(viewport);
        var clip = new Vector4(
            2 * ((surface.X - viewport.X) / viewport.Width) - 1,
            1 - 2 * ((surface.Y - viewport.Y) / viewport.Height),
            surface.Z,
            1);
        return DivideByW(Vector4.Transform(clip, _inverseViewProjection));
    }

    /// <summary>Returns a ray from the near plane with a unit direction into the view.</summary>
    /// <param name="surface">Posição em pixels de superfície.</param>
    /// <param name="viewport">Área de origem em pixels de superfície.</param>
    /// <returns>Raio com origem no plano próximo e direção unitária.</returns>
    public Ray3D PickingRay(Vector2 surface, Viewport viewport)
    {
        Vector3 near = Unproject(new Vector3(surface, 0), viewport);
        // Depth 0.5 also works with an infinite far plane.
        Vector3 middle = Unproject(new Vector3(surface, 0.5f), viewport);
        Vector3 direction = Vector3.Normalize(middle - near);
        if (!IsFinite(direction))
            throw new InvalidOperationException("The camera cannot resolve a finite direction at this pixel.");
        return new Ray3D(near, direction);
    }

    /// <summary>Cria a matriz de mundo para um plano orientado à câmera.</summary>
    /// <param name="position">Posição do plano em coordenadas do mundo.</param>
    /// <param name="mode">Política de alinhamento.</param>
    /// <param name="up">Eixo vertical no modo cilíndrico. Nulo usa +Y.</param>
    /// <returns>Base ortonormal e translação para aplicar ao plano local XY.</returns>
    public Matrix4x4 Billboard(Vector3 position, BillboardMode mode = BillboardMode.Spherical, Vector3? up = null)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        if (!IsFinite(position)) throw new ArgumentOutOfRangeException(nameof(position));
        if (!Matrix4x4.Invert(View, out var cameraWorld)) throw new InvalidOperationException("Vista não inversível.");
        Vector3 cameraRight = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitX, cameraWorld));
        Vector3 facing = Vector3.Normalize(Vector3.TransformNormal(Vector3.UnitZ, cameraWorld));
        Vector3 right, vertical;
        if (mode == BillboardMode.Cylindrical)
        {
            vertical = Vector3.Normalize(up ?? Vector3.UnitY);
            if (!IsFinite(vertical)) throw new ArgumentOutOfRangeException(nameof(up));
            right = Vector3.Cross(vertical, facing);
            if (right.LengthSquared() < 1e-10f)
                right = cameraRight - Vector3.Dot(cameraRight, vertical) * vertical;
            right = Vector3.Normalize(right);
            facing = Vector3.Cross(right, vertical);
        }
        else
        {
            vertical = Vector3.Normalize(Vector3.Cross(facing, cameraRight));
            right = Vector3.Cross(vertical, facing);
        }
        if (!IsFinite(right) || !IsFinite(vertical) || !IsFinite(facing))
            throw new InvalidOperationException("A vista não fornece uma base adequada para este billboard.");
        return new Matrix4x4(right.X, right.Y, right.Z, 0, vertical.X, vertical.Y, vertical.Z, 0,
            facing.X, facing.Y, facing.Z, 0, position.X, position.Y, position.Z, 1);
    }

    private static Vector3 DivideByW(Vector4 point)
    {
        Vector3 result = new Vector3(point.X, point.Y, point.Z) / point.W;
        if (!IsFinite(result) || !float.IsFinite(point.W))
            throw new InvalidOperationException("The point cannot be represented in Cartesian coordinates.");
        return result;
    }

    private static void ValidateViewport(Viewport viewport)
    {
        if (viewport.Width <= 0 || viewport.Height <= 0)
            throw new ArgumentOutOfRangeException(nameof(viewport));
    }

    private static bool IsFinite(Vector3 v) =>
        float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);

    internal static bool IsFinite(Matrix4x4 m) =>
        float.IsFinite(m.M11) && float.IsFinite(m.M12) && float.IsFinite(m.M13) && float.IsFinite(m.M14) &&
        float.IsFinite(m.M21) && float.IsFinite(m.M22) && float.IsFinite(m.M23) && float.IsFinite(m.M24) &&
        float.IsFinite(m.M31) && float.IsFinite(m.M32) && float.IsFinite(m.M33) && float.IsFinite(m.M34) &&
        float.IsFinite(m.M41) && float.IsFinite(m.M42) && float.IsFinite(m.M43) && float.IsFinite(m.M44);
}
