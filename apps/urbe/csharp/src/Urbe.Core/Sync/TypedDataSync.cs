using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Urbe.Core.Data.Typed;

namespace Urbe.Core.Sync;

/// <summary>Something sync could not apply, kept visible instead of dropped in silence (NUM-R06). <c>Code</c> is the store's error code.</summary>
public sealed record TypedSyncNotice(string TxId, string Code, string Message);

/// <summary><c>OtherSpace</c>: the store belongs to another sync space than the one asked for, so nothing was sent or received.</summary>
/// <summary>
/// A change that the journal holds but the table store could not apply because its storage failed (not because the data's rules
/// refused it). It is not lost and not failed: it is applied once the storage works again (tried at each sync and reopening).
/// </summary>
public sealed class TypedChangeKeptException(Exception inner) : DataStoreException(DataErrorCode.Io,
    "Não foi possível salvar esta alteração na tabela agora. Ela ficou guardada neste aparelho e entra na tabela quando o armazenamento voltar a funcionar; o app tenta de novo ao sincronizar e ao reabrir.", inner: inner);

/// <summary>Identity and space already verified by the app host; this value does not authenticate a session.</summary>
public sealed record TypedSyncAccountScope(string Issuer, string Subject, string ServiceInstance, string Space)
{
    internal string Key()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Issuer);
        ArgumentException.ThrowIfNullOrWhiteSpace(Subject);
        ArgumentException.ThrowIfNullOrWhiteSpace(ServiceInstance);
        ArgumentException.ThrowIfNullOrWhiteSpace(Space);
        return "eco-account/1\n" + System.Text.Json.JsonSerializer.Serialize(new[] { Issuer, Subject, ServiceInstance, Space });
    }
}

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
    const string AccountSpacePrefix = "eco-account/1:";
    const int SpaceKeyLength = 32;

    readonly object _gate = new();
    readonly string _root;
    readonly FileTypedDataStore _confirmed;
    FileTypedDataStore _working = null!;
    readonly Journal _journal;
    bool _disposed, _otherSpace;
    Action<IReadOnlyList<DataOp>>? _beforeReplay;

    SyncedTypedDataStore(string root, FileTypedDataStore confirmed, Journal journal)
    { _root = root; _confirmed = confirmed; _journal = journal; }

    /// <summary>Opens (or creates) the synced store under an app-private directory. A second instance on the same directory gets Locked.</summary>
    public static SyncedTypedDataStore Open(string directory) => Open(directory, beforeReplay: null);

    /// <summary>
    /// Opens an account-owned queue in private storage. A new queue durably records its owner before returning;
    /// existing unbound or differently bound data is never adopted here. The host must supply a verified scope
    /// and a caller-private directory dedicated to typed sync, not the local-only typed store directory.
    /// </summary>
    public static SyncedTypedDataStore OpenForAccount(string directory, TypedSyncAccountScope scope)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return Open(directory, beforeReplay: null, accountSpace: AccountSpaceKey(scope));
    }

    // No transaction is moved out of the previous replica. Prove that the restored history
    // still contains the complete, committed state. Never rebuild inside the only local copy.
    internal static void StageRestored(string previous, string candidate, TypedSyncAccountScope scope,
        ISyncRecordAuthority authority)
    {
        var path = Path.Combine(previous, JournalName);
        if (!File.Exists(path)) throw new InvalidDataException("Diário de tabelas ausente.");
        var journal = Journal.Load(path);
        if (journal.Space != AccountSpaceKey(scope) || journal.Pending.Count != 0 || journal.Notices.Count != 0)
            throw new InvalidDataException("As tabelas precisam de conferência antes de retomar.");
        var saved = FileTypedDataStore.ReadSnapshotForExport(Path.Combine(previous, ConfirmedName));
        var visible = FileTypedDataStore.ReadSnapshotForExport(Path.Combine(previous, WorkingName));
        if (saved is null || visible is null || !saved.AsSpan().SequenceEqual(visible))
            throw new InvalidDataException("Há alterações locais nas tabelas.");
        using var fresh = OpenForAccount(candidate, scope);
        if (fresh._confirmed.ConsistentSnapshot().AsSpan().SequenceEqual(saved)) return;
        var result = fresh.SyncForAccount(authority, scope);
        if (result is not { Interrupted: false, OtherSpace: false, Pushed: 0, Rejected: 0, Pending: 0 } ||
            !fresh._confirmed.ConsistentSnapshot().AsSpan().SequenceEqual(saved))
            throw new InvalidDataException("As tabelas não coincidem com o histórico restaurado.");
    }

    /// <summary>Test seam: <paramref name="beforeReplay"/> runs before each pending transaction is replayed by a rebuild (it may throw to simulate a storage failure).</summary>
    internal static SyncedTypedDataStore Open(string directory, Action<IReadOnlyList<DataOp>>? beforeReplay, string? accountSpace = null)
    {
        Directory.CreateDirectory(directory);
        var confirmed = FileTypedDataStore.Open(Path.Combine(directory, ConfirmedName));
        try
        {
            var path = Path.Combine(directory, JournalName);
            // A missing journal erases both ownership and pending edits. Even a local open must
            // stop before Rebuild replaces the only remaining working copy with confirmed data.
            if (!File.Exists(path) &&
                (confirmed.Seq != 0 || Directory.EnumerateFileSystemEntries(directory)
                    .Select(Path.GetFileName)
                    .Any(name => name != ConfirmedName && (accountSpace is not null ||
                        name is WorkingName or NextName or RebuildName or "sync.json.partial"))))
                throw new IOException("Há dados sem diário de sincronização. Restaure o diário original antes de reabrir.");

            var journal = Journal.Load(path, accountSpace);
            if ((accountSpace is not null && journal.Space != accountSpace) ||
                (accountSpace is null && journal.Space?.StartsWith(AccountSpacePrefix, StringComparison.Ordinal) == true))
                throw new IOException("Esta fila não pertence à conta e ao espaço selecionados.");
            var store = new SyncedTypedDataStore(directory, confirmed, journal) { _beforeReplay = beforeReplay };
            store.Rebuild();
            return store;
        }
        catch { confirmed.Dispose(); throw; }
    }

    /// <summary>
    /// The store in <paramref name="directory"/> has synced before: its journal on disk is bound to a sync space. Reads only, creates
    /// nothing; a missing or unreadable journal is not bound. A store that was only opened (offline, or before sync was set up) is not.
    /// </summary>
    public static bool HasBoundSpace(string directory)
    {
        var path = Path.Combine(directory, JournalName);
        try
        {
            if (!File.Exists(path)) return false;
            return JsonNode.Parse(File.ReadAllText(path, Encoding.UTF8)) is JsonObject o
                && o["space"] is JsonValue v && v.TryGetValue<string>(out var space) && !string.IsNullOrEmpty(space);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException) { return false; }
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
    public byte[] PortableSnapshot() { lock (_gate) return _working.PortableSnapshot(); }
    public BackupInfo Backup(string directory) { lock (_gate) return _working.Backup(directory); }
    public IReadOnlyList<DataOp>? ReadOps(long afterSeq) { lock (_gate) return _working.ReadOps(afterSeq); }

    /// <summary>Journals the transaction (durable, offline), then applies it; a refused transaction leaves no trace in the journal.</summary>
    public CommitResult Commit(IReadOnlyList<DataOp> ops)
    {
        CommitResult result;
        try { result = CommitLocal(ops, splittable: false); }
        catch (TypedChangeKeptException) { Committed?.Invoke(); throw; }   // kept in the journal: a sync is what applies it
        if (result.Seq > 0) Committed?.Invoke();
        return result;
    }

    CommitResult CommitLocal(IReadOnlyList<DataOp> ops, bool splittable)
    {
        ArgumentNullException.ThrowIfNull(ops);
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (ops.Count == 0) return _working.Commit(ops); // the store's own refusal of an empty transaction
            var tx = new PendingTx(TxId(ops), ops.ToList(), false, splittable);
            if (_journal.Pending.Any(p => p.TxId == tx.TxId)) return _working.Commit(ops);
            _journal.Pending.Add(tx);
            // the journal is written before anything is applied; if it cannot be written, nothing was applied and nothing will be sent
            try { _journal.Save(); }
            catch { _journal.Pending.Remove(tx); throw; }
            CommitResult result;
            try { result = _working.Commit(ops); }
            catch (DataStoreException e) when (IsStorageFailure(e))
            {
                // The storage failed, not the change: the journal already holds it durably. Contract: the outcome is "kept, applied
                // later" (once the storage works again; it is tried at each sync and reopening), and the caller is told exactly that. Undoing it here could not be made
                // durable either, and a reopened app would then revive a change that the screen called failed.
                _needsRebuild = true;
                throw new TypedChangeKeptException(e);
            }
            catch { _journal.Pending.Remove(tx); SaveSoon(); throw; }   // refused by the data's own rules: a definitive failure
            if (result.Seq == 0) { _journal.Pending.Remove(tx); SaveSoon(); } // every op was already known: nothing to send
            return result;
        }
    }

    /// <summary>
    /// Brings the tables of a store kept only on this device (before sync existed) into this one, once, as one local transaction:
    /// each type at its current shape and each record with its stored values. A record is inserted after the records it points to,
    /// whatever their ids; a reference inside a cycle is set by an update after every record exists. The old files are left as they
    /// are. Revisions start again at 1 (the history before sync is not carried). The transaction may be sent in several parts when
    /// the server's body limit asks for it. Returns the number of records brought in; 0 when this store already has data or the old
    /// one has none.
    /// </summary>
    public int Adopt(ITypedDataStore local)
    {
        ArgumentNullException.ThrowIfNull(local);
        return CopyInitial(local.Types, local.List, null, CancellationToken.None);
    }

    /// <summary>Explicit import only. Reuse the existing local transaction, never the source's owner, cursor or operation IDs.</summary>
    public int CopyFirstTables(FileTypedDataStore.BackupTables backup, TypedSyncAccountScope scope, CancellationToken ct) =>
        CopyInitial(backup.Types, backup.List, AccountSpaceKey(scope), ct);

    int CopyInitial(IReadOnlyList<TypeDef> source, Func<string, IReadOnlyList<EntityView>> list,
        string? expectedAccount, CancellationToken ct)
    {
        List<DataOp> ops;
        int inserted;
        bool committed;
        lock (_gate)
        {
            ct.ThrowIfCancellationRequested();
            var empty = _working.Types.Count == 0 && _journal.Pending.Count == 0;
            if (expectedAccount == null)
            {
                if (!empty || _journal.Cursor is not null || source.Count == 0) return 0;
            }
            // A first successful empty pull already has a cursor. Preserve it. Any data,
            // notice or prior transaction disqualifies this destination, including a retry.
            else if (!empty || _journal.Space != expectedAccount || _otherSpace || _needsRebuild ||
                _working.Seq != 0 || _confirmed.Seq != 0 || _journal.Notices.Count > 0 || source.Count == 0)
                throw new DataStoreException(DataErrorCode.Constraint,
                    "O cofre da conta precisa estar sem tabelas ou alterações de tabela anteriores.");
            // a type that others point to comes first, so references find their record inside the same transaction. Types that point
            // at each other (a cycle made by a migration) cannot all come first: the one taken out of the cycle is created without its
            // references to types not created yet, and those fields are added by a migration once every type exists, before any record.
            var order = new List<TypeDef>();
            var deferred = new List<(string Type, List<FieldDef> Fields)>();
            var left = source.ToList();
            while (left.Count > 0)
            {
                bool Pending(FieldDef f, TypeDef of) => f.Kind == FieldKind.Reference && f.RefType != of.Name && left.Any(l => l.Name == f.RefType);
                var next = left.FirstOrDefault(c => !c.Fields.Any(f => Pending(f, c)));
                if (next is null)
                {
                    var cut = left[0];
                    var back = cut.Fields.Where(f => Pending(f, cut)).ToList();
                    deferred.Add((cut.Name, back));
                    next = cut with { Fields = cut.Fields.Where(f => !back.Contains(f)).ToList() };
                    left.RemoveAt(0);
                }
                else left.Remove(next);
                order.Add(next);
            }
            ops = [];
            foreach (var t in order) ops.Add(DataOp.CreateType(t with { Version = 1 }, "adopt:" + ReplicaId + ":type:" + t.Name));
            foreach (var (type, fields) in deferred)
                ops.Add(DataOp.Migrate(type, 1, fields.Select(f => new MigrationStep(MigrationKind.AddField, f)).ToList(),
                    "adopt:" + ReplicaId + ":type:" + type + ":refs"));
            order = order.Select(t => source.First(l => l.Name == t.Name)).ToList();   // records are placed with the whole shape

            // records in dependency order (depth first: what a record points to goes in before it)
            var types = order.ToDictionary(t => t.Name);
            var all = new Dictionary<(string Type, string Id), EntityView>();
            foreach (var t in order) foreach (var e in list(t.Name)) all[(t.Name, e.Id)] = e;
            var state = new Dictionary<(string, string), int>();   // 1 = being placed, 2 = placed
            var later = new List<(string Type, string Id, string Field, JsonNode? Value)>();
            void Place((string Type, string Id) key)
            {
                if (state.TryGetValue(key, out var st) && st != 0) return;
                state[key] = 1;
                var t = types[key.Type];
                var e = all[key];
                var stored = new Dictionary<string, object?>();
                foreach (var f in t.Fields.Where(f => f.Kind != FieldKind.Derived))
                {
                    var v = e.Values.GetValueOrDefault(f.Name)?.DeepClone();
                    if (f.Kind == FieldKind.Reference && v is JsonValue jv && jv.TryGetValue<string>(out var target) && all.ContainsKey((f.RefType!, target)))
                    {
                        var dep = (f.RefType!, target);
                        if (dep != key && state.GetValueOrDefault(dep) == 1 && !f.Required) { later.Add((key.Type, key.Id, f.Name, v)); v = null; }
                        else if (dep != key) Place(dep);
                    }
                    stored[f.Name] = v;
                }
                ops.Add(DataOp.Insert(key.Type, stored, key.Id, "adopt:" + ReplicaId + ":" + key.Type + ":" + key.Id));
                state[key] = 2;
            }
            foreach (var key in all.Keys) Place(key);
            inserted = all.Count;
            foreach (var g in later.GroupBy(l => (l.Type, l.Id)))
                ops.Add(DataOp.Update(g.Key.Type, g.Key.Id, 1, g.ToDictionary(x => x.Field, x => (object?)x.Value),
                    "adopt:" + ReplicaId + ":" + g.Key.Type + ":" + g.Key.Id + ":refs"));
            ct.ThrowIfCancellationRequested();
            committed = CommitLocal(ops, splittable: true).Seq > 0;
        }
        if (committed) Committed?.Invoke();
        return inserted;
    }

    // ================================================================ sync

    /// <summary>Syncs an account-owned queue only when it was previously opened with the same verified scope.</summary>
    public TypedSyncSummary SyncForAccount(ISyncRecordAuthority authority, TypedSyncAccountScope scope, int pageSize = 200)
    {
        ArgumentNullException.ThrowIfNull(scope);
        return SyncCore(authority, AccountSpaceKey(scope), pageSize, allowFirstBinding: false);
    }

    /// <summary>
    /// Sends pending transactions, then pulls the space's transactions in order. Network trouble stops it without losing anything.
    /// <paramref name="space"/> names the server and space that <paramref name="authority"/> talks to; the first sync binds the store to
    /// it, and a sync for another space touches neither the network nor the data.
    /// </summary>
    public TypedSyncSummary Sync(ISyncRecordAuthority authority, string space, int pageSize = 200)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(space);
        return SyncCore(authority, SpaceKey(space), pageSize, allowFirstBinding: true);
    }

    static string AccountSpaceKey(TypedSyncAccountScope scope) => AccountSpacePrefix + SpaceKey(scope.Key());

    TypedSyncSummary SyncCore(ISyncRecordAuthority authority, string key, int pageSize, bool allowFirstBinding)
    {
        ArgumentNullException.ThrowIfNull(authority);
        int pushed = 0, pulled = 0, applied = 0, rejected = 0;
        var rebuild = false;
        try
        {
            lock (_gate)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                if (_journal.Space is null && allowFirstBinding)
                {
                    // bound only once the binding is on disk: a failed write leaves the store unbound, so a retry in this session cannot send on a binding that a restart would forget
                    _journal.Space = key;
                    try { _journal.Save(); }
                    catch { _journal.Space = null; throw; }
                }
                _otherSpace = _journal.Space != key;
                if (_otherSpace)
                    return new TypedSyncSummary(0, 0, 0, 0, _journal.Pending.Count, false, "Estas tabelas pertencem a outro espaço de sincronização; nada foi enviado nem recebido.", OtherSpace: true);
                if (_journalStale) { _journal.Save(); _journalStale = false; }
                rebuild = _needsRebuild;   // a change kept after a storage failure is applied by the rebuild at the end
            }
            List<PendingTx> toSend;
            lock (_gate) toSend = _journal.Pending.Where(p => !p.Pushed).ToList();
            long? max = null;
            for (var i = 0; i < toSend.Count; i++)
            {
                var tx = toSend[i];
                var body = Body(tx.Ops);
                max ??= authority.MaxBodyBytes();
                if (Encoding.UTF8.GetByteCount(body) > max)
                {
                    lock (_gate)
                    {
                        var at = _journal.Pending.IndexOf(tx);
                        if (tx.Splittable && tx.Ops.Count > 1 && at >= 0)
                        {
                            // an adopted table is many independent records: it goes in parts, in the same order, and reads the same
                            var parts = Split(tx.Ops, max.Value).Select(p => new PendingTx(TxId(p), p, false, true)).ToList();
                            _journal.Pending.RemoveAt(at);
                            _journal.Pending.InsertRange(at, parts);
                            toSend.InsertRange(i + 1, parts);
                        }
                        else
                            // kept here, visible and unsent: refusing it would make it vanish from the table on this device
                            Note(tx.TxId, "too-large", "Alteração maior que o limite do servidor; ela continua neste aparelho e não vai para os outros.");
                        _journal.Save();
                    }
                    continue;
                }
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
                        if (d.RecordType != RecordType) continue;
                        var mine = _journal.Pending.FirstOrDefault(p => p.TxId == d.RecordId);
                        // TxId identifies the operation ids, not their values. Only the exact
                        // transaction we queued may settle it and advance the pull cursor.
                        if (mine is not null && (d.Deleted || d.Body is null ||
                            d.Body != Body(mine.Ops) || d.Revision != Sha256Hex(d.Body)))
                            throw new SyncProtocolException("Transação recebida não confere com a alteração pendente.");
                        if (d.Deleted || d.Body is null) continue;
                        pulled++;
                        var mineAt = mine is null ? -1 : _journal.Pending.IndexOf(mine);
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
                        catch (DataStoreException e) when (IsStorageFailure(e))
                        {
                            // This device's storage failed, not the transaction: stop here without moving the cursor, so the same
                            // transaction is received again once the storage works (the ones before it are already applied and
                            // come back as known operations). Nothing is noted as refused, and a pending one of ours stays pending.
                            if (mine is not null) _journal.Pending.Insert(mineAt, mine);
                            throw new IOException("Não foi possível gravar as tabelas neste aparelho: " + e.Message, e);
                        }
                        catch (DataStoreException e)
                        {
                            // refused the same way on every device: the data still converges, and the refusal stays visible
                            Note(d.RecordId, e.Code.ToString().ToLowerInvariant(), Describe(e)); rejected++;
                            if (mine is not null) rebuild = true;
                        }
                    }
                    var next = page.NextCursor ?? _journal.Cursor;
                    // An interrupted save can leave the in-memory cursor ahead of disk.
                    if (page.Deltas.Count != 0 || next != _journal.Cursor || _journal.SaveIncomplete)
                    {
                        _journal.Cursor = next;
                        _journal.Save();
                    }
                }
                if (!page.HasMore) break;
            }
            if (rebuild) lock (_gate) Rebuild();
            return new TypedSyncSummary(pushed, pulled, applied, rejected, PendingCount, false, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or TimeoutException or HttpRequestException or SyncProtocolException)
        {
            if (rebuild)
                lock (_gate)
                {
                    try { Rebuild(); }
                    catch (Exception again) when (again is IOException or UnauthorizedAccessException) { /* kept for the next sync or reopening */ }
                }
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
        // Refusals are published only once the whole rebuild has succeeded: a storage failure later in the replay leaves every
        // pending transaction, and the journal, exactly as they were.
        var refused = new List<(PendingTx Tx, string Code, string Message)>();
        using (var fresh = FileTypedDataStore.Open(next))
        {
            foreach (var tx in _journal.Pending.ToList())
            {
                try { _beforeReplay?.Invoke(tx.Ops); fresh.Commit(tx.Ops); }
                catch (DataStoreException e) when (IsStorageFailure(e))
                {
                    // the storage failed, not the transaction: keep every pending one and the working store as it was
                    fresh.Dispose();
                    DeleteDir(next);
                    _needsRebuild = true;
                    throw new IOException("Não foi possível reconstruir as tabelas neste aparelho: " + e.Message, e);
                }
                catch (DataStoreException e)
                {
                    // Not sent yet: it can never apply anywhere, so it leaves the journal with a visible notice.
                    // Already sent: the confirmed store decides when it comes back, the same way on every device.
                    if (!tx.Pushed) refused.Add((tx, e.Code.ToString().ToLowerInvariant(), Describe(e)));
                }
            }
        }
        _working?.Dispose();
        DeleteDir(working);
        Directory.Move(next, working);
        _working = FileTypedDataStore.Open(working);
        foreach (var (tx, code, message) in refused) Drop(tx, code, message);
        if (refused.Count > 0) _journal.Save();
        _needsRebuild = false;
    }

    /// <summary>After a refused commit the journal on disk may still hold the transaction; the next save (any sync) writes the truth.</summary>
    void SaveSoon()
    {
        try { _journal.Save(); _journalStale = false; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { _journalStale = true; }
    }

    bool _journalStale, _needsRebuild;

    /// <summary>The device's storage failed (not the data's rules): the transaction is kept and tried again, never noted as refused.</summary>
    static bool IsStorageFailure(DataStoreException e) => e.Code is DataErrorCode.Io or DataErrorCode.Locked or DataErrorCode.Corrupt;

    static string SpaceKey(string space) => Sha256Hex("numa.data.space/1\n" + space)[..SpaceKeyLength];

    /// <summary>Consecutive parts whose bodies fit under <paramref name="max"/> bytes (a single operation above it stays alone).</summary>
    static List<List<DataOp>> Split(List<DataOp> ops, long max)
    {
        var parts = new List<List<DataOp>>();
        var current = new List<DataOp>();
        long size = Encoding.UTF8.GetByteCount(Body([]));
        foreach (var op in ops)
        {
            long add = Encoding.UTF8.GetByteCount(TypedJson.OpToJson(op).ToJsonString()) + 1;
            if (current.Count > 0 && size + add > max) { parts.Add(current); current = []; size = Encoding.UTF8.GetByteCount(Body([])); }
            current.Add(op); size += add;
        }
        if (current.Count > 0) parts.Add(current);
        return parts;
    }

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

    sealed class PendingTx(string txId, List<DataOp> ops, bool pushed, bool splittable)
    {
        public string TxId { get; } = txId;
        public List<DataOp> Ops { get; } = ops;
        public bool Pushed { get; set; } = pushed;
        /// <summary>Independent records (an adoption), so it may go to the server in parts.</summary>
        public bool Splittable { get; } = splittable;
    }

    sealed class Journal
    {
        const string Format = "numa.data.sync-journal/1";
        string _path = "";
        public bool SaveIncomplete { get; private set; }
        public string ReplicaId { get; private set; } = "";
        public string? Cursor { get; set; }
        /// <summary>Hash of the server and space this journal belongs to (null until the first sync).</summary>
        public string? Space { get; set; }
        public List<PendingTx> Pending { get; } = [];
        public List<TypedSyncNotice> Notices { get; } = [];

        public static Journal Load(string path, string? initialSpace = null)
        {
            var j = new Journal { _path = path, Space = initialSpace };
            if (!File.Exists(path)) { j.ReplicaId = "typed-" + Guid.NewGuid().ToString("N")[..20]; j.Save(); return j; }
            var n = TypedJson.ParseOrCorrupt(File.ReadAllText(path, Encoding.UTF8));
            // Rebuild replaces the working copy. Only an explicit empty array in a known
            // journal can establish that there are no queued edits to replay.
            if (n is not JsonObject journal || n["format"] is not JsonValue version ||
                !version.TryGetValue<string>(out var format) || format != Format ||
                n["pending"] is not JsonArray pending)
                throw new DataStoreException(DataErrorCode.Corrupt,
                    "Diário de sincronização incompleto ou incompatível. A cópia local foi preservada.");
            j.ReplicaId = ReadText(journal["replicaId"]);
            // Reject invalid wire tokens before a 400 response can drop an offline edit.
            if (j.ReplicaId.Length is < 1 or > 64 ||
                !j.ReplicaId.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or ':'))
                throw InvalidMetadata();
            j.Cursor = journal["cursor"] is { } cursor ? ReadText(cursor) : null;
            j.Space = ReadSpace(journal);
            foreach (var p in pending) j.Pending.Add(ReadPending(p));
            if (journal["notices"] is { } notices)
            {
                if (notices is not JsonArray items) throw InvalidMetadata();
                foreach (var item in items)
                {
                    if (item is not JsonObject notice) throw InvalidMetadata();
                    j.Notices.Add(new TypedSyncNotice(ReadText(notice["txId"]),
                        ReadText(notice["code"]), ReadText(notice["message"])));
                }
            }
            return j;
        }

        static string ReadText(JsonNode? node) =>
            node is JsonValue value && value.TryGetValue<string>(out var text) ? text : throw InvalidMetadata();

        static DataStoreException InvalidMetadata() => new(DataErrorCode.Corrupt,
            "Metadados inválidos no diário de sincronização. A cópia local foi preservada.");

        static string? ReadSpace(JsonObject journal)
        {
            // V1 writes an explicit null before first binding. Treating a missing
            // field as null would let a local sync claim another account's queue.
            if (journal.TryGetPropertyValue("space", out var node))
            {
                if (node is null) return null;
                if (node is JsonValue value && value.TryGetValue<string>(out var space))
                {
                    var key = space.StartsWith(AccountSpacePrefix, StringComparison.Ordinal)
                        ? space[AccountSpacePrefix.Length..] : space;
                    if (key.Length == SpaceKeyLength && key.All(char.IsAsciiHexDigitLower)) return space;
                }
            }
            throw new DataStoreException(DataErrorCode.Corrupt,
                "Espaço ausente ou inválido no diário de sincronização. A cópia local foi preservada.");
        }

        // Rebuild drops refused local transactions. A damaged entry is not a refusal:
        // stop before replacing working or saving a shorter queue.
        static PendingTx ReadPending(JsonNode? node)
        {
            static DataStoreException Corrupt(Exception? cause = null) => new(DataErrorCode.Corrupt,
                "Transação incompleta ou inconsistente no diário de sincronização. A cópia local foi preservada.", inner: cause);

            try
            {
                if (node is not JsonObject tx || tx["ops"] is not JsonArray { Count: > 0 } entries ||
                    tx["txId"]?.GetValue<string>() is not { } id || tx["pushed"]?.GetValue<bool>() is not { } pushed)
                    throw Corrupt();
                var ops = new List<DataOp>(entries.Count);
                foreach (var entry in entries)
                {
                    if (entry is not JsonObject obj) throw Corrupt();
                    var op = TypedJson.OpFromJson(obj);
                    if (string.IsNullOrEmpty(op.OpId) || string.IsNullOrEmpty(op.Type) ||
                        !HasRequiredFields(op)) throw Corrupt();
                    ops.Add(op);
                }
                if (TxId(ops) != id) throw Corrupt();
                return new PendingTx(id, ops, pushed, tx["splittable"]?.GetValue<bool>() ?? false);
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException or FormatException
                or OverflowException or NullReferenceException or InvalidCastException)
            {
                // TypedJson decodes nested type definitions and migration steps too.
                throw Corrupt(e);
            }
        }

        static bool HasRequiredFields(DataOp op) => op.Kind switch
        {
            OpKind.CreateType => op.TypeDef?.Name == op.Type,
            OpKind.MigrateType => op.ExpectedVersion.HasValue && op.Steps is { Count: > 0 },
            OpKind.Insert => !string.IsNullOrWhiteSpace(op.Id),
            OpKind.Update => op.Id is not null && op.ExpectedRevision.HasValue && op.Values is { Count: > 0 },
            OpKind.Delete => op.Id is not null && op.ExpectedRevision.HasValue,
            _ => false
        };

        /// <summary>Atomic: written to a temporary file, flushed to disk, then moved over the old journal.</summary>
        public void Save()
        {
            SaveIncomplete = true;
            var o = new JsonObject
            {
                ["format"] = Format, ["replicaId"] = ReplicaId, ["cursor"] = Cursor, ["space"] = Space,
                ["pending"] = new JsonArray(Pending.Select(p => (JsonNode)new JsonObject
                {
                    ["txId"] = p.TxId, ["pushed"] = p.Pushed, ["splittable"] = p.Splittable,
                    ["ops"] = new JsonArray(p.Ops.Select(op => (JsonNode)TypedJson.OpToJson(op)).ToArray()),
                }).ToArray()),
                ["notices"] = new JsonArray(Notices.Select(x => (JsonNode)new JsonObject { ["txId"] = x.TxId, ["code"] = x.Code, ["message"] = x.Message }).ToArray()),
            };
            var tmp = _path + ".partial";
            var bytes = Encoding.UTF8.GetBytes(o.ToJsonString());
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None)) { fs.Write(bytes); fs.Flush(true); }
            File.Move(tmp, _path, overwrite: true);
            SaveIncomplete = false;
        }
    }
}
