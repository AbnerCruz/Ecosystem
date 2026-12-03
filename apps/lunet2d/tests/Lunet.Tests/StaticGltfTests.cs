using System.Numerics;
using System.Text;
using Lunet.Content;
using Lunet.Graphics;
using Lunet.Runtime.Graphics;

namespace Lunet.Tests;

public class StaticGltfTests
{
    [Fact]
    public void GlbRoundTripPreservesSharedMeshHierarchyAndMaterial()
    {
        byte[] png = Lunet.Core.PngWriter.Encode(1, 1, new byte[] { 255, 32, 64, 255 });
        var reference = new ModelGeometry(
            [new("Grupo", -1, -1, Matrix4x4.CreateTranslation(5, 6, 7)),
             new("Parafuso", 0, 0, Matrix4x4.CreateScale(0.5f, 2, 3)),
             new("Cópia", 0, 0, Matrix4x4.CreateTranslation(1, 2, 3))],
            [[new([new(Vector3.Zero, Vector2.Zero, Color.White.PackedRgba),
                   new(Vector3.UnitX, Vector2.UnitX, Color.Red.PackedRgba),
                   new(Vector3.UnitY, Vector2.UnitY, Color.Blue.PackedRgba)],
                  [Vector3.UnitZ, Vector3.UnitZ, Vector3.UnitZ], [0u, 1u, 2u], 0)]],
            [new("Pintura", new Vector4(0.3f, 0.2f, 0.7f, 0.9f), png, new MeshDrawState
            {
                AlphaCutoff = 0.6f, Cull = MeshCullMode.None, Sampler = SamplerState.PointClamp,
            })]);
        byte[] glb = StaticGltfWriter.Write(reference);

        if (Environment.GetEnvironmentVariable("LUNET_GLTF_FIXTURE") is { Length: > 0 } capture)
            File.WriteAllBytes(capture, glb);
        Assert.Equal("glTF", Encoding.ASCII.GetString(glb.AsSpan(0, 4)));
        using var stream = new MemoryStream(glb);
        var actual = StaticGltfReader.Instance.Read(stream, _ => throw new Exception("Nenhum arquivo externo esperado."));
        Assert.Equal(reference.Nodes, actual.Nodes);
        Assert.Single(actual.Meshes);
        var triangle = Assert.Single(actual.Meshes[0]);
        Assert.Equal(reference.Meshes[0][0].Vertices, triangle.Vertices);
        Assert.Equal(reference.Meshes[0][0].Normals, triangle.Normals);
        Assert.Equal(new uint[] { 0, 1, 2 }, triangle.Indices);
        Assert.Equal("Pintura", actual.Materials[0].Name);
        Assert.Equal(reference.Materials[0].BaseColor, actual.Materials[0].BaseColor);
        Assert.Equal(png, actual.Materials[0].Png);
        Assert.Equal(TextureFilter.Point, actual.Materials[0].State.Sampler?.Filter);
        Assert.Equal(TextureWrap.Clamp, actual.Materials[0].State.Sampler?.Wrap);
        Assert.Equal(reference.Materials[0].State with { Sampler = null }, actual.Materials[0].State with { Sampler = null });
    }

    [Theory]
    [InlineData("mesh.bin", true)]
    [InlineData("../mesh.bin", false)]
    [InlineData("%2e%2e/mesh.bin", false)]
    [InlineData("https://elsewhere.invalid/mesh.bin", false)]
    public void ExternalBufferUsesOnlyValidatedProjectRelativePaths(string uri, bool allowed)
    {
        var file = $$$"""
            {"asset":{"version":"2.0"},"scene":0,"scenes":[{"nodes":[0]}],"nodes":[{"mesh":0}],
             "meshes":[{"primitives":[{"attributes":{"POSITION":0}}]}],
             "accessors":[{"bufferView":0,"componentType":5126,"count":3,"type":"VEC3","min":[0,0,0],"max":[1,1,0]}],
             "bufferViews":[{"buffer":0,"byteLength":36}],"buffers":[{"uri":"{{{uri}}}","byteLength":36}]}
            """;
        int opens = 0;
        using var stream = new MemoryStream(Encoding.UTF8.GetBytes(file));
        Stream Read(string path)
        {
            Assert.Equal("mesh.bin", path);
            opens++;
            return new MemoryStream(System.Runtime.InteropServices.MemoryMarshal.AsBytes(
                new[] { Vector3.Zero, Vector3.UnitX, Vector3.UnitY }.AsSpan()).ToArray());
        }
        if (allowed)
        {
            var geometry = StaticGltfReader.Instance.Read(stream, Read);
            Assert.Equal(new uint[] { 0, 1, 2 }, geometry.Meshes[0][0].Indices);
            Assert.Equal(1, opens);
        }
        else
        {
            Assert.Throws<InvalidDataException>(() => StaticGltfReader.Instance.Read(stream, Read));
            Assert.Equal(0, opens);
        }
    }
}
