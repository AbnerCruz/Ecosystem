using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Urbe.Core.Data.Typed;

namespace Urbe.Core.Sync;

/// <summary>Something sync could not apply, kept visible instead of dropped in silence (NUM-R06). <c>Code</c> is the store's error code.</summary>
public sealed record TypedSyncNotice(string TxId, string Code, string Message);

/// <summary><c>OtherSpace</c>: the store belongs to another sync space than the one asked for, so nothing was sent or received.</summary>
public sealed record TypedSyncSummary(int Pushed, int Pulled, int Applied, int Rejected, int Pending, bool Interrupted, string? Error, bool OtherSpace = false);

/// <summary>
/// Typed data (ADR-0055) that travels between devices over the generic record face of eco-sync v1, with no new wire version and no
/// remote authority over the data: the server only orders transactions.
/// <list type="bullet">
/// <item>Every local transaction is one record of type <see cref="RecordType"/> (<c>recordId</c> = transaction id, body = the
/// transaction's <see cref="DataOp"/>s as <see cref="TypedJson"/>, <c>revision</c> = SHA-256 of the body). It is journaled before it is
/// applied, so it survives a crash and works offline.</item>
/// <item>The <c>confirmed</c> store applies the transactions of the space in the server's order, one by one; a transaction that the
/// store refuses there (conflict, constraint, invalid) is refused the same way on every device, so every device converges to the same
/// data, and the refusal is kept as a <see cref="TypedSyncNotice"/>.</item>
/// <item>The <c>working</c> store, the one the app reads and writes, is the confirmed state plus this device's pending transactions.
/// When another device's transaction arrives, it is rebuilt from a backup of the confirmed store (never by copying live files) and the
/// pending transactions are replayed on top.</item>
/// </list>
/// The journal belongs to one sync space: the first sync binds it, and a sync for another space sends and receives nothing, so a
/// pending transaction of one space can never reach another.
/// Both stores live in app-private storage, never in the vault. Local writes may come from any thread; <see cref="Sync"/> from one at a time.
/// </summary>
public sealed class SyncedTypedDataStore : ITypedDataStore
{
    public const string RecordType = "numa.data.tx";
    public const string BodyFormat = "numa.data.tx/1";
    const string JournalName = "sync.json", ConfirmedName = "confirmed", WorkingName = "working", NextName = "working.next", RebuildName = "rebuild";
    const int MaxNotices = 200;

    readonly object _gate = new();
    readonly string _root;
    readonly FileTypedDataStore _confirmed;
    FileTypedDataStore _working = null!;
    readonly Journal _journal;
    bool _disposed, _otherSpace;

    SyncedTypedDataStore(string root, FileTypedDataStore confirmed, Journal journal)
    { _root = root; _confirmed = confirmed; _journal = journal; }

    /// <summary>Opens (or creates) the synced store under an app-private directory. A second instance on the same directory gets Locked.</summary>
    public static SyncedTypedDataStore Open(string directory)
    {
        Directory.CreateDirectory(directory);
        var confirmed = FileTypedDataStore.Open(Path.Combine(directory, ConfirmedName));
        try
        {
            var store = new SyncedTypedDataStore(directory, confirmed, Journal.Load(Path.Combine(directory, JournalName)));
            store.Rebuild();
            return store;
        }
        catch { confirmed.Dispose(); throw; }
    }

    /// <summary>A local transaction was journaled and applied (raised after the store's lock is released), so a host can schedule a sync.</summary>
    public event Action? Committed;

    public string ReplicaId => _journal.ReplicaId;
    public int PendingCount { get { lock (_gate) return _journal.Pending.Count; } }
    /// <summary>The last sync was asked for another space than the one this store belongs to.</summary>
    public bool BoundToOtherSpace { get { lock (_gate) return _otherSpace; } }
    public IReadOnlyList<TypedSyncNotice> Notices { get { lock (_gate) return _journal.Notices.ToList(); } }

    // ================================================================ ITypedDataStore (reads and writes go to the working store)

    public long Seq { get { lock (_gate) return _working.Seq; } }
    public IReadOnlyList<TypeDef> Types { get { lock (_gate) return _working.Types; } }
    public TypeDef? GetType(string name) { lock (_gate) return _working.GetType(name); }
    public EntityView? Get(string type, string id) { lock (_gate) return _working.Get(type, id); }
    public IReadOnlyList<EntityView> List(string type) { lock (_gate) return _working.List(type); }
    public string ExportCanonical() { lock (_gate) return _working.ExportCanonical(); }
    public BackupInfo Backup(string directory) { lock (_gate) return _working.Backup(directory); }
    public IReadOnlyList<DataOp>? ReadOps(long afterSeq) { lock (_gate) return _working.ReadOps(afterSeq); }

