using Urbe.Core.Assistant;

namespace Urbe.Core.Sync;

/// <summary>A local move in progress. A null target means the exact trash entry at DeletedAt.</summary>
public sealed record AccountNoteMove(Guid OpId, string NoteId, string DocumentId, string From,
    string? To, string ContentHash, long DeletedAt);

public enum AccountNoteJournalStatus { LocalOnly, Pending, Confirmed, Error, Conflict }

/// <summary>Offline edits for already-owned text notes in one confirmed account/vault/space binding.</summary>
public sealed partial class AccountNoteJournal
{
    private const string TransportError = "transport";
    private readonly Replica _replica;
    private SyncOperation? _sending;
    public event Action? SendingChanged;

    public bool IsSending(string path, string text)
    {
        if (Volatile.Read(ref _sending) is not { } op || op.Path != path ||
            op.ContentHash != SyncRevision.HashContent(text)) return false;
        // The person may have edited and reverted to the same bytes during the request.
        // In that case a newer operation still owns the visible revision.
        lock (_replica) return Journal.State.Ops.LastOrDefault(p => SamePath(p.Path, path)) is { } last &&
            last.OpId == op.OpId && last.NoteId == op.NoteId;
    }

    public bool WaitingForTransport(string path)
    {
        lock (_replica) return Journal.State.Ops.Any(op => SamePath(op.Path, path) &&
            IsPending(op) && op.Outcome == TransportError);
    }

    public static string ConflictPath(string revision) => $"Conflitos/Versão remota {revision}.md";

    public bool TryGetConflict(string path, out IncomingDelta delta)
    {
        lock (_replica)
        {
            var state = Journal.State;
            var id = At(state, path).Id;
            delta = (id == null ? null : state.Incoming.GetValueOrDefault(id))
                ?? state.Incoming.Values.FirstOrDefault(d => SamePath(d.Path, path) ||
                    (!d.Deleted && SamePath(ConflictPath(d.Revision), path)))!;
            return delta != null;
        }
    }

    private sealed class Replica(SyncJournal journal)
    {
        internal readonly SyncJournal Journal = journal;
        internal bool Syncing;
    }

    // A quick reopen can overlap an earlier worker being cancelled. Both use the same
    // committed state and gate; network calls and the vault callback never hold the gate.
    private static readonly Dictionary<string, WeakReference<Replica>> OpenReplicas =
        new(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);

