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

    private static readonly string SystemCss = Urbe.Core.LegacyCustomizeTheme.FontData.First(f => f.Id == "sistema").Css;

    /// <summary>QA da Mai (#1115, 7664743008): opening a vault applies the saved appearance; the default "Do sistema" must not bring the host's Inter back on Linux.</summary>
    [Fact]
    public async Task OpeningAVault_WithTheSystemFont_KeepsTheEmbeddedInter_AndNoBareHostInter() => Assert.True(await HeadlessUiTests.Session.Dispatch<bool>(async () =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-fontvault-" + Guid.NewGuid().ToString("N"));
        var vault = Path.Combine(dir, "vault");
        Directory.CreateDirectory(vault);
        File.WriteAllText(Path.Combine(vault, "Nota.md"), "# Nota\n\nOlá, açaí.\n");
        var previousState = UrbeApp.LocalStatePath;
        UrbeApp.LocalStatePath = Path.Combine(dir, "app", "notes-state.json");
        try
        {
            var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "app", "sel.json")));
            var window = new Avalonia.Controls.Window { Width = 412, Height = 860, Content = view };
            window.Show();
            await view.OpenVaultAsync();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            var names = UrbeAppearance.UiFontNames.ToArray();
            if (OperatingSystem.IsLinux())
            {
                Assert.Contains(UrbeFonts.Embedded, names);
                Assert.DoesNotContain("Inter", names);                                       // no bare host Inter after the real opening
                Assert.True(Array.IndexOf(names, "Roboto") < Array.IndexOf(names, UrbeFonts.Embedded));   // the order is the saved one
            }
            window.Close();
            return true;
        }
        finally
        {
            UrbeApp.LocalStatePath = previousState;
            try { Directory.Delete(dir, true); } catch (IOException) { }
        }
    }, CancellationToken.None));

    private static string[] Names(string css, bool linux) => [.. UrbeAppearance.FamilyList(css, linux)];

    [Fact]
    public void OnlyTheCanonicalSystemStack_SwapsTheInterToken_OnLinux_AndOnlyThatToken()
    {
        var host = Names(SystemCss, false);
        var swapped = Names(SystemCss, true);
        Assert.Contains("Inter", host);                                   // other hosts: the stack is exactly as saved
        Assert.DoesNotContain(UrbeFonts.Embedded, host);
        Assert.DoesNotContain("Inter", swapped);                          // Linux: no bare host Inter ...
        Assert.Equal(host.Select(n => n == "Inter" ? UrbeFonts.Embedded : n), swapped);   // ... same order, same other families, one token changed
        // control: a font the person chose is never touched, even when it is Inter
        Assert.Equal(["Inter"], Names("\"Inter\"", true));
        Assert.Equal(["Georgia"], Names("Georgia,serif", true));
        var humanist = Urbe.Core.LegacyCustomizeTheme.FontData.First(f => f.Id == "humanista").Css;
        Assert.Equal(Names(humanist, false), Names(humanist, true));
        // a similar but different stack with Inter is a choice, not the system stack
        Assert.Equal(["Roboto", "Inter", "Arial"], Names("Roboto, Inter, Arial", true));
    }
}
