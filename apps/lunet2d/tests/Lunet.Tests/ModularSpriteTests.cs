using Lunet.Studio;
using Lunet.Studio.Modules;

namespace Lunet.Tests;

public sealed class ModularSpriteTests
{
    [Fact]
    public void LayerCompositionAlignsAnchorsUsesChosenVariantAndExportsDeterministically()
    {
        var baseSprite = SpriteDocument.Create(2);
        baseSprite.Frames[0][0] = 0xff0000ff;
        baseSprite.SetAnchor(0, "join", 0, 0);
        var overlay = SpriteDocument.Create(2);
        overlay.Frames[0][1] = 0x80ff0000;
        overlay.SetAnchor(0, "join", 1, 0);
        var modules = new ModularSprite
        {
            Version = 1, Width = 3, Height = 2, Origin = [1, 1],
            Variants = new() { ["top"] = "warm" },
            Parts =
            [
                new() { Id = "base", Source = "base.sprite.json", Anchor = "join" },
                new() { Id = "ribbon", Slot = "top", Variant = "warm", Source = "ribbon.sprite.json", Anchor = "join" },
                new() { Id = "other", Slot = "top", Variant = "cold", Source = "cold.sprite.json", Anchor = "join" }
            ]
        };
        string Read(string path) => path switch
        {
            "base.sprite.json" => baseSprite.ToJson(),
            "ribbon.sprite.json" => overlay.ToJson(),
            _ => throw new FileNotFoundException(path)
        };
        var restored = ModularSprite.Parse(modules.ToJson());
        var result = restored.Assemble(Read, TestContext.Current.CancellationToken);
        Assert.Equal(["base", "ribbon"], result.Layers.Select(layer => layer.Name));
        Assert.Equal(new byte[] { 128, 0, 127, 255 }, result.SheetRgba().AsSpan(16, 4).ToArray());
        Assert.Equal(new[] { 1f, 1f }, result.FrameInfo[0].Anchors["ribbon.join"]);
        Assert.Equal(result.ToJson(), restored.Assemble(Read, TestContext.Current.CancellationToken).ToJson());
    }

    [Fact]
    public void ExplicitTimeMappingResolvesDifferentSourceTimings()
    {
        var a = SpriteDocument.Create(1);
        var b = SpriteDocument.Create(1);
        b.Fps = 10;
        var model = new ModularSprite
        {
            Version = 1, Parts = [new() { Id = "a", Source = "a.sprite.json" }, new() { Id = "b", Source = "b.sprite.json" }]
        };
        string Read(string path) => path == "a.sprite.json" ? a.ToJson() : b.ToJson();
        Assert.Throws<InvalidDataException>(() => model.Assemble(Read, TestContext.Current.CancellationToken));
        model.Durations = [0.2];
        Assert.Equal(0.2, model.Assemble(Read, TestContext.Current.CancellationToken).FrameDuration(0));
    }
}
