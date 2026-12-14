using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Urbe.Client;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    [Fact]
    public async Task ExplorerMenu_OpensCommandsWithoutKeyboard_AndKeepsNoteSearchSeparate() =>
        Assert.True(await Session.Dispatch<bool>(async () =>
        {
            var (view, window, vault, dir) = await OpenCreateVault();
            try
            {
                var note = Path.Combine(vault, "Comece.md");
                var before = File.ReadAllBytes(note);
                var folder = Path.Combine(vault, ".urbe", "backup", "sintetico");
                Directory.CreateDirectory(folder);
                var manifest = Path.Combine(folder, "manifest.json");
                const string backupManifest = "{\"at\":\"2026-12-14T00:00:00Z\",\"files\":[]}";
                File.WriteAllText(manifest, backupManifest);

                view.ShowNotes();
                await Settle(window, view);

                Assert.False(view.Search.Palette.IsOpen);
                // Use the Explorer's actual header button, identified by its accessible name.
                ClickButtonWithText(view.Explorer, "Mais opções");
                await UntilDialogSays(view, "Comandos");
                ClickButtonWithText(view.Dialogs, "Comandos");
                await Settle(window, view);
                Assert.True(view.Search.Palette.IsOpen);
                Assert.False(view.Search.QuickOpen.IsOpen);
                view.Search.Palette.Input.Text = "Backups do vault";
                await Settle(window, view);

                var command = Assert.Single(view.Search.Palette.GetVisualDescendants().OfType<TextBlock>(),
                    t => t.Text == "Backups do vault");
                var at = Centre(command, window);
                window.MouseDown(at, MouseButton.Left);
                window.MouseUp(at, MouseButton.Left);
                await UntilDialogSays(view, "Backups do vault");
                await UntilDialogSays(view, "Backup · 0 arquivo(s)");
                Assert.False(view.Search.Palette.IsOpen);
                ClickButtonWithText(view.Dialogs, "Fechar");
                await Settle(window, view);
                Assert.False(view.Dialogs.IsOpen);
                Assert.Equal(before, File.ReadAllBytes(note));
                Assert.Equal(backupManifest, File.ReadAllText(manifest));
                Assert.Single(Directory.GetDirectories(Path.GetDirectoryName(folder)!));

                ClickButtonWithText(view.Explorer, "Mais opções");
                await UntilDialogSays(view, "Buscar notas");
                ClickButtonWithText(view.Dialogs, "Buscar notas");
                await Settle(window, view);
                Assert.True(view.Search.QuickOpen.IsOpen);
                Assert.False(view.Search.Palette.IsOpen);
                return true;
            }
            finally
            {
                view.Dialogs.Cancel();
                window.Close();
                try { Directory.Delete(dir, true); } catch (IOException) { }
            }
        }, CancellationToken.None));
}
