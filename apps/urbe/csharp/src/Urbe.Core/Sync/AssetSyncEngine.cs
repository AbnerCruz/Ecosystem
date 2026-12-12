using System.Security.Cryptography;
using System.Text;
using Urbe.Core.Assistant;

namespace Urbe.Core.Sync;

public sealed record AssetPushSummary(int Accepted, int Conflicts, int Rejected, int Remaining, bool Interrupted, string? Error);
public sealed record AssetPullSummary(int Listed, int Applied, bool Interrupted, string? Error);

/// <summary>
/// Opt-in sync of the vault's folders (empty ones included) and attachments, beside the notes' <see cref="SyncEngine"/> and in the same
/// spirit: local changes are recorded durably and offline (<see cref="Reconcile"/>), pushed with idempotency keys
/// (<see cref="Push"/>), and the authority's stream is pulled and applied (<see cref="Pull"/>). It speaks the generic record face of the
/// eco-sync contract (<see cref="ISyncRecordAuthority"/>) with the record types <see cref="FolderType"/>, <see cref="AttachmentType"/> and
/// <c>numa.blob:*</c>; no new wire version.
/// <list type="bullet">
/// <item>A folder is a record keyed by its path. Create, rename (a rekey) and delete (a tombstone) are operations. A remote delete
/// removes the folder here only when it holds nothing; otherwise the folder is kept, a notice says so, and it syncs back as a new folder.</item>
/// <item>An attachment is a manifest (hash, size, chunk list) plus content-addressed chunks. The manifest goes last, so an upload cut
/// short is never referenced; a download is written to the vault only after every chunk and the whole hash were verified (NUM-R08).</item>
/// <item>Nothing local is lost: a different file already at the path, or a file changed here and there, is kept in a visible
/// "name (conflito xxxxxxxx).ext" copy that syncs as a new attachment.</item>
/// </list>
/// Use it from one thread at a time (the sync worker).
/// </summary>
public sealed class AssetSyncEngine
{
    public const string FolderType = "numa.folder";
    public const string AttachmentType = "numa.attachment";
    private const string FolderBody = "{\"v\":1}";

    private readonly IAssetVault _vault;
    private readonly ISyncRecordAuthority _authority;
    private readonly AssetJournal _journal;
    private readonly Dictionary<Guid, string> _manifestHashes = [];

    public AssetSyncEngine(IAssistantStorage storage, IAssetVault vault, ISyncRecordAuthority authority, string? replicaId = null)
    {
        _vault = vault ?? throw new ArgumentNullException(nameof(vault));
        _authority = authority ?? throw new ArgumentNullException(nameof(authority));
        _journal = AssetJournal.Open(storage, replicaId);
    }

    public string ReplicaId => _journal.State.ReplicaId;
    public IReadOnlyList<AssetOp> Operations => _journal.State.Ops.ToList();
    public IReadOnlyList<AssetNotice> Notices => _journal.State.Notices.ToList();
    public IReadOnlyDictionary<string, AssetRecord> Folders => _journal.State.Folders;
    public IReadOnlyDictionary<string, AssetRecord> Attachments => _journal.State.Attachments;
    public int IncomingCount => _journal.State.Incoming.Count;

    // ================================================================ recording local changes

    /// <summary>Compares the vault with what this replica knows and records the difference. Durable, offline, never calls the authority.</summary>
    public int Reconcile()
    {
        var draft = _journal.State.Clone();
        var before = AssetJournal.Serialize(draft);
        var recorded = ReconcileFolders(draft) + ReconcileFiles(draft);
        if (AssetJournal.Serialize(draft) != before) _journal.Commit(draft);
        return recorded;
    }

    private static Dictionary<string, AssetRecord> Recs(AssetJournalState d, AssetKind kind) => kind == AssetKind.Folder ? d.Folders : d.Attachments;

    private static AssetOp? LastPending(AssetJournalState d, AssetKind kind, string id) =>
        d.Ops.LastOrDefault(o => o.Entity == kind && o.Id == id && o.Status == AssetOpStatus.Pending);

    /// <summary>What each live item will be once its pending work is applied: id to (path, sha, size).</summary>
    private static Dictionary<string, (string Path, string? Sha, long Size)> Effective(AssetJournalState d, AssetKind kind)
    {
        var map = new Dictionary<string, (string, string?, long)>(StringComparer.Ordinal);
        foreach (var (id, rec) in Recs(d, kind)) if (!rec.Deleted) map[id] = (rec.Path, rec.Sha256, rec.Size);
        foreach (var op in d.Ops.Where(o => o.Entity == kind && o.Status == AssetOpStatus.Pending))
        {
            if (op.Kind == RecordPushKind.Delete) map.Remove(op.Id);
            else map[op.Id] = (op.Path, op.Sha256, op.Size);
        }
        return map;
    }

