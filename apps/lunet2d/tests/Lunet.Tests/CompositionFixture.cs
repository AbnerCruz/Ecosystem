using System.Numerics;
using Lunet.Client.Shell;
using Lunet.Core;
using Lunet.Studio.Composition;

namespace Lunet.Tests;

/// <summary>A representative composition (a village yard), not an empty template: sprites at depth, a group, a map.</summary>
internal static class CompositionFixture
{
    public const string Path = "Content/Compositions/vila.composition.json";

    public static void Write(StudioAssetWorkspace storage)
    {
        byte[] Solid(int w, int h, byte r, byte g, byte b) =>
            PngEncoder.Rgba(w, h, Enumerable.Range(0, w * h).SelectMany(_ => new[] { r, g, b, (byte)255 }).ToArray());
        storage.WriteBytes("Content/Textures/arvore.png", Solid(16, 24, 40, 140, 60));
        storage.WriteBytes("Content/Textures/casa.png", Solid(32, 24, 170, 100, 60));
        storage.WriteBytes("Content/Textures/heroi.png", Solid(12, 16, 230, 200, 80));
        storage.WriteText("Content/Data/patio.tilemap.json", Lunet.Graphics.TileMap.Create("Textures/arvore.png", 8, 8, 16, 16).ToJson());

        var editor = new CompositionEditor(CompositionEditor.Initial);
        string Place(CompositionResource kind, string? resource, string name, Vector3 at, Vector2? size = null, string? parent = null)
        {
            var id = editor.Add(kind, resource, parent);
            var item = editor.Items.First(i => i.Id == id);
            editor.Change(item with { Name = name, Position = at, Size = size ?? item.Size });
            return id;
        }
        var bosque = Place(CompositionResource.Group, null, "bosque", new Vector3(-1.6f, 0, -1));
        Place(CompositionResource.Sprite, "Textures/arvore.png", "árvore 1", new Vector3(0, 0.75f, 0), new Vector2(1, 1.5f), bosque);
        Place(CompositionResource.Sprite, "Textures/arvore.png", "árvore 2", new Vector3(0.9f, 0.75f, -1.2f), new Vector2(1, 1.5f), bosque);
        Place(CompositionResource.Sprite, "Textures/arvore.png", "árvore 3", new Vector3(-0.7f, 0.75f, -2.4f), new Vector2(1, 1.5f), bosque);
        Place(CompositionResource.Sprite, "Textures/casa.png", "casa", new Vector3(1.6f, 0.75f, -1.8f), new Vector2(2, 1.5f));
        Place(CompositionResource.Sprite, "Textures/heroi.png", "herói", new Vector3(0.3f, 0.5f, 0.8f), new Vector2(0.75f, 1));
        Place(CompositionResource.TileMap, "Data/patio.tilemap.json", "pátio", new Vector3(0, 0, 0));
        storage.WriteText(Path, editor.Source);
    }
}
