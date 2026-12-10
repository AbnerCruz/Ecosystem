using Urbe.Core;
using Urbe.Core.Mutation;
using Urbe.Core.Semantics;

namespace Urbe.Client;

/// <summary>
/// Semantic references in the editor (ADR-0056): <c>@Nome = valor</c> in one note, <c>@Nome</c> in another. The index is a
/// projection of the notes' text, rebuilt when the store changes; the open note counts with the text on the screen. Reading
/// shows the values, writing shows the references (accent) and the ones that lead nowhere (warning, underlined).
/// </summary>
public sealed partial class MainView
{
    private SemanticIndexCache? _semanticCache;
    private DocumentStore? _semanticStore;
    private (string Path, string Content, SemanticIndex Index)? _semanticOpen;

    /// <summary>The index with the open note as it is on the screen (null before a vault is open).</summary>
    public (string NoteId, SemanticIndex Index)? CurrentSemantics()
    {
        if (_store is null || Editor.Current is not { } note || _store.Get(note.Path) is not { } doc || !ArtifactModel.IsNote(doc.Path)) return null;
        if (!ReferenceEquals(_semanticStore, _store)) { _semanticStore = _store; _semanticCache = new SemanticIndexCache(_store); _semanticOpen = null; }
        var baseIndex = _semanticCache!.Current;
        var content = AiAuthorship.Strip(note.Content);
        if (_semanticOpen is { } open && open.Path == note.Path && open.Content == content && ReferenceEquals(_semanticOpenBase, baseIndex)) return (doc.Id, open.Index);
        var index = baseIndex.With(new SemanticNote(doc.Id, doc.Path, content));
        _semanticOpen = (note.Path, content, index);
        _semanticOpenBase = baseIndex;
        return (doc.Id, index);
    }

    private SemanticIndex? _semanticOpenBase;

    private void WireSemantics()
    {
        MarkdownTextPresenter.Semantic = () => CurrentSemantics() is { } s ? s.Index.LookupFor(s.NoteId) : null;
        Editor.SemanticInspector.NoteChosen += async path =>
        {
            var name = Editor.SemanticInspector.Inspection?.Name;
            var going = Editor.NavigateAsync(new CityNote(path, _contents.GetValueOrDefault(path, "")));
            ShowSemanticInspector(name);
            await going;
        };
        Editor.Surface.SemanticReading = block => CurrentSemantics() is { } s ? SemanticText.Render(s.Index, s.NoteId, block, wholeNote: false).Text : block;
    }

    /// <summary>The diagnostics of the open note, for the Conexões panel.</summary>
    internal IReadOnlyList<SemanticDiagnostic> SemanticDiagnosticsOfOpenNote() =>
        CurrentSemantics() is { } s ? s.Index.DiagnosticsOf(s.NoteId).Where(d => d.Severity != SemanticSeverity.Info).ToList() : [];

    /// <summary>
    /// "Inspetor semântico": opens the read-only panel for <paramref name="name"/> as written in the open note (default: the first
    /// name that does not resolve, else the first). Nothing is written.
    /// </summary>
    public void ShowSemanticInspector(string? name = null)
    {
        if (CurrentSemantics() is not { } s) return;
        Editor.SemanticInspector.Show(s.Index, s.NoteId, name);
    }

    // ---------------------------------------------------------------- rename and anchoring (verified writes, ADR-0056)

    private SemanticPlan? _lastSemanticRename;
    private Task _anchoring = Task.CompletedTask;

    /// <summary>The last rename can be undone (the notes still hold what it wrote).</summary>
    public bool CanUndoSemanticRename => _lastSemanticRename is { } plan && plan.Inverse().StillApplies(id => _store?.Get(id) is { } d ? _contents.GetValueOrDefault(d.Path) : null);

    /// <summary>Anchoring after a save, finished (tests).</summary>
    public Task AnchoringIdle => _anchoring;

    private string? PersistedOf(string path) => _contents.GetValueOrDefault(path);