    /// <summary>The one place a local change becomes an operation; an unsent one is folded into its predecessor.</summary>
    private void Record(AssetJournalState d, AssetKind kind, string id, string verb, string path, string? sha, long size)
    {
        var last = LastPending(d, kind, id);
        var known = Recs(d, kind).GetValueOrDefault(id);
        var replace = last is { Attempts: 0 };
        var chained = last is null ? known?.Revision : replace ? last!.BaseRevision : last!.ResultRevision();
        AssetOp op;
        if (verb == "delete")
        {
            if (replace && last!.BaseRevision is null && d.Ops.Where(o => o.Entity == kind && o.Id == id && o.Status == AssetOpStatus.Pending).All(o => o.Attempts == 0))
            {
                // created and deleted before anything was sent: it never existed for the authority
                d.Ops.RemoveAll(o => o.Entity == kind && o.Id == id && o.Status == AssetOpStatus.Pending);
                return;
            }
            op = new AssetOp(Guid.NewGuid(), kind, id, RecordPushKind.Delete, chained, last?.Path ?? known?.Path ?? path, null, 0, AssetOpStatus.Pending, 0, null, 0);
        }
        else if (verb == "create")
            op = new AssetOp(Guid.NewGuid(), kind, id, RecordPushKind.Put, null, path, sha, size, AssetOpStatus.Pending, 0, null, 0);
        else
        {
            var currentSha = last?.Sha256 ?? known?.Sha256;
            var contentChanged = kind == AssetKind.Attachment && sha != currentSha;
            var put = contentChanged || (replace && last!.Kind == RecordPushKind.Put);
            op = new AssetOp(Guid.NewGuid(), kind, id, put ? RecordPushKind.Put : RecordPushKind.Rekey, chained, path, sha, size, AssetOpStatus.Pending, 0, null, 0);
        }
        if (replace) d.Ops.RemoveAll(o => o.OpId == last!.OpId);
        d.Ops.Add(op);
    }

    private static string Ci(string path) => path.ToLowerInvariant();

    private bool Settled(AssetJournalState d, AssetKind kind, string id, string path, string? sha) =>
        d.Ops.Any(o => o.Entity == kind && o.Id == id && o.Status != AssetOpStatus.Pending && string.Equals(o.Path, path, StringComparison.OrdinalIgnoreCase) && o.Sha256 == sha);

    // ---- folders

