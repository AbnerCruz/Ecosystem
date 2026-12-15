namespace Urbe.Core.Semantics;

/// <summary>Plan a value edit without rewriting consumers or changing the identity of the declaration.</summary>
public static class SemanticValueEdit
{
    public static SemanticPlan Plan(SemanticIndex index, string symbolId, string value)
    {
        SemanticPlan Refuse(string message) => new([], SemanticRefusal.InvalidValue, message, symbolId);
        if (index.Symbol(symbolId) is not { } symbol || index.Note(symbol.NoteId) is not { } note ||
            index.Named(symbol.Name).Count != 1)
            return Refuse("A declaração não é única ou não existe mais.");
        if (value.IndexOfAny(['\r', '\n', '\0']) >= 0)
            return Refuse("Use um valor de uma única linha.");
        var old = symbol.Declaration;
        if (!old.Quoted) value = value.Trim();
        if (old.Value == value) return new([], SemanticRefusal.None, null, symbolId);
        if (!old.Quoted && value.Length == 0)
            return Refuse("O valor não pode ficar vazio.");
        var range = old.ValueRange;
        var text = note.Text[..range.Start] + value + note.Text[range.End..];
        var updated = index.With(note with { Text = text });
        var changed = updated.Symbol(symbolId);
        if (changed is null || changed.Name != symbol.Name || changed.Anchor != symbol.Anchor ||
            changed.Declaration.Quoted != old.Quoted || changed.Declaration.Value != value ||
            updated.SymbolsIn(note.NoteId).Count != index.SymbolsIn(note.NoteId).Count)
            return Refuse("O valor não pode alterar a sintaxe nem o marcador da declaração.");
        if (!updated.ValueOf(changed).Ok)
            return Refuse("O valor cria uma referência inválida ou um ciclo.");
        return new([new SemanticNoteEdit(note.NoteId, note.Path, note.Text, text)], SemanticRefusal.None, null, symbolId);
    }
}
