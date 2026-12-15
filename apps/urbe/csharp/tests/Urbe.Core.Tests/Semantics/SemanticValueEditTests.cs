using Urbe.Core.Semantics;
using Xunit;

namespace Urbe.Core.Tests.Semantics;

public class SemanticValueEditTests
{
    [Theory]
    [InlineData("")]
    [InlineData("\n")]
    [InlineData("\r\n")]
    [InlineData("\r\nTexto seguinte")]
    public void EditsOnlyTheDeclarationAndPreservesAnchorAndReference(string suffix)
    {
        var declaration = new SemanticNote("a", "Pessoa.md", "@PersonagemA = Claudio ^sym-abc" + suffix);
        var consumer = new SemanticNote("b", "História.md", "Olá @PersonagemA\n");
        var index = SemanticIndex.Build([declaration, consumer]);
        var symbol = Assert.Single(index.Symbols);
        var plan = SemanticValueEdit.Plan(index, symbol.Id, "Helena");
        Assert.True(plan.Ok);
        var edit = Assert.Single(plan.Edits);
        Assert.Equal(declaration.Text, edit.Before);
        Assert.Equal("@PersonagemA = Helena ^sym-abc" + suffix, edit.After);
        var updated = index.With(declaration with { Text = edit.After });
        Assert.Equal("Helena", updated.ValueOf(Assert.Single(updated.Symbols)).Text);
        Assert.Equal(symbol.Id, Assert.Single(updated.Symbols).Id);
        Assert.Equal(consumer.Text, updated.Note("b")!.Text);
        Assert.False(plan.StillApplies(_ => edit.After));
        Assert.True(plan.Inverse().StillApplies(_ => edit.After));
    }

    [Theory]
    [InlineData("outro\n@Extra = 1")]
    [InlineData("outro ^sym-injetado")]
    [InlineData("@PersonagemA")]
    public void RefusesMalformedOrCyclicReplacement(string value)
    {
        var index = SemanticIndex.Build([new SemanticNote("a", "Pessoa.md", "@PersonagemA = Claudio")]);
        var plan = SemanticValueEdit.Plan(index, Assert.Single(index.Symbols).Id, value);
        Assert.False(plan.Ok);
        Assert.Empty(plan.Edits);
    }

    [Fact]
    public void RefusesAmbiguousDeclarations()
    {
        var index = SemanticIndex.Build([new SemanticNote("a", "Pessoa.md", "@X = Claudio"),
            new SemanticNote("b", "Outra.md", "@X = Helena")]);
        var plan = SemanticValueEdit.Plan(index, index.Named("X")[0].Id, "outro");
        Assert.False(plan.Ok);
        Assert.Empty(plan.Edits);
    }
}
