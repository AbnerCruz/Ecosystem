using System.Text;
using Urbe.Core.Assistant;

namespace Urbe.Core.Sync;

/// <summary>
/// Opt-in, transport-agnostic note sync (product-local to Urbe.Core; nothing here needs a network or any other product).
/// The host records local changes (<see cref="RecordEdit"/>, <see cref="RecordRename"/>, <see cref="RecordDelete"/>)
/// as it saves them; they are durable at once. <see cref="PushPending"/> sends them to an <see cref="ISyncAuthority"/>
/// and <see cref="Pull"/> applies its stream. Local text is never discarded: a conflict (or a write to a note the
/// authority already deleted) keeps the local text as a visible conflict copy note that syncs as a new note.
/// </summary>
public sealed class SyncEngine
{
    private readonly ISyncVault _vault;
    private readonly ISyncAuthority _authority;
    private readonly SyncJournal _journal;

    public SyncEngine(IAssistantStorage storage, ISyncVault vault, ISyncAuthority authority)
    {
        ArgumentNullException.ThrowIfNull(vault);
        ArgumentNullException.ThrowIfNull(authority);
        _vault = vault;
        _authority = authority;
        _journal = SyncJournal.Open(storage);
    }

    public string ReplicaId => _journal.State.ReplicaId;
    public string? Cursor => _journal.State.Cursor;
    public IReadOnlyList<SyncOperation> Operations => _journal.State.Ops.ToList();
    /// <summary>The ids of the notes this replica knows at the authority and that were not deleted there.</summary>
    public IReadOnlyCollection<string> KnownLiveNoteIds => _journal.State.Notes.Where(n => !n.Value.Deleted).Select(n => n.Key).ToList();
    /// <summary>The server and space this engine talks to; a review recorded against another one does not hold this one.</summary>
    public string? ReviewScope { get; set; }

    /// <summary>The journal says the server rejected the cursor and nobody has reviewed it: nothing is pulled or pushed (recording local edits still works).</summary>
    public bool NeedsReview => Review is not null;

    /// <summary>What was recorded when the cursor was rejected, for this server and space; null when none applies.</summary>
    public SyncReview? Review
    {
        get
        {
            var review = _journal.State.Review;
            if (review is null) return null;
            if (review.Scope == ReviewScope) return review;
            // recorded against another server or space: another history, so it does not hold this one (and is not kept to hold it again later)
            var draft = _journal.State.Clone();
            draft.Review = null;
            _journal.Commit(draft);
            return null;
        }
    }

    public NoteSyncState? Known(string noteId) => _journal.State.Notes.GetValueOrDefault(noteId);

    // ---- recording local changes (offline, durable before returning)

    public SyncOperation RecordEdit(string noteId, string path, string content)
    {
        Require(noteId);
        SyncRevision.Check(path);
        ArgumentNullException.ThrowIfNull(content);
        var draft = _journal.State.Clone();
        NotTombstoned(draft, noteId);
        var hash = _journal.WritePayload(content);
        var (last, baseRevision) = Chain(draft, noteId);
        if (last is { Kind: SyncOperationKind.Delete }) throw new InvalidOperationException("A nota já tem uma exclusão pendente.");
        var op = New(noteId, SyncOperationKind.Edit, baseRevision, path, hash);
        // an unsent last operation is replaced (it was never seen by the authority); a sent one stays and the new one chains after it
        return Put(draft, op, replacing: last is { Attempts: 0 } ? last : null);
    }

