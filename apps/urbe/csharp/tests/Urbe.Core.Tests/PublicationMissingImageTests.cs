namespace Urbe.Core.Tests;

/// <summary>Q6: a publication names the vault images it cannot embed, so export can stop instead of shipping a hole.</summary>
public sealed class PublicationMissingImageTests
{
    [Fact]
    public void AMissingVaultImageIsListed()
    {
        var html = MarkdownEngine.Render("![[foto.png]]\n\n![[sumiu.png]]", (_, _) => "");
        Assert.Equal(["sumiu.png"], PublicationAssets.MissingImages(html, p => p == "foto.png" ? [1, 2, 3] : null));
    }

    [Fact]
    public void PresentImagesAreNotListed()
    {
        var html = MarkdownEngine.Render("![[foto.png]]", (_, _) => "");
        Assert.Empty(PublicationAssets.MissingImages(html, _ => [1]));
    }
}
