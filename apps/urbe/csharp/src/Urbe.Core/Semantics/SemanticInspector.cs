namespace Urbe.Core.Semantics;

public enum SemanticInspectionState { Resolved, Missing, Ambiguous, Broken }

/// <summary>A place where the name is used: note, line, the block (blank-line separated paragraph) and the line as written.</summary>
public sealed record SemanticInspectedUse(string NoteId, string Path, int Line, int Block, string Excerpt, string? ViaName);

public sealed record SemanticInspectedCandidate(string Id, string Path, int Line);

/// <summary>A name in the open note, for choosing what to inspect.</summary>
public sealed record SemanticNameEntry(string Name, SemanticInspectionState State, bool Declares);

/// <summary>
/// What the Inspector shows about a reference or a declaration (dossier 09 §9 #3, read-only): identity
/// <c>{noteId}/{marker}</c>, current value, declaring note, consumers (notes and blocks) and diagnostics. Nothing is
/// written; changing the value stays an edit of the declaration line (no new write path).
/// </summary>
public sealed record SemanticInspection(
    string Name, SemanticInspectionState State, string? Identity, bool Anchored, string? Value, string? ValueProblem,
    string? DeclaringNoteId, string? DeclaringPath, int DeclaringLine,
    IReadOnlyList<SemanticInspectedUse> Consumers, IReadOnlyList<string> DependsOn, IReadOnlyList<string> DependentNames,
    IReadOnlyList<SemanticInspectedCandidate> Candidates, IReadOnlyList<string> CycleChain, IReadOnlyList<SemanticDiagnostic> Diagnostics);

public static class SemanticInspector
{
    /// <summary>Inspects <c>@name</c> as it is written in (or declared by) <paramref name="noteId"/>.</summary>
    public static SemanticInspection InspectName(SemanticIndex index, string noteId, string name)
    {
        ArgumentNullException.ThrowIfNull(index);
        name = name.TrimStart('@');
        var resolution = index.Resolve(noteId, name);
        var here = index.DiagnosticsOf(noteId).Where(d => d.Name == name && d.Severity != SemanticSeverity.Info).ToList();
        if (resolution.Kind == SemanticResolutionKind.Missing)
            return Empty(name, SemanticInspectionState.Missing, [], here.Where(d => d.Code == SemanticDiagnosticCode.Missing).ToList());
        if (resolution.Kind == SemanticResolutionKind.Ambiguous)
            return Empty(name, SemanticInspectionState.Ambiguous,
                [.. resolution.Candidates.OrderBy(c => c.Path, StringComparer.Ordinal).ThenBy(c => c.Line).Select(c => new SemanticInspectedCandidate(c.Id, c.Path, c.Line))],
                here.Where(d => d.Code == SemanticDiagnosticCode.Ambiguous).ToList());

        var symbol = resolution.Symbol!;
        var graph = SemanticGraph.Build(index);
        var value = index.ValueOf(symbol);
        var diagnostics = index.DiagnosticsOf(symbol.NoteId)
            .Where(d => d.Name == symbol.Name && d.Line == symbol.Line && d.Severity != SemanticSeverity.Info).ToList();
        diagnostics.AddRange(here.Where(d => d.Code == SemanticDiagnosticCode.BrokenValue && !diagnostics.Contains(d)));
        string NameOf(string id) => index.Symbol(id)?.Name ?? id;
        var uses = graph.ConsumersOf(symbol.Id)
            .Select(c => new SemanticInspectedUse(c.NoteId, c.Path, c.Line, BlockOf(index.Note(c.NoteId)!.Text, c.Line), Excerpt(index.Note(c.NoteId)!.Text, c.Line), c.ViaSymbolId is { } v ? NameOf(v) : null))
            .ToList();
        return new SemanticInspection(
            symbol.Name, value.Ok ? SemanticInspectionState.Resolved : SemanticInspectionState.Broken, symbol.Id, symbol.Anchored,
            value.Text, value.Ok ? null : SemanticIndex.Describe(value),
            symbol.NoteId, symbol.Path, symbol.Line, uses,
            [.. graph.DependenciesOf(symbol.Id).Select(NameOf).Distinct(StringComparer.Ordinal)],
            [.. graph.DirectDependentSymbols(symbol.Id).Select(NameOf).Distinct(StringComparer.Ordinal)],
            [],
            value.Fault == SemanticFaultKind.Cycle ? value.Chain : [],
            diagnostics);
    }

    /// <summary>The names the note declares or uses, in the order they first appear, with how each resolves.</summary>
    public static IReadOnlyList<SemanticNameEntry> NamesIn(SemanticIndex index, string noteId)
    {
        var scan = index.ScanOf(noteId);
        var seen = new List<(int At, string Name, bool Declares)>();
        foreach (var d in scan.Declarations) seen.Add((d.NameRange.Start, d.Name, true));
        foreach (var u in scan.Usages.Where(u => u.Kind == SemanticUsageKind.Reference)) seen.Add((u.Range.Start, u.Name, false));
        var result = new List<SemanticNameEntry>();
        foreach (var group in seen.OrderBy(s => s.At).GroupBy(s => s.Name, StringComparer.Ordinal))
        {
            var r = index.Resolve(noteId, group.Key);
            var state = r.Kind switch
            {
                SemanticResolutionKind.Missing => SemanticInspectionState.Missing,
                SemanticResolutionKind.Ambiguous => SemanticInspectionState.Ambiguous,
                _ => index.ValueOf(r.Symbol!).Ok ? SemanticInspectionState.Resolved : SemanticInspectionState.Broken
            };
            result.Add(new SemanticNameEntry(group.Key, state, group.Any(g => g.Declares)));
        }
        return result;
    }

    private static SemanticInspection Empty(string name, SemanticInspectionState state, IReadOnlyList<SemanticInspectedCandidate> candidates, IReadOnlyList<SemanticDiagnostic> diagnostics) =>
        new(name, state, null, false, null, null, null, null, 0, [], [], [], candidates, [], diagnostics);

    private static string? LineText(string text, int line)
    {
        var lines = text.Split('\n');
        return line >= 1 && line <= lines.Length ? lines[line - 1].TrimEnd('\r') : null;
    }

    private static string Excerpt(string text, int line)
    {
        var l = (LineText(text, line) ?? "").Trim();
        return l.Length <= 90 ? l : l[..89] + "…";
    }

    /// <summary>The 1-based block of a line: paragraphs are separated by blank lines.</summary>
    private static int BlockOf(string text, int line)
    {
        var lines = text.Split('\n');
        int block = 0;
        bool inBlock = false;
        for (int i = 0; i < Math.Min(line, lines.Length); i++)
        {
            bool blank = lines[i].Trim().Length == 0;
            if (!blank && !inBlock) block++;
            inBlock = !blank;
        }
        return Math.Max(1, block);
    }
}