    /// <summary>The note was moved or renamed in the vault (the vault already holds it at <paramref name="newPath"/>). A case-only rename keeps the id.</summary>
    public SyncOperation RecordRename(string noteId, string newPath)
    {
        Require(noteId);
        SyncRevision.Check(newPath);
        var local = _vault.Find(noteId) ?? throw new InvalidOperationException("Nota desconhecida no vault: " + noteId);
        var draft = _journal.State.Clone();
        NotTombstoned(draft, noteId);
        var (last, baseRevision) = Chain(draft, noteId);
        if (last is { Kind: SyncOperationKind.Delete }) throw new InvalidOperationException("A nota já tem uma exclusão pendente.");
        if (last is null && !draft.Notes.ContainsKey(noteId)) throw new InvalidOperationException("A nota ainda não foi sincronizada; registre a edição.");
        var kind = last is { Attempts: 0 } ? last.Kind : SyncOperationKind.Rename;
        var hash = kind == SyncOperationKind.Edit ? _journal.WritePayload(local.Content) : SyncRevision.HashContent(local.Content);
        return Put(draft, New(noteId, kind, baseRevision, newPath, hash), replacing: last is { Attempts: 0 } ? last : null);
    }

    public SyncOperation? RecordDelete(string noteId)
    {
        Require(noteId);
        var draft = _journal.State.Clone();
        NotTombstoned(draft, noteId);
        var (last, baseRevision) = Chain(draft, noteId);
        if (last is { Kind: SyncOperationKind.Delete }) return last;
        var known = draft.Notes.GetValueOrDefault(noteId);
        if (last is null && known is null) throw new InvalidOperationException("Nota desconhecida para sincronização: " + noteId);
        var path = last?.Path ?? known!.Path;
        if (last is { Attempts: 0 })
        {
            // a note created and deleted before any push never existed for the authority
            if (last.BaseRevision is null && Unsent(draft, noteId)) { draft.Ops.RemoveAll(o => o.NoteId == noteId && o.Status == SyncOperationStatus.Pending); _journal.Commit(draft); return null; }
            return Put(draft, New(noteId, SyncOperationKind.Delete, last.BaseRevision, path, null), replacing: last);
        }
        return Put(draft, New(noteId, SyncOperationKind.Delete, baseRevision, path, null), replacing: null);
    }

    // ---- push

    public SyncPushSummary PushPending()
    {
        if (NeedsReview) return new SyncPushSummary(0, 0, 0, Pending(), false, null);   // in review: the queue waits, untouched
        int accepted = 0, conflicts = 0, rejected = 0;
        while (_journal.State.Ops.FirstOrDefault(o => o.Status == SyncOperationStatus.Pending) is { } op)
        {
            var sending = op with { Attempts = op.Attempts + 1 };
            var draft = _journal.State.Clone();
            draft.Ops[draft.Ops.FindIndex(o => o.OpId == op.OpId)] = sending;
            _journal.Commit(draft); // "possibly sent" is durable before the send
            var request = Request(sending);
            SyncPushResult result;
            try { result = _authority.Push(request); }
            catch (Exception e) when (IsTransport(e))
            {
                return new SyncPushSummary(accepted, conflicts, rejected, Pending(), true, e.Message);
            }
            switch (result)
            {
                case SyncPushResult.Accepted a: Settle(sending, a.Receipt); accepted++; break;
                case SyncPushResult.Duplicate d: Settle(sending, d.Receipt); accepted++; break;
                case SyncPushResult.Conflict c:
                    Fail(sending, SyncOperationStatus.Conflict, "conflito; canônica " + c.CanonicalRevision, preserve: true);
                    conflicts++;
                    break;
                case SyncPushResult.Rejected r:
                    Fail(sending, SyncOperationStatus.Rejected, r.Reason + ": " + r.Message, preserve: r.Reason == SyncRejection.Tombstoned);
                    rejected++;
                    break;
                default: throw new SyncProtocolException("Resposta desconhecida do autoritativo.");
            }
        }
        return new SyncPushSummary(accepted, conflicts, rejected, Pending(), false, null);
    }

    private int Pending() => _journal.State.Ops.Count(o => o.Status == SyncOperationStatus.Pending);

    private SyncPushRequest Request(SyncOperation op)
    {
        string? content = null;
        if (op.Kind == SyncOperationKind.Edit) content = _journal.ReadPayload(op.ContentHash!);
        return new SyncPushRequest(ReplicaId, op.OpId, op.NoteId, op.Kind, op.BaseRevision, op.Path, op.ContentHash, content);
    }

