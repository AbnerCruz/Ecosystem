namespace Urbe.Core;

/// <summary>A note renamed or moved outside the app, recognized by its content: same id, from → to.</summary>
public sealed record IdentityRename(string Id, string From, string To);

/// <summary>Identical notes that vanished and appeared together: they cannot be told apart and enter as new notes.</summary>
public sealed record IdentityAmbiguity(string Fingerprint, IReadOnlyList<string> From, IReadOnlyList<string> To);

/// <summary>What the reconciliation at the opening found.</summary>
/// <param name="Renames">Renames recognized by identical content (the 1.8.4 behavior).</param>
/// <param name="Ambiguous">Identical notes that vanished and appeared together.</param>
/// <param name="SimilarRenames">Renames plus a small edit outside the app, recognized only when one vanished note and
/// one new note are clearly the same text and nothing else competes for either (NUM-R21; never inventing identity).</param>
/// <param name="Unpaired">New notes that entered with a new id while some note vanished without a safe match: the user is told.</param>
public sealed record IdentityReconcile(IReadOnlyList<IdentityRename> Renames, IReadOnlyList<IdentityAmbiguity> Ambiguous,
    IReadOnlyList<IdentityRename> SimilarRenames, IReadOnlyList<string> Unpaired)
{
    public IdentityReconcile(IReadOnlyList<IdentityRename> renames, IReadOnlyList<IdentityAmbiguity> ambiguous)
        : this(renames, ambiguous, [], []) { }
}

/// <summary>
/// The reconciliation at the opening of the 1.8.4 (src/persistence/identity.js reconcile, pair and moveMeta; REQ-042):
/// a note whose path vanished from .urbe/identity.json while a note with the same content (a unique fingerprint on
/// both sides) appeared elsewhere was renamed or moved outside the app (Explorer, Obsidian, a sync tool), so it keeps
/// its id (and with it its history, its place in compositions and its dates). Nothing is written. The 1.8.4 also moved
/// the note's house in the city map (moveMeta); the city left the app (ADD-0028).
/// Proved by csharp/tools/legacy-identity-oracle.mjs.
/// </summary>
public static class LegacyIdentity
{
    /// <summary>A note read from the disk: its path, its content and its id (null when the vault has none for it).</summary>
    public sealed class Item(string path, string content, string? id)
    {
        public string Path { get; } = path;
        public string Content { get; } = content;
        public string? Id { get; set; } = id;
    }

    /// <summary>pair(vanished, appeared): the renames by a unique fingerprint, the rest ambiguous.</summary>
    public static (List<IdentityRename> Pairs, List<IdentityAmbiguity> Ambiguous) Pair(
        IEnumerable<(string Id, string Path, string Fingerprint)> vanished, IEnumerable<(string Path, string Fingerprint)> appeared)
    {
        var byOld = new Dictionary<string, List<(string Id, string Path)>>(StringComparer.Ordinal);
        var byNew = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var order = new List<string>();
        foreach (var v in vanished)
        {
            if (string.IsNullOrEmpty(v.Fingerprint)) continue;
            if (!byOld.TryGetValue(v.Fingerprint, out var l)) byOld[v.Fingerprint] = l = [];
            l.Add((v.Id, v.Path));
        }
        foreach (var a in appeared)
        {
            if (string.IsNullOrEmpty(a.Fingerprint)) continue;
            if (!byNew.TryGetValue(a.Fingerprint, out var l)) { byNew[a.Fingerprint] = l = []; order.Add(a.Fingerprint); }
            l.Add(a.Path);
        }
        var pairs = new List<IdentityRename>();
        var ambiguous = new List<IdentityAmbiguity>();
        foreach (var fp in order)
        {
            var news = byNew[fp];
            if (!byOld.TryGetValue(fp, out var olds)) continue;
            if (olds.Count == 1 && news.Count == 1) pairs.Add(new IdentityRename(olds[0].Id, olds[0].Path, news[0]));
            else ambiguous.Add(new IdentityAmbiguity(fp, olds.Select(o => o.Path).ToList(), news.ToList()));
        }
        return (pairs, ambiguous);
    }

    /// <summary>Minimum shared-line ratio for a rename+edit to be recognized.</summary>
    public const double MinSimilarity = 0.7;

    /// <summary>Notes with fewer distinct lines are never matched by similarity (too little text to tell notes apart).</summary>
    public const int MinSimilarLines = 5;

