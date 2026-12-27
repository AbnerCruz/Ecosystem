using System.Globalization;
using System.Text.Json;
using Urbe.Core.Assistant;

namespace Urbe.Core.Sync;

/// <summary>
/// New binary attachments of one verified account vault. The private journal, owner, payload
/// hashes, idempotency keys and cursor use SyncJournal v1. Only a verified local creation is
/// eligible. The vault itself is never enumerated or inferred to be a source of uploads.
/// </summary>
public sealed class AccountAttachmentJournal
{
    public const int MaxBytes = 32 * 1024 * 1024; // Same ceiling as binary document import.
    private const int PartBytes = 192 * 1024;      // 256 KiB as base64, checked against /info.
    private const string Type = "numa.attachment", Format = "numa.attachment/1", Blob = "numa.blob:";
    private sealed record Manifest(string Format, int Size, string Sha256);
    private readonly SyncJournal _journal;
    private readonly AccountNoteSaveIntent _writes;
    private IReadOnlyList<NoteSaveAttempt> _interrupted;

    public AccountAttachmentJournal(string directory, string ownerIdentity)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        ArgumentException.ThrowIfNullOrWhiteSpace(ownerIdentity);
        Directory.CreateDirectory(directory);
        var empty = !Directory.EnumerateFileSystemEntries(directory).Any();
        _journal = SyncJournal.Open(new FolderAssistantStorage(directory));
        var owner = Owner(ownerIdentity);
        if (empty)
        {
            var state = _journal.State.Clone();
            state.Owner = owner;
            _journal.Commit(state);
        }
        if (_journal.State.Owner != owner)
            throw new IOException("A fila de anexos não pertence ao vínculo atual. Nada foi enviado.");
        _writes = new AccountNoteSaveIntent(directory, ownerIdentity);
        // Never race a native write that started during this session.
        _interrupted = _writes.Pending();
    }

    public int PendingCount
    {
        get { lock (_journal) return _interrupted.Count + _journal.State.Ops.Count(op => IsManifest(op) && IsPending(op)); }
    }

    public int RejectedCount
    {
        get { lock (_journal) return _journal.State.Ops.Count(op => IsManifest(op) && !IsPending(op)); }
    }

    private static bool IsPending(SyncOperation op) => op.Status == SyncOperationStatus.Pending;
    private static bool IsManifest(SyncOperation op) => op.NoteId == op.OpId.ToString("N");

    private static string Owner(string identity) => SyncRevision.HashContent(Format + "\n" + identity);

    // Immutable manifests are the only attachment state we can carry across histories.
    // A pending chunk, an interrupted creation or a missing manifest needs separate review.
    internal static void StageRestored(string oldDirectory, string newDirectory, string previous, string current,
        ISyncRecordAuthority authority, CancellationToken ct)
    {
        var known = SyncJournal.Parse(File.ReadAllText(Path.Combine(oldDirectory, SyncJournal.FileName)));
        if (known.Owner != Owner(previous) || known.Ops.Count != 0 || known.Incoming.Count != 0 ||
            known.PreparedMove != null || new AccountNoteSaveIntent(oldDirectory, previous).Pending().Count != 0)
            throw Invalid();
        var fresh = new AccountAttachmentJournal(newDirectory, current);
        if (known.Notes.Count == 0) return;
        var next = fresh._journal.State.Clone();
        foreach (var page in Pages(authority, Type, null, ct))
        {
            foreach (var delta in page.Deltas)
            {
                if (!known.Notes.Remove(delta.RecordId, out var note)) continue;
                if (note.Deleted || delta.Key != note.Path || delta.Body is null || delta.Revision != note.Revision ||
                    delta.Revision != SyncRevision.Of(note.Path, delta.Body)) throw Invalid();
                next.Notes.Add(delta.RecordId, note with { Seq = delta.Seq });
            }
        }
        if (known.Notes.Count != 0) throw Invalid();
        // Normal pull still has to fetch any manifests that this device has never seen.
        fresh._journal.Commit(next);
    }

    // The intent contains only the hash of a fingerprint. A terminated process can finish
    // enqueueing only the exact bytes that the user explicitly saved into this account.
    public NoteSaveAttempt Begin(string path, byte[] bytes)
    {
        CheckPath(path);
        if (bytes.Length > MaxBytes) throw new InvalidDataException("O anexo excede o limite de sincronização.");
        return _writes.Begin(path, SyncRevision.Hex(bytes), true);
    }

    public void Cancel(NoteSaveAttempt attempt) => _writes.Complete(attempt);

    public void Saved(NoteSaveAttempt attempt, byte[] bytes)
    {
        CheckPath(attempt.Path);
        var hash = SyncRevision.Hex(bytes);
        if (!attempt.Created || bytes.Length > MaxBytes || !attempt.Matches(hash) || !_writes.Pending().Contains(attempt))
            throw new InvalidDataException("Os bytes do anexo não correspondem à gravação.");
        lock (_journal)
        {
            var id = attempt.Id.ToString("N");
            if (!_journal.State.Notes.ContainsKey(id) && !_journal.State.Ops.Any(o => o.OpId == attempt.Id))
            {
                var next = _journal.State.Clone();
                // Split before persistence. Never allocate one huge base64 string on the device.
                for (int offset = 0; offset < bytes.Length; offset += PartBytes)
                {
                    var body = Convert.ToBase64String(bytes, offset, Math.Min(PartBytes, bytes.Length - offset));
                    var digest = _journal.WritePayload(body);
                    var partId = PartId(offset / PartBytes, digest);
                    next.Ops.Add(new(Guid.NewGuid(), id + "/" + partId, SyncOperationKind.Edit, null,
                        attempt.Path, digest, SyncOperationStatus.Pending, 0, null));
                }
                var manifest = JsonSerializer.Serialize(new Manifest(Format, bytes.Length, hash));
                next.Ops.Add(new(attempt.Id, id, SyncOperationKind.Edit, null, attempt.Path,
                    _journal.WritePayload(manifest), SyncOperationStatus.Pending, 0, null));
                _journal.Commit(next);
            }
            _writes.Complete(attempt);
        }
    }

    private static string PartId(int index, string hash) => index.ToString(CultureInfo.InvariantCulture) + ":" + hash;

    /// <summary>One pass on the account's serial Sync worker. Each request rechecks the live session.</summary>
    public bool Sync(ISyncRecordAuthority authority, Func<string, byte[]?> readInterrupted,
        Func<string, byte[], bool> apply, CancellationToken ct)
    {
        foreach (var attempt in _interrupted)
        {
            ct.ThrowIfCancellationRequested();
            if (!_writes.Pending().Contains(attempt)) continue;
            CheckPath(attempt.Path);
            if (readInterrupted(attempt.Path) is { } bytes && attempt.Matches(SyncRevision.Hex(bytes)))
                Saved(attempt, bytes);
            else Cancel(attempt);
        }

        SyncOperation[] pending;
        lock (_journal)
        {
            _interrupted = [];
            pending = _journal.State.Ops.Where(o => IsPending(o) && IsManifest(o)).ToArray();
        }
        var complete = true;
        foreach (var manifest in pending)
        {
            ct.ThrowIfCancellationRequested();
            complete &= Push(authority, manifest, ct);
        }
        string? cursor;
        lock (_journal) cursor = _journal.State.Cursor;
        foreach (var page in Pages(authority, Type, cursor, ct))
        {
            foreach (var delta in page.Deltas)
            {
                ct.ThrowIfCancellationRequested();
                if (delta.Key is not { } path || !Guid.TryParseExact(delta.RecordId, "N", out _) ||
                    delta.Body is not { } body || delta.Revision != SyncRevision.Of(path, body))
                    throw Invalid();
                CheckPath(path);
                lock (_journal)
                {
                    if (_journal.State.Notes.TryGetValue(delta.RecordId, out var known))
                    {
                        if (known.Revision == delta.Revision && known.Seq == delta.Seq) continue;
                        throw Invalid(); // v1 attachments are immutable.
                    }
                }
                var bytes = Download(authority, delta, body, ct);
                ct.ThrowIfCancellationRequested();
                if (!apply(path, bytes)) return false;
                lock (_journal)
                {
                    ct.ThrowIfCancellationRequested();
                    var next = _journal.State.Clone();
                    next.Notes.Add(delta.RecordId, new(delta.Revision, path, false, delta.Seq));
                    _journal.Commit(next);
                }
            }
            lock (_journal)
            {
                ct.ThrowIfCancellationRequested();
                if (page.NextCursor == _journal.State.Cursor) continue;
                var next = _journal.State.Clone();
                next.Cursor = page.NextCursor;
                _journal.Commit(next);
            }
        }
        return complete;
    }

    private bool Push(ISyncRecordAuthority authority, SyncOperation manifest, CancellationToken ct)
    {
        var prefix = manifest.NoteId + "/";
        SyncOperation[] ops;
        lock (_journal)
            ops = _journal.State.Ops.Where(o => o.NoteId.StartsWith(prefix, StringComparison.Ordinal)).Append(manifest).ToArray();
        var limit = authority.MaxBodyBytes();
        foreach (var op in ops)
        {
            ct.ThrowIfCancellationRequested();
            var final = IsManifest(op);
            var body = _journal.ReadPayload(op.ContentHash!);
            if (body.Length > limit) return false; // Neither send nor silently resize a previously queued operation.
            // A manifest is never sent before every part has a receipt. On a lost reply
            // the original operation and replica IDs survive, including across a restart.
            var revision = final ? op.ResultRevision() : op.ContentHash!;
            var push = new RecordPush(_journal.State.ReplicaId, op.OpId, final ? Type : Blob + manifest.NoteId,
                final ? manifest.NoteId : op.NoteId[prefix.Length..], RecordPushKind.Put, null, revision,
                final ? op.Path : null, body, op.ContentHash);
            var result = authority.PushRecord(push);
            ct.ThrowIfCancellationRequested();
            lock (_journal)
            {
                var next = _journal.State.Clone();
                if (result is RecordPushResult.Rejected or RecordPushResult.Conflict)
                {
                    for (int i = 0; i < next.Ops.Count; i++)
                        if (next.Ops[i].NoteId == manifest.NoteId || next.Ops[i].NoteId.StartsWith(prefix, StringComparison.Ordinal))
                            next.Ops[i] = next.Ops[i] with { Status = SyncOperationStatus.Rejected };
                    _journal.Commit(next);
                    return false;
                }
                var seq = result switch
                {
                    RecordPushResult.Accepted(var s, var r) when r == revision && s > 0 => s,
                    RecordPushResult.Duplicate(var s, var r) when r == revision && s > 0 => s,
                    _ => throw Invalid()
                };
                next.Ops.RemoveAll(o => o.OpId == op.OpId);
                if (final) next.Notes.Add(manifest.NoteId, new(revision, manifest.Path, false, seq));
                _journal.Commit(next);
            }
        }
        return true;
    }

    private static byte[] Download(ISyncRecordAuthority authority, RecordDelta delta, string body, CancellationToken ct)
    {
        Manifest? manifest;
        try { manifest = JsonSerializer.Deserialize<Manifest>(body); }
        catch (JsonException) { throw Invalid(); }
        if (manifest is not { Format: Format, Size: >= 0 and <= MaxBytes, Sha256.Length: 64 }) throw Invalid();
        var result = new byte[manifest.Size];
        int offset = 0;
        if (result.Length > 0)
        {
            foreach (var page in Pages(authority, Blob + delta.RecordId, null, ct))
            foreach (var part in page.Deltas)
            {
                ct.ThrowIfCancellationRequested();
                var count = Math.Min(PartBytes, result.Length - offset);
                if (count == 0 || part.Key != null || part.Seq >= delta.Seq || part.Author != delta.Author ||
                    part.Body is not { } text || text.Length != 4 * ((count + 2) / 3) ||
                    part.Revision != SyncRevision.HashContent(text) ||
                    part.RecordId != PartId(offset / PartBytes, part.Revision) ||
                    !Convert.TryFromBase64String(text, result.AsSpan(offset, count), out var actual) || actual != count)
                    throw Invalid();
                offset += count;
            }
        }
        if (offset != result.Length || SyncRevision.Hex(result) != manifest.Sha256) throw Invalid();
        return result;
    }

    private static IEnumerable<RecordPage> Pages(ISyncRecordAuthority authority, string type, string? cursor, CancellationToken ct)
    {
        var visited = new HashSet<string?> { cursor };
        long seq = 0;
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            var page = authority.PullRecords(type, cursor, 4);
            ct.ThrowIfCancellationRequested();
            if ((cursor != null && string.IsNullOrEmpty(page.NextCursor)) ||
                ((page.Deltas.Count != 0 || page.HasMore) && (string.IsNullOrEmpty(page.NextCursor) ||
                !visited.Add(page.NextCursor))) || (page.HasMore && page.Deltas.Count == 0)) throw Invalid();
            foreach (var d in page.Deltas)
            {
                if (d.Seq <= seq || d.RecordType != type || d.Deleted) throw Invalid();
                seq = d.Seq;
            }
            yield return page;
            if (!page.HasMore) yield break;
            cursor = page.NextCursor;
        }
    }

    private static void CheckPath(string path)
    {
        try { SyncRevision.Check(path); }
        catch (ArgumentException) { throw Invalid(); }
        if (path.Contains(':') || path.Contains('\\') || path.Split('/').Any(p => p.Length == 0 || p.StartsWith('.') ||
            p.EndsWith(' ') || p.EndsWith('.')) || VaultTextFiles.IsText(path)) throw Invalid();
    }

    private static SyncProtocolException Invalid() => new("Os dados do anexo não conferem. A cópia local foi preservada.");
}
