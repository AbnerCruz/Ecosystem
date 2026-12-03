using System.Numerics;
using Lunet.Content;
using Lunet.Studio.Composition;

namespace Lunet.Tests;

public sealed class CompositionTests
{
    [Fact]
    public void EditingGroupsAndInstancesPreservesReferencesAndLocalTransforms()
    {
        var editor = new CompositionEditor(CompositionEditor.Initial);
        string group = editor.Add(CompositionResource.Group, null);
        string sprite = editor.Add(CompositionResource.Sprite, "Textures/bandeira.png", group);
        var parent = editor.Items.Single(item => item.Id == group);
        editor.Change(parent with { Position = new Vector3(2, 0, 0), Scale = new Vector3(2, 1, 1) });
        var child = editor.Items.Single(item => item.Id == sprite);
        editor.Change(child with { Position = new Vector3(1, 0, 0) });
        string duplicate = editor.Duplicate(sprite);
        editor.Move(duplicate, -2);

        var reopened = new CompositionEditor(editor.Source);
        Assert.Equal(new Vector3(4, 0, 0), reopened.World(sprite).Translation);
        Assert.Equal(new Vector3(4, 0, 0), reopened.World(duplicate).Translation);
        Assert.Equal("Textures/bandeira.png", reopened.Items[0].Resource);
        Assert.Equal(group, reopened.Items[0].Parent);
        Assert.True(editor.Undo());
        Assert.True(editor.Redo());
    }

    [Fact]
    public void CircularGroupingIsRejectedAndPreservesPriorDocument()
    {
        var editor = new CompositionEditor(CompositionEditor.Initial);
        string a = editor.Add(CompositionResource.Group, null);
        string b = editor.Add(CompositionResource.Group, null, a);
        string prior = editor.Source;
        Assert.Throws<InvalidDataException>(() => editor.Change(editor.Items[0] with { Parent = b }));
        Assert.Equal(prior, editor.Source);
        Assert.Throws<InvalidOperationException>(() => editor.Remove(a));
        Assert.Equal(prior, editor.Source);
    }

    [Fact]
    public void InvalidResourceAndCameraDiagnosticsKeepSource()
    {
        var editor = new CompositionEditor(CompositionEditor.Initial);
        Assert.Throws<InvalidDataException>(() => editor.Add(CompositionResource.Mesh, "../ponte.glb"));
        Assert.Throws<InvalidDataException>(() => editor.SetCamera(new CameraItem("paralela", Vector3.UnitY, Vector3.Zero, null)));
        Assert.Equal(CompositionEditor.Initial, editor.Source);
    }
}
