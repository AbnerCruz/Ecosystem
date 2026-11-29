using System.Buffers;
using System.Buffers.Binary;
using System.Numerics;
using Lunet.Content;
using Lunet.Graphics;
using SharpGLTF.Schema2;

namespace Lunet.Runtime.Graphics;

internal sealed class StaticGltfReader : IStaticModelReader
{
    public static StaticGltfReader Instance { get; } = new();
    private const int MaxAssetBytes = 64 * 1024 * 1024;
    private const int MaxVertices = 1_000_000;

    public ModelGeometry Read(Stream source, Func<string, Stream> openRelative)
    {
        int budget = MaxAssetBytes;
        using var root = new MemoryStream(ReadBounded(source, ref budget), writable: false);
        var externalFiles = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var context = ReadContext.Create(reference =>
        {
            string name = RelativePath(reference);
            if (!externalFiles.TryGetValue(name, out var bytes))
            {
                using var stream = openRelative(name);
                externalFiles.Add(name, bytes = ReadBounded(stream, ref budget));
            }
            return new ArraySegment<byte>(bytes);
        });
        ModelRoot model;
        try { model = context.ReadSchema2(root); }
        catch (SharpGLTF.Validation.ModelException ex) { throw new InvalidDataException(ex.Message, ex); }
        foreach (string extension in model.ExtensionsRequired)
            if (extension != "KHR_materials_unlit")
                throw new NotSupportedException($"A extensão obrigatória {extension} não faz parte do subconjunto estático.");
        if (model.LogicalAnimations.Count != 0 || model.LogicalSkins.Count != 0)
            throw new NotSupportedException("Importação estática requer arquivo sem animações e sem skins.");
        if (model.LogicalNodes.Count > 16_384 || model.LogicalMaterials.Count > 4096 || model.LogicalMeshes.Count > 4096)
            throw new InvalidDataException("O glTF excede o orçamento de nós, malhas ou materiais.");
        var scene = model.DefaultScene ?? throw new InvalidDataException("O modelo não possui uma cena padrão.");
        var nodes = new List<ModelNode>();
        var meshes = new List<ModelPrimitive[]>();
        var materials = new List<ModelMaterial>();
        var meshIds = new Dictionary<int, int>();
        var materialIds = new Dictionary<int, int>();
        var images = new Dictionary<int, byte[]>();
        var pending = new Queue<(Node Node, int Parent)>(scene.VisualChildren.Select(n => (n, -1)));
        long vertexCount = 0, imagePixels = 0;
        while (pending.TryDequeue(out var item))
        {
            if (nodes.Count >= 16_384) throw new InvalidDataException("O glTF excede o orçamento de nós.");
            var node = item.Node;
            var local = node.LocalMatrix;
            if (!Camera3D.IsFinite(local)) throw new InvalidDataException("A transformação de um nó não é finita.");
            if (node.GetExtension<MeshGpuInstancing>() is not null)
                throw new NotSupportedException("Instâncias EXT_mesh_gpu_instancing exigem conversão para nós glTF comuns.");

            int meshId = -1;
            if (node.Mesh is { } mesh && !meshIds.TryGetValue(mesh.LogicalIndex, out meshId))
            {
                meshId = meshes.Count;
                meshIds.Add(mesh.LogicalIndex, meshId);
                var primitives = new ModelPrimitive[mesh.Primitives.Count];
                for (int i = 0; i < primitives.Length; i++)
                {
                    var primitive = mesh.Primitives[i];
                    int materialId = -1;
                    if (primitive.Material is { } material && !materialIds.TryGetValue(material.LogicalIndex, out materialId))
                    {
                        materialId = materials.Count;
                        materialIds.Add(material.LogicalIndex, materialId);
                        materials.Add(ReadMaterial(material, images, ref imagePixels));
                    }
                    primitives[i] = ReadPrimitive(primitive, materialId, ref vertexCount);
                }
                meshes.Add(primitives);
            }
            int nodeId = nodes.Count;
            nodes.Add(new ModelNode(node.Name ?? $"Nó {node.LogicalIndex + 1}", item.Parent, meshId, local));
            foreach (var child in node.VisualChildren) pending.Enqueue((child, nodeId));
        }

        return new ModelGeometry(nodes.ToArray(), meshes.ToArray(), materials.ToArray());
    }