    /// <summary>Journals the transaction (durable, offline), then applies it; a refused transaction leaves no trace in the journal.</summary>
    public CommitResult Commit(IReadOnlyList<DataOp> ops)
    {
        var result = CommitLocal(ops);
        if (result.Seq > 0) Committed?.Invoke();
        return result;
    }

    CommitResult CommitLocal(IReadOnlyList<DataOp> ops)
    {
        ArgumentNullException.ThrowIfNull(ops);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (ops.Count == 0) return _working.Commit(ops); // the store's own refusal of an empty transaction
            var tx = new PendingTx(TxId(ops), ops.ToList(), false);
            if (_journal.Pending.Any(p => p.TxId == tx.TxId)) return _working.Commit(ops);
            _journal.Pending.Add(tx);
            // the journal is written before anything is applied; if it cannot be written, nothing was applied and nothing will be sent
            try { _journal.Save(); }
            catch { _journal.Pending.Remove(tx); throw; }
            CommitResult result;
            try { result = _working.Commit(ops); }
            catch { _journal.Pending.Remove(tx); SaveSoon(); throw; }
            if (result.Seq == 0) { _journal.Pending.Remove(tx); SaveSoon(); } // every op was already known: nothing to send
            return result;
        }
    }

    /// <summary>
    /// Brings the tables of a store kept only on this device (before sync existed) into this one, once, as one local transaction:
    /// each type at its current shape and each record with its stored values. The old files are left as they are. Returns the
    /// number of records brought in; 0 when this store already has data or the old one has none.
    /// </summary>
    public int Adopt(ITypedDataStore local)
    {
        ArgumentNullException.ThrowIfNull(local);
        List<DataOp> ops;
        lock (_gate)
        {
            if (_working.Types.Count > 0 || _journal.Pending.Count > 0 || _journal.Cursor is not null || local.Types.Count == 0) return 0;
            // a type that others point to comes first, so references find their record inside the same transaction
            var order = new List<TypeDef>();
            var left = local.Types.ToList();
            while (left.Count > 0)
            {
                var next = left.FirstOrDefault(t => t.Fields.All(f => f.Kind != FieldKind.Reference || f.RefType == t.Name || !left.Any(l => l.Name == f.RefType))) ?? left[0];
                order.Add(next);
                left.Remove(next);
            }
            ops = [];
            foreach (var t in order) ops.Add(DataOp.CreateType(t with { Version = 1 }, "adopt:" + ReplicaId + ":type:" + t.Name));
            foreach (var t in order)
                foreach (var e in local.List(t.Name))
                {
                    var stored = t.Fields.Where(f => f.Kind != FieldKind.Derived)
                        .ToDictionary(f => f.Name, f => (object?)e.Values.GetValueOrDefault(f.Name)?.DeepClone());
                    ops.Add(DataOp.Insert(t.Name, stored, e.Id, "adopt:" + ReplicaId + ":" + t.Name + ":" + e.Id));
                }
        }
        Commit(ops);
        return ops.Count(o => o.Kind == OpKind.Insert);
    }

    // ================================================================ sync

    /// <summary>
    /// Sends pending transactions, then pulls the space's transactions in order. Network trouble stops it without losing anything.
    /// <paramref name="space"/> names the server and space that <paramref name="authority"/> talks to; the first sync binds the store to
    /// it, and a sync for another space touches neither the network nor the data.
    /// </summary>
    public TypedSyncSummary Sync(ISyncRecordAuthority authority, string space, int pageSize = 200)
    {
        ArgumentNullException.ThrowIfNull(authority);
        ArgumentException.ThrowIfNullOrWhiteSpace(space);
        int pushed = 0, pulled = 0, applied = 0, rejected = 0;
        var rebuild = false;
        try
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                var key = SpaceKey(space);
                if (_journal.Space is null) { _journal.Space = key; _journal.Save(); }
                _otherSpace = _journal.Space != key;
                if (_otherSpace)
                    return new TypedSyncSummary(0, 0, 0, 0, _journal.Pending.Count, false, "Estas tabelas pertencem a outro espaço de sincronização; nada foi enviado nem recebido.", OtherSpace: true);
                if (_journalStale) { _journal.Save(); _journalStale = false; }
            }
            List<PendingTx> toSend;
            lock (_gate) toSend = _journal.Pending.Where(p => !p.Pushed).ToList();
            foreach (var tx in toSend)
            {
                var body = Body(tx.Ops);
                var hash = Sha256Hex(body);
                var result = authority.PushRecord(new RecordPush(ReplicaId, WireOpId(tx.TxId), RecordType, tx.TxId, RecordPushKind.Put, null, hash, null, body, hash));
                lock (_gate)
                {
                    switch (result)
                    {
                        case RecordPushResult.Accepted or RecordPushResult.Duplicate:
                            tx.Pushed = true; pushed++;
                            break;
                        case RecordPushResult.Conflict c when c.CanonicalRevision == hash:
                            tx.Pushed = true; pushed++;           // already there with the same content (an earlier send whose answer was lost)
                            break;
                        case RecordPushResult.Conflict:
                            Drop(tx, "conflict", "Outra transação com o mesmo id já está no servidor; esta não foi enviada.");
                            rebuild = true;
                            break;
                        case RecordPushResult.Rejected r:
                            Drop(tx, "refused", "O servidor recusou a transação: " + r.Message);
                            rebuild = true;
                            break;
                    }
                    _journal.Save();
                }
            }

            while (true)
            {
                string? cursor;
                lock (_gate) cursor = _journal.Cursor;
                var page = authority.PullRecords(RecordType, cursor, pageSize);
                lock (_gate)
                {
                    foreach (var d in page.Deltas)
                    {
                        if (d.RecordType != RecordType || d.Deleted || d.Body is null) continue;
                        pulled++;
                        var mine = _journal.Pending.FirstOrDefault(p => p.TxId == d.RecordId);
                        if (mine is null) rebuild = true;
                        else _journal.Pending.Remove(mine);
                        List<DataOp> ops;
                        try { ops = ParseBody(d.Body); }
                        catch (Exception e)
                        {
                            Note(d.RecordId, "invalid", "Transação ilegível: " + e.Message); rejected++;
                            if (mine is not null) rebuild = true;
                            continue;
                        }
                        try { if (_confirmed.Commit(ops).Seq > 0) applied++; }
                        catch (DataStoreException e)
                        {
                            // refused the same way on every device: the data still converges, and the refusal stays visible
                            Note(d.RecordId, e.Code.ToString().ToLowerInvariant(), Describe(e)); rejected++;
                            if (mine is not null) rebuild = true;
                        }
                    }
                    _journal.Cursor = page.NextCursor ?? _journal.Cursor;
                    _journal.Save();
                }
                if (!page.HasMore) break;
            }
            if (rebuild) lock (_gate) Rebuild();
            return new TypedSyncSummary(pushed, pulled, applied, rejected, PendingCount, false, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or TimeoutException or HttpRequestException or SyncProtocolException)
        {
            if (rebuild) lock (_gate) Rebuild();
            return new TypedSyncSummary(pushed, pulled, applied, rejected, PendingCount, true, e.Message);
        }
    }

    /// <summary>Working = backup of the confirmed store, restored into a fresh folder, plus the pending transactions replayed in order.</summary>
    void Rebuild()
    {
        string next = Path.Combine(_root, NextName), backup = Path.Combine(_root, RebuildName), working = Path.Combine(_root, WorkingName);
        DeleteDir(next); DeleteDir(backup);
        var info = _confirmed.Backup(backup);
        FileTypedDataStore.Restore(info.Path, next);
        DeleteDir(backup);
        var changed = false;
        using (var fresh = FileTypedDataStore.Open(next))
        {
            foreach (var tx in _journal.Pending.ToList())
            {
                try { fresh.Commit(tx.Ops); }
                catch (DataStoreException e)
                {
                    // Not sent yet: it can never apply anywhere, so it leaves the journal with a visible notice.
                    // Already sent: the confirmed store decides when it comes back, the same way on every device.
                    if (!tx.Pushed) { Drop(tx, e.Code.ToString().ToLowerInvariant(), Describe(e)); changed = true; }
                }
            }
        }
        _working?.Dispose();
        DeleteDir(working);
        Directory.Move(next, working);
        _working = FileTypedDataStore.Open(working);
        if (changed) _journal.Save();
    }

    /// <summary>After a refused commit the journal on disk may still hold the transaction; the next save (any sync) writes the truth.</summary>
    void SaveSoon()
    {
        try { _journal.Save(); _journalStale = false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _journalStale = true; }
    }

    bool _journalStale;

    static string SpaceKey(string space) => Sha256Hex("numa.data.space/1\n" + space)[..32];

    void Drop(PendingTx tx, string code, string message) { _journal.Pending.Remove(tx); Note(tx.TxId, code, message); }

    void Note(string txId, string code, string message)
    {
        if (_journal.Notices.Any(n => n.TxId == txId && n.Code == code)) return;
        _journal.Notices.Add(new TypedSyncNotice(txId, code, message));
        if (_journal.Notices.Count > MaxNotices) _journal.Notices.RemoveAt(0);
    }

    static string Describe(DataStoreException e) =>
        e.Conflicts.Count == 0 ? e.Message
            : e.Message + " " + string.Join("; ", e.Conflicts.Select(c => $"{c.Type}.{c.Field} em '{c.Id}': atual {c.CurrentValue?.ToJsonString() ?? "vazio"}, tentado {c.AttemptedValue?.ToJsonString() ?? "vazio"}"));

    // ================================================================ record format

    /// <summary>Stable id of a transaction: the same ops always give the same record, so a retry is a duplicate, never a second write.</summary>
    public static string TxId(IReadOnlyList<DataOp> ops) => "tx-" + Sha256Hex(string.Join("\n", ops.Select(o => o.OpId)))[..40];

    public static string Body(IReadOnlyList<DataOp> ops) =>
        new JsonObject { ["format"] = BodyFormat, ["ops"] = new JsonArray(ops.Select(o => (JsonNode)TypedJson.OpToJson(o)).ToArray()) }.ToJsonString();

    public static List<DataOp> ParseBody(string body)
    {
        var node = TypedJson.ParseOrCorrupt(body);
        if (node["format"]?.GetValue<string>() != BodyFormat) throw new DataStoreException(DataErrorCode.Invalid, "Formato de transação desconhecido.");
        if (node["ops"] is not JsonArray ops || ops.Count == 0) throw new DataStoreException(DataErrorCode.Invalid, "Transação sem operações.");
        return ops.Select(o => TypedJson.OpFromJson(o ?? throw new DataStoreException(DataErrorCode.Invalid, "Operação vazia."))).ToList();
    }

    static Guid WireOpId(string txId) => new(SHA256.HashData(Encoding.UTF8.GetBytes(txId)).AsSpan(0, 16));
    static string Sha256Hex(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();

    static void DeleteDir(string dir) { if (Directory.Exists(dir)) Directory.Delete(dir, true); }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _working?.Dispose(); _confirmed.Dispose();
        }
    }

    // ================================================================ journal (cursor, pending transactions, notices)

    sealed class PendingTx(string txId, List<DataOp> ops, bool pushed)
    {
        public string TxId { get; } = txId;
        public List<DataOp> Ops { get; } = ops;
        public bool Pushed { get; set; } = pushed;
    }

    sealed class Journal
    {
        string _path = "";
        public string ReplicaId { get; private set; } = "";
        public string? Cursor { get; set; }
        /// <summary>Hash of the server and space this journal belongs to (null until the first sync).</summary>
        public string? Space { get; set; }
        public List<PendingTx> Pending { get; } = [];
        public List<TypedSyncNotice> Notices { get; } = [];

        public static Journal Load(string path)
        {
            var j = new Journal { _path = path };
            if (!File.Exists(path)) { j.ReplicaId = "typed-" + Guid.NewGuid().ToString("N")[..20]; j.Save(); return j; }
            var n = TypedJson.ParseOrCorrupt(File.ReadAllText(path, Encoding.UTF8));
            j.ReplicaId = n["replicaId"]?.GetValue<string>() ?? throw new DataStoreException(DataErrorCode.Corrupt, "Diário de sync sem replicaId.");
            j.Cursor = n["cursor"]?.GetValue<string>();
            j.Space = n["space"]?.GetValue<string>();
            foreach (var p in n["pending"]?.AsArray() ?? [])
                j.Pending.Add(new PendingTx(p!["txId"]!.GetValue<string>(), p["ops"]!.AsArray().Select(o => TypedJson.OpFromJson(o!)).ToList(), p["pushed"]!.GetValue<bool>()));
            foreach (var x in n["notices"]?.AsArray() ?? [])
                j.Notices.Add(new TypedSyncNotice(x!["txId"]!.GetValue<string>(), x["code"]!.GetValue<string>(), x["message"]!.GetValue<string>()));
            return j;
        }

        /// <summary>Atomic: written to a temporary file, flushed to disk, then moved over the old journal.</summary>
        public void Save()
        {
            var o = new JsonObject
            {
                ["format"] = "numa.data.sync-journal/1", ["replicaId"] = ReplicaId, ["cursor"] = Cursor, ["space"] = Space,
                ["pending"] = new JsonArray(Pending.Select(p => (JsonNode)new JsonObject
                {
                    ["txId"] = p.TxId, ["pushed"] = p.Pushed,
                    ["ops"] = new JsonArray(p.Ops.Select(op => (JsonNode)TypedJson.OpToJson(op)).ToArray()),
                }).ToArray()),
                ["notices"] = new JsonArray(Notices.Select(x => (JsonNode)new JsonObject { ["txId"] = x.TxId, ["code"] = x.Code, ["message"] = x.Message }).ToArray()),
            };
            var tmp = _path + ".partial";
            var bytes = Encoding.UTF8.GetBytes(o.ToJsonString());
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None)) { fs.Write(bytes); fs.Flush(true); }
            File.Move(tmp, _path, overwrite: true);
        }
    }
}