    /// <summary>
    /// The conservative recovery for a note renamed and edited outside the app: a vanished and a new note pair only when
    /// they are the same size class and share enough lines, AND the pair is mutual and unique (no other new note is a
    /// candidate for the vanished one, no other vanished note for the new one). Anything else stays unpaired.
    /// </summary>
    private static List<IdentityRename> PairSimilar(
        IReadOnlyList<(string Id, VaultIdentityEntry Entry)> vanished, IReadOnlyList<Item> appeared)
    {
        var sketches = appeared.Select(a => VaultIdentity.LineSketch(a.Content)).ToArray();
        var lengths = appeared.Select(a => VaultIdentity.Normalize(a.Content).Length).ToArray();
        var candidates = new List<int>[vanished.Count];
        var rivals = new int[appeared.Count];
        for (var v = 0; v < vanished.Count; v++)
        {
            candidates[v] = [];
            var oldLength = VaultIdentity.FingerprintLength(vanished[v].Entry.Fingerprint);
            if (vanished[v].Entry.Lines.Length == 0 || oldLength <= 0) continue;
            for (var a = 0; a < appeared.Count; a++)
            {
                if (lengths[a] * 2 < oldLength || lengths[a] > oldLength * 2) continue;
                var (similarity, lines) = VaultIdentity.SketchSimilarity(vanished[v].Entry.Lines, sketches[a]);
                if (lines < MinSimilarLines || similarity < MinSimilarity) continue;
                candidates[v].Add(a);
                rivals[a]++;
            }
        }
        var pairs = new List<IdentityRename>();
        for (var v = 0; v < vanished.Count; v++)
            if (candidates[v].Count == 1 && rivals[candidates[v][0]] == 1)
                pairs.Add(new IdentityRename(vanished[v].Id, vanished[v].Entry.Path, appeared[candidates[v][0]].Path));
        return pairs;
    }

    /// <summary>
    /// reconcile(items, meta, identity, onDisk) without the map: ids from the sidecar for the same path, then the
    /// renames. <paramref name="items"/> get their ids set.
    /// </summary>
    public static IdentityReconcile Reconcile(IReadOnlyList<Item> items, VaultIdentityState? identity)
    {
        var docs = identity?.Documents ?? new Dictionary<string, VaultIdentityEntry>();
        var present = new HashSet<string>(items.Select(i => i.Path), StringComparer.Ordinal);
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var i in items) if (i.Id is { } id) used.Add(id);
        // 1) the same path: the sidecar gives the id back when the map has none
        var byPath = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (id, e) in docs) byPath[e.Path] = id;
        foreach (var i in items)
            if (i.Id is null && byPath.TryGetValue(i.Path, out var id) && !used.Contains(id)) { i.Id = id; used.Add(id); }
        // 2) a path vanished + a new note with the same content = a rename/move outside
        var vanished = docs.Where(d => !used.Contains(d.Key) && !present.Contains(d.Value.Path)).Select(d => (d.Key, d.Value.Path, d.Value.Fingerprint)).ToList();
        var appeared = items.Where(i => i.Id is null).ToList();
        var (pairs, ambiguous) = Pair(vanished, appeared.Select(a => (a.Path, VaultIdentity.Fingerprint(a.Content))));
        var byNew = appeared.ToDictionary(a => a.Path, StringComparer.Ordinal);
        foreach (var p in pairs) { byNew[p.To].Id = p.Id; used.Add(p.Id); }
        // 3) NUM-R21: rename + small edit. Identical-content groups that were ambiguous stay out (they never get an identity)
        var paired = new HashSet<string>(pairs.Select(p => p.To), StringComparer.Ordinal);
        var ambiguousFrom = new HashSet<string>(ambiguous.SelectMany(a => a.From), StringComparer.Ordinal);
        var ambiguousTo = new HashSet<string>(ambiguous.SelectMany(a => a.To), StringComparer.Ordinal);
        var left = vanished.Where(v => !used.Contains(v.Key) && !ambiguousFrom.Contains(v.Path)).Select(v => (v.Key, docs[v.Key])).ToList();
        var fresh = appeared.Where(a => a.Id is null && !paired.Contains(a.Path) && !ambiguousTo.Contains(a.Path)).ToList();
        var similar = left.Count > 0 && fresh.Count > 0 ? PairSimilar(left, fresh) : [];
        var similarTo = new Dictionary<string, Item>(StringComparer.Ordinal);
        foreach (var f in fresh) similarTo[f.Path] = f;
        foreach (var p in similar) { similarTo[p.To].Id = p.Id; used.Add(p.Id); }
        // a note vanished with no safe match and new notes entered: they are new, and the user is told
        var stillVanished = vanished.Count(v => !used.Contains(v.Key) && !ambiguousFrom.Contains(v.Path));
        var unpaired = stillVanished > 0 ? appeared.Where(a => a.Id is null && !ambiguousTo.Contains(a.Path)).Select(a => a.Path).ToList() : [];
        return new IdentityReconcile(pairs, ambiguous, similar, unpaired);
    }
}
