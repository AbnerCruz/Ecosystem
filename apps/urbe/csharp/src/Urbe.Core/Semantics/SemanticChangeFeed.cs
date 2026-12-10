namespace Urbe.Core.Semantics;

/// <summary>
/// Remembers the last <see cref="SemanticIndex"/> it was given and answers, for each new one, what changed since
/// (<see cref="SemanticGraph.Between"/>): the declarations and notes whose reading may differ. The first index invalidates
/// nothing. It holds a projection only (NN-001), writes nothing, and is safe to drop.
/// </summary>
public sealed class SemanticChangeFeed
{
    private SemanticIndex? _last;

    public SemanticInvalidation Advance(SemanticIndex now)
    {
        ArgumentNullException.ThrowIfNull(now);
        var before = _last;
        _last = now;
        return before is null || ReferenceEquals(before, now) ? SemanticInvalidation.None : SemanticGraph.Between(before, now);
    }
}
