using Urbe.Core.Semantics;

namespace Urbe.Core.Tests;

/// <summary>The feed that turns each new index into what changed since the last one (SemanticGraph.Between), for the reading view, Conexões and the Inspector.</summary>
public sealed class SemanticChangeFeedTests
{
    private const string Decl = "@A = Claudio ^sym-aaaa0001\n@B = Valdória ^sym-bbbb0002\n";

    private static SemanticIndex Vault(string decl) => SemanticIndex.Build(
    [
        new SemanticNote("d", "Decl.md", decl),
        new SemanticNote("n1", "UsaA.md", "# I\n\n@A chegou.\n"),
        new SemanticNote("n3", "UsaB.md", "# III\n\n@B ao fundo.\n"),
        new SemanticNote("n4", "Nada.md", "# IV\n\nsem referências\n")
    ]);

    [Fact]
    public void TheFirstIndexAndAnUnchangedOneInvalidateNothing()
    {
        var feed = new SemanticChangeFeed();
        var index = Vault(Decl);
        Assert.Empty(feed.Advance(index).Notes);
        Assert.Empty(feed.Advance(index).Notes);
        Assert.Empty(feed.Advance(Vault(Decl)).Notes);   // a rebuilt but equal index
    }

    [Fact]
    public void ChangingAValueReachesOnlyTheDeclarerAndItsDependents()
    {
        var feed = new SemanticChangeFeed();
        feed.Advance(Vault(Decl));
        var inv = feed.Advance(Vault(Decl.Replace("Claudio", "Helena")));
        Assert.Equal(["d", "n1"], inv.Notes.OrderBy(n => n));
        Assert.DoesNotContain("n3", inv.Notes);
        Assert.DoesNotContain("n4", inv.Notes);
        // the next step starts from the new index
        Assert.Empty(feed.Advance(Vault(Decl.Replace("Claudio", "Helena"))).Notes);
    }
}
