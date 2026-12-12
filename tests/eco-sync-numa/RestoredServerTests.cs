using System.Net;
using System.Text;
using Microsoft.Data.Sqlite;
using Urbe.Client;
using Urbe.Core;
using Urbe.Core.Assistant;
using Urbe.Core.Sync;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// Prova C: the real Numa note client (folder vault, journal, NoteSyncCoordinator, HttpSyncAuthority) against the real eco-sync server
/// whose database was restored from a backup taken BEFORE the client's last sync (the runbook's restore; the server side of that
/// is in ProvaCBackupContentRestoreTests and the HTTP-only part in ProvaCRecoveryTests, not repeated here). Synthetic notes, loopback,
/// lab token, no new reset or semantics: this records what the shipped client does today.
///
/// Verified (no loss, nothing silently overwritten): the local text, the pending queue and a conflict copy are kept and shown.
/// Gaps (named, pinned by the Gap_* tests so a future change must update them on purpose; the wire contract says a client of a restored server
/// "restarts without a cursor", and Numa has no such step): a pull refused with 400 is shown as "server trouble", a note synced only inside
/// the lost window is never sent again, and once the server's head catches up with the old cursor the client says "Tudo sincronizado" while
/// diverged and skips whatever sits below that cursor.
/// </summary>
public sealed class RestoredServerTests : IAsyncDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("numa-restored-").FullName;
    private readonly List<IAsyncDisposable> _owned = [];
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    public async ValueTask DisposeAsync() { foreach (var o in _owned) await o.DisposeAsync(); try { Directory.Delete(_dir, true); } catch (IOException) { } }
    private sealed class Stopper(NoteSyncCoordinator c) : IAsyncDisposable { public async ValueTask DisposeAsync() => await c.StopAsync(); }

    /// <summary>One Numa vault on disk with its sync worker.</summary>
    private sealed class Device(string root, FolderVaultStorage storage, NoteLibrary library, NoteSyncCoordinator coordinator, NoteSyncHost host)
    {
        public NoteSyncCoordinator Coordinator => coordinator;
        public NoteSyncHost Host => host;
        public async Task WriteAsync(string path, string text, bool create)
        {
            if (create) { await storage.CreateTextFileAsync(path, text, Token); library.AddNote(path, text, 1_000); }
            else { await storage.SaveExistingTextFileAsync(path, text, Token); library.Edited(path, text, 2_000); }
            await storage.SaveNotesRecordAsync(library.Serialize(), Token);
        }
        public async Task<NoteSyncStatus> SyncNowAsync() { coordinator.NotifyChanged(); return await coordinator.SyncNowAsync(); }
        public string Disk(string path) => File.ReadAllText(Path.Combine(root, path));
        public bool Has(string path) => File.Exists(Path.Combine(root, path));
        public string[] Notes() => Directory.GetFiles(root, "*.md", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f).Replace('\\', '/')).Order(StringComparer.Ordinal).ToArray();
    }

    private async Task<Device> OpenAsync(TestHost host, string name)
    {
        var root = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.Combine(root, ".urbe"));
        File.WriteAllText(Path.Combine(root, ".urbe", "mapa.json"), "{\"v\":4,\"notas\":{}}");
        var storage = new FolderVaultStorage(_ => Task.FromResult<string?>(root), Path.Combine(_dir, "sel-" + name + ".json"));
        var snapshot = await storage.PickAsync(Token) ?? throw new InvalidOperationException();
        var library = NoteLibrary.Open([], null, snapshot.MapJson, null, await storage.ListFolderPathsAsync(Token));
        NoteSyncSettings.Set(storage.OpenSyncStorage()!, true);
        var http = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(5) };
        var observed = new ObservedSyncAuthority(new HttpSyncAuthority(http, "space-a", () => TestHost.TokenA));
        var ui = new InlineSyncUiThread(); var trash = new LegacyTrash();
        NoteSyncCoordinator? coordinator = null;
        var noteHost = NoteSyncHost.TryOpen(storage, library, () => trash, observed, NoteSyncCoordinator.Vault(ui, () => coordinator?.NoteVaultChanged()))!;
        coordinator = new NoteSyncCoordinator(noteHost, observed, ui, new NoteSyncOptions
        {
            Debounce = TimeSpan.FromMilliseconds(50), MaxWait = TimeSpan.FromSeconds(1),
            RetryDelays = [TimeSpan.FromMilliseconds(200)], DeferredRetry = TimeSpan.FromMilliseconds(200),
        });
        _owned.Add(new Stopper(coordinator));
        return new Device(root, storage, library, coordinator, noteHost);
    }

    private static void BackupDb(TestHost h, string file)
    {
        using var src = new SqliteConnection($"Data Source={h.DbPath};Mode=ReadOnly;Pooling=False");
        using var dst = new SqliteConnection($"Data Source={file};Pooling=False");
        src.Open(); dst.Open(); src.BackupDatabase(dst);
    }

    private static Task RestoreAsync(TestHost h, string backup) => h.RestartWithAsync(db =>
    {
        File.Copy(backup, db, overwrite: true);
        foreach (var ext in new[] { "-wal", "-shm" }) if (File.Exists(db + ext)) File.Delete(db + ext);   // runbook step 3
    });

    private static async Task<List<(long Seq, string Key, string? Body)>> ServerNotes(TestHost h)
    {
        var (_, page) = await W.Pull(h.Http, TestHost.TokenA, "space-a", "?limit=500&type=" + HttpSyncAuthority.RecordType);
        return page!["deltas"]!.AsArray().Select(d => ((long)d!["seq"]!, (string)d["key"]!, (string?)d["body"])).ToList();
    }

    /// <summary>The device synced 2 notes, the server was backed up, then the device edited one and created another and synced again (lost by the restore).</summary>
    private async Task<(TestHost Host, Device A)> BackedUpThenSyncedMoreThenRestoredAsync()
    {
        var host = await TestHost.StartAsync(); _owned.Add(host);
        var a = await OpenAsync(host, "A");
        await a.WriteAsync("Estudo.md", "v1", true); await a.WriteAsync("Outra.md", "outra", true);
        await a.SyncNowAsync();
        Assert.Equal(2, (await ServerNotes(host)).Count);
        var backup = Path.Combine(host.Dir, "backup.db");
        BackupDb(host, backup);                                            // the backup: before the last sync
        await a.WriteAsync("Estudo.md", "v2 (depois do backup)", false);
        await a.WriteAsync("Terceira.md", "so existe no servidor perdido e aqui", true);
        var last = await a.SyncNowAsync();
        Assert.Equal(NoteSyncPhase.UpToDate, last.Phase);
        Assert.Equal(4, (await ServerNotes(host)).Count);
        await RestoreAsync(host, backup);                                  // the server goes back to 2 operations
        Assert.Equal(2, (await ServerNotes(host)).Count);
        return (host, a);
    }

    [Fact]
    public async Task LocalNotesAndThePendingQueueSurvive_AConflictIsShown_AndTheServerIsNeverOverwrittenSilently()
    {
        var (host, a) = await BackedUpThenSyncedMoreThenRestoredAsync();
        await a.WriteAsync("Estudo.md", "v3 local depois da restauracao", false);   // based on a revision only the lost history had
        await a.WriteAsync("Nova.md", "nova, pendente", true);
        a.Host.Reconcile();   // the host records the two saves as pending operations (the worker does it before each cycle)
        Assert.Equal(2, a.Host.Engine.Operations.Count(o => o.Status == SyncOperationStatus.Pending));

        var status = await a.SyncNowAsync();

        // nothing local was lost and the failure is visible, not an "all synced"
        Assert.Equal(NoteSyncPhase.Conflict, status.Phase);
        Assert.Equal(1, status.Conflicts);
        Assert.Equal("v3 local depois da restauracao", a.Disk("Estudo.md"));
        Assert.Equal("nova, pendente", a.Disk("Nova.md"));
        Assert.Equal("so existe no servidor perdido e aqui", a.Disk("Terceira.md"));
        var copy = Assert.Single(a.Notes(), n => n.StartsWith("Estudo (conflito ", StringComparison.Ordinal));
        Assert.Equal("v3 local depois da restauracao", a.Disk(copy));

        // the server: the pending new note arrived, the conflicting text arrived only as the conflict copy, the canonical note was not overwritten
        var server = await ServerNotes(host);
        Assert.Contains(server, n => n.Key == "Nova.md" && n.Body == "nova, pendente");
        Assert.Contains(server, n => n.Key == copy && n.Body == "v3 local depois da restauracao");
        Assert.Contains(server, n => n.Key == "Estudo.md" && n.Body == "v1");
        Assert.DoesNotContain(server, n => n.Body == "v3 local depois da restauracao" && n.Key == "Estudo.md");
        var conflict = Assert.Single(a.Host.Engine.Operations, o => o.Status == SyncOperationStatus.Conflict);
        Assert.Contains("conflito", conflict.Outcome);
    }

    [Fact]
    public async Task Gap_APullRefusedWithA400_IsShownAsServerTroubleAndRetried_NotAsARestore_AndNothingIsLost()
    {
        var (_, a) = await BackedUpThenSyncedMoreThenRestoredAsync();
        var cursor = a.Host.Engine.Cursor;

        var first = await a.SyncNowAsync();
        var second = await a.SyncNowAsync();

        // visible but misdiagnosed: the person is told it is connection/server trouble (400), forever, and the cursor never moves
        foreach (var s in new[] { first, second })
        {
            Assert.Equal(NoteSyncPhase.Pending, s.Phase);
            Assert.True(s.Offline);
            Assert.Contains("(400)", s.Detail);
        }
        Assert.Equal(cursor, a.Host.Engine.Cursor);
        // and nothing was lost or changed locally
        Assert.Equal(["Estudo.md", "Outra.md", "Terceira.md"], a.Notes());
        Assert.Equal("v2 (depois do backup)", a.Disk("Estudo.md"));
    }

    [Fact]
    public async Task Gap_ANoteSyncedOnlyInTheLostWindow_IsNeverSentAgain_AndOnceTheHeadCatchesUpTheStatusSaysEverythingIsSynced()
    {
        var (host, a) = await BackedUpThenSyncedMoreThenRestoredAsync();
        await a.SyncNowAsync();                                            // refused (400): server trouble
        // the server head grows past the client's old cursor (c1.4) through another writer: 3 more operations
        for (var i = 0; i < 3; i++)
        {
            var (s, _) = await W.Push(host.Http, TestHost.TokenA, "space-a", W.Put("x" + i, "outro-" + i, "de outro aparelho " + i, null, key: "Outro" + i + ".md", type: "other.type", replica: "dev-b"));
            Assert.Equal(HttpStatusCode.OK, s);
        }

        var status = await a.SyncNowAsync();

        // the 400 is gone and the client reports a clean state although it differs from the server
        Assert.Equal(NoteSyncPhase.UpToDate, status.Phase);
        Assert.Equal(0, status.Pending);
        var server = await ServerNotes(host);
        Assert.DoesNotContain(server, n => n.Key == "Terceira.md");        // synced before the restore, lost with it, never sent again
        Assert.Contains(server, n => n.Key == "Estudo.md" && n.Body == "v1");   // the server holds v1...
        Assert.Equal("v2 (depois do backup)", a.Disk("Estudo.md"));        // ...the device holds v2 and calls it synced
        Assert.Equal("so existe no servidor perdido e aqui", a.Disk("Terceira.md"));   // still only here: nothing local was lost
    }

    [Fact]
    public async Task Gap_OperationsOfAnotherDeviceBelowTheOldCursor_AreSkippedSilentlyOnceTheHeadCatchesUp()
    {
        var (host, a) = await BackedUpThenSyncedMoreThenRestoredAsync();
        // another real Numa client (engine + journal, its own replica) writes 3 notes after the restore: server seq 3, 4, 5
        var bStorage = new FolderAssistantStorage(Directory.CreateDirectory(Path.Combine(_dir, "journal-b")).FullName);
        var bVault = new MemoryVault();
        var bHttp = new HttpClient { BaseAddress = host.BaseAddress, Timeout = TimeSpan.FromSeconds(5) };
        var b = new SyncEngine(bStorage, bVault, new HttpSyncAuthority(bHttp, "space-a", () => TestHost.TokenA));
        foreach (var (id, path, text) in new[] { ("doc_b1", "DeB1.md", "b um"), ("doc_b2", "DeB2.md", "b dois"), ("doc_b3", "DeB3.md", "b tres") })
        { bVault.Put(new SyncLocalNote(id, path, text)); b.RecordEdit(id, path, text); }
        var pushed = b.PushPending();
        Assert.Equal(3, pushed.Accepted);
        var seqs = (await ServerNotes(host)).Where(n => n.Key.StartsWith("DeB", StringComparison.Ordinal)).Select(n => n.Seq).Order().ToList();
        Assert.Equal(new List<long> { 3, 4, 5 }, seqs);

        var status = await a.SyncNowAsync();

        Assert.Equal(NoteSyncPhase.UpToDate, status.Phase);
        // A's old cursor was c1.4: B's notes at seq 3 and 4 never reach A, only the one at seq 5 does; A is told nothing
        Assert.False(a.Has("DeB1.md")); Assert.False(a.Has("DeB2.md"));
        Assert.True(a.Has("DeB3.md"));
        Assert.Equal("c1.5", a.Host.Engine.Cursor);
    }

    private sealed class MemoryVault : ISyncVault
    {
        private readonly Dictionary<string, SyncLocalNote> _notes = [];
        public SyncLocalNote? Find(string noteId) => _notes.GetValueOrDefault(noteId);
        public void Put(SyncLocalNote note) => _notes[note.NoteId] = note;
        public void Remove(string noteId) => _notes.Remove(noteId);
    }
}
