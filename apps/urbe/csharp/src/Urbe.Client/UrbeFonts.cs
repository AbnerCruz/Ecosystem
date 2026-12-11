using Avalonia;
using Avalonia.Media;

namespace Urbe.Client;

/// <summary>
/// Fonts that do not depend on the host. Linux resolves the default family and every weight through Fontconfig, so a profile
/// whose <c>sans-serif</c> has no usable face (or no fonts at all) aborted the app in the first layout (Prova E). The Inter that
/// ships with the app (Avalonia.Fonts.Inter, OFL) is the default family and the family of <see cref="UrbeTheme.UiFont"/> that stands in for the host Inter.
/// </summary>
public static class UrbeFonts
{
    public const string Embedded = "avares://Avalonia.Fonts.Inter/Assets#Inter";

    /// <summary>The interface font stack: the host families first, the embedded Inter where the host Inter used to be.</summary>
    public const string UiStack = "Segoe UI, Roboto, " + Embedded + ", Helvetica Neue, Arial, sans-serif";

    /// <summary>Makes the embedded Inter the default family of the app, whatever the host fonts are.</summary>
    public static AppBuilder UseUrbeFonts(this AppBuilder builder) => builder.WithInterFont().With(new FontManagerOptions { DefaultFamilyName = Embedded });
}
