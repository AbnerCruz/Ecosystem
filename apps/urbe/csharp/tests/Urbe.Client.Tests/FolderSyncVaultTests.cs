using System.Text;
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Sync;
using Urbe.Core.Tests.Sync;

namespace Urbe.Client.Tests;

/// <summary>
/// Slice 2 of note sync: the engine on REAL folder vaults. Two temp folders, the same <see cref="InMemorySyncAuthority"/>:
/// create / edit / rename / delete / conflict travel from one vault to the other with the same ids, a remote delete goes to
/// the trash, and the 1.8.4 city files are never touched. A <see cref="Device"/> does what MainView does around a write
/// (verified storage write, library update, record), then the host's Reconcile records it for the engine.
/// </summary>
public sealed class FolderSyncVaultTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("urbe-sync-").FullName;
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private const string Mapa = "{\"v\":4,\"notas\":{\"Antiga.md\":{\"id\":\"doc_antiga\"}}}";
    private const string Mundo = "{\"mundo\":true}";

    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    private sealed class Device
    {
        public required string Root;
        public required FolderVaultStorage Storage;
        public required NoteLibrary Library;
        public LegacyTrash Trash = new();
        public NoteSyncHost? Host;

        public static async Task<Device> OpenAsync(string root, string selection, bool syncOn, ISyncAuthority? authority)
        {
            Directory.CreateDirectory(Path.Combine(root, ".urbe"));
            var storage = new FolderVaultStorage(_ => Task.FromResult<string?>(root), selection);
            var snapshot = await storage.PickAsync(Token) ?? throw new InvalidOperationException();
            string? Text(string path) => snapshot.Files.FirstOrDefault(f => string.Equals(f.Key, path, StringComparison.OrdinalIgnoreCase)).Value is { } f
                ? Encoding.UTF8.GetString(f.Bytes.Span).TrimStart('﻿') : null;
            var notes = snapshot.Documents.Where(d => d.Text is not null).ToList();
            var known = NoteLibrary.Ids(notes.Select(n => n.Path), Text(NoteLibrary.Path), snapshot.MapJson);
            var library = NoteLibrary.Open(notes.Select(n => (n.Path, n.Text!, known[n.Path] ?? DocumentModel.CreateDocumentId())).ToList(),
                Text(NoteLibrary.Path), snapshot.MapJson, null, await storage.ListFolderPathsAsync());
            var device = new Device { Root = root, Storage = storage, Library = library, Trash = LegacyTrash.Read(Text(LegacyTrash.Path), null, out _) };
            if (syncOn) NoteSyncSettings.Set(storage.OpenSyncStorage()!, true);
            device.Host = NoteSyncHost.TryOpen(storage, library, () => device.Trash, authority);
            return device;
        }

        private Task Record() => Storage.SaveNotesRecordAsync(Library.Serialize(), Token);

        public async Task CreateAsync(string path, string content)
        {
            await Storage.CreateTextFileAsync(path, content, Token);
            Library.AddNote(path, content, 1_000);
            await Record();
            Host?.Reconcile();
        }

        public async Task EditAsync(string path, string content)
        {
            await Storage.SaveExistingTextFileAsync(path, content, Token);
            Library.Edited(path, content, 2_000);
            await Record();
            Host?.Reconcile();
        }

        public async Task RenameAsync(string from, string to)
        {
            await Storage.MoveTextFileAsync(from, to, Token);
            NoteLibrary.MoveDocument(Library.Store, Library.Store.Get(from)!, to);
            await Record();
            Host?.Reconcile();
        }

        public async Task DeleteAsync(string path)
        {
            var doc = Library.Store.Get(path)!;
            await Storage.TrashTextFileAsync(path, Trash.ExportWith(doc, 3_000), Token);
            Trash.Trash(Library.Store, doc.Id, 3_000);
            await Record();
            Host?.Reconcile();
        }

        public (SyncPushSummary Push, SyncPullSummary? Pull) Sync() { Host!.Reconcile(); return Host.Engine.Sync(); }
        public string Id(string path) => Library.Store.Get(path)!.Id;
        public string Disk(string path) => File.ReadAllText(Path.Combine(Root, path));
        public bool Has(string path) => File.Exists(Path.Combine(Root, path));
        public IEnumerable<string> Notes() => Directory.GetFiles(Root, "*.md", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Root, f).Replace('\\', '/')).Order();
    }

    private async Task<(Device A, Device B, InMemorySyncAuthority Remote)> TwoAsync()
    {
        var remote = new InMemorySyncAuthority();
        var a = Path.Combine(_dir, "A"); var b = Path.Combine(_dir, "B");
        foreach (var root in new[] { a, b })
        {
            Directory.CreateDirectory(Path.Combine(root, ".urbe"));
            File.WriteAllText(Path.Combine(root, ".urbe", "mapa.json"), Mapa);
            File.WriteAllText(Path.Combine(root, ".urbe", "mundo.json"), Mundo);
        }
        return (await Device.OpenAsync(a, Path.Combine(_dir, "selA.json"), true, remote), await Device.OpenAsync(b, Path.Combine(_dir, "selB.json"), true, remote), remote);
    }

    [Fact]
    public async Task CreateEditRenameDelete_RoundTripBetweenTwoRealVaults_WithTheSameIds()
    {
        var (a, b, remote) = await TwoAsync();

        await a.CreateAsync("Ideias.md", "# Ideias\nprimeira");
        await a.CreateAsync("Pasta/Fundo.md", "no fundo");
        a.Sync(); b.Sync();
        Assert.Equal(["Ideias.md", "Pasta/Fundo.md"], b.Notes());
        Assert.Equal("# Ideias\nprimeira", b.Disk("Ideias.md"));
        Assert.Equal(a.Id("Ideias.md"), b.Id("Ideias.md"));
        Assert.Equal(a.Id("Pasta/Fundo.md"), b.Id("Pasta/Fundo.md"));
        Assert.Contains("Pasta", b.Library.Folders);
        // B's record (the one authority of ids) holds the same ids on disk, so a restart keeps them
        var reopened = await Device.OpenAsync(b.Root, Path.Combine(_dir, "selB2.json"), false, null);
        Assert.Equal(a.Id("Ideias.md"), reopened.Id("Ideias.md"));

        await a.EditAsync("Ideias.md", "# Ideias\neditada");
        a.Sync(); b.Sync();
        Assert.Equal("# Ideias\neditada", b.Disk("Ideias.md"));

        await b.RenameAsync("Ideias.md", "Ideias novas.md");
        var id = b.Id("Ideias novas.md");
        b.Sync(); a.Sync();
        Assert.True(a.Has("Ideias novas.md"));
        Assert.False(a.Has("Ideias.md"));
        Assert.Equal(id, a.Id("Ideias novas.md"));
        Assert.Equal("# Ideias\neditada", a.Disk("Ideias novas.md"));
        // a case-only rename keeps the note (same id, no duplicate)
        await a.RenameAsync("Ideias novas.md", "ideias novas.md");
        a.Sync(); b.Sync();
        Assert.Equal(id, b.Id("ideias novas.md"));
        Assert.Equal(2, b.Notes().Count());

        await a.DeleteAsync("Pasta/Fundo.md");
        a.Sync(); b.Sync();
        Assert.False(b.Has("Pasta/Fundo.md"));
        Assert.Equal(1, remote.LiveNotes);

        // nothing else moves: running again changes nothing
        var before = remote.Revisions;
        a.Sync(); b.Sync();
        Assert.Equal(before, remote.Revisions);
        // the 1.8.4 city files are byte for byte what they were
        foreach (var d in new[] { a, b })
        {
            Assert.Equal(Mapa, File.ReadAllText(Path.Combine(d.Root, ".urbe", "mapa.json")));
            Assert.Equal(Mundo, File.ReadAllText(Path.Combine(d.Root, ".urbe", "mundo.json")));
        }
    }

    [Fact]
    public async Task ARemoteDelete_GoesToTheTrash_NotAHardDelete_AndIsIdempotent()
    {
        var (a, b, _) = await TwoAsync();
        await a.CreateAsync("Plano.md", "texto que importa");
        a.Sync(); b.Sync();
        var id = b.Id("Plano.md");
        await a.DeleteAsync("Plano.md");
        a.Sync(); b.Sync();

        Assert.False(b.Has("Plano.md"));
        var trashFile = Path.Combine(b.Root, ".urbe", "trash.v2.json");
        Assert.True(File.Exists(trashFile));
        var trash = LegacyTrash.Read(File.ReadAllText(trashFile), null, out var readOnly);
        Assert.False(readOnly);
        var item = Assert.Single(trash.Items);
        Assert.Equal(id, (string?)item["document"]!["id"]);
        Assert.Equal("texto que importa", (string?)item["document"]!["content"]);
        Assert.Null(b.Library.Store.Get(id));
        // asking again (a replayed delta) changes nothing
        b.Host!.Vault.Remove(id);
        Assert.Single(LegacyTrash.Read(File.ReadAllText(trashFile), null, out _).Items);
    }

    [Fact]
    public async Task AConflict_KeepsBothTexts_TheCopyIsRegisteredInTheLibrary_AndReachesTheOtherVault()
    {
        var (a, b, _) = await TwoAsync();
        await a.CreateAsync("Disputa.md", "base");
        a.Sync(); b.Sync();

        await a.EditAsync("Disputa.md", "versão de A");
        await b.EditAsync("Disputa.md", "versão de B");
        a.Sync();
        var (push, _) = b.Sync();
        Assert.Equal(1, push.Conflicts);

        // B now holds the winner under the note and its own text in a visible copy with an id of the library
        Assert.Equal("versão de A", b.Disk("Disputa.md"));
        var copy = Assert.Single(b.Notes(), n => n.Contains("(conflito "));
        Assert.Equal("versão de B", b.Disk(copy));
        Assert.NotNull(b.Library.Store.Get(copy));
        Assert.Contains(copy, b.Library.Serialize());
        // the copy syncs as a new note
        b.Sync(); a.Sync();
        Assert.True(a.Has(copy));
        Assert.Equal(b.Id(copy), a.Id(copy));
        Assert.Equal("versão de B", a.Disk(copy));
    }

    [Fact]
    public async Task AnEditMadeOutsideTheApp_IsKeptAsACopy_WhenTheRemoteVersionArrives()
    {
        var (a, b, _) = await TwoAsync();
        await a.CreateAsync("Fora.md", "base");
        a.Sync(); b.Sync();
        // another app rewrites the file in B (the storage's baseline is now stale) and A edits too
        File.WriteAllText(Path.Combine(b.Root, "Fora.md"), "editada por outro app");
        await a.EditAsync("Fora.md", "versão remota");
        a.Sync();
        b.Sync();

        Assert.Equal("versão remota", b.Disk("Fora.md"));
        var copy = Assert.Single(b.Notes(), n => n.Contains("(conflito "));
        Assert.Equal("editada por outro app", b.Disk(copy));
    }

    [Fact]
    public async Task SyncOff_IsTheDefault_NoEngineNoFilesNoChange()
    {
        var root = Path.Combine(_dir, "Solo");
        Directory.CreateDirectory(root);
        File.WriteAllText(Path.Combine(root, "Nota.md"), "oi");
        var d = await Device.OpenAsync(root, Path.Combine(_dir, "selS.json"), false, null);
        Assert.Null(d.Host);
        var before = Snapshot(root);

        await d.CreateAsync("Outra.md", "x");
        await d.EditAsync("Outra.md", "y");
        await d.RenameAsync("Outra.md", "Renomeada.md");
        await d.DeleteAsync("Renomeada.md");

        Assert.False(Directory.Exists(Path.Combine(root, ".urbe", "sync")));
        Assert.False(File.Exists(Path.Combine(root, ".urbe", "sync.json")));
        // the only files that appeared are the ones the app writes anyway (record, trash, identity), never a sync file
        var after = Snapshot(root);
        Assert.DoesNotContain(after.Keys, k => k.Contains("sync", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(before["Nota.md"], after["Nota.md"]);
    }

    [Fact]
    public async Task TurningSyncOn_IsPersistedPerVault_AndTurningItOffStopsTheHost()
    {
        var root = Path.Combine(_dir, "Opt");
        var d = await Device.OpenAsync(root, Path.Combine(_dir, "selO.json"), false, null);
        var sync = d.Storage.OpenSyncStorage()!;
        Assert.False(NoteSyncSettings.IsEnabled(sync));
        NoteSyncSettings.Set(sync, true);
        Assert.NotNull(NoteSyncHost.TryOpen(d.Storage, d.Library, () => d.Trash));
        NoteSyncSettings.Set(sync, false);
        Assert.Null(NoteSyncHost.TryOpen(d.Storage, d.Library, () => d.Trash));
        File.WriteAllText(Path.Combine(root, ".urbe", "sync", "settings.json"), "{ lixo");
        Assert.False(NoteSyncSettings.IsEnabled(sync));
    }

    [Fact]
    public async Task TheSyncFolder_IsNotVaultContent_SoWritingItNeverTripsTheVaultGuard()
    {
        var (a, _, _) = await TwoAsync();
        await a.CreateAsync("Nota.md", "um");
        a.Sync(); // writes .urbe/sync/journal.json behind the storage's back
        Assert.True(File.Exists(Path.Combine(a.Root, ".urbe", "sync", "journal.json")));
        await a.EditAsync("Nota.md", "dois");
        var all = await a.Storage.ReadAllFilesAsync(Token);
        Assert.DoesNotContain(all, f => f.Path.StartsWith(".urbe/sync/", StringComparison.Ordinal));
        // a write that verifies the whole vault still works
        await a.Storage.CreateBinaryFileAsync("imagem.png", [1, 2, 3], Token);
    }

    [Fact]
    public async Task AStaleBaseline_IsReloadedAndTheWriteRetriedOnce_ButAChangedTargetIsNotOverwritten()
    {
        var (a, b, _) = await TwoAsync();
        await a.CreateAsync("Alvo.md", "base");
        a.Sync(); b.Sync();
        // an unrelated file appears outside: the storage's baseline is stale, the guard fires, the retry succeeds
        File.WriteAllText(Path.Combine(b.Root, "Fora.md"), "x");
        b.Host!.Vault.Put(new SyncLocalNote(b.Id("Alvo.md"), "Alvo.md", "nova"));
        Assert.Equal("nova", b.Disk("Alvo.md"));
        Assert.Equal("x", b.Disk("Fora.md"));
    }

    private static Dictionary<string, string> Snapshot(string root) =>
        Directory.GetFiles(root, "*", SearchOption.AllDirectories).ToDictionary(f => Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText);
}
