using System.Numerics;
using System.Text.Json;
using Lunet.Content;
using Lunet.Graphics;
using Lunet.Runtime.Graphics;

namespace Lunet.Studio.Geometry;

public sealed record GeometryVertex(Guid Id, Vector3 Position, Vector2 Uv, uint Rgba, Vector3? Normal = null);
public sealed record GeometryFace(Guid Id, Guid A, Guid B, Guid C, Guid? Material = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public Guid[] Vertices => [A, B, C];
}
public sealed record GeometryMesh(Guid Id, GeometryVertex[] Vertices, GeometryFace[] Faces);
public sealed record GeometryObject(Guid Id, string Name, Guid? Parent, Guid? Mesh, Matrix4x4 Local);
public sealed record GeometryMaterial(Guid Id, string Name, Vector4 Color, byte[]? Png, BlendMode Blend,
    bool DoubleSided, float? AlphaCutoff, TextureFilter Filter = TextureFilter.Linear, TextureWrap Wrap = TextureWrap.Repeat);

/// <summary>Source editable in the Studio. GLB is generated from this source and can be loaded by a game.</summary>
public sealed record GeometryDocument(GeometryObject[] Objects, GeometryMesh[] Meshes, GeometryMaterial[] Materials, int Version = 1)
{
    private static readonly JsonSerializerOptions Json = new() { IncludeFields = true, PropertyNamingPolicy = JsonNamingPolicy.CamelCase, WriteIndented = true };
    public static GeometryDocument Empty { get; } = new([], [], []);

    public static GeometryDocument Parse(string json)
    {
        try
        {
            var document = JsonSerializer.Deserialize<GeometryDocument>(json, Json)
                ?? throw new InvalidDataException("A geometria está vazia.");
            document.Validate();
            return document;
        }
        catch (JsonException ex) { throw new InvalidDataException("Fonte de geometria inválida: " + ex.Message, ex); }
    }

    public string ToJson() => JsonSerializer.Serialize(this, Json);

    public static GeometryDocument Import(Stream stream, Func<string, Stream> openRelative)
    {
        return FromModel(StaticGltfReader.Instance.Read(stream, openRelative));
    }

    public byte[] ExportGlb()
    {
        try { return StaticGltfWriter.Write(BuildModel()); }
        catch (SharpGLTF.Validation.ModelException ex) { throw new InvalidDataException(ex.Message, ex); }
    }

    internal ModelGeometry BuildModel()
    {
        Validate();
        var used = Meshes.Where(mesh => mesh.Faces.Length > 0).ToArray();
        var meshIds = used.Select((mesh, index) => (mesh.Id, index)).ToDictionary(item => item.Id, item => item.index);
        var materialIds = Materials.Select((material, index) => (material.Id, index)).ToDictionary(item => item.Id, item => item.index);
        var objectIds = Objects.Select((obj, index) => (obj.Id, index)).ToDictionary(item => item.Id, item => item.index);
        var nodes = Objects.Select(obj => new ModelNode(obj.Name, obj.Parent is Guid parent ? objectIds[parent] : -1,
            obj.Mesh is Guid mesh && meshIds.TryGetValue(mesh, out int index) ? index : -1, obj.Local)).ToArray();
        var meshes = used.Select(mesh =>
        {
            var vertices = mesh.Vertices.ToDictionary(vertex => vertex.Id);
            return mesh.Faces.GroupBy(f => f.Material).Select(group =>
            {
                var ids = group.SelectMany(f => f.Vertices).Distinct().ToArray();
                var map = ids.Select((id, index) => (id, index)).ToDictionary(item => item.id, item => (uint)item.index);
                var selected = ids.Select(id => vertices[id]).ToArray();
                var raster = selected.Select(v => new MeshVertex(v.Position, v.Uv, v.Rgba)).ToArray();
                var normals = selected.All(v => v.Normal.HasValue) ? selected.Select(v => v.Normal!.Value).ToArray() : null;
                uint[] indices = group.SelectMany(f => f.Vertices.Select(id => map[id])).ToArray();
                return new ModelPrimitive(raster, normals, indices, group.Key is Guid mat ? materialIds[mat] : -1);
            }).ToArray();
        }).ToArray();
        var materials = Materials.Select(m => new ModelMaterial(m.Name, m.Color, m.Png, new MeshDrawState
        {
            Blend = m.Blend == BlendMode.Alpha ? BlendState.Alpha : BlendState.Opaque,
            DepthWrite = m.Blend != BlendMode.Alpha,
            Cull = m.DoubleSided ? MeshCullMode.None : MeshCullMode.Back,
            AlphaCutoff = m.AlphaCutoff,
            Sampler = new SamplerState(m.Filter, m.Wrap),
        })).ToArray();
        return new ModelGeometry(nodes, meshes, materials);
    }

