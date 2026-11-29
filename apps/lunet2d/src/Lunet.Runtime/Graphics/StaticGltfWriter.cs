using System.Numerics;
using System.Runtime.InteropServices;
using Lunet.Content;
using Lunet.Graphics;
using SharpGLTF.Memory;
using SharpGLTF.Schema2;

namespace Lunet.Runtime.Graphics;

internal static class StaticGltfWriter
{
    public static byte[] Write(ModelGeometry geometry)
    {
        var gltf = ModelRoot.CreateModel();
        var scene = gltf.UseScene(0);
        var materials = geometry.Materials.Select(source => WriteMaterial(gltf, source)).ToArray();
        var meshes = geometry.Meshes.Select(parts =>
        {
            var mesh = gltf.CreateMesh();
            foreach (var part in parts)
            {
                var primitive = mesh.CreatePrimitive();
                if (part.Material >= 0) primitive.Material = materials[part.Material];
                Vector3[] positions = Array.ConvertAll(part.Vertices, source => source.Position);
                Vector2[] uv = Array.ConvertAll(part.Vertices, source => source.TexCoord);
                uint[] colors = Array.ConvertAll(part.Vertices, source => source.Color);
                primitive.SetVertexAccessor("POSITION", WriteAttribute(gltf, positions, DimensionType.VEC3, EncodingType.FLOAT));
                primitive.SetVertexAccessor("TEXCOORD_0", WriteAttribute(gltf, uv, DimensionType.VEC2, EncodingType.FLOAT));
                primitive.SetVertexAccessor("COLOR_0", WriteAttribute(gltf, colors, DimensionType.VEC4, EncodingType.UNSIGNED_BYTE, true));
                if (part.Normals is not null)
                    primitive.SetVertexAccessor("NORMAL", WriteAttribute(gltf, part.Normals, DimensionType.VEC3, EncodingType.FLOAT));

                var indices = gltf.CreateAccessor();
                var buffer = gltf.CreateBufferView(checked(part.Indices.Length * sizeof(uint)), target: BufferMode.ELEMENT_ARRAY_BUFFER);
                MemoryMarshal.AsBytes(part.Indices.AsSpan()).CopyTo(buffer.Content.AsSpan());
                indices.SetIndexData(buffer, 0, part.Indices.Length, IndexEncodingType.UNSIGNED_INT);
                primitive.SetIndexAccessor(indices);
            }
            return mesh;
        }).ToArray();
        var nodes = new Node[geometry.Nodes.Length];
        for (int i = 0; i < nodes.Length; i++)
        {
            var source = geometry.Nodes[i];
            var node = source.Parent < 0 ? scene.CreateNode(source.Name) : nodes[source.Parent].CreateNode(source.Name);
            node.LocalMatrix = source.Transform;
            if (source.Mesh >= 0) node.Mesh = meshes[source.Mesh];
            nodes[i] = node;
        }
        return gltf.WriteGLB().ToArray();
    }

    private static Accessor WriteAttribute<T>(ModelRoot gltf, T[] values, DimensionType dimensions, EncodingType encoding,
        bool normalized = false) where T : unmanaged
    {
        var bytes = MemoryMarshal.AsBytes(values.AsSpan());
        var buffer = gltf.CreateBufferView(bytes.Length, target: BufferMode.ARRAY_BUFFER);
        bytes.CopyTo(buffer.Content.AsSpan());
        var accessor = gltf.CreateAccessor();
        accessor.SetVertexData(buffer, 0, values.Length, (dimensions, encoding, normalized));
        accessor.UpdateBounds();
        return accessor;
    }

    private static SharpGLTF.Schema2.Material WriteMaterial(ModelRoot gltf, ModelMaterial source)
    {
        var material = gltf.CreateMaterial(source.Name);
        material.InitializeUnlit();
        material.DoubleSided = source.State.Cull == MeshCullMode.None;
        material.Alpha = source.State.Blend == BlendState.Alpha ? AlphaMode.BLEND :
            source.State.AlphaCutoff.HasValue ? AlphaMode.MASK : AlphaMode.OPAQUE;
        if (source.State.AlphaCutoff is float cutoff) material.AlphaCutoff = cutoff;
        var channel = material.FindChannel("BaseColor")!.Value;
        channel.Color = source.BaseColor;
        if (source.Png is not null)
        {
            var image = gltf.UseImage(new MemoryImage(source.Png));
            var sample = source.State.Sampler ?? SamplerState.LinearWrap;
            var wrap = sample.Wrap == TextureWrap.Repeat ? TextureWrapMode.REPEAT : TextureWrapMode.CLAMP_TO_EDGE;
            var min = sample.Filter == TextureFilter.Point ? TextureMipMapFilter.NEAREST : TextureMipMapFilter.LINEAR;
            var mag = sample.Filter == TextureFilter.Point ? TextureInterpolationFilter.NEAREST : TextureInterpolationFilter.LINEAR;
            var sampler = gltf.UseTextureSampler(wrap, wrap, min, mag);
            channel.SetTexture(0, gltf.UseTexture(image, sampler));
        }
        return material;
    }
}
