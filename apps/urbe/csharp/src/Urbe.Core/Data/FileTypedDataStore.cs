using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Urbe.Core.Data.Typed;

/// <summary>
/// ADR-0055: typed data store on plain files, no native dependency. State = <c>data.snapshot.json</c> (self-verifying)
/// + <c>data.log</c> (append-only, one checksummed line per transaction, flushed to disk) in an app-private directory.
/// Opening takes an exclusive lock on <c>data.lock</c>: a second writer is refused. The vault (SAF) never holds it.
/// </summary>
public sealed class FileTypedDataStore : ITypedDataStore
{
    public const string SnapshotFormat = "urbe.typed-data/1";
    const string SnapshotName = "data.snapshot.json", LogName = "data.log", LockName = "data.lock";

    readonly object _gate = new();
    readonly string _dir;
    readonly FileStream _lock;
    readonly int _compactEvery;
    FileStream? _log;
    TypedState _state;
    long _baseSeq;
    readonly List<(long Seq, List<DataOp> Ops)> _logOps = [];
    bool _disposed;

    /// <summary>Test seam: called at named points of snapshot/backup writing; an exception simulates a crash there.</summary>
    internal Action<string>? Fault { get; set; }

    FileTypedDataStore(string dir, FileStream @lock, TypedState state, int compactEvery)
    { _dir = dir; _lock = @lock; _state = state; _compactEvery = compactEvery; _baseSeq = state.Seq; }

