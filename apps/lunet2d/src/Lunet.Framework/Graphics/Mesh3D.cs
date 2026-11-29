using System.Numerics;
using System.Runtime.InteropServices;

namespace Lunet.Graphics;

/// <summary>Vértice de uma malha com posição no espaço, coordenada de textura e cor RGBA.</summary>
/// <example>
/// <code>
/// var vertex = new MeshVertex(Vector3.Zero, Vector2.Zero, Color.White.PackedRgba);
/// </code>
/// </example>
[StructLayout(LayoutKind.Sequential)]
public readonly struct MeshVertex
{
    /// <summary>Posição da malha antes da transformação de mundo.</summary>
    public readonly Vector3 Position;
    /// <summary>Coordenada de amostragem da textura.</summary>
    public readonly Vector2 TexCoord;
    /// <summary>Cor RGBA, na ordem de bytes usada por <see cref="Lunet.Graphics.Color.PackedRgba"/>.</summary>
    public readonly uint Color;

    /// <summary>Define um vértice espacial para um triângulo.</summary>
    /// <param name="position">Posição antes da transformação de mundo.</param>
    /// <param name="texCoord">Coordenada da textura, com origem no canto superior esquerdo.</param>
    /// <param name="color">Cor RGBA empacotada.</param>
    public MeshVertex(Vector3 position, Vector2 texCoord, uint color)
    {
        Position = position;
        TexCoord = texCoord;
        Color = color;
    }
}

/// <summary>Determina quais faces são ocultadas ao desenhar uma malha.</summary>
public enum MeshCullMode
{
    /// <summary>Desenha as duas faces.</summary>
    None,
    /// <summary>Oculta a face de trás de triângulos cuja frente tem ordem anti-horária.</summary>
    Back,
    /// <summary>Oculta a frente dos triângulos.</summary>
    Front,
}

/// <summary>Estado de mistura, amostragem, culling e profundidade de um desenho espacial.</summary>
/// <example>
/// <code>
/// var transparent = new MeshDrawState { Blend = BlendState.Alpha, DepthWrite = false };
/// </code>
/// </example>
public sealed record MeshDrawState
{
    /// <summary>Combinação das cores da malha e do alvo de desenho.</summary>
    public BlendState Blend { get; init; } = BlendState.Opaque;
    /// <summary>Modo de ler a textura. Nulo usa o filtro da textura.</summary>
    public SamplerState? Sampler { get; init; }
    /// <summary>Faces ocultadas.</summary>
    public MeshCullMode Cull { get; init; }
    /// <summary>Compara profundidade. Fragmentos mais próximos, inclusive iguais, passam.</summary>
    public bool DepthTest { get; init; } = true;
    /// <summary>Grava a profundidade dos fragmentos aprovados.</summary>
    public bool DepthWrite { get; init; } = true;
    /// <summary>Descarta fragmentos com alfa abaixo deste valor. Nulo mantém todos.</summary>
    public float? AlphaCutoff { get; init; }
    internal static readonly MeshDrawState Default = new();
}

/// <summary>Malha de triângulos indexados pertencente a um dispositivo gráfico.</summary>
/// <example>
/// <code>
/// using var mesh = device.CreateMesh(
///     [new(Vector3.Zero, Vector2.Zero, Color.White.PackedRgba),
///      new(Vector3.UnitX, Vector2.UnitX, Color.White.PackedRgba),
///      new(Vector3.UnitY, Vector2.UnitY, Color.White.PackedRgba)],
///     [0u, 1u, 2u]);
/// </code>
/// </example>
public sealed class Mesh3D : IDisposable
{
    internal Mesh3D(GraphicsDevice device, int handle, int vertexCount, int indexCount)
    {
        Device = device;
        Handle = handle;
        VertexCount = vertexCount;
        IndexCount = indexCount;
    }

    internal int Handle { get; }
    internal GraphicsDevice Device { get; }
    /// <summary>Número de vértices enviados ao dispositivo.</summary>
    public int VertexCount { get; }
    /// <summary>Número de índices enviados ao dispositivo.</summary>
    public int IndexCount { get; }
    /// <summary>Verdadeiro depois de liberar a malha.</summary>
    public bool IsDisposed { get; private set; }

    /// <summary>Libera a malha. Chame na thread de renderização.</summary>
    public void Dispose()
    {
        if (IsDisposed) return;
        Device.ReleaseMesh(this);
        IsDisposed = true;
    }
}

/// <summary>O dispositivo atual não oferece o recurso gráfico solicitado.</summary>
/// <example>
/// <code>
/// try { device.ClearDepth(); }
/// catch (GraphicsFeatureException error) { log.Warning(error.Message); }
/// </code>
/// </example>
/// <param name="message">Descrição do recurso indisponível.</param>
public sealed class GraphicsFeatureException(string message) : NotSupportedException(message);

internal interface ISpatialGraphicsBackend
{
    int CreateMesh(ReadOnlySpan<MeshVertex> vertices, ReadOnlySpan<uint> indices);
    void DeleteMesh(int handle);
    void ClearDepth(float depth);
    void DrawMeshInstances(int handle, int texture, ReadOnlySpan<Matrix4x4> worlds, in Matrix4x4 viewProjection, MeshDrawState state, RectI? clip);
}