    private static GeometryDocument FromModel(ModelGeometry model)
    {
        var materials = model.Materials.Select(m => new GeometryMaterial(Guid.NewGuid(), m.Name, m.BaseColor, m.Png,
            m.State.Blend.Mode, m.State.Cull == MeshCullMode.None, m.State.AlphaCutoff,
            m.State.Sampler?.Filter ?? TextureFilter.Linear, m.State.Sampler?.Wrap ?? TextureWrap.Repeat)).ToArray();
        var meshes = model.Meshes.Select(parts =>
        {
            var vertices = new List<GeometryVertex>();
            var faces = new List<GeometryFace>();
            foreach (var part in parts)
            {
                var corners = part.Vertices.Select((v, j) => new GeometryVertex(Guid.NewGuid(), v.Position, v.TexCoord, v.Color, part.Normals?[j])).ToArray();
                vertices.AddRange(corners);
                Guid? material = part.Material >= 0 ? materials[part.Material].Id : null;
                for (int i = 0; i < part.Indices.Length; i += 3)
                    faces.Add(new GeometryFace(Guid.NewGuid(), corners[part.Indices[i]].Id, corners[part.Indices[i + 1]].Id,
                        corners[part.Indices[i + 2]].Id, material));
            }
            return new GeometryMesh(Guid.NewGuid(), vertices.ToArray(), faces.ToArray());
        }).ToArray();
        var objects = new GeometryObject[model.Nodes.Length];
        for (int i = 0; i < objects.Length; i++)
        {
            var node = model.Nodes[i];
            objects[i] = new GeometryObject(Guid.NewGuid(), node.Name, node.Parent < 0 ? null : objects[node.Parent].Id,
                node.Mesh < 0 ? null : meshes[node.Mesh].Id, node.Transform);
        }
        var document = new GeometryDocument(objects, meshes, materials);
        document.Validate();
        return document;
    }

    public void Validate()
    {
        if (Version != 1 || Objects is null || Meshes is null || Materials is null)
            throw new InvalidDataException("Formato de geometria não suportado.");
        if (Objects.Length > 16_384 || Meshes.Length > 4096 || Materials.Length > 4096)
            throw new InvalidDataException("Número de objetos ou recursos acima do orçamento.");
        var scene = new HashSet<Guid>();
        var meshes = new HashSet<Guid>();
        var materials = new HashSet<Guid>();
        foreach (var material in Materials)
        {
            if (material is null || !AddId(material.Id, materials) || string.IsNullOrWhiteSpace(material.Name) ||
                !Unit(material.Color.X) || !Unit(material.Color.Y) || !Unit(material.Color.Z) || !Unit(material.Color.W) ||
                material.Blend is not (BlendMode.Alpha or BlendMode.Opaque) ||
                (material.AlphaCutoff is float alpha && !Unit(alpha)) || !Enum.IsDefined(material.Filter) || !Enum.IsDefined(material.Wrap))
                throw new InvalidDataException("Material de geometria inválido.");
        }
        long vertexCount = 0, faceCount = 0;
        foreach (var mesh in Meshes)
        {
            if (mesh is null || !AddId(mesh.Id, meshes) || mesh.Vertices is null || mesh.Faces is null)
                throw new InvalidDataException("Malha de geometria inválida.");
            vertexCount += mesh.Vertices.LongLength;
            faceCount += mesh.Faces.LongLength;
            if (vertexCount > 1_000_000 || faceCount > 1_000_000)
                throw new InvalidDataException("A geometria excede o orçamento de vértices ou faces.");
            var vertices = new Dictionary<Guid, Vector3>();
            foreach (var vertex in mesh.Vertices)
            {
                if (vertex is null || vertex.Id == Guid.Empty || !Finite(vertex.Position) ||
                    !float.IsFinite(vertex.Uv.X) || !float.IsFinite(vertex.Uv.Y) ||
                    (vertex.Normal is Vector3 normal && !Finite(normal)) || !vertices.TryAdd(vertex.Id, vertex.Position))
                    throw new InvalidDataException("Vértice inválido ou duplicado.");
            }
            var faces = new HashSet<Guid>();
            foreach (var f in mesh.Faces)
            {
                if (f is null || !AddId(f.Id, faces) || !vertices.TryGetValue(f.A, out var a) ||
                    !vertices.TryGetValue(f.B, out var b) || !vertices.TryGetValue(f.C, out var c) ||
                    (f.Material is Guid material && !materials.Contains(material)) || Degenerate(a, b, c))
                    throw new InvalidDataException("Face degenerada ou com referência inválida.");
            }
        }
        foreach (var obj in Objects)
        {
            if (obj is null || string.IsNullOrWhiteSpace(obj.Name) || !Camera3D.IsFinite(obj.Local) ||
                (obj.Mesh is Guid mesh && !meshes.Contains(mesh)) || (obj.Parent is Guid parent && !scene.Contains(parent)) ||
                !AddId(obj.Id, scene))
                throw new InvalidDataException("Objeto inválido, duplicado ou sem grupo pai anterior.");
        }
    }

    internal static bool Degenerate(Vector3 a, Vector3 b, Vector3 c)
    {
        var cross = Vector3.Cross(b - a, c - a);
        return !Finite(cross) || cross == Vector3.Zero;
    }
    private static bool AddId(Guid id, HashSet<Guid> ids) => id != Guid.Empty && ids.Add(id);
    private static bool Finite(Vector3 v) => float.IsFinite(v.X) && float.IsFinite(v.Y) && float.IsFinite(v.Z);
    private static bool Unit(float value) => value is >= 0 and <= 1;
}
