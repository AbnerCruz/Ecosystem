using Urbe.Core.Calculus;
using Urbe.Core.Semantics;

namespace Urbe.Core.Tests;

/// <summary>Numa Dynamic: ```calculo blocks reading semantic @Nome numbers (ADR-0056 + CST-206). Read-only, no new write path.</summary>
public sealed class SemanticCalcTests
{
    private static SemanticIndex Vault(params (string Id, string Path, string Text)[] notes) =>
        SemanticIndex.Build(notes.Select(n => new SemanticNote(n.Id, n.Path, n.Text)));

    private const string Decl = "@Preco = 12,5 ^sym-pppp0001\n@Qtd = 4 ^sym-qqqq0002\n@Nome = Claudio ^sym-nnnn0003\n";
    private const string Calc = "# Conta\n\n```calculo\ntotal = @Preco * @Qtd\ntotal + 1\n```\n";

    private static string Read(SemanticIndex i, string id) => SemanticText.ForReading(i, id, i.Note(id)!.Text);

    private static IReadOnlyList<CalcLine> Run(SemanticIndex i, string id)
    {
        var text = Read(i, id);
        var start = text.IndexOf("```calculo\n", StringComparison.Ordinal) + "```calculo\n".Length;
        return Calculator.Run(text[start..text.IndexOf("\n```", start, StringComparison.Ordinal)]);
    }

