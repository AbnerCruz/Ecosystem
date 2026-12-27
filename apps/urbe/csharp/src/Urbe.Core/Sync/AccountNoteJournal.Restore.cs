using Urbe.Core.Assistant;

namespace Urbe.Core.Sync;

public sealed partial class AccountNoteJournal
{
    public IReadOnlyList<IncomingDelta> RestoredConflicts()
    {
        lock (_replica) return Journal.State.Incoming.Values.ToArray();
    }

    /// <summary>
    /// DEC-0076 C/B2. Prepare a new history under the SAME verified owner, in an unused
    /// directory. No old cursor is sent. No receipt is inferred from equal text. The caller
    /// publishes the new selection only after checking the conflict files and the live grant.
    /// </summary>
    public static IReadOnlyList<IncomingDelta> StageRestoredHistory<T>(
        string previous, string candidate, string owner, string from, string to,
        TypedSyncAccountScope scope, T authority, CancellationToken ct)
        where T : ISyncAuthority, ISyncRecordAuthority
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(from) || string.IsNullOrWhiteSpace(to)
            || from == to || Path.Exists(candidate) || new AccountNoteSaveIntent(previous, owner).Pending().Count > 0)
            throw Unresolved();
        var oldIdentity = owner + "/" + from;
        var newIdentity = owner + "/" + to;
        var source = Path.Combine(previous, "notes");
        var original = File.ReadAllText(Path.Combine(source, SyncJournal.FileName));
        var prior = SyncJournal.Parse(original);
        VerifyOwner(prior, SyncRevision.HashContent(oldIdentity));
        if (prior.PreparedMove != null) throw Unresolved();

        var readOnly = new RestoredRecords(authority, ct);
        SyncedTypedDataStore.StageRestored(Path.Combine(previous, "tables"), Path.Combine(candidate, "tables"), scope, readOnly);
        AccountAttachmentJournal.StageRestored(Path.Combine(previous, "attachments"), Path.Combine(candidate, "attachments"),
            oldIdentity, newIdentity, readOnly, ct);

        var old = SyncJournal.Open(new FolderAssistantStorage(source));
        var destination = Path.Combine(candidate, "notes");
        Directory.CreateDirectory(destination);
        var staged = SyncJournal.Open(new FolderAssistantStorage(destination));
        var next = prior.Clone();
        next.Owner = SyncRevision.HashContent(newIdentity);
        next.Cursor = null;
        var current = new Dictionary<string, IncomingDelta>(StringComparer.Ordinal);
        var visited = new HashSet<string>(StringComparer.Ordinal);
        string? cursor = null;
        long sequence = 0;
        bool unseen = false;
        do
        {
            ct.ThrowIfCancellationRequested();
            var page = authority.Pull(cursor, 32);
            ct.ThrowIfCancellationRequested();
            if ((page.HasMore && page.Deltas.Count == 0) || (cursor != null && string.IsNullOrEmpty(page.NextCursor)) ||
                (page.Deltas.Count > 0 && (string.IsNullOrEmpty(page.NextCursor) || !visited.Add(page.NextCursor))))
                throw Unresolved();
            foreach (var delta in page.Deltas)
            {
                if (delta.Seq <= sequence) throw Unresolved();
                sequence = delta.Seq;
                ValidateDelta(delta);
                if (!IsTextNote(delta.Path)) continue;
                if (!prior.Notes.ContainsKey(delta.NoteId)) { unseen = true; continue; }
                if (current.GetValueOrDefault(delta.NoteId)?.Deleted == true) throw Unresolved();
                current[delta.NoteId] = new(delta.Seq, delta.Revision, delta.Path, delta.Deleted,
                    delta.Content is null ? null : staged.WritePayload(delta.Content)) { Author = delta.Author };
            }
            cursor = page.NextCursor;
            if (!page.HasMore) break;
        } while (true);
        // Let normal pull apply new notes through the vault writer. Existing ids are compared
        // only against the final revision, never an intermediate edit of the restored stream.
        if (!unseen) next.Cursor = cursor;
        if (prior.Ops.Any(op => !prior.Notes.ContainsKey(op.NoteId)) ||
            prior.Incoming.Keys.Any(id => !prior.Notes.ContainsKey(id))) throw Unresolved();
        foreach (var (id, known) in prior.Notes)
        {
            ct.ThrowIfCancellationRequested();
            if (!current.TryGetValue(id, out var head)) throw Unresolved();
            var basis = known.Deleted ? known.DeletedFrom : known.Revision;
            var revision = known.Revision;
            var deleted = known.Deleted;
            var chain = prior.Ops.Where(op => op.NoteId == id).ToArray();
            foreach (var op in chain)
            {
                if (deleted || op.BaseRevision != revision) throw Unresolved();
                if (op.ContentHash is { } hash && staged.WritePayload(old.ReadPayload(hash)) != hash) throw Unresolved();
                revision = op.ResultRevision();
                deleted = op.Kind == SyncOperationKind.Delete;
            }
            var incoming = prior.Incoming.GetValueOrDefault(id);
            // The revision includes path and text, not authorship. An old conflict must
            // match in all respects except its position in the restored history.
            if (incoming != null && (incoming with { Seq = head.Seq }) != head) throw Unresolved();
            if (incoming == null && chain.Length == 0 && known.Revision == head.Revision)
            {
                if (known.Path != head.Path || known.Deleted != head.Deleted) throw Unresolved();
                next.Notes[id] = known with { Seq = head.Seq };
                continue;
            }
            // A predicted revision of an unacknowledged edit is NOT a confirmed base.
            // No new delete, retry or acknowledgement on a missing/ambiguous base.
            if (basis == null || head.Revision == basis && incoming == null) throw Unresolved();
            Block(next, id, SyncOperationStatus.Conflict);
            next.Incoming[id] = head;
            // Only Incoming has a sequence in this history. Retain the local basis, including
            // the tombstone. A later edit must stay a conflict, not resurrect a deleted note.
            next.Notes[id] = known with { Seq = 0 };
        }
        ct.ThrowIfCancellationRequested();
        if (File.ReadAllText(Path.Combine(source, SyncJournal.FileName)) != original) throw Unresolved();
        staged.Commit(next);
        return next.Incoming.Values.ToArray();
    }

    private static InvalidDataException Unresolved() =>
        new("O histórico restaurado exige conferência. A fila anterior foi preservada.");

    // Existing attachment and table readers share the authenticated transport, without
    // exposing any write capability while reconstructing their committed state.
    private sealed class RestoredRecords(ISyncRecordAuthority source, CancellationToken ct) : ISyncRecordAuthority
    {
        public long MaxBodyBytes() => throw Unresolved();
        public RecordPushResult PushRecord(RecordPush push) => throw Unresolved();
        public RecordPage PullRecords(string recordType, string? cursor, int limit)
        {
            ct.ThrowIfCancellationRequested();
            var page = source.PullRecords(recordType, cursor, limit);
            ct.ThrowIfCancellationRequested();
            if ((page.HasMore && page.Deltas.Count == 0) ||
                (page.Deltas.Count != 0 && (string.IsNullOrEmpty(page.NextCursor) || page.NextCursor == cursor)))
                throw Unresolved();
            return page;
        }
    }
}
