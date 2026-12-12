using Urbe.Core.Sync;

namespace Urbe.Core.Tests.Sync;

/// <summary>A faithful in-memory authority: ordered stream, receipts per (replica, op), tombstones, path collisions.</summary>
public sealed class InMemorySyncAuthority : ISyncAuthority, ISyncRecordAuthority
{
    private sealed record Head(string Revision, string Path, string? Content, bool Deleted);

    private readonly object _lock = new();
    private readonly Dictionary<string, Head> _notes = new(StringComparer.Ordinal);
    private readonly List<SyncDelta> _log = [];
    private readonly Dictionary<(string, Guid), (string Fingerprint, SyncPushResult Result)> _receipts = [];

    /// <summary>The next push is recorded durably, then its answer is lost (IOException).</summary>
    public bool LoseNextAck { get; set; }
    public bool Offline { get; set; }
    /// <summary>What an offline call throws; an IOException unless a test needs another kind (like a platform HTTP handler's own).</summary>
    public Func<Exception>? OfflineFailure { get; set; }
    private Exception OfflineError() => OfflineFailure?.Invoke() ?? new IOException("offline");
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
            if (Offline) throw OfflineError();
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

    // ---- generic records (folders, attachments, chunks): a faithful in-memory eco-sync record store

    private sealed record RecHead(string Revision, string? Key, string? Body, bool Deleted, long Seq);
    private readonly Dictionary<(string Type, string Id), RecHead> _records = [];
    private readonly List<RecordDelta> _recLog = [];
    private readonly Dictionary<(string, Guid), (string Fingerprint, RecordPushResult Result)> _recReceipts = [];

    public long MaxBody { get; set; } = 1024 * 1024;
    /// <summary>The record push after this many succeeded ones throws IOException (a connection that drops mid upload); null: never.</summary>
    public int? DropRecordPushAfter { get; set; }
    private int _recordPushes;
    public int RecordPushCalls { get; private set; }
    /// <summary>Changes the body of every chunk served on pull (a corrupted transfer).</summary>
    public bool CorruptChunksOnPull { get; set; }

    public long MaxBodyBytes() { if (Offline) throw OfflineError(); return MaxBody; }
    public IEnumerable<RecordDelta> RecordLog => _recLog.ToList();
    public int RecordsOf(string type) => _records.Count(r => r.Key.Type == type && !r.Value.Deleted);
    public IEnumerable<string> LiveKeys(string type) => _records.Where(r => r.Key.Type == type && !r.Value.Deleted).Select(r => r.Value.Key!);
    public RecHeadView? Record(string type, string id) => _records.TryGetValue((type, id), out var h) ? new RecHeadView(h.Revision, h.Key, h.Body, h.Deleted) : null;
    public sealed record RecHeadView(string Revision, string? Key, string? Body, bool Deleted);

    public RecordPushResult PushRecord(RecordPush r)
    {
        lock (_lock)
        {
            RecordPushCalls++;
            if (Offline) throw OfflineError();
            if (DropRecordPushAfter is { } n && _recordPushes >= n) throw new IOException("conexão caiu");
            var result = DecideRecord(r);
            if (result is RecordPushResult.Accepted) _recordPushes++;
            return result;
        }
    }

    private RecordPushResult DecideRecord(RecordPush r)
    {
        var fp = string.Join('\0', r.OpId, r.RecordType, r.RecordId, r.Kind, r.ExpectedRevision ?? "", r.Revision, r.Key ?? "", r.BodyHash ?? "");
        var key = (r.ReplicaId, r.OpId);
        if (_recReceipts.TryGetValue(key, out var prior))
        {
            if (prior.Fingerprint != fp) return new RecordPushResult.Rejected(SyncRejection.KeyMismatch, "mesma chave, conteúdo diferente");
            return prior.Result is RecordPushResult.Accepted a ? new RecordPushResult.Duplicate(a.Seq, a.Revision) : prior.Result;
        }
        RecordPushResult Store(RecordPushResult res) { _recReceipts[key] = (fp, res); return res; }
        if (r.Body is not null && System.Text.Encoding.UTF8.GetByteCount(r.Body) > MaxBody) return new RecordPushResult.Rejected(SyncRejection.Invalid, "corpo acima do limite (413)");
        if (r.Kind == RecordPushKind.Put && (r.Body is null || SyncRevision.HashContent(r.Body) != r.BodyHash)) return new RecordPushResult.Rejected(SyncRejection.Invalid, "bodyHash não confere");
        _records.TryGetValue((r.RecordType, r.RecordId), out var head);
        if (head is { Deleted: true }) return Store(new RecordPushResult.Rejected(SyncRejection.Tombstoned, "registro excluído"));
        if (head is null && r.ExpectedRevision is not null) return new RecordPushResult.Rejected(SyncRejection.Invalid, "registro desconhecido");
        if (head is null && r.Kind != RecordPushKind.Put) return new RecordPushResult.Rejected(SyncRejection.Invalid, "registro desconhecido");
        if (head is not null && r.ExpectedRevision != head.Revision) return Store(new RecordPushResult.Conflict(head.Revision));
        if (r.Kind != RecordPushKind.Delete && r.Key is not null
            && _records.Any(x => x.Key.Type == r.RecordType && x.Key.Id != r.RecordId && !x.Value.Deleted && string.Equals(x.Value.Key, r.Key, StringComparison.OrdinalIgnoreCase)))
            return Store(new RecordPushResult.Rejected(SyncRejection.PathCollision, "chave em uso"));
        string? body = r.Kind == RecordPushKind.Put ? r.Body : head!.Body;
        if (r.Kind == RecordPushKind.Rekey && (head!.Body is null || SyncRevision.HashContent(head.Body) != r.BodyHash)) return new RecordPushResult.Rejected(SyncRejection.Invalid, "bodyHash não confere");
        long seq = _recLog.Count + 1;
        var next = r.Kind == RecordPushKind.Delete ? new RecHead(r.Revision, head!.Key, null, true, seq) : new RecHead(r.Revision, r.Key, body, false, seq);
        _records[(r.RecordType, r.RecordId)] = next;
        _recLog.Add(new RecordDelta(seq, r.RecordType, r.RecordId, r.Revision, next.Deleted ? null : next.Key, next.Deleted, next.Body));
        return Store(new RecordPushResult.Accepted(seq, r.Revision));
    }

    public RecordPage PullRecords(string recordType, string? cursor, int limit)
    {
        lock (_lock)
        {
            if (Offline) throw OfflineError();
            var after = cursor is null ? 0 : long.Parse(cursor);
            var all = _recLog.Where(d => d.RecordType == recordType && d.Seq > after).ToList();
            var deltas = all.Take(limit).Select(d => CorruptChunksOnPull && d.Body is not null && d.RecordType.StartsWith("numa.blob:") ? d with { Body = Convert.ToBase64String([1, 2, 3]) } : d).ToList();
            var last = deltas.Count == 0 ? after : deltas[^1].Seq;
            return new RecordPage(deltas, last.ToString(), all.Count > deltas.Count);
        }
    }

    public SyncPullPage Pull(string? cursor, int limit)
    {
        lock (_lock)
        {
            if (Offline) throw OfflineError();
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
