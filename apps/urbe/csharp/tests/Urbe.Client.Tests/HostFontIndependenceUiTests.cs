using Avalonia;
using Avalonia.Media;
using Urbe.Client;

namespace Urbe.Client.Tests;

/// <summary>
/// Prova E (Linux): the package aborted in the first layout (<c>Could not create glyphTypeface … Inter … DemiBold</c>, or
/// "Default font family name can't be null") under a Fontconfig profile whose default sans-serif had no usable face. The app must
/// not depend on the host: the embedded Inter is the default family and carries every weight the interface asks for.
/// Real startup under hostile Fontconfig profiles is recorded in docs/proposals/numa-1107-lab/platforms/PROVA-E-LINUX-FONTES.md.
/// </summary>
public sealed class HostFontIndependenceUiTests
{
    [Fact]
    public async Task TheEmbeddedInterIsTheDefaultFamilyAndHasEveryWeightTheUiUses() => Assert.True(await HeadlessUiTests.Session.Dispatch<bool>(() =>
    {
        var fallback = FontManager.Current.DefaultFontFamily;
        Assert.Equal("Inter", fallback.Name);
        foreach (var weight in new[] { FontWeight.Normal, FontWeight.Medium, FontWeight.SemiBold, FontWeight.Bold })
        {
            var ok = FontManager.Current.TryGetGlyphTypeface(new Typeface(UrbeFonts.Embedded, FontStyle.Normal, weight), out var face);
            Assert.True(ok && face is not null, $"the embedded Inter must resolve at weight {weight}");
        }
        return Task.FromResult(true);
    }, CancellationToken.None));

    [Fact]
    public void TheUiFontCarriesTheEmbeddedInterInPlaceOfTheHostInter()
    {
        Assert.Contains(UrbeFonts.Embedded, UrbeFonts.UiStack);
        Assert.DoesNotContain(", Inter,", UrbeFonts.UiStack); // a bare "Inter" is the host's file, the one that aborted Linux
        Assert.Equal(new FontFamily(UrbeFonts.UiStack).ToString(), UrbeTheme.UiFont.ToString());
    }
}