    private void Settle(SyncOperation op, SyncReceipt receipt)
    {
        if (receipt.Revision is null || receipt.NoteId != op.NoteId || receipt.OpId != op.OpId) throw new SyncProtocolException("Recibo inconsistente.");
        var draft = _journal.State.Clone();
        var predicted = op.ResultRevision();
        draft.Ops.RemoveAll(o => o.OpId == op.OpId);
        draft.Notes[op.NoteId] = new NoteSyncState(receipt.Revision, op.Path, op.Kind == SyncOperationKind.Delete, receipt.Seq);
        for (int i = 0; i < draft.Ops.Count; i++)
            if (draft.Ops[i].NoteId == op.NoteId && draft.Ops[i].BaseRevision == predicted) draft.Ops[i] = draft.Ops[i] with { BaseRevision = receipt.Revision };
        if (draft.Incoming.TryGetValue(op.NoteId, out var incoming) && incoming.Seq <= receipt.Seq) draft.Incoming.Remove(op.NoteId);
        _journal.Commit(draft);
    }

    private void Fail(SyncOperation op, SyncOperationStatus status, string outcome, bool preserve)
    {
        var draft = _journal.State.Clone();
        var chain = draft.Ops.Where(o => o.NoteId == op.NoteId && o.Status == SyncOperationStatus.Pending).ToList();
        if (preserve)
            foreach (var hash in chain.Where(o => o.Kind == SyncOperationKind.Edit).Select(o => o.ContentHash!).Distinct())
                PreserveCopy(draft, op.NoteId, chain.Last(o => o.ContentHash == hash).Path, _journal.ReadPayload(hash));
        for (int i = 0; i < draft.Ops.Count; i++)
            if (chain.Any(c => c.OpId == draft.Ops[i].OpId))
                draft.Ops[i] = draft.Ops[i] with { Status = status, Outcome = draft.Ops[i].OpId == op.OpId ? outcome : "cadeia: " + outcome };
        if (draft.Incoming.TryGetValue(op.NoteId, out var incoming)) Materialize(draft, op.NoteId, incoming);
        _journal.Commit(draft);
    }

    // ---- pull

    public SyncPullSummary Pull(int pageSize = 100)
    {
        if (pageSize < 1) throw new ArgumentOutOfRangeException(nameof(pageSize));
        if (NeedsReview) return new SyncPullSummary(0, 0, false, null, NeedsReview: true);   // in review: the server is not asked, an empty answer is never trusted
        int applied = 0, pages = 0;
        while (true)
        {
            var cursor = _journal.State.Cursor;
            SyncPullPage page;
            try { page = _authority.Pull(cursor, pageSize) ?? throw new SyncProtocolException("Página ausente."); }
            catch (Exception e) when (IsTransport(e)) { return new SyncPullSummary(applied, pages, true, e.Message); }
            catch (SyncCursorRejectedException e) { return Hold(cursor, e, applied, pages); }
            Check(page, cursor, pageSize);
            // all of the page lands in a draft: the vault is written first, the journal (cursor included) commits last,
            // so a failure anywhere leaves the old cursor and the page is replayed (every step is idempotent)
            var draft = _journal.State.Clone();
            foreach (var d in page.Deltas.GroupBy(d => d.NoteId).Select(g => g.Last()).OrderBy(d => d.Seq))
            {
                if (ApplyDelta(draft, d)) applied++;
            }
            foreach (var (id, incoming) in draft.Incoming.ToList())
                if (!draft.Ops.Any(o => o.NoteId == id && o.Status == SyncOperationStatus.Pending)) Materialize(draft, id, incoming);
            draft.Cursor = page.NextCursor ?? cursor;
            _journal.Commit(draft);
            pages++;
            if (!page.HasMore) return new SyncPullSummary(applied, pages, false, null);
        }
    }

