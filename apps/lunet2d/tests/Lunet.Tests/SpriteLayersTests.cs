using System.Numerics;
using Lunet.Client.Shell;
using Lunet.Content;
using Lunet.Graphics;
using Lunet.Studio;

namespace Lunet.Tests;

public sealed class SpriteLayersTests
{
    [Fact]
    public void LayeredCelsComposeAndUndoAcrossLayerSelection()
    {
        var document = SpriteDocument.Create(1);
        document.Frames[0][0] = 0xFF0000FF;
        var history = new SpriteHistory();
        history.ChangeDocument(document, () => document.AddLayer("Luz"));
        history.CheckpointFrame(document, 0);
        document.Frames[0][0] = 0x80FF0000;
        Assert.Equal(new byte[] { 128, 0, 127, 255 }, document.SheetRgba());
        document.SelectLayer(0);
        history.Undo(document);
        Assert.Equal(0xFF0000FFu, document.Frames[0][0]);
        Assert.Equal(new byte[] { 0, 0, 255, 255 }, document.SheetRgba());
        history.Redo(document);
        Assert.Equal(new byte[] { 128, 0, 127, 255 }, document.SheetRgba());

        document.AddFrame(0);
        document.SelectLayer(1);
        document.Frames[1][0] = 0x8000FF00;
        Assert.NotEqual(document.Frames[0][0], document.Frames[1][0]);
        document.SetLayer(1, "Luz", 255, visible: false, locked: true, SpriteLayerBlend.Normal);
        Assert.False(document.CanEditLayer);
        var restored = SpriteDocument.Parse(document.ToJson());
        Assert.False(restored.Layers[1].Visible);
        Assert.True(restored.Layers[1].Locked);
        Assert.Equal(new byte[] { 0, 0, 255, 255, 0, 0, 255, 255 }, restored.SheetRgba());
    }

    [Fact]
    public void ExportedClipLoadsRealSheetAndPreservesTimingPivotAndAnchors()
    {
        var document = SpriteDocument.Create(2);
        document.AddFrame();
        document.Frames[1][0] = 0xFF802010;
        document.SetFrameInfo(1, 0.2, 0.5f, 1.5f);
        document.SetAnchor(1, "left", 1, 2);
        document.SetClip("rua", 1, 1, false);
        var restored = SpriteDocument.Parse(document.ToJson());

        var folder = Path.Combine(Path.GetTempPath(), "lunet-clip-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllBytes(Path.Combine(folder, "sheet.png"), PngEncoder.Rgba(4, 2, restored.SheetRgba()));
            File.WriteAllBytes(Path.Combine(folder, "walk.sprite-clips.json"), restored.ClipMetadata("sheet.png"));
            var device = new GraphicsDevice(new HeadlessGraphicsBackend(), 32, 32);
            using var content = new ContentManager(new DirectoryContentSource(folder), device);
            var clip = content.LoadSpriteClip("walk.sprite-clips.json", "rua");
            Assert.Equal(1, clip.FrameCount);
            Assert.False(clip.Loop);
            var frame = clip.Frame(0);
            Assert.Equal(new RectangleF(2, 0, 2, 2), frame.Source);
            Assert.Equal(0.2, frame.DurationSeconds);
            Assert.Equal(new Vector2(0.5f, 1.5f), frame.Pivot);
            Assert.Equal(new Vector2(1, 2), frame.Anchors["left"]);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
