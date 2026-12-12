using Urbe.Core.Sync;
using static Ecosystem.Sync.Tests.RestoreDetectionProofTests;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// Second half of the isolated proof: once a restore is detected (generation changed), what may a client do WITHOUT resending everything and
/// WITHOUT resurrecting deletions? Test-only prototype over the journal's public API (SyncJournal.Open/Commit, SyncOperation) and the real
/// engine and server; no production code is changed and nothing here is a behaviour of the product today.
///
/// The prototype, in four steps: (1) keep the journal as it is (pending operations, conflict operations and conflict copies untouched);
/// (2) read the server's current state from the start (an idempotent pull); (3) compare it with what the journal says is synced and queue only
/// the differences: a live note the server lost is recreated, a note the server holds in another revision goes through the ordinary conflict path
/// (a visible copy, never an overwrite), a note deleted here that the server holds alive gets its deletion asserted again; (4) drop the cursor so
/// the next pull starts from the beginning of the restored history. Seq numbers of the lost history are never trusted.
/// </summary>
public sealed class RestoreReconcilePrototypeTests : IAsyncDisposable
{
    private readonly List<IAsyncDisposable> _owned = [];
    private readonly List<string> _dirs = [];
    public async ValueTask DisposeAsync() { foreach (var o in _owned) await o.DisposeAsync(); foreach (var d in _dirs) try { Directory.Delete(d, true); } catch (IOException) { } }

    private sealed record World(Rig Rig, Client A, Client Other, int NotesBefore);

    /// <summary>
    /// A synced estudo, outra and lixo; a conflict on outra (kept as a copy); backup; then A deleted lixo, edited estudo and created terceira and
    /// synced; the server was restored from the backup, the generation replaced, others wrote until the head passed A's old cursor; A edited outra offline.
    /// </summary>
    private async Task<World> BuildAsync()
    {
        var rig = await NewRigAsync(_owned, _dirs);
        var a = rig.NewClient("A"); var other = rig.NewClient("other");
        a.Write("doc_estudo", "Estudo.md", "v1"); a.Write("doc_outra", "Outra.md", "outra"); a.Write("doc_lixo", "Lixo.md", "para apagar");
        a.SyncOk(); other.SyncOk();
        other.Write("doc_outra", "Outra.md", "outra, pelo outro aparelho"); other.SyncOk();
        a.Write("doc_outra", "Outra.md", "outra, minha edicao concorrente");
        var conflictSync = a.Engine.Sync();                                   // conflict: A keeps its text as a visible copy
        Assert.Equal(1, conflictSync.Push.Conflicts);
        a.RecordedGeneration = a.Proxy.LastSeen;
        var backup = Path.Combine(rig.Host.Dir, "backup.db"); BackupDb(rig.Host, backup);

        a.Vault.Remove("doc_lixo"); a.Engine.RecordDelete("doc_lixo");
        a.Write("doc_estudo", "Estudo.md", "v2");
        a.Write("doc_terceira", "Terceira.md", "so no historico perdido");
        a.SyncOk();

        await RestoreDb(rig.Host, backup);
        rig.Generation = "gen-" + Guid.NewGuid().ToString("N")[..8];
        for (var i = 0; i < 6; i++) other.Write("doc_o" + i, "Outro" + i + ".md", "de outro " + i);
        other.SyncOk();                                                       // the head is past A's cursor: no 400 any more
        a.Write("doc_outra", "Outra.md", "outra editada offline depois da restauracao");   // pending, never sent
        return new World(rig, a, other, a.Vault.Notes.Count);
    }

    private static Dictionary<string, (string Revision, string Path, bool Deleted)> ServerView(ISyncAuthority authority)
    {
        var view = new Dictionary<string, (string, string, bool)>(); string? cursor = null;
        while (true)
        {
            var page = authority.Pull(cursor, 100);
            foreach (var d in page.Deltas.OrderBy(d => d.Seq)) view[d.NoteId] = (d.Revision, d.Path, d.Deleted);
            cursor = page.NextCursor;
            if (!page.HasMore) return view;
        }
    }

    /// <summary>The prototype. Returns what it queued, by kind. The engine must be re-opened afterwards (the journal file changed under it).</summary>
    private static (List<string> Missing, List<string> Diverged, List<string> DeletionsToAssert) Reconcile(Client a)
    {
        var server = ServerView(a.Authority);
        var journal = SyncJournal.Open(a.Storage);
        var draft = journal.State.Clone();
        var missing = new List<string>(); var diverged = new List<string>(); var deletions = new List<string>();
        foreach (var (id, known) in journal.State.Notes.OrderBy(n => n.Key, StringComparer.Ordinal))
        {
            if (draft.Ops.Any(o => o.NoteId == id && o.Status == SyncOperationStatus.Pending)) continue;   // already queued: it will go out as it is
            var there = server.TryGetValue(id, out var s);
            if (!known.Deleted && !there) { draft.Notes.Remove(id); missing.Add(id); }                      // recreate: the server has no such note
            else if (!known.Deleted && there && !s.Deleted && s.Revision != known.Revision) diverged.Add(id); // ordinary conflict path, never an overwrite
            else if (known.Deleted && there && !s.Deleted)                                                   // our deletion was lost with the restore
            {
                draft.Ops.Add(new SyncOperation(Guid.NewGuid(), id, SyncOperationKind.Delete, s.Revision, known.Path, null, SyncOperationStatus.Pending, 0, "exclusão reafirmada após restauração"));
                deletions.Add(id);
            }
        }
        draft.Cursor = null;
        journal.Commit(draft);
        a.Open();                                                             // re-open the engine on the changed journal
        foreach (var id in missing.Concat(diverged)) { var n = a.Vault.Find(id)!; a.Engine.RecordEdit(id, n.Path, n.Content); }
        return (missing, diverged, deletions);
    }

