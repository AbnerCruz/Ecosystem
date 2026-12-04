using System.Numerics;
using Lunet.Graphics;

namespace Lunet.Content;

internal sealed record ModelPrimitive(MeshVertex[] Vertices, Vector3[]? Normals, uint[] Indices, int Material);
internal sealed record ModelMaterial(string Name, Vector4 BaseColor, byte[]? Png, MeshDrawState State);
internal sealed record ModelNode(string Name, int Parent, int Mesh, Matrix4x4 Transform);
internal sealed record ModelGeometry(ModelNode[] Nodes, ModelPrimitive[][] Meshes, ModelMaterial[] Materials);

internal interface IStaticModelReader
{
    ModelGeometry Read(Stream source, Func<string, Stream> openRelative);
}

/// <summary>Modelo estático com malhas, transformações e materiais carregados do Content.</summary>
/// <example>
/// <code>
/// var model = content.LoadStaticModel("Models/ponte.glb");
/// var camera = new Camera3D(Matrix4x4.Identity, Matrix4x4.Identity);
/// model.Draw(camera, Matrix4x4.Identity);
/// </code>
/// </example>
public sealed class StaticModel : IDisposable
{
    private readonly record struct Part(Mesh3D Mesh, Texture2D? Texture, MeshDrawState State, Vector3 Center);
    private readonly record struct Instance(Part Part, Matrix4x4 Transform);
    private readonly GraphicsDevice _device;
    private readonly List<Mesh3D> _meshes = [];
    private readonly List<Texture2D> _textures = [];
    private readonly List<Instance> _opaque = [], _transparent = [];
    private readonly (float Depth, int Index)[] _order;
    private readonly Matrix4x4[] _instanceWorlds;

    internal StaticModel(GraphicsDevice device, ModelGeometry geometry)
    {
        _device = device;
        try
        {
            var textures = new Texture2D?[geometry.Materials.Length];
            var images = new Dictionary<byte[], Texture2D>(ReferenceEqualityComparer.Instance);
            for (int i = 0; i < textures.Length; i++)
            {
                var material = geometry.Materials[i];
                if (material.Png is null) continue;
                if (!images.TryGetValue(material.Png, out var texture))
                {
                    var image = PngDecoder.Decode(material.Png);
                    texture = Texture2D.FromPixels(device, image.Width, image.Height, image.Rgba);
                    images.Add(material.Png, texture);
                    _textures.Add(texture);
                }
                textures[i] = texture;
            }

            var meshes = new Part[geometry.Meshes.Length][];
            for (int mesh = 0; mesh < meshes.Length; mesh++)
            {
                meshes[mesh] = geometry.Meshes[mesh].Select(source =>
                {
                    var material = source.Material < 0 ? null : geometry.Materials[source.Material];
                    MeshVertex[] vertices = source.Vertices;
                    if (material is not null && material.BaseColor != Vector4.One)
                        vertices = Array.ConvertAll(vertices, v => new MeshVertex(v.Position, v.TexCoord, Multiply(v.Color, material.BaseColor)));
                    var uploaded = device.CreateMesh(vertices, source.Indices);
                    _meshes.Add(uploaded);
                    Vector3 minimum = vertices[0].Position, maximum = minimum;
                    foreach (var vertex in vertices)
                    {
                        minimum = Vector3.Min(minimum, vertex.Position);
                        maximum = Vector3.Max(maximum, vertex.Position);
                    }
                    return new Part(uploaded, source.Material < 0 ? null : textures[source.Material],
                        material?.State ?? new MeshDrawState { Cull = MeshCullMode.Back }, (minimum + maximum) * 0.5f);
                }).ToArray();
            }

            var transforms = new Matrix4x4[geometry.Nodes.Length];
            for (int i = 0; i < transforms.Length; i++)
            {
                var node = geometry.Nodes[i];
                transforms[i] = node.Parent == -1 ? node.Transform : node.Transform * transforms[node.Parent];
                if (node.Mesh < 0) continue;
                foreach (var part in meshes[node.Mesh])
                {
                    var instance = new Instance(part, transforms[i]);
                    (part.State.Blend == BlendState.Alpha ? _transparent : _opaque).Add(instance);
                }
            }
            _order = new (float, int)[_transparent.Count];
            _instanceWorlds = new Matrix4x4[_opaque.Count];
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    /// <summary>Indica se o modelo já foi liberado.</summary>
    public bool IsDisposed { get; private set; }

    /// <summary>Desenha as instâncias do modelo no alvo atual.</summary>
    /// <param name="camera">Vista e projeção aplicadas aos objetos.</param>
    /// <param name="world">Transformação adicional aplicada ao modelo inteiro.</param>
    public void Draw(Camera3D camera, Matrix4x4 world)
    {
        ObjectDisposedException.ThrowIf(IsDisposed, this);
        ArgumentNullException.ThrowIfNull(camera);
        for (int cursor = 0; cursor < _opaque.Count;)
        {
            var start = _opaque[cursor];
            Matrix4x4 transform = start.Transform * world;
            bool flipped = IsFlipped(start.Part, transform);
            int count = 0;
            do
            {
                _instanceWorlds[count++] = transform;
                cursor++;
                if (cursor == _opaque.Count || !_opaque[cursor].Part.Equals(start.Part)) break;
                transform = _opaque[cursor].Transform * world;
            } while (IsFlipped(start.Part, transform) == flipped);

            var state = flipped ? start.Part.State with { Cull = MeshCullMode.Front } : start.Part.State;
            _device.DrawMeshInstances(start.Part.Mesh, camera, _instanceWorlds.AsSpan(0, count), start.Part.Texture, state);
        }
        for (int i = 0; i < _transparent.Count; i++)
        {
            var instance = _transparent[i];
            var clip = Vector4.Transform(new Vector4(instance.Part.Center, 1),
                instance.Transform * world * camera.ViewProjection);
            _order[i] = (-clip.Z / clip.W, i);
        }
        Array.Sort(_order);
        foreach (var entry in _order) DrawInstance(_transparent[entry.Index], camera, world);
    }

    private void DrawInstance(Instance instance, Camera3D camera, Matrix4x4 world)
    {
        var transform = instance.Transform * world;
        var part = instance.Part;
        var state = part.State;
        if (IsFlipped(part, transform))
            state = state with { Cull = MeshCullMode.Front };
        _device.DrawMesh(part.Mesh, camera, transform, part.Texture, state);
    }

    private static bool IsFlipped(Part part, Matrix4x4 world) =>
        part.State.Cull == MeshCullMode.Back && world.GetDeterminant() < 0;

    /// <summary>Libera as malhas e texturas do modelo.</summary>
    public void Dispose()
    {
        if (IsDisposed) return;
        foreach (var mesh in _meshes) mesh.Dispose();
        foreach (var texture in _textures) texture.Dispose();
        _meshes.Clear();
        _textures.Clear();
        _opaque.Clear();
        _transparent.Clear();
        IsDisposed = true;
    }

    private static uint Multiply(uint pixel, Vector4 tint)
    {
        static byte Component(uint rgba, int channel, float scale) =>
            (byte)Math.Clamp(MathF.Round((rgba >> channel & 255) * scale), 0, 255);
        return new Color(Component(pixel, 0, tint.X), Component(pixel, 8, tint.Y), Component(pixel, 16, tint.Z), Component(pixel, 24, tint.W)).PackedRgba;
    }
}
