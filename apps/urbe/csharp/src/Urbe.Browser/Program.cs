using System.Runtime.InteropServices.JavaScript;
using Avalonia;
using Avalonia.Browser;
using Urbe.Client;

namespace Urbe.Browser;

internal static partial class Program
{
    private static async Task Main()
    {
        await JSHost.ImportAsync(BrowserVaultInterop.Module, "./numa-vault.js");
        UrbeApp.VaultStorageFactory = static () => new BrowserVaultStorage();
        await AppBuilder.Configure<UrbeApp>().StartBrowserAppAsync("out");
    }
}