    public static FileTypedDataStore Open(string directory, int compactEvery = 1000)
    {
        Directory.CreateDirectory(directory);
        FileStream lk;
        try { lk = new FileStream(Path.Combine(directory, LockName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None); }
        catch (IOException e) { throw new DataStoreException(DataErrorCode.Locked, "Outro escritor já tem este banco aberto.", inner: e); }
        try
        {
            var snap = Path.Combine(directory, SnapshotName);
            // a leftover .partial is an interrupted snapshot: never trusted, removed
            foreach (var p in Directory.GetFiles(directory, "*.partial")) File.Delete(p);
            var state = File.Exists(snap) ? ParseSnapshot(File.ReadAllBytes(snap), out _) : new TypedState();
            var store = new FileTypedDataStore(directory, lk, state, compactEvery);
            store.ReplayLog();
            store._log = OpenLog(directory);
            return store;
        }
        catch { lk.Dispose(); throw; }
    }

    static FileStream OpenLog(string directory)
    {
        // not FileMode.Append: that mode forbids truncating (needed to drop a failed write and to fold the log)
        var fs = new FileStream(Path.Combine(directory, LogName), FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read);
        fs.Seek(0, SeekOrigin.End);
        return fs;
    }

    // ---------- snapshot files ----------
    static byte[] SnapshotBytes(TypedState s, bool includeOperationIds = true)
    {
        var state = s.ToJson();
        if (!includeOperationIds) state["opIds"] = new JsonArray();
        var body = Encoding.UTF8.GetBytes(state.ToJsonString());
        var header = new JsonObject
        {
            ["format"] = SnapshotFormat, ["seq"] = s.Seq, ["bytes"] = body.Length,
            ["sha256"] = Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant(),
        }.ToJsonString();
        return [.. Encoding.UTF8.GetBytes(header + "\n"), .. body];
    }

    static TypedState ParseSnapshot(byte[] bytes, out string sha256)
    {
        var nl = Array.IndexOf(bytes, (byte)'\n');
        if (nl < 0) throw new DataStoreException(DataErrorCode.Corrupt, "Snapshot sem cabeçalho.");
        var header = TypedJson.ParseOrCorrupt(Encoding.UTF8.GetString(bytes, 0, nl));
        var body = bytes[(nl + 1)..];
        if ((string?)header["format"] != SnapshotFormat) throw new DataStoreException(DataErrorCode.Corrupt, "Formato de snapshot desconhecido.");
        if (header["bytes"]?.GetValue<int>() != body.Length) throw new DataStoreException(DataErrorCode.Corrupt, "Snapshot incompleto (tamanho).");
        sha256 = Convert.ToHexString(SHA256.HashData(body)).ToLowerInvariant();
        if ((string?)header["sha256"] != sha256) throw new DataStoreException(DataErrorCode.Corrupt, "Snapshot adulterado ou incompleto (hash).");
        var state = TypedState.FromJson(TypedJson.ParseOrCorrupt(Encoding.UTF8.GetString(body)));
        if (header["seq"]?.GetValue<long>() != state.Seq) throw new DataStoreException(DataErrorCode.Corrupt, "Snapshot com seq divergente.");
        return state;
    }

    /// <summary>Writes through a .partial file, flushes to disk, then renames: the final name only ever holds a complete file.</summary>
    void WriteAtomic(string finalPath, byte[] bytes)
    {
        var partial = finalPath + ".partial";
        using (var fs = new FileStream(partial, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            var half = bytes.Length / 2;
            fs.Write(bytes, 0, half);
            Fault?.Invoke("write:half");
            fs.Write(bytes, half, bytes.Length - half);
            fs.Flush(true);
        }
        Fault?.Invoke("write:beforeRename");
        File.Move(partial, finalPath, overwrite: true);
    }

    // ---------- log ----------
    static string Checksum(string json) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)))[..16].ToLowerInvariant();

    void ReplayLog(bool repairTail = true)
    {
        var path = Path.Combine(_dir, LogName);
        if (!File.Exists(path)) return;
        var bytes = File.ReadAllBytes(path);
        long good = 0, pos = 0;
        while (pos < bytes.Length)
        {
            var nl = Array.IndexOf(bytes, (byte)'\n', (int)pos);
            if (nl < 0) break; // torn tail: no newline
            var line = Encoding.UTF8.GetString(bytes, (int)pos, nl - (int)pos);
            var last = nl + 1 >= bytes.Length;
            var ok = line.Length > 17 && line[16] == ' ' && Checksum(line[17..]) == line[..16];
            if (!ok)
            {
                if (last) break; // torn/corrupt final line: the interrupted transaction never happened
                throw new DataStoreException(DataErrorCode.Corrupt, $"Registro corrompido no meio do log (byte {pos}).");
            }
            var node = TypedJson.ParseOrCorrupt(line[17..]);
            var seq = node["seq"]!.GetValue<long>();
            var ops = node["ops"]!.AsArray().Select(o => TypedJson.OpFromJson(o!)).ToList();
            if (seq > _state.Seq)
            {
                if (seq != _state.Seq + 1) throw new DataStoreException(DataErrorCode.Corrupt, $"Lacuna no log: esperado seq {_state.Seq + 1}, achado {seq}.");
                var undo = new List<Action>();
                try { foreach (var op in ops) _state.Apply(op, undo); }
                catch (DataStoreException e) { throw new DataStoreException(DataErrorCode.Corrupt, "Log não reaplica: " + e.Message, inner: e); }
                _state.Seq = seq;
                _logOps.Add((seq, ops));
            }
            pos = nl + 1; good = pos;
        }
        if (good < bytes.Length)
        {
            if (!repairTail)
                throw new DataStoreException(DataErrorCode.Corrupt, "O diário da tabela está incompleto. A exportação não alterou os dados.");
            // The torn tail is dropped from the live log so later commits can append. The original bytes stay beside it.
            var copy = path + ".preserved";
            if (File.Exists(copy)) copy += "." + Guid.NewGuid().ToString("N");
            using (var saved = new FileStream(copy, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                saved.Write(bytes);
                saved.Flush(true);
            }
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.None)) { fs.SetLength(good); fs.Flush(true); }
        }
    }

    // ---------- reads ----------
    public long Seq { get { lock (_gate) return _state.Seq; } }
    public IReadOnlyList<TypeDef> Types { get { lock (_gate) return _state.Types.Values.OrderBy(t => t.Name, StringComparer.Ordinal).ToList(); } }
    public TypeDef? GetType(string name) { lock (_gate) return _state.Types.GetValueOrDefault(name); }
    public EntityView? Get(string type, string id)
    {
        lock (_gate) return _state.Ents.TryGetValue(type, out var e) && e.TryGetValue(id, out var ent) ? _state.View(type, id, ent) : null;
    }
    public IReadOnlyList<EntityView> List(string type) { lock (_gate) return Rows(_state, type); }
    private static IReadOnlyList<EntityView> Rows(TypedState state, string type) =>
        state.Ents.TryGetValue(type, out var e)
            ? e.OrderBy(k => k.Key, StringComparer.Ordinal).Select(k => state.View(type, k.Key, k.Value)).ToList()
            : [];

    /// <summary>The exact verified snapshot shown for consent. Never opens the old queue or writes a temporary database.</summary>
    public sealed class BackupTables
    {
        readonly TypedState _data;

        public BackupTables(VaultArchiveImportResult archive)
        {
            if (!archive.IsUrbeExport || archive.Verification is not { Ok: true } ||
                archive.TypedDataSnapshot is not { } bytes || archive.Manifest?.TypedData is not { Format: SnapshotFormat } entry ||
                !string.Equals(VaultExportManifestCodec.Sha256(bytes), entry.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("O ZIP não inclui tabelas verificáveis. Mantenha o original e confira a exportação.");
            _data = ParseSnapshot(bytes, out _);
        }

        public IReadOnlyList<string> Names => _data.Types.Keys.Order(StringComparer.Ordinal).ToArray();
        public int Count => _data.Ents.Values.Sum(rows => rows.Count);
        internal IReadOnlyList<TypeDef> Types => _data.Types.Values.OrderBy(t => t.Name, StringComparer.Ordinal).ToList();
        internal IReadOnlyList<EntityView> List(string type) => Rows(_data, type);
    }
    public string ExportCanonical() { lock (_gate) return _state.ToJson().ToJsonString(); }

    /// <summary>The consistent snapshot from memory. The live snapshot and log files are not read or copied (NUM-R12).</summary>
    public byte[] ConsistentSnapshot() { lock (_gate) return SnapshotBytes(_state); }
    // User data only: operation ledger remains private.
    public byte[] PortableSnapshot() { lock (_gate) return SnapshotBytes(_state, includeOperationIds: false); }
    // Read the same committed state as Open, without deleting partials, opening the log for writing, or repairing it.
    public static byte[]? ReadSnapshotForExport(string directory)
    {
        static bool Present(string path)
        {
            try { _ = File.GetAttributes(path); return true; }
            catch (FileNotFoundException) { return false; }
            catch (DirectoryNotFoundException) { return false; }
        }

        var snapshot = Path.Combine(directory, SnapshotName);
        if (!Present(snapshot) && !Present(Path.Combine(directory, LogName))) return null;
        // An unopened, restored snapshot does not yet have a writer lock. Only the lock file can be created.
        using var lease = new FileStream(Path.Combine(directory, LockName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        var state = Present(snapshot) ? ParseSnapshot(File.ReadAllBytes(snapshot), out _) : new TypedState();
        using var reader = new FileTypedDataStore(directory, lease, state, compactEvery: 1000);
        reader.ReplayLog(repairTail: false);
        return reader.ConsistentSnapshot();
    }

    public IReadOnlyList<DataOp>? ReadOps(long afterSeq)
    {
        lock (_gate)
        {
            if (afterSeq < _baseSeq) return null;
            return _logOps.Where(l => l.Seq > afterSeq).SelectMany(l => l.Ops).ToList();
        }
    }

    // ---------- writes ----------
    public event Action? Committed;
    public CommitResult Commit(IReadOnlyList<DataOp> ops)
    {
        var result = CommitCore(ops);
        if (result.Seq > 0) Committed?.Invoke();
        return result;
    }
    private CommitResult CommitCore(IReadOnlyList<DataOp> ops)
    {
        ArgumentNullException.ThrowIfNull(ops);
        if (ops.Count == 0) throw new DataStoreException(DataErrorCode.Invalid, "Transação vazia.");
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            var undo = new List<Action>(); var applied = new List<DataOp>(); var outcomes = new List<OpOutcome>();
            try
            {
                foreach (var op in ops)
                {
                    if (_state.Apply(op, undo)) { applied.Add(op); outcomes.Add(OpOutcome.Applied); }
                    else outcomes.Add(OpOutcome.Duplicate);
                }
            }
            catch { Rollback(undo); throw; }
            if (applied.Count == 0) return new CommitResult(0, outcomes);

            var seq = _state.Seq + 1;
            var json = new JsonObject { ["seq"] = seq, ["ops"] = new JsonArray(applied.Select(o => (JsonNode)TypedJson.OpToJson(o)).ToArray()) }.ToJsonString();
            var line = Encoding.UTF8.GetBytes(Checksum(json) + " " + json + "\n");
            var before = _log!.Length;
            try { _log.Write(line, 0, line.Length); _log.Flush(true); }
            catch (Exception e)
            {
                Rollback(undo);
                try { _log.SetLength(before); _log.Seek(0, SeekOrigin.End); } catch { /* the torn tail is dropped at the next open */ }
                throw new DataStoreException(DataErrorCode.Io, "Falha ao gravar no log: " + e.Message, inner: e);
            }
            _state.Seq = seq;
            _logOps.Add((seq, applied));
            // compaction only folds an already durable log: its failure must not turn a committed transaction into a failed one
            if (_logOps.Count >= _compactEvery)
            {
                try { CompactLocked(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* tried again at the next commit */ }
            }
            return new CommitResult(seq, outcomes);
        }
    }

    static void Rollback(List<Action> undo) { for (var i = undo.Count - 1; i >= 0; i--) undo[i](); }

    /// <summary>Folds the log into the snapshot (atomic) and empties the log. A crash between the two is safe: replay skips seq already in the snapshot.</summary>
    public void Compact() { lock (_gate) CompactLocked(); }

    void CompactLocked()
    {
        WriteAtomic(Path.Combine(_dir, SnapshotName), SnapshotBytes(_state));
        Fault?.Invoke("compact:afterSnapshot");
        _log!.SetLength(0); _log.Seek(0, SeekOrigin.Begin); _log.Flush(true);
        _baseSeq = _state.Seq; _logOps.Clear();
    }

    // ---------- backup / restore ----------
    public BackupInfo Backup(string directory)
    {
        lock (_gate)
        {
            Directory.CreateDirectory(directory);
            var bytes = SnapshotBytes(_state); // from memory: the live files are never copied
            var path = Path.Combine(directory, $"typed-data-{_state.Seq:D12}.backup.json");
            WriteAtomic(path, bytes);
            return new BackupInfo(path, _state.Seq, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
                _state.Types.Count, _state.Ents.Values.Sum(e => e.Count));
        }
    }

    /// <summary>Verifies a backup file end to end (size, hash, structure). Throws Corrupt otherwise.</summary>
    public static BackupInfo VerifyBackup(string path)
    {
        byte[] bytes;
        try { bytes = File.ReadAllBytes(path); }
        catch (IOException e) { throw new DataStoreException(DataErrorCode.Io, "Backup ilegível: " + e.Message, inner: e); }
        return VerifyBytes(bytes, path);
    }

    private static BackupInfo VerifyBytes(byte[] bytes, string path)
    {
        var s = ParseSnapshot(bytes, out _);
        return new BackupInfo(path, s.Seq, Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(), s.Types.Count, s.Ents.Values.Sum(e => e.Count));
    }

    /// <summary>Restores a verified backup into a fresh (absent or empty) directory; never over an existing database.</summary>
    public static BackupInfo Restore(string backupPath, string freshDirectory)
    {
        byte[] bytes;
        try { bytes = File.ReadAllBytes(backupPath); }
        catch (IOException e) { throw new DataStoreException(DataErrorCode.Io, "Backup ilegível: " + e.Message, inner: e); }
        return RestoreBytes(bytes, backupPath, freshDirectory);
    }

    private static BackupInfo RestoreBytes(byte[] bytes, string source, string freshDirectory)
    {
        var info = VerifyBytes(bytes, source);
        if (Directory.Exists(freshDirectory) && Directory.EnumerateFileSystemEntries(freshDirectory).Any())
            throw new DataStoreException(DataErrorCode.Constraint, "Restauração exige uma pasta nova ou vazia.");
        Directory.CreateDirectory(freshDirectory);
        var tmp = Path.Combine(freshDirectory, SnapshotName + ".partial");
        using (var fs = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) { fs.Write(bytes); fs.Flush(true); }
        File.Move(tmp, Path.Combine(freshDirectory, SnapshotName));
        return info;
    }

    /// <summary>Verify and write the same bytes without putting a database copy in shared temporary storage.</summary>
    public static BackupInfo RestoreSnapshot(ReadOnlyMemory<byte> snapshot, string freshDirectory) =>
        RestoreBytes(snapshot.ToArray(), Path.Combine(freshDirectory, SnapshotName), freshDirectory);

    public const int MaxPortableRecoveryBytes = 128 * 1024 * 1024;

    /// <summary>Checks the portable snapshot's internal length, digest, format and canonical structure.
    /// This is integrity, not proof of account ownership or permission.</summary>
    public static BackupInfo VerifyPortableSnapshot(ReadOnlyMemory<byte> snapshot)
    {
        if (snapshot.Length > MaxPortableRecoveryBytes)
            throw new DataStoreException(DataErrorCode.Invalid, "A cópia de tabelas ultrapassa o limite de recuperação neste aparelho.");
        var bytes = snapshot.ToArray();
        var state = ParseSnapshot(bytes, out _);
        if (state.Seq < 0 || state.OpIds.Count != 0 || !SnapshotBytes(state, includeOperationIds: false).AsSpan().SequenceEqual(bytes))
            throw new DataStoreException(DataErrorCode.Corrupt, "A cópia não é uma geração portável canônica de tabelas.");
        return new BackupInfo("cópia portável", state.Seq, Convert.ToHexStringLower(SHA256.HashData(bytes)),
            state.Types.Count, state.Ents.Values.Sum(rows => rows.Count));
    }

    public static bool IsEmptyLocalRecoveryTarget(string directory) => !Directory.Exists(directory) ||
        !Directory.EnumerateFileSystemEntries(directory).Select(Path.GetFileName)
            .Any(name => name is not (LockName or "physical-tables"));

    /// <summary>Explicit local-content recovery only. A surviving physical receipt is allowed;
    /// no existing table or journal is replaced, and no account queue or cursor is restored.</summary>
    public static BackupInfo RecoverPortableSnapshotToEmptyLocalStore(ReadOnlyMemory<byte> snapshot, string directory)
    {
        var info = VerifyPortableSnapshot(snapshot);
        Directory.CreateDirectory(directory);
        using var lease = new FileStream(Path.Combine(directory, LockName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        if (!IsEmptyLocalRecoveryTarget(directory))
            throw new DataStoreException(DataErrorCode.Constraint, "Já existem dados ou diários. Escolha uma pasta local vazia para recuperar.");
        var partial = Path.Combine(directory, SnapshotName + ".partial");
        using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        { output.Write(snapshot.Span); output.Flush(true); }
        File.Move(partial, Path.Combine(directory, SnapshotName), overwrite: false);
        return info;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true;
            _log?.Dispose(); _lock.Dispose();
        }
    }
}
