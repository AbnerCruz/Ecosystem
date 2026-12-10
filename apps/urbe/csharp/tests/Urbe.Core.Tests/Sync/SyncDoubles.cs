using Urbe.Core.Sync;

namespace Urbe.Core.Tests.Sync;

/// <summary>A faithful in-memory authority: ordered stream, receipts per (replica, op), tombstones, path collisions.</summary>
public sealed class InMemorySyncAuthority : ISyncAuthority
{
    private sealed record Head(string Revision, string Path, string? Content, bool Deleted);

    private readonly object _lock = new();
    private readonly Dictionary<string, Head> _notes = new(StringComparer.Ordinal);
    private readonly List<SyncDelta> _log = [];
    private readonly Dictionary<(string, Guid), (string Fingerprint, SyncPushResult Result)> _receipts = [];

    /// <summary>The next push is recorded durably, then its answer is lost (IOException).</summary>
    public bool LoseNextAck { get; set; }
    public bool Offline { get; set; }
    public int PushCalls { get; private set; }
    public int Revisions => _log.Count;
    public int LiveNotes => _notes.Values.Count(n => !n.Deleted);
    public string? Content(string noteId) => _notes.GetValueOrDefault(noteId)?.Content;
    public string? Revision(string noteId) => _notes.GetValueOrDefault(noteId)?.Revision;
    public IEnumerable<string> LivePaths => _notes.Values.Where(n => !n.Deleted).Select(n => n.Path);

    public SyncPushResult Push(SyncPushRequest request)
    {
        lock (_lock)
        {
            PushCalls++;
            if (Offline) throw new IOException("offline");
            var result = Decide(request);
            if (LoseNextAck) { LoseNextAck = false; throw new IOException("ack perdido"); }
            return result;
        }
    }

    private SyncPushResult Decide(SyncPushRequest r)
    {
        var key = (r.ReplicaId, r.OpId);
        if (_receipts.TryGetValue(key, out var prior))
        {
            if (prior.Fingerprint != r.Fingerprint()) return new SyncPushResult.Rejected(SyncRejection.KeyMismatch, "mesma chave, conteúdo diferente");
            return prior.Result is SyncPushResult.Accepted a ? new SyncPushResult.Duplicate(a.Receipt) : prior.Result;
        }
        SyncPushResult Store(SyncPushResult result) { _receipts[key] = (r.Fingerprint(), result); return result; }
        if (r.Kind == SyncOperationKind.Edit && (r.Content is null || SyncRevision.HashContent(r.Content) != r.ContentHash))
            return new SyncPushResult.Rejected(SyncRejection.Invalid, "conteúdo não confere");
        _notes.TryGetValue(r.NoteId, out var note);
        if (note is { Deleted: true })
            return Store(new SyncPushResult.Rejected(SyncRejection.Tombstoned, "nota excluída"));
        if (note is null && r.BaseRevision is not null) return new SyncPushResult.Rejected(SyncRejection.Invalid, "nota desconhecida");
        if (note is null ? r.Kind != SyncOperationKind.Edit : false) return new SyncPushResult.Rejected(SyncRejection.Invalid, "nota desconhecida");
        if (note is not null && r.BaseRevision != note.Revision)
            return Store(new SyncPushResult.Conflict(new SyncReceipt(r.OpId, r.NoteId, SyncReceiptOutcome.Conflict, note.Revision, _log.Count), note.Revision));
        if (r.Kind != SyncOperationKind.Delete
            && _notes.Any(n => n.Key != r.NoteId && !n.Value.Deleted && string.Equals(n.Value.Path, r.Path, StringComparison.OrdinalIgnoreCase)))
            return Store(new SyncPushResult.Rejected(SyncRejection.PathCollision, "caminho em uso"));
        Head next;
        if (r.Kind == SyncOperationKind.Delete) next = new Head(SyncRevision.Tombstone(r.NoteId), note!.Path, null, true);
        else if (r.Kind == SyncOperationKind.Rename)
        {
            if (SyncRevision.HashContent(note!.Content!) != r.ContentHash) return new SyncPushResult.Rejected(SyncRejection.Invalid, "conteúdo não confere");
            next = new Head(SyncRevision.Of(r.Path, note.Content!), r.Path, note.Content, false);
        }
        else next = new Head(SyncRevision.Of(r.Path, r.Content!), r.Path, r.Content, false);
        _notes[r.NoteId] = next;
        long seq = _log.Count + 1;
        _log.Add(new SyncDelta(seq, r.NoteId, next.Revision, next.Path, next.Deleted, next.Content));
        return Store(new SyncPushResult.Accepted(new SyncReceipt(r.OpId, r.NoteId, SyncReceiptOutcome.Accepted, next.Revision, seq)));
    }

    public SyncPullPage Pull(string? cursor, int limit)
    {
        lock (_lock)
        {
            if (Offline) throw new IOException("offline");
            var after = cursor is null ? 0 : long.Parse(cursor);
            var deltas = _log.Where(d => d.Seq > after).Take(limit).ToList();
            var last = deltas.Count == 0 ? after : deltas[^1].Seq;
            return new SyncPullPage(deltas, last.ToString(), _log.Any(d => d.Seq > last));
        }
    }
}

public sealed class InMemorySyncVault : ISyncVault
{
    private readonly Dictionary<string, SyncLocalNote> _notes = new(StringComparer.Ordinal);
    /// <summary>Puts allowed before one throws (simulated failure while applying a pull); null: never.</summary>
    public int? FailAfterPuts { get; set; }
    private int _puts;

    public IReadOnlyCollection<SyncLocalNote> Notes => _notes.Values;
    public SyncLocalNote? Find(string noteId) => _notes.GetValueOrDefault(noteId);
    public void Remove(string noteId) => _notes.Remove(noteId);

    public void Put(SyncLocalNote note)
    {
        if (FailAfterPuts is { } n && _puts++ >= n) throw new InvalidOperationException("falha ao aplicar localmente");
        _notes[note.NoteId] = note;
    }

    /// <summary>What the person does: saves text in the vault (no sync involved).</summary>
    public void Save(string noteId, string path, string content) => _notes[noteId] = new SyncLocalNote(noteId, path, content);
    public void ResetFailure() { FailAfterPuts = null; _puts = 0; }
}

public sealed class ThrowingAuthority : ISyncAuthority
{
    public SyncPushResult Push(SyncPushRequest request) => throw new InvalidOperationException("a rede não deve ser usada");
    public SyncPullPage Pull(string? cursor, int limit) => throw new InvalidOperationException("a rede não deve ser usada");
}
