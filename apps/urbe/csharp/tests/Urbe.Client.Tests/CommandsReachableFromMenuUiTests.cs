using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Urbe.Client;

namespace Urbe.Client.Tests;

/// <summary>
/// The commands (e.g. "Tabela de dados") must be reachable without a keyboard: the Explorer's menu has "Comandos" and it opens the
/// command palette, which lists them. Found on the Linux lab run (Prova A): the item said "notas e comandos" but opened notes only.
/// </summary>
public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task Commands_AreReachableFromTheExplorerMenuWithoutAKeyboard() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var (view, window, _, dir) = await OpenCreateVault();
        try
        {
            Assert.False(view.Search.Palette.IsOpen);
            await PickFromNotesMenu(view, "Comandos", () => Task.CompletedTask);
            Assert.True(view.Search.Palette.IsOpen);
            Assert.False(view.Search.QuickOpen.IsOpen);
            view.Search.Palette.Input.Text = "Tabela";
            await UiWait.UntilAsync(() => view.Search.Palette.RowCount == 1, "the palette lists Tabela de dados");
            window.Close();
            return true;
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }, CancellationToken.None));
}
