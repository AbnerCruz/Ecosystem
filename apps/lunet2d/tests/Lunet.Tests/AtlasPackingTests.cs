using System.Numerics;
using Lunet.Client.Shell;
using Lunet.Graphics;
using Lunet.Studio.Atlas;

namespace Lunet.Tests;

public sealed class AtlasPackingTests
{
    [Fact]
    public void PackTrimsExtrudesAndKeepsNamesAcrossPages()
    {
        byte[] pixels = new byte[4 * 4 * 4];
        pixels[(2 * 4 + 1) * 4] = 255;
        pixels[(2 * 4 + 1) * 4 + 3] = 255;
        var png = PngEncoder.Rgba(4, 4, pixels);
        var options = new AtlasPacking
        {
            Version = 1, PageWidth = 5, PageHeight = 5, Margin = 1, Extrusion = 1, Trim = true,
            Entries = [new("z", "a.png"), new("a", "a.png")]
        };
        var result = AtlasPacking.Parse(options.ToJson()).Pack(_ => png, TestContext.Current.CancellationToken);
        Assert.Equal(2, result.Length);
        var first = result[0];
        var region = Assert.Single(first.Regions);
        Assert.Equal("a", region.Name);
        Assert.Equal((1, 2, 1, 1), (region.TrimX, region.TrimY, region.Width, region.Height));
        Assert.Equal(9, first.Rgba.Where((b, i) => i % 4 == 3 && b != 0).Count());
        var atlas = TextureAtlas.Parse(System.Text.Encoding.UTF8.GetString(first.Metadata("p1.png")));
        var loaded = Assert.Single(atlas.Regions);
        Assert.Equal(new Vector2(4, 4), loaded.OriginalSize);
        Assert.Equal(new Vector2(1, 2), loaded.TrimOffset);
        Assert.Equal(1f, loaded.PivotX);
        Assert.Equal(0f, loaded.PivotY);
    }

    [Fact]
    public void OverflowsAndCancellationAreReportedBeforeExport()
    {
        var options = new AtlasPacking { Version = 1, PageWidth = 2, PageHeight = 2, Entries = [new("a", "b.png")] };
        byte[] png = PngEncoder.Rgba(1, 1, [0, 0, 0, 255]);
        Assert.Throws<InvalidDataException>(() => options.Pack(_ => png, TestContext.Current.CancellationToken));
        Assert.Throws<OperationCanceledException>(() => options.Pack(_ => png, new CancellationToken(true)));
    }
}