    private int ReconcileFolders(AssetJournalState d)
    {
        var local = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);   // ci path -> exact path
        foreach (var raw in _vault.Folders())
            if (Safe(raw) is { } p) local[p] = p;
        var eff = Effective(d, AssetKind.Folder);
        var byCi = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, e) in eff) byCi.TryAdd(e.Path, id);
        int n = 0;
        // a change of case only keeps the folder
        foreach (var (id, e) in eff.ToList())
            if (local.TryGetValue(e.Path, out var exact) && exact != e.Path && !Settled(d, AssetKind.Folder, id, exact, null)) { Record(d, AssetKind.Folder, id, "change", exact, null, 0); eff[id] = (exact, null, 0); n++; }
        var vanished = eff.Where(kv => !local.ContainsKey(kv.Value.Path)).Select(kv => kv.Key).ToList();
        var appeared = local.Keys.Where(p => !byCi.ContainsKey(p)).ToList();
        // a failed rename is not tried again until the folder changes: both its ends leave the comparison
        foreach (var op in d.Ops.Where(o => o.Entity == AssetKind.Folder && o.Status != AssetOpStatus.Pending && o.Kind == RecordPushKind.Rekey))
        { vanished.Remove(op.Id); appeared.RemoveAll(p => string.Equals(p, op.Path, StringComparison.OrdinalIgnoreCase)); }
        foreach (var op in d.Ops.Where(o => o.Entity == AssetKind.Folder && o.Status != AssetOpStatus.Pending && o.Kind == RecordPushKind.Put))
            appeared.RemoveAll(p => string.Equals(p, op.Path, StringComparison.OrdinalIgnoreCase));
        // a renamed folder: the one vanished top folder and the one appeared top folder under the same parent; the folders below follow
        var topVanished = vanished.Where(id => !vanished.Any(o => o != id && IsBelow(eff[id].Path, eff[o].Path))).ToList();
        var topAppeared = appeared.Where(p => !appeared.Any(o => o != p && IsBelow(p, o))).ToList();
        foreach (var v in topVanished.ToList())
        {
            var parent = Parent(eff[v].Path);
            var sameParentV = topVanished.Where(o => Parent(eff[o].Path) == parent).ToList();
            var sameParentA = topAppeared.Where(p => Parent(p) == parent).ToList();
            if (sameParentV.Count != 1 || sameParentA.Count != 1) continue;
            var from = eff[v].Path;
            var to = sameParentA[0];
            foreach (var id in vanished.Where(id => eff[id].Path == from || IsBelow(eff[id].Path, from)).ToList())
            {
                var target = to + eff[id].Path[from.Length..];
                if (!local.TryGetValue(target, out var exact) || !appeared.Contains(exact)) continue;
                Record(d, AssetKind.Folder, id, "change", exact, null, 0);
                vanished.Remove(id);
                appeared.Remove(exact);
                n++;
            }
        }
        foreach (var id in vanished) { Record(d, AssetKind.Folder, id, "delete", eff[id].Path, null, 0); n++; }
        foreach (var p in appeared.OrderBy(p => p.Length)) { Record(d, AssetKind.Folder, "fld_" + Guid.NewGuid().ToString("N"), "create", p, null, 0); n++; }
        return n;
    }

    private static bool IsBelow(string path, string ancestor) => path.StartsWith(ancestor + "/", StringComparison.OrdinalIgnoreCase);
    private static string Parent(string path) { var i = path.LastIndexOf('/'); return i < 0 ? "" : path[..i].ToLowerInvariant(); }

    private static string? Safe(string path)
    {
        try { return SyncRevision.Check(DocumentModel.NormalizePath(path).Trim('/')); }
        catch (ArgumentException) { return null; }
    }

    // ---- attachments

    private int ReconcileFiles(AssetJournalState d)
    {
        var files = new Dictionary<string, AssetFileInfo>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in _vault.Files()) if (Safe(f.Path) == f.Path) files[f.Path] = f;
        var eff = Effective(d, AssetKind.Attachment);
        var byCi = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (id, e) in eff) byCi.TryAdd(e.Path, id);
        int n = 0;
        // known items that are still there: a changed file is read once to see whether its content really changed
        foreach (var (id, e) in eff.ToList())
        {
            if (!files.TryGetValue(e.Path, out var file) || d.Incoming.ContainsKey(Key(AssetKind.Attachment, id))) continue;
            var rec = d.Attachments.GetValueOrDefault(id);
            var pending = LastPending(d, AssetKind.Attachment, id);
            var unchanged = pending is null && rec is not null && rec.Stamp is not null && rec.Stamp == file.Stamp && rec.Size == file.Size && file.Path == rec.Path;
            if (unchanged) continue;
            if (_vault.Read(file.Path) is not { } bytes) continue;
            var sha = AttachmentManifest.Hash(bytes);
            if (sha == e.Sha)
            {
                if (pending is null && rec is not null && (rec.Stamp != file.Stamp)) d.Attachments[id] = rec with { Stamp = file.Stamp };
                if (file.Path != e.Path && !Settled(d, AssetKind.Attachment, id, file.Path, sha)) { Record(d, AssetKind.Attachment, id, "change", file.Path, sha, bytes.Length); eff[id] = (file.Path, sha, bytes.Length); n++; }
                continue;
            }
            if (Settled(d, AssetKind.Attachment, id, file.Path, sha)) continue;
            Record(d, AssetKind.Attachment, id, "change", file.Path, sha, bytes.Length);
            eff[id] = (file.Path, sha, bytes.Length);
            n++;
        }
        var vanished = eff.Where(kv => !files.ContainsKey(kv.Value.Path) && !d.Incoming.ContainsKey(Key(AssetKind.Attachment, kv.Key))).Select(kv => kv.Key).ToList();
        var appeared = files.Keys.Where(p => !byCi.ContainsKey(p)).ToList();
        foreach (var op in d.Ops.Where(o => o.Entity == AssetKind.Attachment && o.Status != AssetOpStatus.Pending))
            if (op.Kind == RecordPushKind.Rekey) { vanished.Remove(op.Id); appeared.RemoveAll(p => string.Equals(p, op.Path, StringComparison.OrdinalIgnoreCase)); }
            else if (op.Kind == RecordPushKind.Put && op.BaseRevision is null) appeared.RemoveAll(p => string.Equals(p, op.Path, StringComparison.OrdinalIgnoreCase));
        // read each new file once; a vanished item and a new file with the same size and hash are one rename
        var newFiles = new List<(string Path, string Sha, long Size)>();
        foreach (var p in appeared.ToList())
        {
            if (_vault.Read(files[p].Path) is not { } bytes) { appeared.Remove(p); continue; }
            newFiles.Add((files[p].Path, AttachmentManifest.Hash(bytes), bytes.Length));
        }
        foreach (var id in vanished.ToList())
        {
            var e = eff[id];
            var match = newFiles.FirstOrDefault(f => f.Sha == e.Sha && f.Size == e.Size);
            if (match.Path is null) continue;
            Record(d, AssetKind.Attachment, id, "change", match.Path, match.Sha, match.Size);
            newFiles.Remove(match);
            vanished.Remove(id);
            n++;
        }
        foreach (var id in vanished) { Record(d, AssetKind.Attachment, id, "delete", eff[id].Path, null, 0); n++; }
        foreach (var f in newFiles) { Record(d, AssetKind.Attachment, "att_" + Guid.NewGuid().ToString("N"), "create", f.Path, f.Sha, f.Size); n++; }
        return n;
    }

    private static string Key(AssetKind kind, string id) => (kind == AssetKind.Folder ? "F:" : "A:") + id;

    // ================================================================ push

    public AssetPushSummary Push()
    {
        int accepted = 0, conflicts = 0, rejected = 0;
        try { ReevaluateTooLarge(); }
        catch (Exception e) when (IsTransport(e)) { return new AssetPushSummary(0, 0, 0, Pending(), true, e.Message); }
        while (_journal.State.Ops.FirstOrDefault(o => o.Status == AssetOpStatus.Pending) is { } op)
        {
            var sending = op with { Attempts = op.Attempts + 1 };
            Mutate(d => d.Ops[d.Ops.FindIndex(o => o.OpId == op.OpId)] = sending);   // "possibly sent" is durable before the send
            RecordPushResult? result;
            try { result = Send(sending); }
            catch (Exception e) when (IsTransport(e)) { return new AssetPushSummary(accepted, conflicts, rejected, Pending(), true, e.Message); }
            switch (result)
            {
                case null: break;   // stale or too large: already settled
                case RecordPushResult.Accepted a: Settle(sending, a.Seq, a.Revision); accepted++; break;
                case RecordPushResult.Duplicate dup: Settle(sending, dup.Seq, dup.Revision); accepted++; break;
                case RecordPushResult.Conflict c: Fail(sending, AssetOpStatus.Conflict, "conflito; canônica " + c.CanonicalRevision); conflicts++; break;
                case RecordPushResult.Rejected r: Rejection(sending, r); rejected++; break;
            }
        }
        return new AssetPushSummary(accepted, conflicts, rejected, Pending(), false, null);
    }

    private int Pending() => _journal.State.Ops.Count(o => o.Status == AssetOpStatus.Pending);

    private void Mutate(Action<AssetJournalState> change)
    {
        var draft = _journal.State.Clone();
        change(draft);
        _journal.Commit(draft);
    }

    private void ReevaluateTooLarge()
    {
        if (!_journal.State.Ops.Any(o => o.Status == AssetOpStatus.TooLarge)) return;
        var limit = AttachmentManifest.MaxAttachmentBytes(_authority.MaxBodyBytes());
        Mutate(d =>
        {
            for (int i = 0; i < d.Ops.Count; i++)
                if (d.Ops[i].Status == AssetOpStatus.TooLarge && d.Ops[i].Size <= limit) d.Ops[i] = d.Ops[i] with { Status = AssetOpStatus.Pending, Outcome = null };
        });
    }

    private RecordPushResult? Send(AssetOp op)
    {
        var o = op;
        if (o.Entity == AssetKind.Folder)
            return _authority.PushRecord(Push(o, o.Kind == RecordPushKind.Delete ? null : FolderBody, o.Kind == RecordPushKind.Delete ? null : o.Path, o.Kind == RecordPushKind.Delete ? null : SyncRevision.HashContent(FolderBody), o.ResultRevision()));
        if (o.Kind == RecordPushKind.Delete)
            return _authority.PushRecord(Push(o, null, null, null, o.ResultRevision()));
        if (o.Kind == RecordPushKind.Rekey)
        {
            var known = Known(o);
            var hash = known?.ManifestHash ?? throw new InvalidDataException("Anexo sem manifesto conhecido: " + o.Id);
            return _authority.PushRecord(Push(o, null, o.Path, hash, o.ResultRevision()));
        }
        // put: the bytes are read now and must still be what was recorded; chunks first, the manifest last
        var bytes = _vault.Read(o.Path);
        if (bytes is null || AttachmentManifest.Hash(bytes) != o.Sha256)
        {
            Mutate(d => d.Ops.RemoveAll(x => x.OpId == o.OpId));   // the file changed or left since it was recorded: the next reconcile records what is true
            return null;
        }
        var max = _authority.MaxBodyBytes();
        var limit = AttachmentManifest.MaxAttachmentBytes(max);
        if (bytes.Length > limit)
        {
            Mutate(d =>
            {
                var i = d.Ops.FindIndex(x => x.OpId == o.OpId);
                d.Ops[i] = d.Ops[i] with
                {
                    Status = AssetOpStatus.TooLarge,
                    Outcome = "O anexo “" + System.IO.Path.GetFileName(o.Path) + "” tem " + SizeText(bytes.Length, limit) + " e o servidor aceita no máximo " + SizeText(limit, bytes.Length) + " por anexo. Ele continua só neste aparelho."
                };
            });
            return null;
        }
        var chunkBytes = AttachmentManifest.ChunkBytes(max);
        var chunks = AttachmentManifest.Split(bytes, chunkBytes);
        var hashes = chunks.Select(AttachmentManifest.Hash).ToList();
        var type = AttachmentManifest.BlobType(o.Sha256!);
        for (int i = Math.Min(o.ChunksSent, chunks.Count); i < chunks.Count; i++)
        {
            var body = Convert.ToBase64String(chunks[i]);
            var result = _authority.PushRecord(new RecordPush(ReplicaId, ChunkOpId(o.Sha256!, hashes[i]), type, hashes[i], RecordPushKind.Put, null, hashes[i], null, body, SyncRevision.HashContent(body)));
            switch (result)
            {
                case RecordPushResult.Accepted or RecordPushResult.Duplicate: break;
                case RecordPushResult.Conflict c when c.CanonicalRevision == hashes[i]: break;   // content addressed: it is already there
                case RecordPushResult.Rejected: return result;
                default: throw new SyncProtocolException("Resposta inesperada ao enviar uma parte do anexo.");
            }
            var sent = i + 1;
            Mutate(d => { var k = d.Ops.FindIndex(x => x.OpId == o.OpId); d.Ops[k] = d.Ops[k] with { ChunksSent = sent }; });
        }
        var manifest = new AttachmentManifest(o.Sha256!, bytes.Length, hashes).ToBody();
        _manifestHashes[o.OpId] = SyncRevision.HashContent(manifest);
        return _authority.PushRecord(Push(o, manifest, o.Path, SyncRevision.HashContent(manifest), o.ResultRevision()));
    }

    private RecordPush Push(AssetOp o, string? body, string? key, string? bodyHash, string revision) => new(
        ReplicaId, o.OpId, o.Entity == AssetKind.Folder ? FolderType : AttachmentType, o.Id, o.Kind, o.BaseRevision, revision, key, body, bodyHash);

    private static Guid ChunkOpId(string sha, string chunk) => new(SHA256.HashData(Encoding.UTF8.GetBytes("numa-chunk-op-v1\0" + sha + "\0" + chunk)).AsSpan(0, 16));

    private AssetRecord? Known(AssetOp o) => Recs(_journal.State, o.Entity).GetValueOrDefault(o.Id);

    /// <summary>The size in the unit a person reads; when two sizes would read the same, exact bytes, so the message never says "171 KB is more than 171 KB".</summary>
    private static string SizeText(long bytes, long other) =>
        HumanSize(bytes) == HumanSize(other) ? bytes.ToString("N0", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")) + " bytes" : HumanSize(bytes);

    private static string HumanSize(long bytes) => bytes switch
    {
        >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")) + " GB",
        >= 1L << 20 => (bytes / (double)(1L << 20)).ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")) + " MB",
        >= 1L << 10 => (bytes / (double)(1L << 10)).ToString("0.#", System.Globalization.CultureInfo.GetCultureInfo("pt-BR")) + " KB",
        _ => bytes + " bytes"
    };

    private void Settle(AssetOp op, long seq, string revision)
    {
        var draft = _journal.State.Clone();
        draft.Ops.RemoveAll(o => o.OpId == op.OpId);
        var predicted = op.ResultRevision();
        var prior = Recs(draft, op.Entity).GetValueOrDefault(op.Id);
        string? manifestHash = op.Kind == RecordPushKind.Put && _manifestHashes.Remove(op.OpId, out var built) ? built : prior?.ManifestHash;
        Recs(draft, op.Entity)[op.Id] = op.Kind == RecordPushKind.Delete
            ? new AssetRecord(op.Path, revision, true, seq, null, 0, null, null)
            : new AssetRecord(op.Path, revision, false, seq, op.Sha256, op.Size, op.Entity == AssetKind.Attachment ? manifestHash : null, null);
        for (int i = 0; i < draft.Ops.Count; i++)
            if (draft.Ops[i].Entity == op.Entity && draft.Ops[i].Id == op.Id && draft.Ops[i].BaseRevision == predicted) draft.Ops[i] = draft.Ops[i] with { BaseRevision = revision };
        if (draft.Incoming.TryGetValue(Key(op.Entity, op.Id), out var inc) && inc.Seq <= seq) draft.Incoming.Remove(Key(op.Entity, op.Id));
        _journal.Commit(draft);
    }

    private void Fail(AssetOp op, AssetOpStatus status, string outcome)
    {
        var draft = _journal.State.Clone();
        var chain = draft.Ops.Where(o => o.Entity == op.Entity && o.Id == op.Id && o.Status == AssetOpStatus.Pending).ToList();
        if (op.Entity == AssetKind.Attachment && op.Kind == RecordPushKind.Put && _vault.Read(op.Path) is { } bytes)
            KeepCopy(draft, op.Id, op.Path, bytes, moveLocal: false);
        for (int i = 0; i < draft.Ops.Count; i++)
            if (chain.Any(c => c.OpId == draft.Ops[i].OpId))
                draft.Ops[i] = draft.Ops[i] with { Status = status, Outcome = draft.Ops[i].OpId == op.OpId ? outcome : "cadeia: " + outcome };
        _journal.Commit(draft);
    }

    private void Rejection(AssetOp op, RecordPushResult.Rejected r)
    {
        if (r.Reason == SyncRejection.PathCollision && op.Kind == RecordPushKind.Put && op.BaseRevision is null)
        {
            // the server already has an item at this path (another device made it first): this create is dropped and the pull decides.
            // The same folder or the same bytes are adopted; different bytes keep the local file in a visible copy that goes up as its own attachment.
            Mutate(d => d.Ops.RemoveAll(o => o.OpId == op.OpId));
            return;
        }
        Fail(op, AssetOpStatus.Rejected, r.Reason + ": " + r.Message);
    }

    // ================================================================ pull

    /// <summary>Lists what the authority has after the cursors (cheap: manifests and folders only), then applies it item by item.</summary>
    public AssetPullSummary Pull(int pageSize = 50)
    {
        if (pageSize < 1) throw new ArgumentOutOfRangeException(nameof(pageSize));
        int listed = 0;
        try
        {
            listed += List(AttachmentType, AssetKind.Attachment, pageSize);
            listed += List(FolderType, AssetKind.Folder, pageSize);
        }
        catch (Exception e) when (IsTransport(e)) { return new AssetPullSummary(listed, 0, true, e.Message); }
        try { return new AssetPullSummary(listed, ApplyIncoming(), false, null); }
        catch (Exception e) when (IsTransport(e)) { return new AssetPullSummary(listed, 0, true, e.Message); }
    }

    public (AssetPushSummary Push, AssetPullSummary? Pull) Sync(int pageSize = 50)
    {
        Reconcile();
        var push = Push();
        return push.Interrupted ? (push, null) : (push, Pull(pageSize));
    }

    private int List(string type, AssetKind kind, int pageSize)
    {
        int listed = 0;
        while (true)
        {
            var cursor = _journal.State.Cursors.GetValueOrDefault(type);
            var page = _authority.PullRecords(type, cursor, pageSize) ?? throw new SyncProtocolException("Página ausente.");
            long last = long.MinValue;
            foreach (var d in page.Deltas)
            {
                if (d.Seq <= last || d.RecordType != type || string.IsNullOrEmpty(d.RecordId)) throw new SyncProtocolException("Sequência inválida.");
                last = d.Seq;
                CheckDelta(kind, d);
            }
            if (page.HasMore && (page.NextCursor is null || page.NextCursor == cursor)) throw new SyncProtocolException("Cursor não avançou.");
            var draft = _journal.State.Clone();
            foreach (var d in page.Deltas.GroupBy(x => x.RecordId).Select(g => g.Last()).OrderBy(x => x.Seq))
            {
                var known = Recs(draft, kind).GetValueOrDefault(d.RecordId);
                if (known is not null && (known.Revision == d.Revision || d.Seq <= known.Seq)) continue;   // our own echo, or older than what is known
                if (known is { Deleted: true }) continue;                                                    // a tombstone is final
                draft.Incoming[Key(kind, d.RecordId)] = new AssetIncoming(kind, d.RecordId, d.Seq, d.Revision, d.Key, d.Deleted, d.Body);
                listed++;
            }
            if (page.NextCursor is not null) draft.Cursors[type] = page.NextCursor;
            _journal.Commit(draft);
            if (!page.HasMore) return listed;
        }
    }

    private static void CheckDelta(AssetKind kind, RecordDelta d)
    {
        if (d.Deleted) { if (d.Revision != AssetRevision.Tombstone(d.RecordId)) throw new SyncProtocolException("Revisão de exclusão não confere: " + d.RecordId); return; }
        if (d.Key is null || Safe(d.Key) != d.Key) throw new SyncProtocolException("Caminho inválido: " + d.RecordId);
        if (kind == AssetKind.Folder) { if (d.Revision != AssetRevision.Folder(d.Key)) throw new SyncProtocolException("Revisão de pasta não confere: " + d.RecordId); return; }
        if (d.Body is null) throw new SyncProtocolException("Anexo sem manifesto: " + d.RecordId);
        var m = AttachmentManifest.Parse(d.Body);
        if (d.Revision != AssetRevision.Attachment(d.Key, m.Sha256)) throw new SyncProtocolException("Revisão de anexo não confere: " + d.RecordId);
    }

    /// <summary>Applies the waiting deltas whose items have no local work pending; attachments first (their files), folders after (removing the emptied ones).</summary>
    public int ApplyIncoming()
    {
        int applied = 0;
        foreach (var inc in _journal.State.Incoming.Values.OrderBy(i => i.Entity == AssetKind.Attachment ? 0 : 1).ThenBy(i => i.Seq).ToList())
        {
            if (_journal.State.Ops.Any(o => o.Entity == inc.Entity && o.Id == inc.Id && o.Status == AssetOpStatus.Pending)) continue;   // local work first
            var draft = _journal.State.Clone();
            if (inc.Entity == AssetKind.Folder) MaterializeFolder(draft, inc); else MaterializeAttachment(draft, inc);
            draft.Incoming.Remove(Key(inc.Entity, inc.Id));
            _journal.Commit(draft);
            applied++;
        }
        return applied;
    }

    private void MaterializeFolder(AssetJournalState d, AssetIncoming inc)
    {
        var known = d.Folders.GetValueOrDefault(inc.Id);
        if (known is { Deleted: true }) return;
        if (inc.Deleted)
        {
            if (known is null) return;
            if (_vault.HasFolder(known.Path) && !_vault.RemoveFolderIfEmpty(known.Path))
                Notice(d, "A pasta “" + known.Path + "” foi excluída em outro aparelho, mas ainda tem arquivos aqui. Ela foi mantida e volta a ser sincronizada como pasta nova.");
            d.Folders[inc.Id] = known with { Revision = inc.Revision, Deleted = true, Seq = inc.Seq };
            return;
        }
        var path = inc.Key!;
        if (known is not null && known.Path != path && string.Equals(known.Path, path, StringComparison.OrdinalIgnoreCase) && _vault.HasFolder(known.Path))
            _vault.RenameFolder(known.Path, path);                       // a change of case
        else
        {
            if (!_vault.HasFolder(path)) _vault.CreateFolder(path);
            if (known is not null && !string.Equals(known.Path, path, StringComparison.OrdinalIgnoreCase) && _vault.HasFolder(known.Path))
                _vault.RemoveFolderIfEmpty(known.Path);                  // a rename from elsewhere: the old one goes when nothing is left in it (else it stays and syncs as a new folder)
        }
        d.Folders[inc.Id] = new AssetRecord(path, inc.Revision, false, inc.Seq, null, 0, null, null);
    }

    private void MaterializeAttachment(AssetJournalState d, AssetIncoming inc)
    {
        var known = d.Attachments.GetValueOrDefault(inc.Id);
        if (known is { Deleted: true }) return;
        if (inc.Deleted)
        {
            if (known is null) return;
            if (_vault.Read(known.Path) is { } current)
            {
                if (AttachmentManifest.Hash(current) == known.Sha256) _vault.DeleteFile(known.Path);
                else Notice(d, "O anexo “" + known.Path + "” foi excluído em outro aparelho, mas foi alterado aqui. Ele foi mantido e volta a ser sincronizado como anexo novo.");
            }
            d.Attachments[inc.Id] = known with { Revision = inc.Revision, Deleted = true, Seq = inc.Seq };
            return;
        }
        var path = inc.Key!;
        var manifest = AttachmentManifest.Parse(inc.Body!);
        var manifestHash = SyncRevision.HashContent(inc.Body!);
        var record = new AssetRecord(path, inc.Revision, false, inc.Seq, manifest.Sha256, manifest.Size, manifestHash, null);
        var localPath = known?.Path;
        var local = localPath is null ? null : _vault.Read(localPath);
        var atTarget = localPath is not null && string.Equals(localPath, path, StringComparison.OrdinalIgnoreCase) ? local : _vault.Read(path);
        if (local is not null && localPath == path && AttachmentManifest.Hash(local) == manifest.Sha256) { d.Attachments[inc.Id] = record; return; }   // already here
        if (known is null && atTarget is not null && AttachmentManifest.Hash(atTarget) == manifest.Sha256) { d.Attachments[inc.Id] = record; return; } // adopt the same file
        var bytes = Download(manifest);                                  // everything is verified before anything in the vault changes
        if (known is null || local is null)
        {
            if (atTarget is not null) { KeepCopy(d, inc.Id, path, atTarget, moveLocal: true); }
            _vault.CreateFile(path, bytes);
        }
        else
        {
            if (AttachmentManifest.Hash(local) != known.Sha256) KeepCopy(d, inc.Id, localPath!, local, moveLocal: false);   // changed here too: this version is kept apart
            if (!string.Equals(localPath, path, StringComparison.Ordinal))
            {
                if (atTarget is not null && !string.Equals(localPath, path, StringComparison.OrdinalIgnoreCase)) KeepCopy(d, inc.Id, path, atTarget, moveLocal: true);
                _vault.DeleteFile(localPath!);
            }
            else _vault.DeleteFile(path);
            _vault.CreateFile(path, bytes);
        }
        d.Attachments[inc.Id] = record;
    }

    /// <summary>The chunks of this content, read by their own record type, each verified, then the whole. Nothing is written until all of it holds.</summary>
    private byte[] Download(AttachmentManifest m)
    {
        var type = AttachmentManifest.BlobType(m.Sha256);
        var got = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        string? cursor = null;
        while (true)
        {
            var page = _authority.PullRecords(type, cursor, 4) ?? throw new SyncProtocolException("Página ausente.");
            foreach (var d in page.Deltas)
            {
                if (d.Deleted || d.Body is null || !AttachmentManifest.IsHash(d.RecordId)) continue;
                byte[] chunk;
                try { chunk = Convert.FromBase64String(d.Body); }
                catch (FormatException) { throw new SyncProtocolException("Parte de anexo ilegível: " + d.RecordId); }
                if (AttachmentManifest.Hash(chunk) != d.RecordId) throw new SyncProtocolException("Parte de anexo não confere com o hash: " + d.RecordId);
                got[d.RecordId] = chunk;
            }
            if (!page.HasMore) break;
            if (page.NextCursor is null || page.NextCursor == cursor) throw new SyncProtocolException("Cursor não avançou.");
            cursor = page.NextCursor;
        }
        using var all = new MemoryStream();
        foreach (var h in m.Chunks)
        {
            if (!got.TryGetValue(h, out var part)) throw new IOException("Faltam partes do anexo no servidor; a transferência não foi concluída e será tentada de novo.");
            all.Write(part);
        }
        var bytes = all.ToArray();
        if (bytes.Length != m.Size || AttachmentManifest.Hash(bytes) != m.Sha256) throw new SyncProtocolException("O anexo baixado não confere com o hash do servidor; nada foi gravado.");
        return bytes;
    }

    /// <summary>
    /// A visible copy of a file that must not be lost: "name (conflito xxxxxxxx).ext", registered as a new attachment. Its id derives from
    /// (item, content), so doing it twice is the same copy. <paramref name="moveLocal"/> moves the original file there; otherwise the bytes are
    /// written beside it.
    /// </summary>
    private void KeepCopy(AssetJournalState d, string id, string path, byte[] bytes, bool moveLocal)
    {
        var sha = AttachmentManifest.Hash(bytes);
        var digest = SHA256.HashData(Encoding.UTF8.GetBytes("urbe-asset-copy-v1\0" + id + "\0" + sha));
        var copyId = "att_" + new Guid(digest.AsSpan(0, 16)).ToString("N");
        var slash = path.LastIndexOf('/');
        var file = path[(slash + 1)..];
        var dot = file.LastIndexOf('.');
        var (name, ext) = dot > 0 ? (file[..dot], file[dot..]) : (file, "");
        var copyPath = path[..(slash + 1)] + name + " (conflito " + sha[..8] + ")" + ext;
        if (!d.Attachments.ContainsKey(copyId) && !d.Ops.Any(o => o.Id == copyId))
        {
            if (_vault.Read(copyPath) is null)
            {
                if (moveLocal) _vault.MoveFile(path, copyPath); else _vault.CreateFile(copyPath, bytes);
            }
            d.Ops.Add(new AssetOp(new Guid(digest.AsSpan(16, 16)), AssetKind.Attachment, copyId, RecordPushKind.Put, null, copyPath, sha, bytes.Length, AssetOpStatus.Pending, 0, null, 0));
        }
        Notice(d, "O arquivo “" + path + "” tinha outra versão em outro aparelho. A sua foi guardada como “" + copyPath + "”; abra as duas e fique com a que quiser.");
    }

    private static void Notice(AssetJournalState d, string message)
    {
        var id = new Guid(SHA256.HashData(Encoding.UTF8.GetBytes("urbe-asset-notice-v1\0" + message)).AsSpan(0, 16));
        if (!d.Notices.Any(n => n.Id == id)) d.Notices.Add(new AssetNotice(id, message));
    }

    private static bool IsTransport(Exception e) => e is IOException or TimeoutException or HttpRequestException;
}
