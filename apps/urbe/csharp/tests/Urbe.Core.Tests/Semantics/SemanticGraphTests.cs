using Urbe.Core.Semantics;

namespace Urbe.Core.Tests;

/// <summary>Numa semantic Inspector, Core half (dossier 09 §9 #3 and the reactive-graph row): declaration -> consumers, selective invalidation, cycles.</summary>
public sealed class SemanticGraphTests
{
    private static SemanticIndex Vault(params (string Id, string Path, string Text)[] notes) =>
        SemanticIndex.Build(notes.Select(n => new SemanticNote(n.Id, n.Path, n.Text)));

    private const string Decl = "@A = Claudio ^sym-aaaa0001\n@B = Valdória ^sym-bbbb0002\n@C = @A de @B ^sym-cccc0003\n@Solo = só ^sym-ssss0004\n";

    private static SemanticIndex Base() => Vault(
        ("d", "Decl.md", Decl),
        ("n1", "UsaA.md", "# I\n\n@A chegou.\n"),
        ("n2", "UsaC.md", "# II\n\n@C voltou.\n"),
        ("n3", "UsaB.md", "# III\n\n@B ao fundo.\n"),
        ("n4", "Nada.md", "# IV\n\nsem referências\n"),
        ("n5", "UsaSolo.md", "# V\n\n@Solo\n"));

    [Fact]
    public void ConsumersAreTheNotesAndTheDeclarationsThatUseADeclaration()
    {
        var g = SemanticGraph.Build(Base());
        var a = "d/sym-aaaa0001";
        Assert.Equal(["d/sym-cccc0003"], g.DirectDependentSymbols(a));
        var uses = g.ConsumersOf(a);
        Assert.Contains(uses, u => u.NoteId == "n1" && u.Line == 3 && u.ViaSymbolId is null);
        Assert.Contains(uses, u => u.NoteId == "d" && u.ViaSymbolId == "d/sym-cccc0003");
    }

    [Fact]
    public void ChangingAValueInvalidatesOnlyItsTransitiveDependents()
    {
        var before = Base();
        var after = before.With(new SemanticNote("d", "Decl.md", Decl.Replace("Claudio", "Helena")));
        var inv = SemanticGraph.Between(before, after);
        Assert.Equal(["d/sym-aaaa0001", "d/sym-cccc0003"], inv.Symbols.OrderBy(s => s));
        Assert.Equal(["d", "n1", "n2"], inv.Notes.OrderBy(s => s));   // n3 uses only @B, n4 nothing, n5 only @Solo
        Assert.DoesNotContain("n3", inv.Notes);
        Assert.DoesNotContain("n5", inv.Notes);
    }

    [Fact]
    public void TheInvalidationCoversEveryNoteWhoseReadingReallyChanged_AndNoNoteThatCouldNotChange()
    {
        var before = Base();
        var after = before.With(new SemanticNote("d", "Decl.md", Decl.Replace("Valdória", "Ravena")));
        var inv = SemanticGraph.Between(before, after);
        string Read(SemanticIndex i, string id) => SemanticText.ForReading(i, id, i.Note(id)!.Text);
        var reallyChanged = before.Notes.Select(n => n.NoteId).Where(id => Read(before, id) != Read(after, id)).ToHashSet();
        Assert.True(reallyChanged.IsSubsetOf(inv.Notes), "invalidation must be sound");
        Assert.Equal(["n2", "n3"], reallyChanged.OrderBy(s => s));
        Assert.Equal(reallyChanged.Concat(["d"]).OrderBy(s => s), inv.Notes.OrderBy(s => s));
    }

    [Fact]
    public void ANoteThatDoesNotChangeTheValueInvalidatesNothing()
    {
        var before = Base();
        var after = before.With(new SemanticNote("n4", "Nada.md", "# IV\n\noutro texto\n"));
        var inv = SemanticGraph.Between(before, after);
        Assert.Empty(inv.Symbols);
        Assert.Empty(inv.Notes);
    }

    [Fact]
    public void ATextOnlyEditOfAConsumerInvalidatesNothingElse()
    {
        var before = Base();
        var after = before.With(new SemanticNote("n1", "UsaA.md", "# I\n\n@A partiu.\n"));
        Assert.Empty(SemanticGraph.Between(before, after).Symbols);
    }

    [Fact]
    public void ADeclarationThatAppearsReachesTheUsesThatWereMissing()
    {
        var before = Vault(("n1", "U.md", "@Novo e @Outro\n"), ("n2", "O.md", "@Outro = x ^sym-oooo0001\n"));
        var after = before.With(new SemanticNote("n3", "N.md", "@Novo = 1 ^sym-nnnn0001\n"));
        var inv = SemanticGraph.Between(before, after);
        Assert.Contains("n1", inv.Notes);
        Assert.Contains("n3", inv.Notes);
        Assert.DoesNotContain("n2", inv.Notes);
    }

    [Fact]
    public void ARenameOnlyInvalidatesTheOldAndNewNamesConsumers()
    {
        var before = Base();
        var after = before.With(new SemanticNote("d", "Decl.md", Decl.Replace("@Solo =", "@Unico =")));
        var inv = SemanticGraph.Between(before, after);
        Assert.Contains("n5", inv.Notes);
        Assert.DoesNotContain("n1", inv.Notes);
        Assert.DoesNotContain("n3", inv.Notes);
    }

    [Fact]
    public void CyclesAreDetectedDirectAndIndirectAndTerminate()
    {
        var i = Vault(("n", "C.md", "@X = @Y ^sym-xxxx0001\n@Y = @Z ^sym-yyyy0002\n@Z = @X ^sym-zzzz0003\n@S = @S ^sym-ssss0004\n@Ok = 1 ^sym-oooo0005\n"),
            ("u", "U.md", "@X\n"));
        var g = SemanticGraph.Build(i);
        var cycles = g.Cycles;
        Assert.Equal(2, cycles.Count);
        Assert.Contains(cycles, c => c.OrderBy(s => s).SequenceEqual(["n/sym-xxxx0001", "n/sym-yyyy0002", "n/sym-zzzz0003"]));
        Assert.Contains(cycles, c => c.SequenceEqual(["n/sym-ssss0004"]));
        Assert.True(g.InCycle("n/sym-yyyy0002"));
        Assert.False(g.InCycle("n/sym-oooo0005"));
        // invalidation walks a cycle once
        var inv = g.Invalidate(["n/sym-xxxx0001"]);
        Assert.Equal(["n/sym-xxxx0001", "n/sym-yyyy0002", "n/sym-zzzz0003"], inv.Symbols.OrderBy(s => s));
        Assert.Contains("u", inv.Notes);
    }

    [Fact]
    public void AmbiguousAndMissingNamesCreateNoEdges()
    {
        var i = Vault(("a", "A.md", "@D = 1 ^sym-aaaa0001\n"), ("b", "B.md", "@D = 2 ^sym-bbbb0001\n"), ("u", "U.md", "@D e @Nada\n"));
        var g = SemanticGraph.Build(i);
        Assert.Empty(g.ConsumersOf("a/sym-aaaa0001"));
        Assert.Empty(g.ConsumersOf("b/sym-bbbb0001"));
    }
}
