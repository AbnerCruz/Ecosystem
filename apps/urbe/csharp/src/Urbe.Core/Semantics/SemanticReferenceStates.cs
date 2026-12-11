namespace Urbe.Core.Semantics;

/// <summary>
/// How a written <c>@Nome</c> answers beyond "resolved / missing / ambiguous" (NUM-R07, ADR-0056): only the states that the
/// notes themselves can show. Permission, revocation and expired review need grants (a contract that does not exist yet) and
/// are not here.
/// </summary>
public enum SemanticReferenceState
{
    Resolved,
    /// <summary>No declaration anywhere, and nothing says there used to be one.</summary>
    Missing,
    Ambiguous,
    /// <summary>The declaration is in a dependency cycle (reuses the index's cycle detection).</summary>
    Cycle,
    /// <summary>The declaration lives in a note that is in the trash (or deleted); restoring the note brings it back.</summary>
    Trashed,
    /// <summary>The declaration was in a note that can no longer be read (unsupported encoding, broken file).</summary>
    Unreadable,
    /// <summary>The declaration was renamed; this use still writes the old name.</summary>
    Stale
}

public enum SemanticUnavailability { Trashed, Unreadable }

/// <summary>
/// A note the vault knows about but the index does not hold. A trashed note carries its text (the trash keeps it), so its
/// declarations can be named; an unreadable one has no text, so what it declared comes only from <see cref="SemanticReferenceContext.Previous"/>.
/// </summary>
public sealed record SemanticUnavailableNote(string NoteId, string Path, SemanticUnavailability Reason, string? Text = null);

/// <summary>What the caller remembers: the index before the last change (for renames) and the notes that are out of the index.</summary>
public sealed record SemanticReferenceContext(SemanticIndex? Previous, IReadOnlyList<SemanticUnavailableNote> Unavailable)
{
    public static SemanticReferenceContext None { get; } = new(null, []);
}

public sealed record SemanticReferenceStateInfo(SemanticReferenceState State, string Message, IReadOnlyList<string> Related);

/// <summary>Read-only classification of a reference; writes nothing, keeps nothing (NN-001: a projection of the notes).</summary>
public static class SemanticReferenceStates
{
    public static SemanticReferenceStateInfo Classify(SemanticIndex index, string noteId, string name, SemanticReferenceContext? context = null)
    {
        ArgumentNullException.ThrowIfNull(index);
        name = name.TrimStart('@');
        context ??= SemanticReferenceContext.None;
        var r = index.Resolve(noteId, name);
        if (r.Kind == SemanticResolutionKind.Ambiguous)
            return new(SemanticReferenceState.Ambiguous, "@" + name + " foi declarado em mais de um lugar.", [.. r.Candidates.Select(c => c.Id)]);
        if (r.Kind == SemanticResolutionKind.Resolved)
        {
            var value = index.ValueOf(r.Symbol!);
            return value.Fault == SemanticFaultKind.Cycle
                ? new(SemanticReferenceState.Cycle, "Ciclo: " + string.Join(" → ", value.Chain.Select(n => "@" + n)) + ".", value.Chain)
                : new(SemanticReferenceState.Resolved, "", []);
        }

        // missing from the live index: say what is known about why
        foreach (var gone in context.Unavailable)
        {
            if (gone.Reason == SemanticUnavailability.Trashed && gone.Text is not null
                && SemanticSyntax.Scan(AiAuthorship.Strip(gone.Text)).Declarations.Any(d => d.Name == name))
                return new(SemanticReferenceState.Trashed, "@" + name + " é declarado em “" + gone.Path + "”, que está na lixeira. Restaure a nota para voltar a resolver.", [gone.NoteId]);
            if (gone.Reason == SemanticUnavailability.Unreadable && context.Previous?.SymbolsIn(gone.NoteId).Any(s => s.Name == name) == true)
                return new(SemanticReferenceState.Unreadable, "@" + name + " era declarado em “" + gone.Path + "”, que não pode ser lido (codificação não suportada ou arquivo danificado).", [gone.NoteId]);
        }
        if (context.Previous is { } before)
            foreach (var old in before.Named(name))
                if (index.Symbol(old.Id) is { } now && now.Name != name)
                    return new(SemanticReferenceState.Stale, "@" + name + " foi renomeado para @" + now.Name + "; este uso ainda escreve o nome antigo.", [now.Id, now.Name]);
        return new(SemanticReferenceState.Missing, "Não existe declaração de @" + name + ".", []);
    }

    /// <summary>
    /// The diagnostics of a note with the states above: where the index only says "missing" or the cycle it already says, the
    /// more specific diagnostic replaces it at the same place; every other diagnostic stays as it was.
    /// </summary>
    public static IReadOnlyList<SemanticDiagnostic> DiagnosticsOf(SemanticIndex index, string noteId, SemanticReferenceContext? context)
    {
        ArgumentNullException.ThrowIfNull(index);
        var all = index.DiagnosticsOf(noteId);
        if (context is null || (context.Previous is null && context.Unavailable.Count == 0)) return all;
        var result = new List<SemanticDiagnostic>(all.Count);
        foreach (var d in all)
        {
            if (d.Code != SemanticDiagnosticCode.Missing) { result.Add(d); continue; }
            var info = Classify(index, noteId, d.Name, context);
            var code = info.State switch
            {
                SemanticReferenceState.Trashed => SemanticDiagnosticCode.Trashed,
                SemanticReferenceState.Unreadable => SemanticDiagnosticCode.Unreadable,
                SemanticReferenceState.Stale => SemanticDiagnosticCode.Stale,
                _ => (SemanticDiagnosticCode?)null
            };
            result.Add(code is null ? d : d with { Code = code.Value, Message = info.Message, Related = info.Related });
        }
        return result;
    }
}