    [Theory]
    [InlineData("12", "12")]
    [InlineData("12,5", "12.5")]
    [InlineData("-3.25", "-3.25")]
    [InlineData("1.000,50", "1000.50")]
    [InlineData("1,000.50", "1000.50")]
    [InlineData("1.000.000", "1000000")]
    [InlineData(" +7 ", "7")]
    [InlineData(",5", "0.5")]
    public void NumbersAreReadInPortugueseOrInvariantNotation(string written, string canonical)
    {
        Assert.True(SemanticCalc.TryNumber(written, out var n));
        Assert.Equal(canonical, n);
    }

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("10%")]
    [InlineData("3 kg")]
    [InlineData("1e5")]
    [InlineData("1.2.3,4,5x")]
    public void NonNumbersAreRefused(string written) => Assert.False(SemanticCalc.TryNumber(written, out _));

    [Fact]
    public void ACalcBlockReadsTheNumbersOfDeclarations()
    {
        var i = Vault(("d", "Dados.md", Decl), ("c", "Conta.md", Calc));
        var lines = Run(i, "c");
        Assert.All(lines, l => Assert.True(l.Ok, l.Error));
        Assert.Equal("total = 50", lines[0].Result);
        Assert.Equal("51", lines[1].Result);
    }

    [Fact]
    public void TheNoteKeepsItsReferences_ReadingOnlyShowsTheNumber()
    {
        var i = Vault(("d", "Dados.md", Decl), ("c", "Conta.md", Calc));
        Assert.Contains("@Preco * @Qtd", i.Note("c")!.Text);
        Assert.Contains("total = 12.5 * 4", Read(i, "c"));
        Assert.DoesNotContain("@Preco", Read(i, "c"));
    }

    [Fact]
    public void ANegativeValueKeepsItsPrecedence()
    {
        var i = Vault(("d", "D.md", "@T = -3 ^sym-tttt0001\n"), ("c", "C.md", "```calculo\n@T^2\n```\n"));
        Assert.Equal("9", Run(i, "c")[0].Result);
    }

    [Fact]
    public void AValueThatIsAnotherReferenceIsFollowed()
    {
        var i = Vault(("d", "D.md", "@A = 2 ^sym-aaaa0001\n@B = @A ^sym-bbbb0002\n"), ("c", "C.md", "```calculo\n@B * 5\n```\n"));
        Assert.Equal("10", Run(i, "c")[0].Result);
    }

    [Fact]
    public void AMissingNameIsADiagnosticAndAnErrorLine_NeverAZero()
    {
        var i = Vault(("c", "C.md", "```calculo\nx = @Fantasma + 1\n2 + 2\n```\n"));
        var d = Assert.Single(i.DiagnosticsOf("c"), x => x.Code == SemanticDiagnosticCode.Missing);
        Assert.Equal("Fantasma", d.Name);
        Assert.Equal(2, d.Line);
        var lines = Run(i, "c");
        Assert.False(lines[0].Ok);
        Assert.Contains("@Fantasma", lines[0].Error);
        Assert.Equal("4", lines[1].Result);   // the other lines still run
    }

    [Fact]
    public void ATextValueIsNotNumericAndSaysWhich()
    {
        var i = Vault(("d", "Dados.md", Decl), ("c", "C.md", "```calculo\n@Nome * 2\n```\n"));
        var d = Assert.Single(i.DiagnosticsOf("c"), x => x.Code == SemanticDiagnosticCode.CalcNotNumeric);
        Assert.Contains("Claudio", d.Message);
        Assert.False(Run(i, "c")[0].Ok);
    }

    [Fact]
    public void AmbiguousDeclarationsAreADiagnostic()
    {
        var i = Vault(("d1", "A.md", "@X = 1 ^sym-xxxx0001\n"), ("d2", "B.md", "@X = 2 ^sym-xxxx0002\n"), ("c", "C.md", "```calculo\n@X + 1\n```\n"));
        Assert.Contains(i.DiagnosticsOf("c"), x => x.Code == SemanticDiagnosticCode.Ambiguous && x.Name == "X");
        Assert.False(Run(i, "c")[0].Ok);
    }

    [Fact]
    public void ACycleInTheValueIsADiagnosticNotACrash()
    {
        var i = Vault(("d", "D.md", "@A = @B ^sym-aaaa0001\n@B = @A ^sym-bbbb0002\n"), ("c", "C.md", "```calculo\n@A + 1\n```\n"));
        var d = Assert.Single(i.DiagnosticsOf("c"), x => x.Code == SemanticDiagnosticCode.BrokenValue);
        Assert.Contains("ciclo", d.Message);
        var r = SemanticInspector.InspectName(i, "c", "A");
        Assert.NotEmpty(r.CycleChain);
        Assert.False(Run(i, "c")[0].Ok);
    }

    [Fact]
    public void ADeclarationLineInsideACalcBlockIsNotADeclaration()
    {
        var i = Vault(("c", "C.md", "```calculo\n@y = 3\n```\n"));
        Assert.Empty(i.Symbols);
    }

    [Fact]
    public void CommentsAndOtherFencesAreNotUses()
    {
        var i = Vault(("d", "D.md", "@A = 1 ^sym-aaaa0001\n"), ("c", "C.md", "```calculo\n// @A aqui\n# @A\n```\n\n```js\n@A\n```\n"));
        Assert.Empty(i.CalcBlocksOf("c"));
        Assert.Empty(SemanticGraph.Build(i).ConsumersOf("d/sym-aaaa0001"));
    }

    [Fact]
    public void TheDependencyIsInTheGraph_AndChangingTheValueInvalidatesTheBlockAndItsNote()
    {
        var before = Vault(("d", "Dados.md", Decl), ("c", "Conta.md", Calc), ("o", "Outra.md", "# x\n\n```calculo\n2 + 2\n```\n"));
        var graph = SemanticGraph.Build(before);
        var consumer = Assert.Single(graph.ConsumersOf("d/sym-pppp0001"));
        Assert.Equal("c", consumer.NoteId);
        Assert.Equal("c#calculo:3", consumer.CalcBlockId);
        Assert.Equal(4, consumer.Line);

        var after = before.With(new SemanticNote("d", "Dados.md", Decl.Replace("12,5", "20")));
        var inv = SemanticGraph.Between(before, after);
        Assert.Contains("c#calculo:3", inv.Blocks);
        Assert.Contains("c", inv.Notes);
        Assert.DoesNotContain("o", inv.Notes);
        Assert.Equal("total = 80", Run(after, "c")[0].Result);
    }

    [Fact]
    public void ChangingAnUnrelatedDeclarationLeavesTheBlockAlone()
    {
        var before = Vault(("d", "Dados.md", Decl), ("c", "Conta.md", Calc));
        var inv = SemanticGraph.Between(before, before.With(new SemanticNote("d", "Dados.md", Decl.Replace("Claudio", "Helena"))));
        Assert.DoesNotContain("c", inv.Notes);
        Assert.Empty(inv.Blocks);
    }

    [Fact]
    public void ANameThatAppearsReachesTheBlocksThatWroteItBefore()
    {
        var before = Vault(("c", "Conta.md", Calc));
        var after = before.With(new SemanticNote("d", "Dados.md", Decl));
        var inv = SemanticGraph.Between(before, after);
        Assert.Contains("c#calculo:3", inv.Blocks);
        Assert.Contains("c", inv.Notes);
    }

    [Fact]
    public void TheInspectorListsCalcConsumersApartFromTheOthers()
    {
        var i = Vault(("d", "Dados.md", Decl), ("c", "Conta.md", Calc + "\nTexto com @Qtd.\n"), ("t", "T.md", "@Preco aqui\n"));
        var r = SemanticInspector.InspectName(i, "d", "Qtd");
        var calc = Assert.Single(r.CalcConsumers);
        Assert.Equal("Conta.md", calc.Path);
        Assert.Equal(1, calc.Block);
        Assert.Equal(4, calc.Line);
        Assert.Contains("@Preco * @Qtd", calc.Excerpt);
        Assert.Single(r.Consumers);                       // the text use, not the block
        Assert.Equal("Conta.md", r.Consumers[0].Path);
        Assert.Empty(SemanticInspector.InspectName(i, "d", "Nome").CalcConsumers);
    }

    [Fact]
    public void TheInspectorListsNamesUsedOnlyInsideACalcBlock()
    {
        var i = Vault(("d", "Dados.md", Decl), ("c", "Conta.md", Calc));
        var names = SemanticInspector.NamesIn(i, "c");
        Assert.Equal(["Preco", "Qtd"], names.Select(n => n.Name));
        var bad = Vault(("d", "Dados.md", Decl), ("c", "C.md", "```calculo\n@Nome + 1\n```\n"));
        Assert.Equal(SemanticInspectionState.Broken, Assert.Single(SemanticInspector.NamesIn(bad, "c")).State);
        var shown = SemanticInspector.InspectName(bad, "c", "Nome");
        Assert.Contains(shown.Diagnostics, d => d.Code == SemanticDiagnosticCode.CalcNotNumeric);
    }

    [Fact]
    public void AMatchingBlockInAFragmentOfTheNoteAlsoReadsTheNumbers()
    {
        var i = Vault(("d", "Dados.md", Decl), ("c", "Conta.md", Calc));
        var part = SemanticText.Render(i, "c", "```calculo\n@Qtd * 2\n```\n", wholeNote: false);
        Assert.Contains("4 * 2", part.Text);
    }

    [Fact]
    public void TheHtmlExportShowsTheComputedResult()
    {
        var i = Vault(("d", "Dados.md", Decl), ("c", "Conta.md", Calc));
        var html = Calculator.RenderHtml(MarkdownEngine.Render(Read(i, "c")));
        Assert.Contains("50", html);
        Assert.DoesNotContain("urbe-calc-error", html);
    }

    [Fact]
    public void ReadingNeverChangesTheSource_AndNoteWithoutCalcIsUntouched()
    {
        var plain = "```calculo\nx = 2\nx * 3\n```\n";
        var i = Vault(("c", "C.md", plain), ("d", "D.md", Decl));
        Assert.Equal(plain, Read(i, "c"));
        Assert.Equal(plain, i.Note("c")!.Text);
    }
}
