namespace Urbe.Core.Semantics;

/// <summary>A note as the index reads it: its stable id (the document id, not the path), its path and its text.</summary>
public sealed record SemanticNote(string NoteId, string Path, string Text);

/// <summary>
/// A declared name. <see cref="Id"/> is its identity: the note's id and the declaration's block marker
/// (<c>{noteId}/{anchor}</c>), neither its name, nor its value, nor its path. A declaration written without a marker
/// has only a provisional identity (<c>{noteId}/~{name}</c>) that a rename or an edit may change; the marker is what
/// makes it durable (ADR-0056, NN-001, NN-019). The id is shaped to become the opaque id of a Eco ResourceRef later.
/// </summary>
public sealed record SemanticSymbol(
    string Id, string Name, string NoteId, string Path, string? Anchor, int Line, SemanticDeclaration Declaration, int DeclarationIndex)
{
    public bool Anchored => Anchor is not null;
}

public enum SemanticResolutionKind { Resolved, Missing, Ambiguous }

public sealed record SemanticResolution(SemanticResolutionKind Kind, SemanticSymbol? Symbol, IReadOnlyList<SemanticSymbol> Candidates)
{
    public static SemanticResolution Missing { get; } = new(SemanticResolutionKind.Missing, null, []);
}

public enum SemanticFaultKind { None, Missing, Ambiguous, Cycle, Reserved }

/// <summary>The value of a symbol once the references inside it are resolved, or why it cannot be.</summary>
public sealed record SemanticValue(string? Text, SemanticFaultKind Fault, string? FaultName, IReadOnlyList<string> Chain)
{
    public bool Ok => Fault == SemanticFaultKind.None;
}

public enum SemanticDiagnosticCode
{
    /// <summary>A use that no declaration answers to.</summary>
    Missing,
    /// <summary>A use that more than one declaration answers to.</summary>
    Ambiguous,
    /// <summary>A declaration whose value leads back to itself.</summary>
    Cycle,
    /// <summary>A use or declaration that depends on a value that cannot be resolved.</summary>
    BrokenValue,
    /// <summary>Two declarations of one name in one note.</summary>
    DuplicateDeclaration,
    /// <summary>Two declarations of one note with the same marker (a copied line).</summary>
    DuplicateAnchor,
    /// <summary>A <c>@Nome</c> in a <c>```calculo</c> block whose value is not a number.</summary>
    CalcNotNumeric,
    /// <summary><c>@Nome = </c> with nothing after the sign.</summary>
    EmptyValue,
    /// <summary><c>@Nome.Campo</c> or <c>@Nome(…)</c>: syntax kept for later; the text is left as written.</summary>
    Reserved,
    /// <summary>A declaration with no marker: its identity is provisional.</summary>
    Unanchored,
    /// <summary>A use whose declaration is in a note in the trash.</summary>
    Trashed,
    /// <summary>A use whose declaration was in a note that cannot be read.</summary>
    Unreadable,
    /// <summary>A use that still writes the name a declaration had before it was renamed.</summary>
    Stale
}

public enum SemanticSeverity { Info, Warning, Error }

public sealed record SemanticDiagnostic(
    SemanticDiagnosticCode Code, SemanticSeverity Severity, string NoteId, string Path, SemanticRange Range, int Line,
    string Name, string Message, IReadOnlyList<string> Related);

/// <summary>What the editor asks about a name while it draws a block.</summary>
public interface ISemanticLookup
{
    /// <summary>True when the name leads to exactly one declaration whose value resolves.</summary>
    bool Resolves(string name);
}

/// <summary>
/// The semantic index of a vault: every declaration, every use, how each use resolves and what is wrong. It is a
/// reconstructible projection of the text of the notes (their <c>.md</c> files are the only authority, NN-001): nothing
/// here is saved, a rebuild from the same notes gives the same answers.
/// Scope (ADR-0056): a declaration is visible in its own note and, when its name is declared once in the vault, in every
/// other note. A declaration in the note itself shadows the others. More than one candidate is an ambiguity, never a guess.
/// </summary>
public sealed class SemanticIndex
{
    private readonly Dictionary<string, SemanticNote> _notes;
    private readonly Dictionary<string, SemanticScan> _scans;
    private readonly Dictionary<string, List<SemanticSymbol>> _byName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<SemanticSymbol>> _byNote = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SemanticSymbol> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<string, SemanticValue> _values = new(StringComparer.Ordinal);
    private readonly Func<SemanticNote, SemanticScan> _scanner;
    private Dictionary<string, List<SemanticDiagnostic>>? _diagnostics;
    private readonly Dictionary<string, IReadOnlyList<SemanticCalcBlock>> _calcBlocks = new(StringComparer.Ordinal);

