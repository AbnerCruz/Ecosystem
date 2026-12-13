namespace Urbe.Client;

/// <summary>
/// Fonts that do not depend on the host (Linux desktop only). Linux resolves the default family and every weight through Fontconfig, so a
/// profile whose <c>sans-serif</c> has no usable face (or no fonts at all) aborted the app in the first layout (Prova E). The desktop head
/// that ships the Inter package (Avalonia.Fonts.Inter, OFL fonts under an MIT wrapper; notices next to the executable) calls
/// <see cref="Enable"/>; every other head (Android, Windows, macOS) never does, never references the package, and keeps the stack as it was.
/// </summary>
public static class UrbeFonts
{
    public const string Embedded = "avares://Avalonia.Fonts.Inter/Assets#Inter";

    /// <summary>True only when a head that ships the embedded Inter turned it on.</summary>
    public static bool IsEnabled { get; private set; }

    /// <summary>Called once by a head that ships the package, before the first window, after it registered the font collection.</summary>
    public static void Enable() => IsEnabled = true;

    /// <summary>The interface font stack: the host families first; the embedded Inter stands in for the host Inter only when enabled.</summary>
    public static string UiStack => "Segoe UI, Roboto, " + (IsEnabled ? Embedded : "Inter") + ", Helvetica Neue, Arial, sans-serif";
}
