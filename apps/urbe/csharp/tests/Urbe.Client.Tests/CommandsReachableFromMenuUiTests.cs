using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Urbe.Client;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task ExplorerMenu_OpensCommandsWithoutKeyboard_AndKeepsNoteSearchSeparate() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var (view, window, _, dir) = await OpenCreateVault();
            try
            {
                Assert.False(view.Search.Palette.IsOpen);
                var commandMenu = view.ShowNotesMenuAsync();
                Dispatcher.UIThread.RunJobs();
                Assert.True(view.Dialogs.GetVisualDescendants()
                    .OfType<TextBlock>().Any(t => t.Text == "Comandos"),
                    "O menu Explorer precisa expor Comandos sem teclado.");
                ClickButtonWithText(view.Dialogs, "Comandos");
                await commandMenu.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.True(view.Search.Palette.IsOpen);
                Assert.False(view.Search.QuickOpen.IsOpen);
                view.Search.Palette.Input.Text = "Backups do vault";
                await UiWait.UntilAsync(() => view.Search.Palette.GetVisualDescendants()
                    .OfType<TextBlock>().Any(t => t.Text == "Backups do vault"),
                    "a paleta exibe um comando disponível");
                view.Search.Palette.Close();

                await PickFromNotesMenu(view, "Buscar notas", () => Task.CompletedTask);
                Assert.True(view.Search.QuickOpen.IsOpen);
                Assert.False(view.Search.Palette.IsOpen);
                return true;
            }
            finally
            {
                window.Close();
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        }, CancellationToken.None));
}