    private SemanticIndex(Dictionary<string, SemanticNote> notes, Dictionary<string, SemanticScan> scans, Func<SemanticNote, SemanticScan> scanner)
    {
        _notes = notes;
        _scans = scans;
        _scanner = scanner;
        foreach (var (noteId, note) in _notes)
        {
            var scan = _scans[noteId];
            var anchors = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < scan.Declarations.Count; i++)
            {
                var d = scan.Declarations[i];
                // a copied line repeats its marker: only the first keeps it as identity
                var anchor = d.Anchor is not null && anchors.Add(d.Anchor) ? d.Anchor : null;
                var id = noteId + "/" + (anchor ?? "~" + d.Name + (scan.Declarations.Take(i).Count(o => o.Name == d.Name) is var n and > 0 ? ":" + n : ""));
                var symbol = new SemanticSymbol(id, d.Name, noteId, note.Path, anchor, d.LineNumber, d, i);
                _byId[id] = symbol;
                if (!_byName.TryGetValue(d.Name, out var named)) _byName[d.Name] = named = [];
                named.Add(symbol);
                if (!_byNote.TryGetValue(noteId, out var inNote)) _byNote[noteId] = inNote = [];
                inNote.Add(symbol);
            }
        }
    }

    /// <summary>Builds the index. <paramref name="scanner"/> lets a caller keep scans between builds (default: scan each note).</summary>
    public static SemanticIndex Build(IEnumerable<SemanticNote> notes, Func<SemanticNote, SemanticScan>? scanner = null)
    {
        ArgumentNullException.ThrowIfNull(notes);
        scanner ??= n => SemanticSyntax.Scan(n.Text);
        var byId = new Dictionary<string, SemanticNote>(StringComparer.Ordinal);
        foreach (var note in notes) byId[note.NoteId] = note;
        var scans = new Dictionary<string, SemanticScan>(StringComparer.Ordinal);
        foreach (var (id, note) in byId) scans[id] = scanner(note);
        return new SemanticIndex(byId, scans, scanner);
    }

    /// <summary>The index as it would be if this note had this text (the editor's unsaved text) and path.</summary>
    public SemanticIndex With(SemanticNote note)
    {
        ArgumentNullException.ThrowIfNull(note);
        if (_notes.TryGetValue(note.NoteId, out var same) && same == note) return this;
        var notes = new Dictionary<string, SemanticNote>(_notes, StringComparer.Ordinal) { [note.NoteId] = note };
        var scans = new Dictionary<string, SemanticScan>(_scans, StringComparer.Ordinal) { [note.NoteId] = _scanner(note) };
        return new SemanticIndex(notes, scans, _scanner);
    }

    /// <summary>The index without a note (deleted, or in the trash).</summary>
    public SemanticIndex Without(string noteId)
    {
        if (!_notes.ContainsKey(noteId)) return this;
        var notes = new Dictionary<string, SemanticNote>(_notes, StringComparer.Ordinal);
        var scans = new Dictionary<string, SemanticScan>(_scans, StringComparer.Ordinal);
        notes.Remove(noteId);
        scans.Remove(noteId);
        return new SemanticIndex(notes, scans, _scanner);
    }

    public IReadOnlyCollection<SemanticNote> Notes => _notes.Values;
    public SemanticNote? Note(string noteId) => _notes.GetValueOrDefault(noteId);
    public SemanticScan ScanOf(string noteId) => _scans.GetValueOrDefault(noteId) ?? SemanticScan.Empty;
    public IReadOnlyCollection<SemanticSymbol> Symbols => _byId.Values;
    public SemanticSymbol? Symbol(string symbolId) => _byId.GetValueOrDefault(symbolId);
    public IReadOnlyList<SemanticSymbol> SymbolsIn(string noteId) => _byNote.GetValueOrDefault(noteId) ?? (IReadOnlyList<SemanticSymbol>)[];
    /// <summary>The <c>```calculo</c> blocks of the note that read <c>@Nome</c> (a projection of the text, like the scans).</summary>
    public IReadOnlyList<SemanticCalcBlock> CalcBlocksOf(string noteId)
    {
        if (!_notes.TryGetValue(noteId, out var note)) return [];
        lock (_calcBlocks)
        {
            if (!_calcBlocks.TryGetValue(noteId, out var blocks)) _calcBlocks[noteId] = blocks = SemanticCalc.Scan(noteId, note.Text);
            return blocks;
        }
    }

    public IReadOnlyList<SemanticSymbol> Named(string name) => _byName.GetValueOrDefault(name) ?? (IReadOnlyList<SemanticSymbol>)[];

    /// <summary>
    /// How <c>@name</c> written in <paramref name="noteId"/> resolves: the note's own declaration first (two of them are an
    /// ambiguity), else the only declaration of the name in the vault.
    /// </summary>
    public SemanticResolution Resolve(string noteId, string name)
    {
        if (!_byName.TryGetValue(name, out var named)) return SemanticResolution.Missing;
        var own = named.Where(s => s.NoteId == noteId).ToList();
        var pool = own.Count > 0 ? own : named;
        return pool.Count == 1
            ? new SemanticResolution(SemanticResolutionKind.Resolved, pool[0], pool)
            : new SemanticResolution(SemanticResolutionKind.Ambiguous, null, pool);
    }

    /// <summary>The value of a symbol, its own references resolved in the scope of the note that declares it.</summary>
    public SemanticValue ValueOf(SemanticSymbol symbol) => ValueOf(symbol, []);

    private SemanticValue ValueOf(SemanticSymbol symbol, List<string> stack)
    {
        if (_values.TryGetValue(symbol.Id, out var known)) return known;
        if (stack.Contains(symbol.Id, StringComparer.Ordinal))
            return new SemanticValue(null, SemanticFaultKind.Cycle, symbol.Name, [.. stack.SkipWhile(s => s != symbol.Id).Select(NameOf), symbol.Name]);
        stack.Add(symbol.Id);
        try
        {
            var scan = _scans[symbol.NoteId];
            var d = symbol.Declaration;
            var inside = scan.Usages.Where(u => u.Declaration == symbol.DeclarationIndex).OrderBy(u => u.Range.Start).ToList();
            var text = new System.Text.StringBuilder();
            var raw = d.Value;
            var cursor = 0;
            SemanticValue? fault = null;
            foreach (var u in inside)
            {
                AppendLiteral(text, raw, cursor, u.Range.Start - d.ValueRange.Start, d.Quoted);
                cursor = u.Range.End - d.ValueRange.Start;
                if (u.Kind != SemanticUsageKind.Reference)
                {
                    fault ??= new SemanticValue(null, SemanticFaultKind.Reserved, u.Name, [symbol.Name]);
                    continue;
                }
                var resolution = Resolve(symbol.NoteId, u.Name);
                if (resolution.Kind == SemanticResolutionKind.Missing) { fault ??= new SemanticValue(null, SemanticFaultKind.Missing, u.Name, [symbol.Name]); continue; }
                if (resolution.Kind == SemanticResolutionKind.Ambiguous) { fault ??= new SemanticValue(null, SemanticFaultKind.Ambiguous, u.Name, [symbol.Name]); continue; }
                var inner = ValueOf(resolution.Symbol!, stack);
                if (!inner.Ok) { fault ??= inner; continue; }
                text.Append(inner.Text);
            }
            AppendLiteral(text, raw, cursor, raw.Length, d.Quoted);
            var result = fault ?? new SemanticValue(text.ToString(), SemanticFaultKind.None, null, []);
            // every node that was on the way to a cycle is in it or depends on it, so its failure is final too
            _values[symbol.Id] = result;
            return result;
        }
        finally { stack.RemoveAt(stack.Count - 1); }
    }

    private string NameOf(string symbolId) => _byId.TryGetValue(symbolId, out var s) ? s.Name : symbolId;

    private static void AppendLiteral(System.Text.StringBuilder text, string raw, int from, int to, bool quoted)
    {
        for (int i = Math.Max(0, from); i < Math.Min(raw.Length, to); i++)
        {
            var c = raw[i];
            if (c == '\\' && i + 1 < raw.Length && i + 1 < to && (raw[i + 1] == '@' || (quoted && raw[i + 1] is '"' or '\\'))) { text.Append(raw[i + 1]); i++; continue; }
            text.Append(c);
        }
    }

    /// <summary>The uses (in any note) that resolve to <paramref name="symbol"/>: its consumers.</summary>
    public IReadOnlyList<(SemanticNote Note, SemanticUsage Usage)> UsesOf(SemanticSymbol symbol)
    {
        var found = new List<(SemanticNote, SemanticUsage)>();
        if (!_byName.ContainsKey(symbol.Name)) return found;
        foreach (var (noteId, scan) in _scans)
            foreach (var u in scan.Usages)
                if (u.Kind == SemanticUsageKind.Reference && u.Name == symbol.Name && Resolve(noteId, u.Name) is { Kind: SemanticResolutionKind.Resolved } r && r.Symbol!.Id == symbol.Id)
                    found.Add((_notes[noteId], u));
        return found;
    }

    /// <summary>What the editor asks while it draws a block of <paramref name="noteId"/>.</summary>
    public ISemanticLookup LookupFor(string noteId) => new Lookup(this, noteId);

    private sealed class Lookup(SemanticIndex index, string noteId) : ISemanticLookup
    {
        public bool Resolves(string name) =>
            index.Resolve(noteId, name) is { Kind: SemanticResolutionKind.Resolved } r && index.ValueOf(r.Symbol!).Ok;
    }

    /// <summary>Everything wrong or worth saying in one note, in text order.</summary>
    public IReadOnlyList<SemanticDiagnostic> DiagnosticsOf(string noteId)
    {
        _diagnostics ??= new Dictionary<string, List<SemanticDiagnostic>>(StringComparer.Ordinal);
        if (!_diagnostics.TryGetValue(noteId, out var list))
            _diagnostics[noteId] = list = _notes.ContainsKey(noteId) ? [.. Compute(_notes[noteId], _scans[noteId]).Concat(CalcDiagnostics(_notes[noteId])).OrderBy(d => d.Range.Start)] : [];
        return list;
    }

    /// <summary>Every diagnostic of the vault that is not just information.</summary>
    public IReadOnlyList<SemanticDiagnostic> AllDiagnostics() =>
        _notes.Keys.OrderBy(k => _notes[k].Path, StringComparer.Ordinal).SelectMany(DiagnosticsOf).Where(d => d.Severity != SemanticSeverity.Info).ToList();

    private IEnumerable<SemanticDiagnostic> Compute(SemanticNote note, SemanticScan scan)
    {
        SemanticDiagnostic Make(SemanticDiagnosticCode code, SemanticSeverity severity, SemanticRange range, int line, string name, string message, params string[] related) =>
            new(code, severity, note.NoteId, note.Path, range, line, name, message, related);

        var seenAnchors = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (d, i) in scan.Declarations.Select((d, i) => (d, i)))
        {
            var symbol = _byNote.GetValueOrDefault(note.NoteId)?.FirstOrDefault(s => s.DeclarationIndex == i);
            if (d.Value.Length == 0)
                yield return Make(SemanticDiagnosticCode.EmptyValue, SemanticSeverity.Warning, d.NameRange, d.LineNumber, d.Name, "@" + d.Name + " foi declarado sem valor.");
            if (scan.Declarations.Count(o => o.Name == d.Name) > 1)
                yield return Make(SemanticDiagnosticCode.DuplicateDeclaration, SemanticSeverity.Error, d.NameRange, d.LineNumber, d.Name,
                    "@" + d.Name + " foi declarado mais de uma vez nesta nota (linhas " + string.Join(", ", scan.Declarations.Where(o => o.Name == d.Name).Select(o => o.LineNumber)) + ").");
            if (d.Anchor is null)
                yield return Make(SemanticDiagnosticCode.Unanchored, SemanticSeverity.Info, d.NameRange, d.LineNumber, d.Name, "@" + d.Name + " ainda não tem marcador de identidade; renomear ou editar pode trocar a identidade dele.");
            else if (!seenAnchors.Add(d.Anchor))
                yield return Make(SemanticDiagnosticCode.DuplicateAnchor, SemanticSeverity.Warning, d.AnchorRange ?? d.NameRange, d.LineNumber, d.Name, "O marcador ^" + d.Anchor + " aparece em mais de uma declaração desta nota; só a primeira mantém a identidade.");
            if (symbol is not null)
            {
                var value = ValueOf(symbol);
                if (value.Fault == SemanticFaultKind.Cycle)
                    yield return Make(SemanticDiagnosticCode.Cycle, SemanticSeverity.Error, d.NameRange, d.LineNumber, d.Name, "Ciclo: " + string.Join(" → ", value.Chain.Select(n => "@" + n)) + ".", value.Chain.ToArray());
                // missing / ambiguous names inside the value are reported at the use itself, below
            }
        }

        foreach (var u in scan.Usages)
        {
            switch (u.Kind)
            {
                case SemanticUsageKind.Member:
                    yield return Make(SemanticDiagnosticCode.Reserved, SemanticSeverity.Info, u.Range, u.LineNumber, u.Name, "@" + u.Name + ".campo é sintaxe reservada para objetos; o texto fica como escrito.");
                    continue;
                case SemanticUsageKind.Call:
                    yield return Make(SemanticDiagnosticCode.Reserved, SemanticSeverity.Info, u.Range, u.LineNumber, u.Name, "@" + u.Name + "(…) é sintaxe reservada para funções; o texto fica como escrito.");
                    continue;
            }
            var r = Resolve(note.NoteId, u.Name);
            if (r.Kind == SemanticResolutionKind.Missing)
                yield return Make(SemanticDiagnosticCode.Missing, SemanticSeverity.Warning, u.Range, u.LineNumber, u.Name,
                    "Não existe declaração de @" + u.Name + ". Escreva \\@" + u.Name + " se for só um arroba no texto.");
            else if (r.Kind == SemanticResolutionKind.Ambiguous)
                yield return Make(SemanticDiagnosticCode.Ambiguous, SemanticSeverity.Warning, u.Range, u.LineNumber, u.Name,
                    "@" + u.Name + " foi declarado em mais de um lugar: " + string.Join(", ", r.Candidates.Select(c => "“" + c.Path + "”")) + ".", r.Candidates.Select(c => c.Id).ToArray());
            else if (u.Declaration < 0 && ValueOf(r.Symbol!) is { Ok: false } broken)
                yield return Make(SemanticDiagnosticCode.BrokenValue, SemanticSeverity.Warning, u.Range, u.LineNumber, u.Name,
                    "O valor de @" + u.Name + " não pôde ser resolvido (" + Describe(broken) + ").", r.Symbol!.Id);
        }
    }

    private IEnumerable<SemanticDiagnostic> CalcDiagnostics(SemanticNote note)
    {
        foreach (var b in CalcBlocksOf(note.NoteId))
            foreach (var u in b.Uses)
            {
                var v = SemanticCalc.Resolve(this, note.NoteId, u.Name);
                if (v.Ok) continue;
                var code = v.Fault switch
                {
                    SemanticCalcFault.Missing => SemanticDiagnosticCode.Missing,
                    SemanticCalcFault.Ambiguous => SemanticDiagnosticCode.Ambiguous,
                    SemanticCalcFault.NotNumeric => SemanticDiagnosticCode.CalcNotNumeric,
                    _ => SemanticDiagnosticCode.BrokenValue
                };
                yield return new SemanticDiagnostic(code, SemanticSeverity.Warning, note.NoteId, note.Path, u.Range, u.LineNumber, u.Name, v.Message, v.Related);
            }
    }

    public static string Describe(SemanticValue value) => value.Fault switch
    {
        SemanticFaultKind.Missing => "@" + value.FaultName + " não existe",
        SemanticFaultKind.Ambiguous => "@" + value.FaultName + " é ambíguo",
        SemanticFaultKind.Cycle => "ciclo " + string.Join(" → ", value.Chain.Select(n => "@" + n)),
        SemanticFaultKind.Reserved => "sintaxe reservada em @" + value.FaultName,
        _ => "sem erro"
    };
}