    private static ModelPrimitive ReadPrimitive(MeshPrimitive primitive, int material, ref long vertexCount)
    {
        if (primitive.DrawPrimitiveType != PrimitiveType.TRIANGLES || primitive.MorphTargetsCount != 0)
            throw new NotSupportedException("O importador estático aceita primitivas TRIANGLES sem morph targets.");
        var positions = primitive.GetVertexAccessor("POSITION")?.AsVector3Array()
            ?? throw new InvalidDataException("A primitiva não tem POSITION.");
        vertexCount += positions.Count;
        if (positions.Count < 3 || vertexCount > MaxVertices) throw new InvalidDataException("A malha excede o orçamento de vértices.");
        var uv = primitive.GetVertexAccessor("TEXCOORD_0")?.AsVector2Array();
        var colors = primitive.GetVertexAccessor("COLOR_0")?.AsColorArray();
        var normals = primitive.GetVertexAccessor("NORMAL")?.AsVector3Array().ToArray();
        var vertices = new MeshVertex[positions.Count];
        for (int i = 0; i < vertices.Length; i++)
            vertices[i] = new MeshVertex(positions[i], uv?[i] ?? Vector2.Zero, Pack(colors?[i] ?? Vector4.One));
        var sourceIndices = primitive.GetIndices();
        int count = sourceIndices?.Count ?? positions.Count;
        if (count < 3 || count % 3 != 0 || count > 3 * MaxVertices) throw new InvalidDataException("Quantidade de índices inválida.");
        uint[] indices = sourceIndices?.ToArray() ?? Enumerable.Range(0, count).Select(i => (uint)i).ToArray();
        return new ModelPrimitive(vertices, normals, indices, material);
    }

    private static ModelMaterial ReadMaterial(SharpGLTF.Schema2.Material material, Dictionary<int, byte[]> images, ref long pixels)
    {
        var color = material.FindChannel("BaseColor");
        byte[]? png = null;
        SamplerState? sampling = null;
        if (color?.Texture is { } texture)
        {
            if (color.Value.TextureCoordinate != 0 || color.Value.TextureTransform is not null)
                throw new NotSupportedException("Use TEXCOORD_0 sem transformação de textura para a cor base.");
            var image = texture.PrimaryImage;
            if (!images.TryGetValue(image.LogicalIndex, out png))
            {
                var content = image.Content;
                if (!content.IsPng) throw new NotSupportedException("Use PNG na textura de cor base do glTF.");
                var bytes = content.Content.Span;
                if (bytes.Length < 24) throw new InvalidDataException("Textura PNG truncada.");
                int width = BinaryPrimitives.ReadInt32BigEndian(bytes[16..]);
                int height = BinaryPrimitives.ReadInt32BigEndian(bytes[20..]);
                pixels += (long)width * height;
                if (width <= 0 || height <= 0 || width > 4096 || height > 4096 || pixels > 16_777_216)
                    throw new InvalidDataException("As texturas glTF excedem o orçamento de pixels.");
                images.Add(image.LogicalIndex, png = bytes.ToArray());
            }
            var sampler = texture.Sampler;
            if (sampler is null) sampling = SamplerState.LinearWrap;
            else
            {
                if (sampler.WrapS != sampler.WrapT || sampler.WrapS == TextureWrapMode.MIRRORED_REPEAT)
                    throw new NotSupportedException("Use repetição ou clamp igual nos dois eixos da textura.");
                sampling = new SamplerState(sampler.MagFilter == TextureInterpolationFilter.NEAREST ? TextureFilter.Point : TextureFilter.Linear,
                    sampler.WrapS == TextureWrapMode.CLAMP_TO_EDGE ? TextureWrap.Clamp : TextureWrap.Repeat);
            }
        }
        var state = new MeshDrawState
        {
            Cull = material.DoubleSided ? MeshCullMode.None : MeshCullMode.Back,
            Blend = material.Alpha == AlphaMode.BLEND ? BlendState.Alpha : BlendState.Opaque,
            DepthWrite = material.Alpha != AlphaMode.BLEND,
            AlphaCutoff = material.Alpha == AlphaMode.MASK ? Math.Clamp(material.AlphaCutoff, 0, 1) : null,
            Sampler = sampling,
        };
        return new ModelMaterial(material.Name ?? $"Material {material.LogicalIndex + 1}", color?.Color ?? Vector4.One, png, state);
    }

    private static uint Pack(Vector4 color)
    {
        static byte Channel(float value) => (byte)MathF.Round(Math.Clamp(value, 0, 1) * 255);
        return new Color(Channel(color.X), Channel(color.Y), Channel(color.Z), Channel(color.W)).PackedRgba;
    }

    private static string RelativePath(string reference)
    {
        string decoded = Uri.UnescapeDataString(reference);
        if (decoded.Length == 0 || Path.IsPathRooted(decoded) ||
            decoded.IndexOfAny(['\\', ':', '?', '#', '\0']) >= 0 || decoded.Split('/').Any(part => part is "" or "." or ".."))
            throw new InvalidDataException($"Caminho externo glTF inválido: {reference}");
        return decoded;
    }

    private static byte[] ReadBounded(Stream stream, ref int budget)
    {
        using var content = new MemoryStream();
        byte[] block = ArrayPool<byte>.Shared.Rent(64 * 1024);
        try
        {
            int count;
            while ((count = stream.Read(block)) > 0)
            {
                budget -= count;
                if (budget < 0) throw new InvalidDataException("O modelo e suas dependências excedem o orçamento de 64 MiB.");
                content.Write(block, 0, count);
            }
            return content.ToArray();
        }
        finally { ArrayPool<byte>.Shared.Return(block); }
    }
}