    public AccountNoteJournal(string privateDirectory, string ownerIdentity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(privateDirectory);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerIdentity);
        var directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(privateDirectory));
        var owner = SyncRevision.HashContent(ownerIdentity);

        lock (OpenReplicas)
        {
            if (OpenReplicas.TryGetValue(directory, out var open) && open.TryGetTarget(out var replica))
            {
                VerifyOwner(replica.Journal.State, owner);
                _replica = replica;
                return;
            }

            Directory.CreateDirectory(directory);
            var storage = new FolderAssistantStorage(directory);
            var hasFiles = Directory.EnumerateFileSystemEntries(directory).Any();
            var journal = SyncJournal.Open(storage);
            if (!hasFiles)
            {
                var state = journal.State.Clone();
                state.Owner = owner;
                journal.Commit(state);
            }
            VerifyOwner(journal.State, owner);
            _replica = new Replica(journal);
            foreach (var stale in OpenReplicas.Where(pair => !pair.Value.TryGetTarget(out _)).Select(pair => pair.Key).ToList())
                OpenReplicas.Remove(stale);
            OpenReplicas[directory] = new WeakReference<Replica>(_replica);
        }
    }

    private static void VerifyOwner(SyncJournalState state, string owner)
    {
        if (!string.Equals(state.Owner, owner, StringComparison.Ordinal))
            throw new InvalidDataException("O diário de notas não pertence a este vínculo confirmado. Nada foi enviado.");
    }

    private SyncJournal Journal => _replica.Journal;

    public bool HasPending
    {
        get { lock (_replica) return Journal.State.Ops.Any(IsPending); }
    }

    // A path can be reused immediately after moving a note, even before its receipt.
    // Resolve the last local state of each id, not an older operation at the same path.
    private static (string? Id, string? Revision) At(SyncJournalState state, string path)
    {
        var touched = new HashSet<string>(StringComparer.Ordinal);
        for (int i = state.Ops.Count - 1; i >= 0; i--)
        {
            var op = state.Ops[i];
            if (touched.Add(op.NoteId) && op.Kind != SyncOperationKind.Delete && SamePath(op.Path, path))
                return (op.NoteId, op.ResultRevision());
        }
        foreach (var (id, note) in state.Notes)
            if (!note.Deleted && !touched.Contains(id) && SamePath(note.Path, path))
                return (id, note.Revision);
        return default;
    }

    public AccountNoteMove? PreparedMove { get { lock (_replica) return Journal.State.PreparedMove; } }

    /// <summary>Capture the revision actually seen before the native move, never a later server head.</summary>
    public AccountNoteMove? PrepareMove(string from, string? to, string text, string documentId, long deletedAt)
    {
        if (!IsTextNote(from)) return null;
        lock (_replica)
        {
            var state = Journal.State;
            var (id, revision) = At(state, from);
            if (id == null) return null; // An untracked local note is never implicitly adopted.
            if (state.PreparedMove != null || revision != SyncRevision.Of(from, text))
                throw new IOException("Há uma alteração pendente de confirmação neste cofre.");
            if (to != null && (!IsTextNote(SyncRevision.Check(to)) || (At(state, to).Id is { } occupied && occupied != id)))
                throw new IOException("O destino não está disponível para esta nota.");
            var next = state.Clone();
            next.PreparedMove = new(Guid.NewGuid(), id, documentId, from, to, SyncRevision.HashContent(text), deletedAt);
            Journal.Commit(next);
            return next.PreparedMove;
        }
    }

    /// <summary>Consume the intent atomically with the queued operation, after checking the vault.</summary>
    public void CompleteMove(AccountNoteMove move, string? verifiedText)
    {
        lock (_replica)
        {
            var state = Journal.State;
            if (state.PreparedMove != move) return;
            var next = state.Clone();
            next.PreparedMove = null;
            if (verifiedText != null)
            {
                if (SyncRevision.HashContent(verifiedText) != move.ContentHash)
                    throw new InvalidDataException("O conteúdo da nota mudou durante a operação.");
                var basis = SyncRevision.OfHash(move.From, move.ContentHash);
                var blocked = At(state, move.From) != (move.NoteId, basis) ||
                    state.Incoming.ContainsKey(move.NoteId) ||
                    state.Ops.Any(op => op.NoteId == move.NoteId && !IsPending(op));
                next.Ops.Add(new SyncOperation(move.OpId, move.NoteId,
                    move.To == null ? SyncOperationKind.Delete : SyncOperationKind.Rename,
                    basis, move.To ?? move.From, move.To == null ? null : Journal.WritePayload(verifiedText),
                    blocked ? SyncOperationStatus.Conflict : SyncOperationStatus.Pending, 0, null));
            }
            Journal.Commit(next);
        }
    }

    public void Save(string path, string content, bool created)
    {
        if (!IsTextNote(path)) return;
        SyncRevision.Check(path);
        ArgumentNullException.ThrowIfNull(content);
        lock (_replica)
        {
            var state = Journal.State;
            var (id, baseRevision) = At(state, path);
            if (id is null && !created) return;
            if (baseRevision == SyncRevision.Of(path, content)) return;

            var noteId = id ?? Guid.NewGuid().ToString("N");
            var blocked = state.Ops.Any(op => op.NoteId == noteId && !IsPending(op))
                || state.Incoming.ContainsKey(noteId) || state.Incoming.Values.Any(delta => SamePath(delta.Path, path));
            var status = blocked ? SyncOperationStatus.Conflict : SyncOperationStatus.Pending;
            var next = state.Clone();
            next.Ops.Add(new SyncOperation(Guid.NewGuid(), noteId, SyncOperationKind.Edit, baseRevision,
                path, Journal.WritePayload(content), status, 0, null));
            Journal.Commit(next);
        }
    }

    public AccountNoteJournalStatus Inspect(string path, string content)
    {
        if (!IsTextNote(path)) return AccountNoteJournalStatus.LocalOnly;
        var revision = SyncRevision.Of(path, content);
        lock (_replica)
        {
            var state = Journal.State;
            var (id, applied) = At(state, path);
            var operations = state.Ops.Where(op => op.NoteId == id).ToList();
            if (operations.Any(op => op.Status == SyncOperationStatus.Conflict) ||
                (id is not null && state.Incoming.ContainsKey(id)) ||
                state.Incoming.Values.Any(delta => SamePath(delta.Path, path) ||
                    (!delta.Deleted && SamePath(ConflictPath(delta.Revision), path) &&
                        delta.ContentHash == SyncRevision.HashContent(content))))
                return AccountNoteJournalStatus.Conflict;
            if (operations.Any(op => op.Status == SyncOperationStatus.Rejected || op.Outcome == TransportError))
                return AccountNoteJournalStatus.Error;
            if (operations.Count != 0) return AccountNoteJournalStatus.Pending;
            return applied == revision
                ? AccountNoteJournalStatus.Confirmed
                : AccountNoteJournalStatus.LocalOnly;
        }
    }

    /// <summary>Returns false when the vault could not accept an incoming revision. Retry keeps the same cursor.
    /// Transport failures propagate without removing pending work. The caller owns cancellation and scheduling.</summary>
    public bool Sync(ISyncAuthority authority, Func<SyncDelta, NoteSyncState?, bool, bool> apply, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(authority);
        ArgumentNullException.ThrowIfNull(apply);
        Guid[] pending;
        lock (_replica)
        {
            if (_replica.Syncing) return false;
            _replica.Syncing = true;
            pending = Journal.State.Ops.Where(IsPending).Select(op => op.OpId).ToArray();
        }

        try
        {
            foreach (var id in pending) Push(authority, id, ct);
            return Pull(authority, apply, ct);
        }
        finally { lock (_replica) _replica.Syncing = false; }
    }

    private void Push(ISyncAuthority authority, Guid id, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        SyncOperation operation;
        SyncPushRequest request;
        lock (_replica)
        {
            if (Journal.State.Ops.Find(op => op.OpId == id) is not { Status: SyncOperationStatus.Pending } found) return;
            operation = found;
            request = new SyncPushRequest(Journal.State.ReplicaId, id, found.NoteId, found.Kind,
                found.BaseRevision, found.Path, found.ContentHash,
                found.Kind == SyncOperationKind.Edit ? Journal.ReadPayload(found.ContentHash!) : null);
        }

        SyncPushResult result;
        Volatile.Write(ref _sending, operation);
        SendingChanged?.Invoke();
        try { result = authority.Push(request); }
        catch (Exception error) when (error is IOException or TimeoutException or HttpRequestException)
        {
            lock (_replica)
            {
                var next = Journal.State.Clone();
                var index = next.Ops.FindIndex(op => op.OpId == id);
                next.Ops[index] = operation with { Outcome = TransportError };
                Journal.Commit(next);
            }
            throw;
        }
        finally
        {
            Volatile.Write(ref _sending, null);
            SendingChanged?.Invoke();
        }
        ct.ThrowIfCancellationRequested();

        lock (_replica)
        {
            var next = Journal.State.Clone();
            switch (result)
            {
                case SyncPushResult.Accepted(var receipt):
                    Confirm(next, operation, receipt);
                    break;
                case SyncPushResult.Duplicate(var receipt):
                    Confirm(next, operation, receipt);
                    break;
                case SyncPushResult.Conflict(var receipt, var canonical):
                    if (receipt.OpId != id || receipt.NoteId != operation.NoteId ||
                        receipt.Outcome != SyncReceiptOutcome.Conflict || receipt.Revision != canonical)
                        throw new SyncProtocolException("Recibo de conflito de nota divergente.");
                    Block(next, operation.NoteId, SyncOperationStatus.Conflict);
                    break;
                case SyncPushResult.Rejected(var reason, _):
                    Block(next, operation.NoteId, reason is SyncRejection.PathCollision or SyncRejection.Tombstoned
                        ? SyncOperationStatus.Conflict : SyncOperationStatus.Rejected);
                    break;
                default:
                    throw new SyncProtocolException("Resposta de sincronização de nota desconhecida.");
            }
            Journal.Commit(next);
        }
    }

    private static void Confirm(SyncJournalState next, SyncOperation operation, SyncReceipt receipt)
    {
        if (receipt.OpId != operation.OpId || receipt.NoteId != operation.NoteId ||
            receipt.Outcome != SyncReceiptOutcome.Accepted || receipt.Revision != operation.ResultRevision() ||
            receipt.Seq <= (next.Notes.GetValueOrDefault(operation.NoteId)?.Seq ?? 0))
            throw new SyncProtocolException("Recibo de nota divergente da operação enviada.");

        next.Notes[operation.NoteId] = new NoteSyncState(receipt.Revision!, operation.Path,
            operation.Kind == SyncOperationKind.Delete, receipt.Seq)
        {
            DeletedFrom = operation.Kind == SyncOperationKind.Delete ? operation.BaseRevision : null
        };
        next.Ops.RemoveAll(op => op.OpId == operation.OpId);
    }

    private bool Pull(ISyncAuthority authority, Func<SyncDelta, NoteSyncState?, bool, bool> apply, CancellationToken ct)
    {
        string? cursor;
        lock (_replica) cursor = Journal.State.Cursor;
        var visited = new HashSet<string?>(StringComparer.Ordinal) { cursor };
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var page = authority.Pull(cursor, 100);
            ct.ThrowIfCancellationRequested();
            if ((cursor is not null && string.IsNullOrEmpty(page.NextCursor)) ||
                ((page.Deltas.Count != 0 || page.HasMore) &&
                (string.IsNullOrEmpty(page.NextCursor) || !visited.Add(page.NextCursor))))
                throw new SyncProtocolException("O cursor de notas não avançou.");
            long previous = 0;
            foreach (var delta in page.Deltas)
            {
                if (delta.Seq <= previous) throw new SyncProtocolException("A página de notas está fora de ordem.");
                previous = delta.Seq;
                ValidateDelta(delta);
            }
            foreach (var delta in page.Deltas)
            {
                ct.ThrowIfCancellationRequested();
                if (!Apply(delta, apply, ct)) return false;
            }
            lock (_replica)
            {
                ct.ThrowIfCancellationRequested();
                if (cursor != page.NextCursor)
                {
                    var next = Journal.State.Clone();
                    next.Cursor = page.NextCursor;
                    Journal.Commit(next);
                }
            }
            if (!page.HasMore) return true;
            cursor = page.NextCursor;
        }
    }

    private bool Apply(SyncDelta delta, Func<SyncDelta, NoteSyncState?, bool, bool> apply, CancellationToken ct)
    {
        NoteSyncState? known;
        bool conflict;
        lock (_replica)
        {
            var state = Journal.State;
            known = state.Notes.GetValueOrDefault(delta.NoteId);
            if (delta.Seq <= (known?.Seq ?? 0) ||
                delta.Seq <= (state.Incoming.GetValueOrDefault(delta.NoteId)?.Seq ?? 0)) return true;
            if (!IsTextNote(delta.Path)) return true;
            if (known is null && delta.Deleted && !state.Ops.Any(op => op.NoteId == delta.NoteId)) return true;
            if (state.PreparedMove is { } move && (move.NoteId == delta.NoteId || SamePath(move.From, delta.Path)
                || (move.To != null && SamePath(move.To, delta.Path)))) return false;
            if (known?.Deleted == true && !(known.Seq == 0 && known.DeletedFrom != null &&
                state.Incoming.TryGetValue(delta.NoteId, out var restored) && !restored.Deleted))
                throw new SyncProtocolException("A identidade de uma nota excluída foi reutilizada.");
            var occupant = At(state, delta.Path).Id;
            conflict = state.Incoming.ContainsKey(delta.NoteId) ||
                (!delta.Deleted && occupant != null && occupant != delta.NoteId) ||
                state.Ops.Any(op => op.NoteId == delta.NoteId);
        }

        if (!apply(delta, known, conflict)) return false;
        ct.ThrowIfCancellationRequested();

        lock (_replica)
        {
            var next = Journal.State.Clone();
            if (conflict)
            {
                // Keep both the local payloads and the received revision, even after advancing the cursor.
                Block(next, delta.NoteId, SyncOperationStatus.Conflict);
                if (!delta.Deleted && At(next, delta.Path).Id is { } collision)
                    Block(next, collision, SyncOperationStatus.Conflict);
                next.Incoming[delta.NoteId] = new IncomingDelta(delta.Seq, delta.Revision, delta.Path,
                    delta.Deleted, delta.Content is null ? null : Journal.WritePayload(delta.Content)) { Author = delta.Author };
            }
            else
            {
                next.Notes[delta.NoteId] = new NoteSyncState(delta.Revision, delta.Path, delta.Deleted, delta.Seq);
            }
            Journal.Commit(next);
        }

        return true;
    }

    private static void ValidateDelta(SyncDelta delta)
    {
        if (string.IsNullOrWhiteSpace(delta.NoteId) ||
            (delta.Deleted ? delta.Content is not null || delta.Revision != SyncRevision.Tombstone(delta.NoteId)
                : delta.Content is null || delta.Revision != SyncRevision.Of(delta.Path, delta.Content)))
            throw new SyncProtocolException("O conteúdo da nota não corresponde à revisão recebida.");
        SyncRevision.Check(delta.Path);
    }

    private static void Block(SyncJournalState next, string noteId, SyncOperationStatus status)
    {
        for (var i = 0; i < next.Ops.Count; i++)
            if (next.Ops[i].NoteId == noteId && IsPending(next.Ops[i]))
                next.Ops[i] = next.Ops[i] with { Status = status, Outcome = null };
    }

    private static bool IsPending(SyncOperation op) => op.Status == SyncOperationStatus.Pending;
    private static bool SamePath(string left, string right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    public static bool IsTextNote(string path) => Path.GetExtension(path).ToLowerInvariant() is ".md" or ".markdown" or ".txt";
}
