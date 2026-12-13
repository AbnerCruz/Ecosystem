using Avalonia;
using Avalonia.Media;
using Urbe.Client;

namespace Urbe.Desktop;

/// <summary>The Inter that ships with the desktop head: on Linux it is the default family, whatever the host fonts are (Prova E).</summary>
public static class DesktopFonts
{
    public static AppBuilder UseUrbeFonts(this AppBuilder builder)
    {
        if (!OperatingSystem.IsLinux()) return builder;
        UrbeFonts.Enable();
        return builder.WithInterFont().With(new FontManagerOptions { DefaultFamilyName = UrbeFonts.Embedded });
    }
}