    /// <summary>
    /// "Renomear referência": changes <c>@Nome</c> in the declaration and in every use that resolves to it, across notes, through
    /// the mutation service (verified writes, "Versões anteriores", revision guard) — one plan, undone by
    /// <see cref="UndoSemanticRenameAsync"/>. <paramref name="name"/>/<paramref name="newName"/> skip the dialogs (tests).
    /// </summary>
    public async Task<SemanticApplyResult?> RenameSemanticAsync(string? name = null, string? newName = null)
    {
        if (_store is null || !VaultWritable) { await Dialogs.AlertAsync("Renomear referência", NoVaultMessage); return null; }
        // the plan is made from what is saved: the open note is saved first
        if (Editor.IsVisible && Editor.HasChanges && !await Editor.SaveAsync()) return null;
        if (!ReferenceEquals(_semanticStore, _store)) { _semanticStore = _store; _semanticCache = new SemanticIndexCache(_store); _semanticOpen = null; }
        var index = _semanticCache!.Current;   // the saved notes
        var openId = Editor.Current is { } cur ? _store.Get(cur.Path)?.Id : null;
        var symbols = index.Symbols.OrderBy(x => x.NoteId == openId ? 0 : 1).ThenBy(x => x.Path, StringComparer.Ordinal).ThenBy(x => x.Line).ToList();
        SemanticSymbol? symbol;
        if (name is not null) symbol = symbols.FirstOrDefault(x => x.Name == name.TrimStart('@'));
        else
        {
            if (symbols.Count == 0) { ShowLifeNotice("Nenhuma referência @Nome foi declarada ainda. Escreva @Nome = valor numa nota.", Ui.ToastKind.Info); return null; }
            if (symbols.Count == 1) symbol = symbols[0];
            else
            {
                var pick = await Dialogs.ChooseAsync("Renomear referência", [.. symbols.Select(x => new DialogItem("@" + x.Name, Detail: x.Path))], "Qual declaração mudar de nome?");
                if (pick is not { } at) return null;
                symbol = symbols[at];
            }
        }
        if (symbol is null) { ShowLifeNotice("A referência @" + name + " não foi declarada.", Ui.ToastKind.Warning); return null; }
        newName ??= await Dialogs.PromptAsync(new PromptOptions("Renomear @" + symbol.Name, "Novo nome", symbol.Name, Confirm: "Renomear",
            Hint: "Muda a declaração e todos os usos em todas as notas. O valor não muda.",
            Validate: v => SemanticSyntax.IsValidName(v.Trim().TrimStart('@')) ? null : "Use letras, números e _, começando por letra."));
        if (newName is null) return null;
        var (result, plan) = await SemanticMutations.RenameAsync(Mutations, index, symbol.Id, newName, MutationActor.Person, PersistedOf);
        if (!result.Ok)
        {
            ShowLifeNotice(result.Message ?? "Não foi possível renomear.", Ui.ToastKind.Warning);
            return result;
        }
        _lastSemanticRename = plan;
        AfterSemanticWrite(result.Written);
        ShowLifeNotice("@" + symbol.Name + " agora é @" + newName.Trim().TrimStart('@') + " em " + result.Written.Count + (result.Written.Count == 1 ? " nota." : " notas.") +
            " Para desfazer: Comandos, “Desfazer renomeação de referência”.");
        return result;
    }

    /// <summary>Puts the last rename back through the same verified path, when no note changed since.</summary>
    public async Task<SemanticApplyResult?> UndoSemanticRenameAsync()
    {
        if (_lastSemanticRename is not { } plan) return null;
        if (Editor.IsVisible && Editor.HasChanges && !await Editor.SaveAsync()) return null;
        var back = plan.Inverse();
        string? PathOf(string id) => _store?.Get(id)?.Path;
        if (!back.StillApplies(id => PathOf(id) is { } p ? PersistedOf(p) : null))
        {
            _lastSemanticRename = null;
            ShowLifeNotice("As notas mudaram depois da renomeação; não dá para desfazer sem perder alterações.", Ui.ToastKind.Warning);
            return null;
        }
        var result = await SemanticMutations.ApplyAsync(Mutations, back, MutationActor.Person, PersistedOf);
        if (!result.Ok) { ShowLifeNotice(result.Message ?? "Não foi possível desfazer.", Ui.ToastKind.Warning); return result; }
        _lastSemanticRename = null;
        AfterSemanticWrite(result.Written);
        ShowLifeNotice("Renomeação desfeita.");
        return result;
    }

    private void AfterSemanticWrite(IReadOnlyList<string> paths)
    {
        // the open note shows the new text with the caret and the block being written kept (EditorOverlay.OpenDirect)
        if (Editor.Current is { } current && paths.Contains(current.Path) && _contents.TryGetValue(current.Path, out var text)) Editor.Open(new CityNote(current.Path, text));
        NotesChanged();
        RefreshNotes();
        if (Editor.IsVisible) ShowEditorConnections();
    }

    /// <summary>
    /// After the editor saved a note: a declaration without its <c>^sym-</c> marker gets one, through the mutation service
    /// (never when reading). Not while a block of that note is being written, so the person's typing is never moved under
    /// them; the next save tries again. Nothing happens for a note without declarations.
    /// </summary>
    private void AnchorAfterSave(string path, string content)
    {
        if (!SemanticSyntax.MayContain(content) || !VaultWritable) return;
        _anchoring = AnchorAsync(path, content);
    }

    private async Task AnchorAsync(string path, string content)
    {
        try
        {
            await _anchoring;   // one at a time
        }
        catch (Exception) { }
        try
        {
            if (Editor.IsVisible && Editor.Current?.Path == path && (Editor.Writing || Editor.HasChanges)) return;
            if (!await SemanticMutations.AnchorAsync(Mutations, path, content, MutationActor.Person)) return;
            if (Editor.Current?.Path == path && _contents.TryGetValue(path, out var text)) Editor.Open(new CityNote(path, text));
            NotesChanged();
            RefreshNotes();
        }
        catch (Exception) { /* the identity stays provisional until the next save; the declaration still works */ }
    }
}
