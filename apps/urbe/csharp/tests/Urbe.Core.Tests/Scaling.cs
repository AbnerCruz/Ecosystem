using System.Diagnostics;

namespace Urbe.Core.Tests;

/// <summary>
/// Timing checks that do not depend on how fast the machine is: they compare how the cost grows with the input
/// (t(big)/t(small), best of several runs after a warm-up) instead of asserting a wall-clock limit that a shared
/// runner can exceed. A linear algorithm gives about <c>factor</c>; a quadratic one gives about <c>factor²</c>.
/// </summary>
internal static class Scaling
{
    /// <summary>The fastest of <paramref name="runs"/> runs, in ms (the least disturbed by other work on the machine).</summary>
    public static double BestMs(Action work, int runs = 5)
    {
        work(); // warm-up: JIT and first-use caches stay out of the measure
        var best = double.MaxValue;
        for (var i = 0; i < runs; i++)
        {
            var clock = Stopwatch.StartNew();
            work();
            best = Math.Min(best, clock.Elapsed.TotalMilliseconds);
        }
        return best;
    }

    /// <summary>
    /// Fails when the cost of <c>work(big)</c> grows more than <paramref name="maxRatio"/> times over <c>work(small)</c>
    /// (default: the geometric middle between linear, <c>big/small</c>, and quadratic, <c>(big/small)²</c>, times a margin).
    /// </summary>
    public static void AssertNearLinear(Func<int, Action> prepare, int small, int big, double? maxRatio = null)
    {
        var factor = (double)big / small;
        var limit = maxRatio ?? factor * Math.Sqrt(factor) * 1.5;
        var smallMs = Math.Max(BestMs(prepare(small)), 0.5); // below half a millisecond the timer, not the algorithm, is measured
        var bigMs = BestMs(prepare(big));
        Assert.True(bigMs / smallMs < limit,
            $"{big} took {bigMs:0.0} ms and {small} took {smallMs:0.0} ms: ×{bigMs / smallMs:0.0} for ×{factor:0} the input (limit ×{limit:0})");
    }
}
