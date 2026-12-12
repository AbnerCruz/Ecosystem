using System.Reflection;
using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using Urbe.Client;

namespace Urbe.Desktop;

public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        WindowsStudyWebView.Register();
        // The vault is a folder of the computer, chosen with the system folder picker and
        // remembered in the app data (never a hidden copy of the notes).
        var selection = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Urbe", "native-vault.json");
        UrbeApp.VaultStorageFactory = () => new FolderVaultStorage(PickFolderAsync, selection);
        UrbeApp.LocalStatePath = Path.Combine(Path.GetDirectoryName(selection)!, "notes-state.json");
        UrbeApp.OpeningNamesPath = Path.Combine(Path.GetDirectoryName(selection)!, "opening-names.json");
        UrbeApp.AssistantFolder = Path.Combine(Path.GetDirectoryName(selection)!, "assistant");
        // Imprimir ou salvar PDF: the page in the browser, which opens its print dialog (the 1.8.4's print frame)
        ContentViewers.Printer = (title, html, _) =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "urbe-print");
            Directory.CreateDirectory(dir);
            var name = string.Concat((string.IsNullOrWhiteSpace(title) ? "pagina" : title).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '-' : c));
            var file = Path.Combine(dir, name + ".html");
            File.WriteAllText(file, html.Replace("</body>", "<script>addEventListener(\"load\",function(){(document.fonts&&document.fonts.ready||Promise.resolve()).then(function(){setTimeout(function(){print()},250)})})</script></body>"));
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(file) { UseShellExecute = true }); }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException or FileNotFoundException)
            {
                // Linux without xdg-open (or no default browser): said with where the file is, never an unhandled crash
                return Task.FromException(new InvalidOperationException("o sistema não abriu o navegador (" + (OperatingSystem.IsLinux() ? "falta o xdg-open ou um navegador padrão" : e.Message) + "). A página foi salva em " + file + "; abra-a no navegador e use Imprimir."));
            }
            return Task.CompletedTask;
        };
        // the offline AI was removed (16/11/2026): the models it downloaded into the app's own data go, to free the space
        try { Directory.Delete(Path.Combine(Path.GetDirectoryName(selection)!, "local-ai"), true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        UrbeApp.DesktopWindowReady = DesktopQuickNote.Install;
        WindowsSpeech.Install();
        if (OperatingSystem.IsWindows())
        {
            // Configurações → Verificar atualização: the zip of the newest direct release (extracted over this one)
            UrbeApp.UpdateAsset = Urbe.Core.AppUpdate.WindowsAsset;
            var version = typeof(Program).Assembly.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];
            UrbeApp.InstalledVersion = Urbe.Core.AppUpdate.Parts(version) is { Major: >= 2 } ? version : null;
        }
        else
        {
            // Linux and macOS have no update file in the releases yet: Configurações says so instead of showing nothing
            UrbeApp.ManualUpdateNote = "Este sistema não se atualiza sozinho: ainda não há um pacote de atualização para ele. Para ter a versão mais nova, baixe-a na página de lançamentos do Numa e instale por cima. Suas notas ficam na pasta do vault e não são tocadas.";
            var version = typeof(Program).Assembly.GetCustomAttribute<System.Reflection.AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];
            UrbeApp.InstalledVersion = Urbe.Core.AppUpdate.Parts(version) is { Major: >= 2 } ? version : null;
        }
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<UrbeApp>().UsePlatformDetect().UseUrbeFonts();

    private static async Task<string?> PickFolderAsync(CancellationToken cancellationToken)
    {
        if (Application.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } window })
            return null;
        var folders = await window.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Escolha a pasta do vault",
            AllowMultiple = false
        });
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }
}
