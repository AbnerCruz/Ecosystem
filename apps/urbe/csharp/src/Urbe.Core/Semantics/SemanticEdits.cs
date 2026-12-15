using System.Security.Cryptography;

namespace Urbe.Core.Semantics;

/// <summary>One note's text before and after a semantic change (the caller writes it through the verified path and can undo it).</summary>
public sealed record SemanticNoteEdit(string NoteId, string Path, string Before, string After);

public enum SemanticRefusal { None, InvalidName, SameName, NameTaken, UnknownSymbol, Cycle, InvalidValue }

/// <summary>A planned change across notes. Nothing is applied by planning: <see cref="Inverse"/> is the undo.</summary>
public sealed record SemanticPlan(IReadOnlyList<SemanticNoteEdit> Edits, SemanticRefusal Refusal, string? Message, string? SymbolId)
{
    public bool Ok => Refusal == SemanticRefusal.None;

    /// <summary>The same notes, back as they were (undo; it is valid while the notes still hold <see cref="SemanticNoteEdit.After"/>).</summary>
    public SemanticPlan Inverse() => new([.. Edits.Select(e => e with { Before = e.After, After = e.Before })], Refusal, Message, SymbolId);

    /// <summary>True when every note still holds what the plan expects to replace (nothing changed it meanwhile).</summary>
    public bool StillApplies(Func<string, string?> currentText) => Edits.All(e => string.Equals(currentText(e.NoteId), e.Before, StringComparison.Ordinal));
}

/// <summary>Durable identity for declarations: the block marker <c>^sym-…</c> at the end of the line (ADR-0056).</summary>
public static class SemanticAnchors
{
    public static string NewAnchor()
    {
        const string alphabet = "abcdefghijklmnopqrstuvwxyz234567";
        Span<byte> bytes = stackalloc byte[8];
        RandomNumberGenerator.Fill(bytes);
        var chars = new char[8];
        for (int i = 0; i < 8; i++) chars[i] = alphabet[bytes[i] & 31];
        return SemanticSyntax.AnchorPrefix + new string(chars);
    }

    /// <summary>
    /// Gives every declaration of the text that has no marker one (ids from <paramref name="newId"/>, unique in the note).
    /// Returns the text unchanged when there is nothing to anchor. Nothing but the markers is added.
    /// </summary>
    public static string Ensure(string text, Func<string>? newId = null, string? onlyName = null)
    {
        if (!SemanticSyntax.MayContain(text)) return text;
        var scan = SemanticSyntax.Scan(text);
        // an empty unquoted value has no place for a marker that the grammar would read back ("@a = ^sym-x" is a value): it stays provisional
        var missing = scan.Declarations.Where(d => d.Anchor is null && (d.Value.Length > 0 || d.Quoted) && (onlyName is null || d.Name == onlyName)).ToList();
        if (missing.Count == 0) return text;
        newId ??= NewAnchor;
        var taken = new HashSet<string>(scan.Declarations.Where(d => d.Anchor is not null).Select(d => d.Anchor!).Concat(EmbedFragments.BlockIds(text)), StringComparer.Ordinal);
        var result = text;
        var ids = missing.OrderBy(d => d.Line.Start).Select(d =>
        {
            string id;
            var guard = 0;
            do { id = newId(); } while (!taken.Add(id) && ++guard < 64);
            if (guard >= 64) throw new InvalidOperationException("Não foi possível gerar um marcador único.");
            return (Decl: d, Id: id);
        }).ToList();
        // inserted from the end, so earlier offsets stay valid
        foreach (var (d, id) in Enumerable.Reverse(ids))
        {
            var at = d.Quoted ? d.ValueRange.End + 1 : d.ValueRange.End;
            result = result.Insert(at, " ^" + id);
        }
        return result;
    }
}

/// <summary>
/// Renaming a declared name (ADR-0056): the declaration and every use that resolves to it change in one plan, across
/// notes. The identity (the marker) does not change; the value is not touched. A name already in use is refused, not merged.
/// </summary>
public static class SemanticRename
{
    public static SemanticPlan Plan(SemanticIndex index, string symbolId, string newName, Func<string>? newAnchor = null)
    {
        ArgumentNullException.ThrowIfNull(index);
        var symbol = index.Symbol(symbolId);
        if (symbol is null) return Refuse(SemanticRefusal.UnknownSymbol, "A declaração não existe mais.", symbolId);
        newName = (newName ?? "").Trim().TrimStart('@');
        if (!SemanticSyntax.IsValidName(newName)) return Refuse(SemanticRefusal.InvalidName, "“" + newName + "” não é um nome válido: use letras, números e _, começando por letra.", symbolId);
        if (newName == symbol.Name) return Refuse(SemanticRefusal.SameName, "O nome é o mesmo.", symbolId);
        if (index.Named(newName).FirstOrDefault() is { } taken)
            return Refuse(SemanticRefusal.NameTaken, "@" + newName + " já é declarado em “" + taken.Path + "”.", symbolId);
        if (!index.ValueOf(symbol).Ok && index.ValueOf(symbol).Fault == SemanticFaultKind.Cycle)
            return Refuse(SemanticRefusal.Cycle, "@" + symbol.Name + " está num ciclo; desfaça o ciclo antes de renomear.", symbolId);

        var rewrites = new Dictionary<string, List<(int Start, int End, string With)>>(StringComparer.Ordinal);
        void Add(string noteId, SemanticRange range, string with)
        {
            if (!rewrites.TryGetValue(noteId, out var list)) rewrites[noteId] = list = [];
            list.Add((range.Start, range.End, with));
        }
        Add(symbol.NoteId, symbol.Declaration.NameRange, "@" + newName);
        foreach (var (note, use) in index.UsesOf(symbol)) Add(note.NoteId, use.Range, "@" + newName);

        var edits = new List<SemanticNoteEdit>();
        foreach (var (noteId, list) in rewrites)
        {
            var note = index.Note(noteId)!;
            var text = note.Text;
            foreach (var (start, end, with) in list.OrderByDescending(r => r.Start)) text = text.Remove(start, end - start).Insert(start, with);
            edits.Add(new SemanticNoteEdit(noteId, note.Path, note.Text, text));
        }
        // the identity becomes durable together with the rename
        if (!symbol.Anchored)
        {
            var i = edits.FindIndex(e => e.NoteId == symbol.NoteId);
            var after = SemanticAnchors.Ensure(edits[i].After, newAnchor, newName);
            edits[i] = edits[i] with { After = after };
        }
        return new SemanticPlan([.. edits.OrderBy(e => e.Path, StringComparer.Ordinal)], SemanticRefusal.None, null, symbol.Id);
    }

    private static SemanticPlan Refuse(SemanticRefusal why, string message, string? id) => new([], why, message, id);
}
