namespace Urbe.Core.Semantics;

/// <summary>
/// Where a declaration is consumed: a use in the text of a note (<see cref="ViaSymbolId"/> null) or a use inside the value of
/// another declaration (<see cref="ViaSymbolId"/> is that declaration's identity).
/// </summary>
public sealed record SemanticConsumer(string NoteId, string Path, int Line, SemanticRange Range, string? ViaSymbolId, string? CalcBlockId = null);

/// <summary>
/// What a change reaches: the declarations whose value may differ, the notes whose reading may differ and the
/// <c>```calculo</c> blocks that read a changed value (<see cref="SemanticCalcBlock.Id"/>).
/// </summary>
public sealed record SemanticInvalidation(IReadOnlySet<string> Symbols, IReadOnlySet<string> Notes)
{
    public IReadOnlySet<string> Blocks { get; init; } = new HashSet<string>();

    public static SemanticInvalidation None { get; } = new(new HashSet<string>(), new HashSet<string>());
}

/// <summary>
/// The reactive dependency graph of one <see cref="SemanticIndex"/> (ADR-0056, dossier 09 "Dependências reativas"):
/// declaration -> its consumers, the declarations that use it in their value and the notes that use it in their text.
/// Only <i>resolved</i> references make an edge (a missing or ambiguous name depends on nothing). Like the index, it is a
/// reconstructible projection of the notes' text (NN-001): nothing here is saved, and it only reads.
/// </summary>
public sealed class SemanticGraph
{
    private readonly SemanticIndex _index;
    private readonly Dictionary<string, List<SemanticConsumer>> _consumers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _dependents = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<string>> _dependsOn = new(StringComparer.Ordinal);
    private readonly Lazy<IReadOnlyList<IReadOnlyList<string>>> _cycles;

    private SemanticGraph(SemanticIndex index)
    {
        _index = index;
        foreach (var (noteId, note) in index.Notes.Select(n => (n.NoteId, n)))
        {
            var scan = index.ScanOf(noteId);
            var inNote = index.SymbolsIn(noteId);
            foreach (var u in scan.Usages)
            {
                if (u.Kind != SemanticUsageKind.Reference) continue;
                if (index.Resolve(noteId, u.Name) is not { Kind: SemanticResolutionKind.Resolved } r) continue;
                var target = r.Symbol!;
                var via = u.Declaration >= 0 ? inNote.FirstOrDefault(s => s.DeclarationIndex == u.Declaration) : null;
                if (u.Declaration >= 0 && via is null) continue;
                Add(_consumers, target.Id, new SemanticConsumer(noteId, note.Path, u.LineNumber, u.Range, via?.Id));
                if (via is not null)
                {
                    AddOnce(_dependents, target.Id, via.Id);
                    AddOnce(_dependsOn, via.Id, target.Id);
                }
            }
            // the ```calculo blocks that read @Nome: an edge from the declaration to the block (and so to the note)
            foreach (var block in index.CalcBlocksOf(noteId))
                foreach (var u in block.Uses)
                    if (index.Resolve(noteId, u.Name) is { Kind: SemanticResolutionKind.Resolved } r)
                        Add(_consumers, r.Symbol!.Id, new SemanticConsumer(noteId, note.Path, u.LineNumber, u.Range, null, block.Id));
        }
        foreach (var list in _consumers.Values) list.Sort((a, b) => (a.Path, a.Line, a.Range.Start).CompareTo((b.Path, b.Line, b.Range.Start)));
        _cycles = new Lazy<IReadOnlyList<IReadOnlyList<string>>>(FindCycles);
    }

    public static SemanticGraph Build(SemanticIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        return new SemanticGraph(index);
    }

