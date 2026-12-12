using Avalonia.Controls;
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Sync;

namespace Urbe.Client.Tests;

public sealed partial class HeadlessUiTests
{
    private static async Task<(MainView View, Window Window)> OpenSyncVaultAsync(string vault, string dir)
    {
        var view = new MainView(new FolderVaultStorage(_ => Task.FromResult<string?>(vault), Path.Combine(dir, "app", "sel.json")));
        var window = new Window { Width = 412, Height = 860, Content = view };
        window.Show();
        await view.OpenVaultAsync();
        await Settle(window, view);
        return (view, window);
    }

    /// <summary>Sync is opt-in: a vault that never turned it on gets no engine, no journal and no sync folder, whatever the person does.</summary>
    [Fact]
    public async Task NoteSync_IsOffByDefault_AndTheHostCreatesNothing() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-syncoff-" + Guid.NewGuid().ToString("N"));
        var vault = WorkspaceVault(dir);
        try
        {
            var (view, window) = await OpenSyncVaultAsync(vault, dir);
            Assert.Null(view.NoteSync);
            var note = await view.CreateNoteAsync(null, "Nova.md", open: false);
            await view.RenameNoteAsync(note!.Path, "Outra.md");
            Assert.False(Directory.Exists(Path.Combine(vault, ".urbe", "sync")));
            window.Close();
            return true;
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }, CancellationToken.None));

    /// <summary>With sync on, the host's save/rename/delete paths reach the engine's journal (offline, durable), and nothing else changes.</summary>
    [Fact]
    public async Task NoteSync_WhenOn_RecordsCreateRenameAndDeleteFromTheHostPaths() => Assert.True(await Session.Dispatch<bool>(async () =>
    {
        var dir = Path.Combine(Path.GetTempPath(), "urbe-syncon-" + Guid.NewGuid().ToString("N"));
        var vault = WorkspaceVault(dir);
        Directory.CreateDirectory(Path.Combine(vault, ".urbe", "sync"));
        File.WriteAllText(Path.Combine(vault, ".urbe", "sync", "settings.json"), "{\"version\":1,\"enabled\":true}");
        try
        {
            var (view, window) = await OpenSyncVaultAsync(vault, dir);
            var sync = Assert.IsType<NoteSyncHost>(view.NoteSync);
            var opened = sync.Engine.Operations.Count; // the notes the vault already had are recorded once
            Assert.True(opened >= 7);

            var note = await view.CreateNoteAsync(null, "Sincronizada.md", open: false);
            var id = view.Library!.Store.Get(note!.Path)!.Id;
            Assert.Equal(opened + 1, sync.Engine.Operations.Count);
            await view.RenameNoteAsync(note.Path, "Renomeada.md");
            var op = Assert.Single(sync.Engine.Operations, o => o.NoteId == id);
            Assert.Equal("Renomeada.md", op.Path); // an unsent create takes the new path
            Assert.True(await view.DeleteNoteAsync("Renomeada.md", confirmed: true));
            Assert.DoesNotContain(sync.Engine.Operations, o => o.NoteId == id); // created and deleted before any push: never existed for the authority

            // reopening keeps the journal: the same operations, not recorded twice
            var again = sync.Engine.Operations.Count;
            window.Close();
            var (view2, window2) = await OpenSyncVaultAsync(vault, dir);
            Assert.Equal(again, view2.NoteSync!.Engine.Operations.Count);
            window2.Close();
            return true;
        }
        finally { try { Directory.Delete(dir, true); } catch (IOException) { } }
    }, CancellationToken.None));
}
