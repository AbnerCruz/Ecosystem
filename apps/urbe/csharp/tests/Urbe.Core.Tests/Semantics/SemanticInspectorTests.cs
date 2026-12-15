using Urbe.Core.Semantics;

namespace Urbe.Core.Tests;

/// <summary>Numa semantic Inspector, Core half: what the panel shows for a selected reference or declaration (read-only).</summary>
public sealed class SemanticInspectorTests
{
    private static SemanticIndex Vault(params (string Id, string Path, string Text)[] notes) =>
        SemanticIndex.Build(notes.Select(n => new SemanticNote(n.Id, n.Path, n.Text)));

    [Fact]
    public void ADeclarationShowsIdentityValueDeclaringNoteAndConsumers()
    {
        var i = Vault(("d", "Pers.md", "# P\n\n@Heroi = Claudio ^sym-aaaa1111\n"), ("c", "Cap.md", "# C\n\n@Heroi chegou.\n\nE @Heroi riu.\n"));
        var r = SemanticInspector.InspectName(i, "d", "Heroi");
        Assert.Equal(SemanticInspectionState.Resolved, r.State);
        Assert.Equal("d/sym-aaaa1111", r.Identity);
        Assert.True(r.Anchored);
        Assert.Equal("Claudio", r.Value);
        Assert.Equal("Pers.md", r.DeclaringPath);
        Assert.Equal("d", r.DeclaringNoteId);
        Assert.Equal(2, r.Consumers.Count);
        Assert.All(r.Consumers, c => Assert.Equal("Cap.md", c.Path));
        Assert.Equal([3, 5], r.Consumers.Select(c => c.Line));
        Assert.Contains("@Heroi chegou.", r.Consumers[0].Excerpt);
        Assert.Empty(r.Diagnostics);
    }

    [Fact]
    public void AReferenceInAnotherNoteInspectsTheSameDeclaration()
    {
        var i = Vault(("d", "Pers.md", "@Heroi = Claudio ^sym-aaaa1111\n"), ("c", "Cap.md", "@Heroi\n"));
        var r = SemanticInspector.InspectName(i, "c", "Heroi");
        Assert.Equal("d/sym-aaaa1111", r.Identity);
        Assert.Single(r.Consumers);
    }

    [Fact]
    public void MissingReferenceHasNoIdentityAndSaysWhy()
    {
        var i = Vault(("c", "Cap.md", "@Fantasma\n"));
        var r = SemanticInspector.InspectName(i, "c", "Fantasma");
        Assert.Equal(SemanticInspectionState.Missing, r.State);
        Assert.Null(r.Identity);
        Assert.Contains(r.Diagnostics, d => d.Code == SemanticDiagnosticCode.Missing);
    }

    [Fact]
    public void AmbiguousReferenceListsTheCandidates()
    {
        var i = Vault(("a", "A.md", "@D = 1 ^sym-aaaa0001\n"), ("b", "B.md", "@D = 2 ^sym-bbbb0001\n"), ("u", "U.md", "@D\n"));
        var r = SemanticInspector.InspectName(i, "u", "D");
        Assert.Equal(SemanticInspectionState.Ambiguous, r.State);
        Assert.Equal(["A.md", "B.md"], r.Candidates.Select(c => c.Path).OrderBy(p => p));
        Assert.Contains(r.Diagnostics, d => d.Code == SemanticDiagnosticCode.Ambiguous);
    }

    [Fact]
    public void ACycleIsShownWithItsChain_AndAProvisionalIdentityIsSaid()
    {
        var i = Vault(("n", "C.md", "@X = @Y ^sym-xxxx0001\n@Y = @X\n"));
        var r = SemanticInspector.InspectName(i, "n", "X");
        Assert.Null(r.Value);
        Assert.Contains(r.Diagnostics, d => d.Code == SemanticDiagnosticCode.Cycle);
        Assert.NotEmpty(r.CycleChain);
        var y = SemanticInspector.InspectName(i, "n", "Y");
        Assert.False(y.Anchored);
        Assert.Equal("n/~Y", y.Identity);
        Assert.Contains(y.Diagnostics, d => d.Code == SemanticDiagnosticCode.Cycle);
    }

    [Fact]
    public void ADeclarationShowsWhatItDependsOn_AndConsumersViaOtherDeclarations()
    {
        var i = Vault(("d", "D.md", "@A = x ^sym-aaaa0001\n@B = @A y ^sym-bbbb0002\n"), ("u", "U.md", "@B\n"));
        var b = SemanticInspector.InspectName(i, "d", "B");
        Assert.Equal("x y", b.Value);
        Assert.Equal(["A"], b.DependsOn);
        var a = SemanticInspector.InspectName(i, "d", "A");
        Assert.Contains(a.Consumers, c => c.ViaName == "B");
        Assert.Equal(["B"], a.DependentNames);
    }

    [Fact]
    public void NamesOfANoteListsItsDeclarationsAndUsesInOrderWithTheirState()
    {
        var i = Vault(("d", "D.md", "@A = 1 ^sym-aaaa0001\n\n@A e @Nada e @A\n"));
        var names = SemanticInspector.NamesIn(i, "d");
        Assert.Equal(["A", "Nada"], names.Select(n => n.Name));
        Assert.Equal([SemanticInspectionState.Resolved, SemanticInspectionState.Missing], names.Select(n => n.State));
        Assert.True(names[0].Declares);
    }

    [Fact]
    public void InspectingNeverWrites()
    {
        var i = Vault(("d", "D.md", "@A = 1 ^sym-aaaa0001\n"));
        _ = SemanticInspector.InspectName(i, "d", "A");
        Assert.Equal("@A = 1 ^sym-aaaa0001\n", i.Note("d")!.Text);
    }
}