    private static void Add<T>(Dictionary<string, List<T>> map, string key, T item)
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = [];
        list.Add(item);
    }

    private static void AddOnce(Dictionary<string, List<string>> map, string key, string item)
    {
        if (!map.TryGetValue(key, out var list)) map[key] = list = [];
        if (!list.Contains(item, StringComparer.Ordinal)) list.Add(item);
    }

    /// <summary>Every use that resolves to the declaration, in the notes' text and inside other declarations.</summary>
    public IReadOnlyList<SemanticConsumer> ConsumersOf(string symbolId) => _consumers.GetValueOrDefault(symbolId) ?? (IReadOnlyList<SemanticConsumer>)[];

    /// <summary>The declarations whose value uses this one directly.</summary>
    public IReadOnlyList<string> DirectDependentSymbols(string symbolId) => _dependents.GetValueOrDefault(symbolId) ?? (IReadOnlyList<string>)[];

    /// <summary>The declarations this one uses directly in its value.</summary>
    public IReadOnlyList<string> DependenciesOf(string symbolId) => _dependsOn.GetValueOrDefault(symbolId) ?? (IReadOnlyList<string>)[];

    /// <summary>Groups of declarations that lead back to themselves (a self-reference is a group of one).</summary>
    public IReadOnlyList<IReadOnlyList<string>> Cycles => _cycles.Value;

    public bool InCycle(string symbolId) => Cycles.Any(c => c.Contains(symbolId, StringComparer.Ordinal));

    /// <summary>
    /// What a change to the value of these declarations reaches: the declarations that depend on them, directly or not, and the
    /// notes that declare or use any of them. A cycle is walked once. Nothing outside the dependents is touched.
    /// </summary>
    public SemanticInvalidation Invalidate(IEnumerable<string> changedSymbolIds)
    {
        var symbols = new HashSet<string>(StringComparer.Ordinal);
        var notes = new HashSet<string>(StringComparer.Ordinal);
        var blocks = new HashSet<string>(StringComparer.Ordinal);
        var queue = new Queue<string>();
        foreach (var id in changedSymbolIds)
            if (_index.Symbol(id) is not null && symbols.Add(id)) queue.Enqueue(id);
        while (queue.Count > 0)
        {
            var id = queue.Dequeue();
            notes.Add(_index.Symbol(id)!.NoteId);
            foreach (var c in ConsumersOf(id))
            {
                notes.Add(c.NoteId);
                if (c.CalcBlockId is { } block) blocks.Add(block);
            }
            foreach (var next in DirectDependentSymbols(id))
                if (symbols.Add(next)) queue.Enqueue(next);
        }
        return new SemanticInvalidation(symbols, notes) { Blocks = blocks };
    }

    /// <summary>
    /// What going from <paramref name="before"/> to <paramref name="after"/> invalidates. A declaration that was added, removed,
    /// renamed or whose value text changed is a seed; the dependents of the seeds, in the graph of either side, and the notes
    /// that wrote a name that appeared or went away are reached. A note whose text changed but whose declarations did not
    /// invalidates nothing else.
    /// </summary>
    public static SemanticInvalidation Between(SemanticIndex before, SemanticIndex after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        var seeds = new HashSet<string>(StringComparer.Ordinal);
        var names = new HashSet<string>(StringComparer.Ordinal);
        var notes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var o in before.Symbols)
        {
            var n = after.Symbol(o.Id);
            if (n is null) { seeds.Add(o.Id); names.Add(o.Name); notes.Add(o.NoteId); }
            else if (n.Name != o.Name) { seeds.Add(o.Id); names.Add(o.Name); names.Add(n.Name); }
            else if (n.Declaration.Value != o.Declaration.Value || n.Declaration.Quoted != o.Declaration.Quoted) seeds.Add(o.Id);
        }
        foreach (var n in after.Symbols)
            if (before.Symbol(n.Id) is null) { seeds.Add(n.Id); names.Add(n.Name); notes.Add(n.NoteId); }
        if (seeds.Count == 0) return SemanticInvalidation.None;

        var symbols = new HashSet<string>(StringComparer.Ordinal);
        var blocks = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (index, graph) in new[] { (before, Build(before)), (after, Build(after)) })
        {
            var reached = graph.Invalidate(seeds);
            symbols.UnionWith(reached.Symbols);
            notes.UnionWith(reached.Notes);
            blocks.UnionWith(reached.Blocks);
            // a name that appeared or went away changes what every use of that name answers to
            var more = new HashSet<string>(StringComparer.Ordinal);
            foreach (var note in index.Notes)
            {
                var inNote = index.SymbolsIn(note.NoteId);
                foreach (var u in index.ScanOf(note.NoteId).Usages)
                {
                    if (u.Kind != SemanticUsageKind.Reference || !names.Contains(u.Name)) continue;
                    if (u.Declaration < 0) notes.Add(note.NoteId);
                    else if (inNote.FirstOrDefault(s => s.DeclarationIndex == u.Declaration) is { } owner) more.Add(owner.Id);
                }
                foreach (var block in index.CalcBlocksOf(note.NoteId))
                    if (block.Uses.Any(u => names.Contains(u.Name))) { notes.Add(note.NoteId); blocks.Add(block.Id); }
            }
            var extra = graph.Invalidate(more);
            symbols.UnionWith(extra.Symbols);
            notes.UnionWith(extra.Notes);
            blocks.UnionWith(extra.Blocks);
        }
        return new SemanticInvalidation(symbols, notes) { Blocks = blocks };
    }

    // Tarjan, iterative enough for the graph sizes of a vault; recursion depth is the length of a dependency chain
    private IReadOnlyList<IReadOnlyList<string>> FindCycles()
    {
        var order = new Dictionary<string, int>(StringComparer.Ordinal);
        var low = new Dictionary<string, int>(StringComparer.Ordinal);
        var onStack = new HashSet<string>(StringComparer.Ordinal);
        var stack = new Stack<string>();
        var found = new List<IReadOnlyList<string>>();
        int counter = 0;

        void Visit(string v)
        {
            order[v] = low[v] = counter++;
            stack.Push(v);
            onStack.Add(v);
            foreach (var w in DirectDependentSymbols(v))
            {
                if (!order.ContainsKey(w)) { Visit(w); low[v] = Math.Min(low[v], low[w]); }
                else if (onStack.Contains(w)) low[v] = Math.Min(low[v], order[w]);
            }
            if (low[v] != order[v]) return;
            var group = new List<string>();
            string x;
            do { x = stack.Pop(); onStack.Remove(x); group.Add(x); } while (x != v);
            if (group.Count > 1 || DirectDependentSymbols(v).Contains(v, StringComparer.Ordinal)) found.Add(group.OrderBy(s => s, StringComparer.Ordinal).ToList());
        }

        foreach (var s in _index.Symbols.OrderBy(s => s.Id, StringComparer.Ordinal))
            if (!order.ContainsKey(s.Id)) Visit(s.Id);
        return found.OrderBy(g => g[0], StringComparer.Ordinal).ToList();
    }
}
