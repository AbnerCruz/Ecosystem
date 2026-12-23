using Urbe.Core;

namespace Urbe.Core.Tests;

/// <summary>F4 (ECO-1107 lab): a link that leads to no note, or to more than one, is diagnosed per note, not dropped silently.</summary>
public sealed class BrokenLinksTests
{
    private static (DocumentStore Store, KnowledgeIndex Index) Vault(params (string Path, string Content)[] notes)
    {
        var store = new DocumentStore();
        foreach (var (path, content) in notes) store.Upsert(new DocumentInput { Path = path, Content = content });
        return (store, new KnowledgeIndex(store));
    }

    [Fact]
    public void AWikiLinkToANoteThatDoesNotExistIsMissing_AndOneThatExistsIsNot()
    {
        var (_, index) = Vault(("A.md", "vai para [[B]] e para [[Fantasma]]\nlinha 2 com [[B|apelido]] e [[Fantasma#Seção]]"), ("B.md", "b"));
        var broken = Assert.Single(index.Unresolved("A.md"));
        Assert.Equal(BrokenLinkKind.Wiki, broken.Kind);
        Assert.Equal("Fantasma", broken.Target);
        Assert.Equal(BrokenLinkReason.Missing, broken.Reason);
        Assert.Equal(1, broken.Line);
        Assert.Equal("[[Fantasma]]", broken.Written);
        Assert.DoesNotContain(index.Links("A.md"), d => d.Path == "Fantasma.md");
    }

    [Fact]
    public void ANameMoreThanOneNoteAnswersToIsAmbiguousAndNamesTheCandidates_AFullPathIsNot()
    {
        var (_, index) = Vault(("Ref.md", "[[Ideias]] e [[Pessoal/Ideias]]"), ("Pessoal/Ideias.md", "p"), ("Trabalho/Ideias.md", "t"));
        var broken = Assert.Single(index.Unresolved("Ref.md"));
        Assert.Equal(BrokenLinkReason.Ambiguous, broken.Reason);
        Assert.Equal("Ideias", broken.Target);
        Assert.Equal(["Pessoal/Ideias.md", "Trabalho/Ideias.md"], broken.Candidates);
        Assert.Contains("Pessoal/Ideias.md", broken.Describe());
    }

    [Fact]
    public void MarkdownLinksToMissingNotesAreDiagnosed_RelativeToTheNoteThenToTheRoot_AndAddressesAnchorsFilesAndCodeAreNot()
    {
        var text = string.Join('\n',
            "[existe](Irma.md) [relativa](../Raiz.md) [da raiz](Pasta/Irma.md) [acento](Nota%20com%20espa%C3%A7o.md)",
            "[perdida](Sumiu.md) [pasta](Pasta/Sumiu.md#trecho) [web](https://x.org/a.md) [ancora](#topo) ![img](foto.png) [pdf](a.pdf)",
            "`[em codigo](Codigo.md)`",
            "```",
            "[bloco](Bloco.md)",
            "```",
            "[ref]: Referencia.md");
        var (_, index) = Vault(("Pasta/N.md", text), ("Pasta/Irma.md", "i"), ("Raiz.md", "r"), ("Pasta/Nota com espaço.md", "e"));
        var broken = index.Unresolved("Pasta/N.md");
        Assert.All(broken, b => Assert.Equal(BrokenLinkKind.Markdown, b.Kind));
        Assert.Equal(["Sumiu.md", "Pasta/Sumiu.md", "Referencia.md"], broken.Select(b => b.Target));
        Assert.Equal([2, 2, 7], broken.Select(b => b.Line));
    }

    [Fact]
    public void LinksInsideCodeAndToOtherFilesAreNotJudged_AndLinesStayTrueAfterCode()
    {
        var (_, index) = Vault(("A.md", "`[[NoCodigo]]`\n```\n[[NoBloco]]\n```\n![[foto.png]] [[manual.pdf]] [[Dr. Silva]]"));
        var broken = Assert.Single(index.Unresolved("A.md"));
        Assert.Equal("Dr. Silva", broken.Target);
        Assert.Equal(5, broken.Line);
    }

    [Fact]
    public void ALinkBecomesResolvedWhenTheNoteIsCreated_AndNothingIsReportedForAnUnknownNote()
    {
        var (store, index) = Vault(("A.md", "[[B]]"));
        Assert.Single(index.Unresolved("A.md"));
        store.Upsert(new DocumentInput { Path = "B.md", Content = "b" });
        Assert.Empty(index.Unresolved("A.md"));
        Assert.Empty(index.Unresolved("Nao-existe.md"));
    }

    [Fact]
    public void AnAliasResolvesALink_ButNeverBeatsATitle()
    {
        var (_, index) = Vault(("A.md", "[[Apelido]] [[Titulo]]"), ("B.md", "---\naliases: [Apelido, Titulo]\n---\nb"), ("Titulo.md", "t"));
        Assert.Empty(index.Unresolved("A.md"));
    }
}