    private static Dictionary<string, (string Path, bool Deleted, string? Body)> ServerNow(Client c)
    {
        var all = new Dictionary<string, (string, bool, string?)>(); string? cursor = null;
        while (true)
        {
            var page = c.Authority.Pull(cursor, 100);
            foreach (var d in page.Deltas.OrderBy(d => d.Seq)) all[d.NoteId] = (d.Path, d.Deleted, d.Content);
            cursor = page.NextCursor;
            if (!page.HasMore) return all;
        }
    }

    [Fact]
    public async Task Reconcile_QueuesOnlyTheDifferences_KeepsPendingAndConflicts_AndNeverResurrectsADeletion_AndIsIdempotent()
    {
        var w = await BuildAsync();
        var a = w.A;
        var opsBefore = a.Engine.Operations.ToList();
        var conflictBefore = Assert.Single(opsBefore, o => o.Status == SyncOperationStatus.Conflict);
        var copyId = conflictBefore.NoteId;
        Assert.Equal(1, opsBefore.Count(o => o.Status == SyncOperationStatus.Pending));       // the offline edit of outra
        var serverNotesBefore = ServerNow(a).Count(n => !n.Value.Deleted);

        var (missing, diverged, deletions) = Reconcile(a);

        Assert.Equal(["doc_terceira"], missing);                                // synced inside the lost window, absent now
        Assert.Equal(["doc_estudo"], diverged);                                 // the server holds v1, the journal says v2 is synced
        Assert.Equal(["doc_lixo"], deletions);                                  // the server holds it alive again
        var total = a.Engine.Operations.Count(o => o.Status == SyncOperationStatus.Pending);
        Assert.Equal(4, total);                                                 // the offline edit + 3 differences; the other notes are not touched
        Assert.True(a.Vault.Notes.Count + 1 > total);                           // not "everything"

        var sync = a.Engine.Sync();
        Assert.False(sync.Push.Interrupted);
        Assert.False(sync.Pull!.Interrupted);
        Assert.Equal(4, sync.Push.Accepted);                                    // outra's offline edit, terceira, lixo's deletion and estudo's conflict copy (a new note)
        Assert.Equal(1, sync.Push.Conflicts);                                   // estudo: a visible copy, not an overwrite

        var server = ServerNow(a);
        // pending work was kept and delivered
        Assert.Contains(server.Values, n => n.Path == "Outra.md" && n.Body == "outra editada offline depois da restauracao");
        // the earlier conflict (a copy) survived untouched in the journal, the vault and the server
        Assert.Contains(a.Engine.Operations, o => o.OpId == conflictBefore.OpId && o.Status == SyncOperationStatus.Conflict);
        Assert.NotNull(a.Vault.Find(copyId));
        Assert.True(server.ContainsKey(copyId) && !server[copyId].Deleted);
        // the note the server lost is back, once
        Assert.Equal("so no historico perdido", server["doc_terceira"].Body);
        // the deletion is not resurrected: not in the vault, tombstoned at the server
        Assert.Null(a.Vault.Find("doc_lixo"));
        Assert.True(server["doc_lixo"].Deleted);
        // estudo: the server keeps its canonical text; A's v2 is a visible conflict copy (nothing lost, nothing overwritten)
        Assert.Equal("v1", server["doc_estudo"].Body);
        Assert.Contains(a.Vault.Notes.Values, n => n.Path.StartsWith("Estudo (conflito ", StringComparison.Ordinal) && n.Content == "v2");
        Assert.Contains(server.Values, n => n.Path.StartsWith("Estudo (conflito ", StringComparison.Ordinal) && n.Body == "v2");
        // other devices' notes were never touched
        Assert.True(Enumerable.Range(0, 6).All(i => server["doc_o" + i].Body == "de outro " + i));

        // idempotent: a second pass finds only the (acknowledged) conflict and queues nothing new
        var again = Reconcile(a);
        Assert.Empty(again.Missing); Assert.Empty(again.DeletionsToAssert);
        Assert.Equal(["doc_estudo"], again.Diverged);                           // still diverged by design until the person resolves the copy
        var pushed = a.Engine.Sync();
        Assert.Equal(0, pushed.Push.Accepted + pushed.Push.Rejected);
        Assert.True(ServerNow(a).Count(n => !n.Value.Deleted) >= serverNotesBefore);
    }

    [Fact]
    public async Task ResettingTheCursorAlone_IsNotEnough_TheLostNoteAndTheLostDeletionStayLost()
    {
        var w = await BuildAsync();
        var a = w.A;
        // a cursor reset without the comparison step
        var journal = SyncJournal.Open(a.Storage); var draft = journal.State.Clone(); draft.Cursor = null; journal.Commit(draft); a.Open();

        var sync = a.Engine.Sync();

        Assert.False(sync.Push.Interrupted);
        var server = ServerNow(a);
        Assert.False(server.ContainsKey("doc_terceira"));                       // never sent again
        Assert.False(server["doc_lixo"].Deleted);                               // the deletion was lost; others still see the note
        Assert.Null(a.Vault.Find("doc_lixo"));                                  // ...and locally it stays deleted (tombstone is final): the two sides disagree
        Assert.Equal("v1", server["doc_estudo"].Body);                          // v2 stays only here, reported as synced
    }
}
