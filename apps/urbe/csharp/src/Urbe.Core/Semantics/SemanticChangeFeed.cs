namespace Urbe.Core.Semantics;

/// <summary>
/// Remembers the last <see cref="SemanticIndex"/> it was given and answers, for each new one, what changed since
/// (<see cref="SemanticGraph.Between"/>): the declarations and notes whose reading may differ. The first index invalidates
/// nothing. It holds a projection only (NN-001), writes nothing, and is safe to drop.
/// </summary>
public sealed class SemanticChangeFeed
{
    private SemanticIndex? _last;
    private SemanticIndex? _before;

    /// <summary>The index as it was before the last change: what a rename is measured against (stale references).</summary>
    public SemanticIndex? Before => _before;

    public SemanticInvalidation Advance(SemanticIndex now)
    {
        ArgumentNullException.ThrowIfNull(now);
        var before = _last;
        if (before is not null && !ReferenceEquals(before, now)) _before = before;
        _last = now;
        return before is null || ReferenceEquals(before, now) ? SemanticInvalidation.None : SemanticGraph.Between(before, now);
    }
}