    /// <summary>Push, then pull.</summary>
    public (SyncPushSummary Push, SyncPullSummary? Pull) Sync(int pageSize = 100)
    {
        if (NeedsReview) return (new SyncPushSummary(0, 0, 0, Pending(), false, null), new SyncPullSummary(0, 0, false, null, NeedsReview: true));
        // with a cursor, the cycle first checks it with a one-item read (nothing of it is applied; the real pull stays where it was, after the push):
        // a refusal stops the cycle before the queue is sent, and a failure to check is not a reason to send either (fail closed)
        if (CheckCursor() is { } stop) return (new SyncPushSummary(0, 0, 0, Pending(), stop.Interrupted, stop.Error), stop);
        var push = PushPending();
        return push.Interrupted ? (push, null) : (push, Pull(pageSize));
    }

    /// <summary>Null when there is no cursor yet or the server accepts it; otherwise the summary that ends the cycle (review, or interrupted because the check failed).</summary>
    private SyncPullSummary? CheckCursor()
    {
        var cursor = _journal.State.Cursor;
        if (cursor is null) return null;
        try { _ = _authority.Pull(cursor, 1) ?? throw new SyncProtocolException("Página ausente."); }
        catch (Exception e) when (IsTransport(e)) { return new SyncPullSummary(0, 0, true, e.Message); }
        catch (SyncCursorRejectedException e) { return Hold(cursor, e, 0, 0); }
        return null;
    }

    /// <summary>The one unambiguous sign: keep everything (vault, queue, cursor) and only record that this needs a person's review.</summary>
    private SyncPullSummary Hold(string? cursor, SyncCursorRejectedException e, int applied, int pages)
    {
        var held = _journal.State.Clone();
        held.Review = new SyncReview(ReviewScope, cursor, e.Message, DateTimeOffset.UtcNow);
        _journal.Commit(held);
        return new SyncPullSummary(applied, pages, false, e.Message, NeedsReview: true);
    }

    private static void Check(SyncPullPage page, string? cursor, int limit)
    {
        if (page.Deltas is null || page.Deltas.Count > limit) throw new SyncProtocolException("Página inválida.");
        long last = long.MinValue;
        foreach (var d in page.Deltas)
        {
            if (d.Seq <= last || string.IsNullOrEmpty(d.NoteId)) throw new SyncProtocolException("Sequência inválida.");
            last = d.Seq;
            SyncRevision.Check(d.Path);
            var expected = d.Deleted ? SyncRevision.Tombstone(d.NoteId) : d.Content is null ? null : SyncRevision.Of(d.Path, d.Content);
            if (expected is null || expected != d.Revision) throw new SyncProtocolException("Revisão não confere com o conteúdo: " + d.NoteId);
        }
        if (page.HasMore && (page.NextCursor is null || page.NextCursor == cursor)) throw new SyncProtocolException("Cursor não avançou.");
    }

    private bool ApplyDelta(SyncJournalState draft, SyncDelta d)
    {
        var known = draft.Notes.GetValueOrDefault(d.NoteId);
        if (known is { Deleted: true }) return false; // a tombstone is final: nothing resurrects the note
        if (known is not null && (known.Revision == d.Revision || d.Seq <= known.Seq)) return false; // our own echo, or older than what is known
        var delta = new IncomingDelta(d.Seq, d.Revision, d.Path, d.Deleted, d.Deleted ? null : _journal.WritePayload(d.Content!));
        if (draft.Ops.Any(o => o.NoteId == d.NoteId && o.Status == SyncOperationStatus.Pending)) draft.Incoming[d.NoteId] = delta; // local work first
        else Materialize(draft, d.NoteId, delta);
        return true;
    }

