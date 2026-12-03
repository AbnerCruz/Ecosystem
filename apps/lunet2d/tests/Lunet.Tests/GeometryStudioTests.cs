using System.Numerics;
using Lunet.Core;
using Lunet.Studio.Geometry;

namespace Lunet.Tests;

public sealed class GeometryStudioTests
{
    [Theory]
    [InlineData(GeometryShape.Plane)]
    [InlineData(GeometryShape.Box)]
    [InlineData(GeometryShape.Disk)]
    [InlineData(GeometryShape.Cylinder)]
    [InlineData(GeometryShape.Sphere)]
    public void ShapesProduceEditableNondegenerateGlb(GeometryShape shape)
    {
        var editor = new GeometryEditor(GeometryDocument.Empty);
        Guid id = editor.AddShape(shape, "Forma", new Vector3(2, 3, 4), 12);
        var mesh = editor.Mesh(id);
        Assert.NotEmpty(mesh.Faces);
        var source = GeometryDocument.Parse(editor.Document.ToJson());
        using var glb = new MemoryStream(source.ExportGlb());
        var reopened = GeometryDocument.Import(glb, _ => throw new InvalidOperationException());
        Assert.Equal(mesh.Faces.Length, Assert.Single(reopened.Meshes).Faces.Length);
        Assert.Equal(mesh.Vertices[0].Position, source.Meshes[0].Vertices[0].Position);
    }

    [Fact]
    public void ExtrusionVertexEditUvAndUndoRetainIdentityAndPublishSourceWithGlb()
    {
        var editor = new GeometryEditor(GeometryDocument.Empty);
        Guid id = editor.AddShape(GeometryShape.Plane, "Chão", new Vector3(2));
        var face = editor.Mesh(id).Faces[0];
        editor.Extrude(id, face.Id, 0.5f);
        var extruded = editor.Mesh(id);
        Assert.Equal(8, extruded.Faces.Length);
        var cap = Assert.Single(extruded.Faces, f => f.Id == face.Id);
        var vertex = Assert.Single(extruded.Vertices, v => v.Id == cap.A);
        Assert.Equal(0.5f, vertex.Position.Z);
        var selected = new HashSet<Guid> { vertex.Id };
        editor.TransformVertices(id, selected, Matrix4x4.CreateTranslation(0.2f, 0.1f, 0.3f));
        editor.TransformUv(id, selected, Matrix3x2.CreateTranslation(0.1f, 0.2f));
        var moved = Assert.Single(editor.Mesh(id).Vertices, v => v.Id == vertex.Id);
        Assert.Equal(new Vector3(0.2f, 0.1f, 0.3f) + vertex.Position, moved.Position);
        Assert.Equal(new Vector2(0.1f, 0.2f) + vertex.Uv, moved.Uv);
        Assert.True(editor.Undo());
        Assert.Equal(vertex.Uv, Assert.Single(editor.Mesh(id).Vertices, v => v.Id == vertex.Id).Uv);
        Assert.True(editor.Redo());
        Assert.Equal(moved, Assert.Single(editor.Mesh(id).Vertices, v => v.Id == vertex.Id));

        var entry = Assert.Single(ProjectAssetCatalog.Build(["Content/Models/chão.geometry.json", "Content/Models/chão.glb"]));
        Assert.Equal(ProjectAssetKind.Geometry, entry.Kind);
        Assert.Equal("Content.LoadStaticModel(\"Models/chão.glb\")", entry.UsageCode);
    }

    [Fact]
    public void InstancingAndReparentingPreserveWorldAndRejectCycles()
    {
        var editor = new GeometryEditor(GeometryDocument.Empty);
        Guid group = editor.AddGroup("Conjunto");
        Guid shape = editor.AddShape(GeometryShape.Box, "Peça", Vector3.One);
        editor.SetLocal(group, Matrix4x4.CreateTranslation(5, 0, 0));
        editor.SetLocal(shape, Matrix4x4.CreateTranslation(1, 4, 2));
        Matrix4x4 before = editor.World(shape);
        editor.SetParent(shape, group);
        Assert.Equal(before, editor.World(shape));
        var instanced = editor.Duplicate(shape, instance: true);
        Assert.Equal(editor.Object(shape).Mesh, editor.Object(instanced).Mesh);
        var copy = editor.Duplicate(shape, instance: false);
        Assert.NotEqual(editor.Object(shape).Mesh, editor.Object(copy).Mesh);
        var saved = editor.Document;
        Assert.Throws<InvalidDataException>(() => editor.SetParent(group, shape));
        Assert.Same(saved, editor.Document);
    }
}
