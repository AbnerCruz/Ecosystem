using Urbe.Core.Data;

namespace Urbe.Core.Tests.Data;

/// <summary>P21 (#1113): a publication reads a variable used inside a ```dados block as its value; the note keeps the variable.</summary>
public sealed class DataBlockVariablesInPublicationTests
{
    private const string Decl = "# Regras\n\n@Limite = 10 ^sym-aaaa1111\n";
    private const string Use = "# Gastos\n\n@Limite é o corte.\n\n```dados\nfonte: gastos.csv\nfiltrar valor > @Limite\n```\n\nFim @Limite.\n";

    [Fact]
    public void ThePublicationSeesTheValueInsideTheDataBlock_AndTheNoteKeepsTheVariable()
    {
        var store = new DocumentStore();
        store.Upsert(new DocumentInput { Path = "Regras.md", Content = Decl });
        var use = store.Upsert(new DocumentInput { Path = "Gastos.md", Content = Use });
        using var catalog = new PublicationSourceCatalog(store);

        var markdown = catalog.Read(new PublicationSourceReference(use.Id))!.Markdown;

        Assert.Contains("filtrar valor > 10", markdown);
        Assert.Contains("10 é o corte.", markdown);
        Assert.Equal(Use, store.Get(use.Id)!.Content);
        var result = DataBlock.Run("fonte: gastos.csv\nfiltrar valor > 10", p => "item,valor\nA,5\nB,50\n");
        Assert.Single(result.Table.Rows);
    }

    [Fact]
    public void AnUndeclaredVariableInTheBlock_StaysAsWritten_SoTheBlockSaysWhatIsWrong()
    {
        var store = new DocumentStore();
        var use = store.Upsert(new DocumentInput { Path = "Gastos.md", Content = "```dados\nfonte: g.csv\nfiltrar valor > @Fantasma\n```\n" });
        using var catalog = new PublicationSourceCatalog(store);
        Assert.Contains("@Fantasma", catalog.Read(new PublicationSourceReference(use.Id))!.Markdown);
    }
}