    /// <summary>Puts the canonical state of a note into the vault, keeping any local text that was never recorded.</summary>
    private void Materialize(SyncJournalState draft, string noteId, IncomingDelta delta)
    {
        var known = draft.Notes.GetValueOrDefault(noteId);
        if (known is { Deleted: true }) { draft.Incoming.Remove(noteId); return; }
        var local = _vault.Find(noteId);
        if (local is not null)
        {
            var localRevision = SyncRevision.Of(local.Path, local.Content);
            if (localRevision != known?.Revision && localRevision != delta.Revision)
                PreserveCopy(draft, noteId, local.Path, local.Content);
        }
        if (delta.Deleted) _vault.Remove(noteId);
        else _vault.Put(new SyncLocalNote(noteId, delta.Path, _journal.ReadPayload(delta.ContentHash!)));
        draft.Notes[noteId] = new NoteSyncState(delta.Revision, delta.Path, delta.Deleted, delta.Seq);
        draft.Incoming.Remove(noteId);
    }

    /// <summary>
    /// A visible note holding text that must not be lost. Its id, path and operation id derive from (note, text), so doing
    /// it again (a retry after a crash, the same text found twice) is the same copy, never a second one.
    /// </summary>
    private void PreserveCopy(SyncJournalState draft, string noteId, string path, string content)
    {
        var hash = _journal.WritePayload(content);
        var key = Encoding.UTF8.GetBytes("urbe-sync-copy-v1\0" + noteId + "\0" + hash);
        var digest = System.Security.Cryptography.SHA256.HashData(key);
        var copyId = "doc_" + new Guid(digest.AsSpan(0, 16));
        if (draft.Notes.ContainsKey(copyId) || draft.Ops.Any(o => o.NoteId == copyId)) return;
        var slash = path.LastIndexOf('/');
        var file = path[(slash + 1)..];
        var dot = file.LastIndexOf('.');
        var (name, ext) = dot > 0 ? (file[..dot], file[dot..]) : (file, ".md");
        var copyPath = path[..(slash + 1)] + name + " (conflito " + Convert.ToHexString(digest, 0, 4).ToLowerInvariant() + ")" + ext;
        _vault.Put(new SyncLocalNote(copyId, copyPath, content));
        draft.Ops.Add(new SyncOperation(new Guid(digest.AsSpan(16, 16)), copyId, SyncOperationKind.Edit, null, copyPath, hash, SyncOperationStatus.Pending, 0, "cópia de conflito de " + noteId));
    }

    // ---- helpers

    private static bool IsTransport(Exception e) => e is IOException or TimeoutException or HttpRequestException;

    private static void Require(string noteId)
    {
        if (string.IsNullOrWhiteSpace(noteId)) throw new ArgumentException("Id de nota vazio.", nameof(noteId));
    }

    private static void NotTombstoned(SyncJournalState draft, string noteId)
    {
        if (draft.Notes.GetValueOrDefault(noteId) is { Deleted: true }) throw new InvalidOperationException("A nota foi excluída na sincronização e não pode ser editada.");
    }

    /// <summary>The last pending operation of the note and the revision a new one is based on.</summary>
    private static (SyncOperation? Last, string? Base) Chain(SyncJournalState draft, string noteId)
    {
        var last = draft.Ops.LastOrDefault(o => o.NoteId == noteId && o.Status == SyncOperationStatus.Pending);
        if (last is null) return (null, draft.Notes.GetValueOrDefault(noteId)?.Revision);
        // an unsent last operation is replaced, so the new one keeps its base
        return (last, last.Attempts == 0 ? last.BaseRevision : last.ResultRevision());
    }

    private static bool Unsent(SyncJournalState draft, string noteId) =>
        draft.Ops.Where(o => o.NoteId == noteId && o.Status == SyncOperationStatus.Pending).All(o => o.Attempts == 0);

    private static SyncOperation New(string noteId, SyncOperationKind kind, string? baseRevision, string path, string? contentHash) =>
        new(Guid.NewGuid(), noteId, kind, baseRevision, path, contentHash, SyncOperationStatus.Pending, 0, null);

    private SyncOperation Put(SyncJournalState draft, SyncOperation op, SyncOperation? replacing)
    {
        if (replacing is not null) draft.Ops.RemoveAll(o => o.OpId == replacing.OpId);
        draft.Ops.Add(op);
        _journal.Commit(draft);
        return op;
    }
}
