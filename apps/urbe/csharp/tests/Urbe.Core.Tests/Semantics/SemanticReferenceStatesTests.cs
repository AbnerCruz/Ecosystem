using Urbe.Core.Semantics;

namespace Urbe.Core.Tests;

/// <summary>Reference states beyond missing/ambiguous that the notes themselves can show (NUM-R07/R24): trashed, unreadable, stale, cycle.</summary>
public sealed class SemanticReferenceStatesTests
{
    private static SemanticIndex Vault(params (string Id, string Path, string Text)[] notes) =>
        SemanticIndex.Build(notes.Select(n => new SemanticNote(n.Id, n.Path, n.Text)));

    private const string Declaring = "@Heroi = Claudio ^sym-aaaa1111\n";

    [Fact]
    public void AReferenceToANoteInTheTrashIsTrashedNotJustMissing()
    {
        var live = Vault(("c", "Cap.md", "@Heroi chegou.\n"));
        var ctx = new SemanticReferenceContext(null, [new("d", "Pers.md", SemanticUnavailability.Trashed, Declaring)]);
        var info = SemanticReferenceStates.Classify(live, "c", "Heroi", ctx);
        Assert.Equal(SemanticReferenceState.Trashed, info.State);
        Assert.Equal(["d"], info.Related);
        Assert.Contains("lixeira", info.Message);
        Assert.Equal(SemanticReferenceState.Missing, SemanticReferenceStates.Classify(live, "c", "Heroi").State);
        Assert.Equal(SemanticReferenceState.Missing, SemanticReferenceStates.Classify(live, "c", "Outro", ctx).State);
        var diag = Assert.Single(SemanticReferenceStates.DiagnosticsOf(live, "c", ctx));
        Assert.Equal(SemanticDiagnosticCode.Trashed, diag.Code);
        Assert.Equal(SemanticInspectionState.Trashed, SemanticInspector.InspectName(live, "c", "Heroi", ctx).State);
    }

    [Fact]
    public void RestoringTheTrashedNoteResolvesAgain()
    {
        var restored = Vault(("c", "Cap.md", "@Heroi chegou.\n"), ("d", "Pers.md", Declaring));
        var ctx = new SemanticReferenceContext(null, []);
        Assert.Equal(SemanticReferenceState.Resolved, SemanticReferenceStates.Classify(restored, "c", "Heroi", ctx).State);
        Assert.Empty(SemanticReferenceStates.DiagnosticsOf(restored, "c", ctx));
    }

    [Fact]
    public void AReferenceToAnUnreadableNoteIsUnreadableOnlyWhenItWasKnownToDeclareTheName()
    {
        var before = Vault(("c", "Cap.md", "@Heroi chegou.\n"), ("d", "Pers.md", Declaring));
        var now = before.Without("d");
        var ctx = new SemanticReferenceContext(before, [new("d", "Pers.md", SemanticUnavailability.Unreadable)]);
        var info = SemanticReferenceStates.Classify(now, "c", "Heroi", ctx);
        Assert.Equal(SemanticReferenceState.Unreadable, info.State);
        Assert.Contains("Pers.md", info.Message);
        // never known: stays plainly missing; no previous index: nothing to say
        Assert.Equal(SemanticReferenceState.Missing, SemanticReferenceStates.Classify(now, "c", "Fantasma", ctx).State);
        Assert.Equal(SemanticReferenceState.Missing, SemanticReferenceStates.Classify(now, "c", "Heroi", new(null, ctx.Unavailable)).State);
        Assert.Equal(SemanticInspectionState.Unreadable, SemanticInspector.InspectName(now, "c", "Heroi", ctx).State);
    }

    [Fact]
    public void ANameRenamedOutsideTheTransactionLeavesTheOldUseStaleAndPointsToTheNewName()
    {
        var before = Vault(("c", "Cap.md", "@Heroi chegou.\n"), ("d", "Pers.md", Declaring));
        var now = before.With(new SemanticNote("d", "Pers.md", "@Protagonista = Claudio ^sym-aaaa1111\n"));
        var ctx = new SemanticReferenceContext(before, []);
        var info = SemanticReferenceStates.Classify(now, "c", "Heroi", ctx);
        Assert.Equal(SemanticReferenceState.Stale, info.State);
        Assert.Equal("Protagonista", info.Related[1]);
        Assert.Equal(SemanticDiagnosticCode.Stale, Assert.Single(SemanticReferenceStates.DiagnosticsOf(now, "c", ctx)).Code);
        Assert.Equal(SemanticInspectionState.Stale, SemanticInspector.InspectName(now, "c", "Heroi", ctx).State);
        // the renamed declaration itself is fine
        Assert.Equal(SemanticReferenceState.Resolved, SemanticReferenceStates.Classify(now, "c", "Protagonista", ctx).State);
    }

    [Fact]
    public void ADeletedDeclarationIsNotStale()
    {
        var before = Vault(("c", "Cap.md", "@Heroi chegou.\n"), ("d", "Pers.md", Declaring));
        var now = before.Without("d");
        Assert.Equal(SemanticReferenceState.Missing, SemanticReferenceStates.Classify(now, "c", "Heroi", new(before, [])).State);
    }

    [Fact]
    public void ACycleIsReportedAsCycleThroughTheSameClassifier()
    {
        var i = Vault(("a", "A.md", "@X = @Y ^sym-aaaa0001\n@Y = @X ^sym-aaaa0002\n"), ("c", "C.md", "@X\n"));
        var info = SemanticReferenceStates.Classify(i, "c", "X");
        Assert.Equal(SemanticReferenceState.Cycle, info.State);
        Assert.Contains("@X", info.Message);
    }

    [Fact]
    public void TheChangeFeedRemembersTheIndexBeforeTheLastChange()
    {
        var feed = new SemanticChangeFeed();
        var a = Vault(("d", "Pers.md", Declaring));
        var b = a.With(new SemanticNote("d", "Pers.md", "@Outro = Claudio ^sym-aaaa1111\n"));
        Assert.Null(feed.Before);
        feed.Advance(a);
        Assert.Null(feed.Before);
        feed.Advance(b);
        Assert.Same(a, feed.Before);
        feed.Advance(b);
        Assert.Same(a, feed.Before);
    }
}
