using Urbe.Core;
using Urbe.Core.Mutation;
using Urbe.Core.Semantics;

namespace Urbe.Client;

/// <summary>How many times the reading view, Conexões and the Inspector were refreshed by a changed declaration.</summary>
public readonly record struct SemanticRefreshCounts(int Reading, int Connections, int Inspector);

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
        var baseIndex = EnsureSemanticCache().Current;
        var content = AiAuthorship.Strip(note.Content);
        if (_semanticOpen is { } open && open.Path == note.Path && open.Content == content && ReferenceEquals(_semanticOpenBase, baseIndex)) return (doc.Id, open.Index);
        var index = baseIndex.With(new SemanticNote(doc.Id, doc.Path, content));
        _semanticOpen = (note.Path, content, index);
        _semanticOpenBase = baseIndex;
        return (doc.Id, index);
    }

    private SemanticIndex? _semanticOpenBase;

    private SemanticChangeFeed _semanticFeed = new();

    /// <summary>How many times each reader of the semantic index was refreshed because a declaration it depends on changed (tests, diagnostics).</summary>
    public SemanticRefreshCounts SemanticRefreshes { get; private set; }

    /// <summary>The saved notes' index changed: what it reaches (the declarations and notes whose reading may differ). Raised before the panels are refreshed.</summary>
    public event Action<SemanticInvalidation>? SemanticsInvalidated;

    private SemanticIndexCache EnsureSemanticCache()
    {
        if (ReferenceEquals(_semanticStore, _store) && _semanticCache is not null) return _semanticCache;
        _semanticStore = _store;
        _semanticCache = new SemanticIndexCache(_store!);
        _semanticOpen = null;
        _semanticFeed = new SemanticChangeFeed();
        _semanticFeed.Advance(_semanticCache.Current);   // the baseline: later changes are measured from here
        return _semanticCache;
    }

    /// <summary>
    /// After the notes changed: <see cref="SemanticGraph.Between"/> says which declarations moved and which notes read them. Only
    /// the open note's reading, "Conexões" and the Inspector are drawn again, and only when the open note is one of those. Reads
    /// only; no write path (ADR-0056).
    /// </summary>
    private void RefreshSemanticDependents()
    {
        if (_store is null) return;
        if (!ReferenceEquals(_semanticStore, _store) || _semanticCache is null) { EnsureSemanticCache(); return; }
        var invalidation = _semanticFeed.Advance(_semanticCache.Current);
        if (invalidation.Notes.Count == 0) return;
        SemanticsInvalidated?.Invoke(invalidation);
        if (Editor.Current is not { } note || _store.Get(note.Path) is not { } doc) return;
        // P21: a variable used inside a ```dados block is not a reference of the note (code is literal), so the note is not in the
        // invalidation; its reading is drawn again when any declaration moved and one of its blocks names a variable
        if (!invalidation.Notes.Contains(doc.Id))
        {
            if (Editor.IsVisible && DataBlocksNameVariables(doc.Content) && Editor.Surface.RefreshSemanticReading()) SemanticRefreshes = SemanticRefreshes with { Reading = SemanticRefreshes.Reading + 1 };
            return;
        }
        var counts = SemanticRefreshes;
        if (Editor.IsVisible && Editor.Surface.RefreshSemanticReading()) counts = counts with { Reading = counts.Reading + 1 };
        if (Editor.Connections.IsVisible) { ShowEditorConnections(); counts = counts with { Connections = counts.Connections + 1 }; }
        if (Editor.SemanticInspector.IsVisible) { ShowSemanticInspector(Editor.SemanticInspector.Inspection?.Name); counts = counts with { Inspector = counts.Inspector + 1 }; }
        SemanticRefreshes = counts;
    }

    private static bool DataBlocksNameVariables(string markdown)
    {
        bool inBlock = false;
        foreach (var raw in markdown.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith("```", StringComparison.Ordinal)) { inBlock = !inBlock && Urbe.Core.Data.DataBlock.IsLanguage(line[3..]); continue; }
            if (inBlock && line.Contains('@')) return true;
        }
        return false;
    }

    private void WireSemantics()
    {
        MarkdownTextPresenter.Semantic = () => CurrentSemantics() is { } s ? s.Index.LookupFor(s.NoteId) : null;
        Editor.SemanticInspector.CanEditValue = inspection => InspectorEditTarget(inspection) is not null;
        Editor.SemanticInspector.EditValueRequested += EditInspectorValueAsync;
        Editor.SemanticInspector.NoteChosen += async path =>
        {
            var name = Editor.SemanticInspector.Inspection?.Name;
            var going = Editor.NavigateAsync(new CityNote(path, _contents.GetValueOrDefault(path, "")));
            ShowSemanticInspector(name);
            await going;
        };
        Editor.Surface.FormStore = OpenTypedStoreForNotes;
        Editor.Surface.FormSaved = RefreshAfterTableForm;
        Editor.Surface.DataCode = code => CurrentSemantics() is { } s ? SemanticText.Render(s.Index, s.NoteId, code, wholeNote: false).Text : code;
        Editor.Surface.SemanticReading = block => CurrentSemantics() is { } s ? SemanticText.Render(s.Index, s.NoteId, block, wholeNote: false).Text : block;
    }

    /// <summary>The diagnostics of the open note, for the Conexões panel.</summary>
    public IReadOnlyList<SemanticDiagnostic> SemanticDiagnosticsOfOpenNote() =>
        CurrentSemantics() is { } s ? SemanticReferenceStates.DiagnosticsOf(s.Index, s.NoteId, SemanticReferenceContextNow()).Where(d => d.Severity != SemanticSeverity.Info).ToList() : [];

    /// <summary>
    /// What the app can say about a reference beyond missing: the index before the last change (renames) and the notes now in the
    /// Lixeira (the trash keeps each note's text, so what it declared can be named). Read-only and local: nothing is written, and the
    /// text never leaves this call. Unreadable notes are still not tracked by the app.
    /// </summary>
    private SemanticReferenceContext SemanticReferenceContextNow() => new(_semanticFeed.Before, TrashedNotesForSemantics());

    private IReadOnlyList<SemanticUnavailableNote> TrashedNotesForSemantics()
    {
        var list = new List<SemanticUnavailableNote>();
        foreach (var item in _trash.Items)
        {
            var id = (string?)item["document"]?["id"];
            var text = (string?)item["document"]?["content"];
            if (id is null || text is null) continue;
            var path = (string?)item["originalPath"] ?? (string?)item["document"]?["path"] ?? "";
            list.Add(new SemanticUnavailableNote(id, path, SemanticUnavailability.Trashed, text));
        }
        return list;
    }

    /// <summary>
    /// "Inspetor semântico": opens the panel for <paramref name="name"/> as written in the open note (default: the first
    /// name that does not resolve, else the first). Nothing is written.
    /// </summary>
    public void ShowSemanticInspector(string? name = null)
    {
        if (CurrentSemantics() is not { } s) return;
        Editor.SemanticInspector.Context = SemanticReferenceContextNow();
        Editor.SemanticInspector.Show(s.Index, s.NoteId, name);
    }


    private (string OpenId, SemanticSymbol Symbol, string Text)? InspectorEditTarget(SemanticInspection inspection)
    {
        if (_store is null || !VaultWritable || Editor.HasChanges || Editor.Current is not { } open ||
            inspection.Identity is null || _store.Get(open.Path) is not { } source) return null;
        var index = EnsureSemanticCache().Current;
        var symbol = index.Resolve(source.Id, inspection.Name).Symbol;
        if (symbol is null || index.Named(inspection.Name).Count != 1 ||
            symbol.Id != inspection.Identity || symbol.NoteId != inspection.DeclaringNoteId ||
            symbol.Path != inspection.DeclaringPath || index.Note(symbol.NoteId) is not { } note ||
            _store.Get(symbol.Path)?.Id != symbol.NoteId ||
            !string.Equals(AiAuthorship.Strip(note.Text), note.Text, StringComparison.Ordinal) ||
            !string.Equals(PersistedOf(symbol.Path), note.Text, StringComparison.Ordinal)) return null;
        return (source.Id, symbol, note.Text);
    }

    private async Task EditInspectorValueAsync(SemanticInspection inspection)
    {
        if (InspectorEditTarget(inspection) is not { } before) return;
        var originalStore = _store;
        var input = await Dialogs.PromptAsync(new PromptOptions("Editar @" + inspection.Name, "Novo valor",
            before.Symbol.Declaration.Value, Confirm: "Salvar",
            Hint: "Altera somente a declaração em “" + before.Symbol.Path + "”."));
        if (input is null) return;
        if (!ReferenceEquals(originalStore, _store) ||
            InspectorEditTarget(inspection) is not { } now ||
            now.OpenId != before.OpenId || now.Symbol != before.Symbol || now.Text != before.Text)
        {
            ShowLifeNotice("A declaração ou a nota mudou. Abra o Inspetor e tente novamente.", Ui.ToastKind.Warning);
            return;
        }

        var plan = SemanticValueEdit.Plan(EnsureSemanticCache().Current, before.Symbol.Id, input);
        if (plan.Ok && plan.Edits.Count == 0) return;
        var result = await SemanticMutations.ApplyAsync(Mutations, plan, MutationActor.Person, PersistedOf);
        if (!result.Ok)
        {
            ShowLifeNotice(result.Message ?? "Não foi possível alterar o valor.", Ui.ToastKind.Warning);
            return;
        }
        AfterSemanticWrite(result.Written);
        ShowSemanticInspector(inspection.Name);
        ShowLifeNotice("Valor de @" + inspection.Name + " atualizado.");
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
        var index = EnsureSemanticCache().Current;   // the saved notes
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
