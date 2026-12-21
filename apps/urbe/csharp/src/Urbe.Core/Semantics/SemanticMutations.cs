using Urbe.Core.Mutation;

namespace Urbe.Core.Semantics;

/// <summary>What applying a <see cref="SemanticPlan"/> through the mutation path did.</summary>
public sealed record SemanticApplyResult(bool Ok, IReadOnlyList<string> Written, string? Message, bool RolledBack)
{
    public static SemanticApplyResult Done(IEnumerable<string> written) => new(true, [.. written], null, false);
}

/// <summary>
/// Writes semantic plans (rename, anchoring) through <see cref="NoteMutationService"/> — the verified path with history,
/// protected authorship and the revision guard (ADR-0056, MUTATION.md). Nothing here touches the disk itself, and nothing
/// is written while reading: only a caller that asks for a change gets one.
/// </summary>
public static class SemanticMutations
{
    /// <summary>
    /// Applies every edit of the plan, each as an update that expects the exact text the plan was made from. Every note is
    /// checked first, so a stale or sealed note refuses the whole plan before anything is written; when a write still fails
    /// midway, the notes already written are put back (verified) and the result says so.
    /// </summary>
    public static async Task<SemanticApplyResult> ApplyAsync(NoteMutationService mutations, SemanticPlan plan, MutationActor actor, Func<string, string?> currentText)
    {
        ArgumentNullException.ThrowIfNull(mutations);
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(actor);
        if (!plan.Ok) return new SemanticApplyResult(false, [], plan.Message, false);
        foreach (var e in plan.Edits)
            if (!string.Equals(currentText(e.Path), e.Before, StringComparison.Ordinal))
                return new SemanticApplyResult(false, [], "“" + e.Path + "” mudou ou tem selo de autoria; nada foi alterado. Salve a nota, tire o selo ou tente de novo.", false);
        var written = new List<SemanticNoteEdit>();
        foreach (var e in plan.Edits)
        {
            try
            {
                await mutations.ApplyAsync(new NoteMutation(e.Path, e.After, actor, MutationMode.Update, NoteRevision.Of(e.Before)));
                written.Add(e);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                var back = true;
                // the failing note itself may have reached the disk before the failure (e.g. persisting the history): put it back too
                if (currentText(e.Path) is { } now && string.Equals(now, e.After, StringComparison.Ordinal)) written.Add(e);
                foreach (var done in Enumerable.Reverse(written))
                {
                    try { await mutations.ApplyAsync(new NoteMutation(done.Path, done.Before, actor, MutationMode.Update, NoteRevision.Of(done.After))); }
                    catch (Exception) { back = false; }
                }
                return new SemanticApplyResult(false, [], "Não foi possível alterar “" + e.Path + "”: " + error.Message +
                    (written.Count == 0 ? "" : back ? " As outras notas voltaram ao que eram." : " Algumas notas já alteradas não puderam voltar; use as versões anteriores."), written.Count > 0 && back);
            }
        }
        return SemanticApplyResult.Done(written.Select(w => w.Path));
    }

    /// <summary>Renames a declared name across notes (plan + verified writes). The plan is returned for undo (<see cref="SemanticPlan.Inverse"/>).</summary>
    public static async Task<(SemanticApplyResult Result, SemanticPlan Plan)> RenameAsync(NoteMutationService mutations, SemanticIndex index, string symbolId,
        string newName, MutationActor actor, Func<string, string?> currentText, Func<string>? newAnchor = null)
    {
        var plan = SemanticRename.Plan(index, symbolId, newName, newAnchor);
        return (await ApplyAsync(mutations, plan, actor, currentText), plan);
    }

    /// <summary>
    /// Gives the declarations of a saved note their <c>^sym-</c> marker, as one verified update (history entry, event). Returns
    /// false, writing nothing, when there is nothing to anchor, the note is not what <paramref name="text"/> says, or the write
    /// is refused (the identity stays provisional; the next save tries again).
    /// </summary>
    public static async Task<bool> AnchorAsync(NoteMutationService mutations, string path, string text, MutationActor actor, Func<string>? newId = null)
    {
        ArgumentNullException.ThrowIfNull(mutations);
        if (!ArtifactModel.IsNote(path) || !SemanticSyntax.MayContain(text)) return false;
        string anchored;
        try { anchored = SemanticAnchors.Ensure(AiAuthorship.Strip(text), newId); }
        catch (InvalidOperationException) { return false; }
        // a note with AI seals is left as it is: the markers are added to the text without seals only
        if (!string.Equals(AiAuthorship.Strip(text), text, StringComparison.Ordinal) || anchored == text) return false;
        try
        {
            await mutations.ApplyAsync(new NoteMutation(path, anchored, actor, MutationMode.Update, NoteRevision.Of(text)));
            return true;
        }
        catch (Exception error) when (error is NoteMutationException or IOException) { return false; }
    }
}
