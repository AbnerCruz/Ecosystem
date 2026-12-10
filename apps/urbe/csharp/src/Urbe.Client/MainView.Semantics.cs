using Urbe.Core;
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
        Editor.Surface.SemanticReading = block => CurrentSemantics() is { } s ? SemanticText.Render(s.Index, s.NoteId, block, wholeNote: false).Text : block;
    }

    /// <summary>The diagnostics of the open note, for the Conexões panel.</summary>
    internal IReadOnlyList<SemanticDiagnostic> SemanticDiagnosticsOfOpenNote() =>
        CurrentSemantics() is { } s ? s.Index.DiagnosticsOf(s.NoteId).Where(d => d.Severity != SemanticSeverity.Info).ToList() : [];
}
