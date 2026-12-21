namespace Urbe.Core.Semantics;

/// <summary>
/// The semantic index of a <see cref="DocumentStore"/>, kept for the store's revision and rebuilt when it changes. Only the notes
/// that changed are scanned again. It owns nothing: the index is a projection of the notes' text (NN-001), safe to drop.
/// </summary>
public sealed class SemanticIndexCache
{
    private readonly DocumentStore _documents;
    private readonly Dictionary<string, (int Revision, string Path, SemanticScan Scan)> _scans = new(StringComparer.Ordinal);
    private SemanticIndex? _index;
    private long _revision = -1;

    public SemanticIndexCache(DocumentStore documents) => _documents = documents ?? throw new ArgumentNullException(nameof(documents));

    public SemanticIndex Current
    {
        get
        {
            if (_index is not null && _revision == _documents.Revision) return _index;
            var notes = new List<SemanticNote>();
            var live = new HashSet<string>(StringComparer.Ordinal);
            foreach (var d in _documents.List())
            {
                if (!ArtifactModel.IsNote(d.Path)) continue;
                live.Add(d.Id);
                notes.Add(new SemanticNote(d.Id, d.Path, AiAuthorship.Strip(d.Content)));
                if (_scans.TryGetValue(d.Id, out var known) && known.Revision == d.Revision) continue;
                _scans[d.Id] = (d.Revision, d.Path, SemanticSyntax.Scan(AiAuthorship.Strip(d.Content)));
            }
            foreach (var gone in _scans.Keys.Where(k => !live.Contains(k)).ToList()) _scans.Remove(gone);
            // a note the store no longer has is not scanned; one it has but that changed was scanned above
            var snapshot = _scans;
            _index = SemanticIndex.Build(notes, n => snapshot.TryGetValue(n.NoteId, out var s) ? s.Scan : SemanticSyntax.Scan(n.Text));
            _revision = _documents.Revision;
            return _index;
        }
    }
}
