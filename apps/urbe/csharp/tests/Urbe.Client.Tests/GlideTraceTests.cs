using Xunit;

namespace Urbe.Client.Tests;

public sealed class GlideTraceTests
{
    [Fact]
    public void AGlideThatGrowsAndThenStandsStillIsNotARegression()
    {
        var t = new GlideTrace();
        foreach (var (ms, y) in new[] { (0L, 64.0), (50, 120), (100, 190), (150, 230), (200, 230), (250, 230) }) t.Add(ms, y);
        Assert.Null(t.Regression());
    }

    [Fact]
    public void TheJumpToTheTopSeenOnCiIsCaught()
    {
        // 64 → 0 after the release (urbe-checks of 474536cac): the detector must name it, with where and when
        var t = new GlideTrace();
        foreach (var (ms, y) in new[] { (0L, 64.0), (50, 64), (100, 0), (150, 0) }) t.Add(ms, y);
        var back = t.Regression();
        Assert.NotNull(back);
        Assert.Equal((100L, 64.0, 0.0), back!.Value);
    }

    [Fact]
    public void ASubPixelWobbleIsNotAJump() { var t = new GlideTrace(); t.Add(0, 100); t.Add(50, 99.8); Assert.Null(t.Regression()); }
}
