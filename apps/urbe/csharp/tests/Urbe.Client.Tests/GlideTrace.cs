using System;
using System.Collections.Generic;
using System.Linq;

namespace Urbe.Client.Tests;

/// <summary>
/// The offsets seen while a note glides after a flick (every ~50 ms). A glide only ever grows the offset (a flick up) until it stops, so
/// any later sample below an earlier one is a jump back: what a reader would see as the note leaping to the top after the finger left.
/// </summary>
internal sealed class GlideTrace
{
    private readonly List<(long Ms, double Y)> _samples = new();
    public void Add(long ms, double y) => _samples.Add((ms, y));
    public double Highest => _samples.Count == 0 ? 0 : _samples.Max(s => s.Y);

    /// <summary>The first sample that fell below the highest offset seen before it (by more than half a pixel), or null.</summary>
    public (long Ms, double From, double To)? Regression()
    {
        double high = double.MinValue;
        foreach (var (ms, y) in _samples)
        {
            if (y < high - .5) return (ms, high, y);
            high = Math.Max(high, y);
        }
        return null;
    }

    public override string ToString() => string.Join(' ', _samples.Select(s => $"{s.Ms}ms:{s.Y:0}"));
}
