using Urbe.Core.Assistant;

namespace Urbe.Core.Sync;

public enum AccountNoteJournalStatus { LocalOnly, Pending, Confirmed, Error, Conflict }

/// <summary>Offline edits for already-owned text notes in one confirmed account/vault/space binding.</summary>
public sealed class AccountNoteJournal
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

    public bool TryGetConflict(string path, out IncomingDelta delta)
    {
        lock (_replica)
        {
            var state = Journal.State;
            var id = state.Notes.FirstOrDefault(pair => SamePath(pair.Value.Path, path)).Key;
            delta = (id == null ? null : state.Incoming.GetValueOrDefault(id))
                ?? state.Incoming.Values.FirstOrDefault(d => SamePath(d.Path, path))!;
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

    public void Save(string path, string content, bool created)
    {
        if (!IsTextNote(path)) return;
        SyncRevision.Check(path);
        ArgumentNullException.ThrowIfNull(content);
        lock (_replica)
        {
            var state = Journal.State;
            var last = state.Ops.LastOrDefault(op => SamePath(op.Path, path));
            var known = state.Notes.FirstOrDefault(note => SamePath(note.Value.Path, path));
            if (last is null && known.Value is null && !created) return;
            if (known.Value?.Deleted == true) return;
            var revision = SyncRevision.Of(path, content);
            var baseRevision = last?.ResultRevision() ?? known.Value?.Revision;
            if (baseRevision == revision) return;

            var noteId = last?.NoteId ?? known.Key ?? Guid.NewGuid().ToString("N");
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
            var operations = state.Ops.Where(op => SamePath(op.Path, path)).ToList();
            var known = state.Notes.FirstOrDefault(note => SamePath(note.Value.Path, path));
            if (operations.Any(op => op.Status == SyncOperationStatus.Conflict) ||
                (known.Key is not null && state.Incoming.ContainsKey(known.Key)) ||
                state.Incoming.Values.Any(delta => SamePath(delta.Path, path)))
                return AccountNoteJournalStatus.Conflict;
            if (operations.Any(op => op.Status == SyncOperationStatus.Rejected || op.Outcome == TransportError))
                return AccountNoteJournalStatus.Error;
            if (operations.Count != 0) return AccountNoteJournalStatus.Pending;
            return known.Value is { Deleted: false } applied && applied.Revision == revision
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
                found.BaseRevision, found.Path, found.ContentHash, Journal.ReadPayload(found.ContentHash!));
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

        next.Notes[operation.NoteId] = new NoteSyncState(receipt.Revision!, operation.Path, false, receipt.Seq);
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
            var samePath = state.Notes.Values.FirstOrDefault(note => !note.Deleted && SamePath(note.Path, delta.Path));
            conflict = delta.Deleted || (known is not null && known.Path != delta.Path) ||
                (known is null && samePath is not null) || state.Ops.Any(op => op.NoteId == delta.NoteId || SamePath(op.Path, delta.Path));
            known ??= samePath;
        }

        if (!apply(delta, known, conflict)) return false;
        ct.ThrowIfCancellationRequested();

        lock (_replica)
        {
            var next = Journal.State.Clone();
            if (conflict)
            {
                // Keep both the local payloads and the received revision, even after advancing the cursor.
                var involved = next.Ops.Where(op => op.NoteId == delta.NoteId || SamePath(op.Path, delta.Path))
                    .Select(op => op.NoteId).Distinct().ToArray();
                foreach (var id in involved)
                    Block(next, id, SyncOperationStatus.Conflict);
                next.Incoming[delta.NoteId] = new IncomingDelta(delta.Seq, delta.Revision, delta.Path,
                    delta.Deleted, delta.Content is null ? null : Journal.WritePayload(delta.Content));
            }
            else
            {
                next.Notes[delta.NoteId] = new NoteSyncState(delta.Revision, delta.Path, false, delta.Seq);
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
