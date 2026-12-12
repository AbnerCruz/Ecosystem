using System.Security.Cryptography;
using System.Text;

namespace Urbe.Core.Sync;

public enum SyncOperationKind { Edit, Rename, Delete }

public enum SyncOperationStatus
{
    /// <summary>Waiting to reach the authority (never sent, or sent and not acknowledged).</summary>
    Pending,
    /// <summary>The authority had a different canonical revision; the local text was kept in a visible conflict copy.</summary>
    Conflict,
    /// <summary>The authority refused it (tombstone, key mismatch, invalid, path collision); kept for inspection.</summary>
    Rejected
}

/// <summary>
/// One local change waiting for the authority. <see cref="OpId"/> is the idempotency key: retrying it never makes a
/// second revision. <see cref="BaseRevision"/> is the canonical revision the change was made on (null: a new note).
/// The text of an edit is not here: <see cref="ContentHash"/> points to a payload kept beside the journal.
/// </summary>
public sealed record SyncOperation(
    Guid OpId,
    string NoteId,
    SyncOperationKind Kind,
    string? BaseRevision,
    string Path,
    string? ContentHash,
    SyncOperationStatus Status,
    int Attempts,
    string? Outcome)
{
    /// <summary>The revision this operation makes when accepted (null revision never exists: a delete gives the tombstone).</summary>
    public string ResultRevision() => Kind == SyncOperationKind.Delete
        ? SyncRevision.Tombstone(NoteId)
        : SyncRevision.OfHash(Path, ContentHash ?? throw new InvalidDataException("Operação sem conteúdo."));
}

/// <summary>What this replica knows of one note at the authority: the revision it applied (or acknowledged), and its path.</summary>
public sealed record NoteSyncState(string Revision, string Path, bool Deleted, long Seq);

/// <summary>A delta that arrived while the note had local pending work; applied when that work is settled.</summary>
public sealed record IncomingDelta(long Seq, string Revision, string Path, bool Deleted, string? ContentHash);

/// <summary>Revisions are content addressed (SHA-256), so a chain of local edits can predict its own bases.</summary>
public static class SyncRevision
{
    public static string HashContent(string content) => Hex(Encoding.UTF8.GetBytes(content));

    public static string Of(string path, string content) => OfHash(path, HashContent(content));

    /// <summary>The revision of a note at <paramref name="path"/> holding text with SHA-256 <paramref name="contentHash"/>: a rename (even case only) is a new revision.</summary>
    public static string OfHash(string path, string contentHash) =>
        Hex(Encoding.UTF8.GetBytes("urbe-sync-rev-v1\0" + path + "\0" + contentHash));

    public static string Tombstone(string noteId) => Hex(Encoding.UTF8.GetBytes("urbe-sync-tomb-v1\0" + noteId));

    internal static string Hex(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();

    internal static string Check(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > 1024 || DocumentModel.NormalizePath(path) != path
            || path.Any(char.IsControl) || path.Split('/').Any(s => s is "." or "..")
            || path.StartsWith(".urbe/", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Caminho de nota inválido para sincronização: " + path, nameof(path));
        return path;
    }
}

public enum SyncRejection { KeyMismatch, Tombstoned, PathCollision, Invalid }

public enum SyncReceiptOutcome { Accepted, Conflict, Rejected }

/// <summary>What the authority recorded for one operation key. Stable: asking again returns the same receipt.</summary>
public sealed record SyncReceipt(Guid OpId, string NoteId, SyncReceiptOutcome Outcome, string? Revision, long Seq);

/// <summary>The request of one pending operation. The authority keys receipts by (<see cref="ReplicaId"/>, <see cref="OpId"/>).</summary>
public sealed record SyncPushRequest(
    string ReplicaId, Guid OpId, string NoteId, SyncOperationKind Kind, string? BaseRevision, string Path,
    string? ContentHash, string? Content)
{
    /// <summary>Same key with a different fingerprint means a changed payload under the same idempotency key.</summary>
    public string Fingerprint() => SyncRevision.Hex(Encoding.UTF8.GetBytes(string.Join('\0',
        "urbe-sync-op-v1", OpId, NoteId, Kind, BaseRevision ?? "", Path, ContentHash ?? "")));
}

/// <summary>Accepted(new revision) | Duplicate(the original receipt) | Conflict(receipt, canonical revision) | Rejected(reason).</summary>
public abstract record SyncPushResult
{
    private SyncPushResult() { }
    public sealed record Accepted(SyncReceipt Receipt) : SyncPushResult;
    public sealed record Duplicate(SyncReceipt Receipt) : SyncPushResult;
    public sealed record Conflict(SyncReceipt Receipt, string CanonicalRevision) : SyncPushResult;
    public sealed record Rejected(SyncRejection Reason, string Message) : SyncPushResult;
}

/// <summary>One change in the authority's ordered stream. <see cref="Content"/> is null for a tombstone.</summary>
public sealed record SyncDelta(long Seq, string NoteId, string Revision, string Path, bool Deleted, string? Content);

public sealed record SyncPullPage(IReadOnlyList<SyncDelta> Deltas, string? NextCursor, bool HasMore);

/// <summary>
/// The contract of whatever holds the canonical history (a future server). Transport failures are signalled with
/// <see cref="IOException"/>, <see cref="TimeoutException"/> or <see cref="HttpRequestException"/>; the engine then
/// keeps everything pending and tries again later.
/// </summary>
public interface ISyncAuthority
{
    SyncPushResult Push(SyncPushRequest request);
    /// <summary>The deltas after the opaque <paramref name="cursor"/> (null: from the start), at most <paramref name="limit"/>.</summary>
    SyncPullPage Pull(string? cursor, int limit);
}

public sealed record SyncLocalNote(string NoteId, string Path, string Content);

/// <summary>
/// The notes of the vault as the engine sees them. <see cref="Put"/> creates, replaces or moves the note with that id
/// (never a second note for the same id) and <see cref="Remove"/> deletes it; both are idempotent.
/// </summary>
public interface ISyncVault
{
    SyncLocalNote? Find(string noteId);
    void Put(SyncLocalNote note);
    void Remove(string noteId);
}

public sealed record SyncPushSummary(int Accepted, int Conflicts, int Rejected, int Remaining, bool Interrupted, string? Error);

/// <param name="NeedsReview">The journal is in review (see <see cref="SyncReview"/>): nothing was asked of the server and nothing was changed.</param>
public sealed record SyncPullSummary(int Applied, int Pages, bool Interrupted, string? Error, bool NeedsReview = false);

/// <summary>
/// The server refused the cursor this replica sent: a 400 on a pull that carried a cursor, whose error names the cursor. It does not say
/// why (a restore of the server from an older backup is one cause), only that the history the cursor came from is not the one answering.
/// </summary>
public sealed class SyncCursorRejectedException(string message) : InvalidOperationException(message);

/// <summary>
/// "This vault's sync needs a person's review": recorded durably when the server rejects the cursor, and kept until the person points the
/// vault at another server or space. While it stands nothing is pulled, pushed, deleted or rewritten; local edits are still recorded.
/// <paramref name="Scope"/> is the server and space it was seen against; <paramref name="Cursor"/> is the cursor that was refused.
/// </summary>
public sealed record SyncReview(string? Scope, string? Cursor, string Reason, DateTimeOffset At);

/// <summary>The journal file cannot be read as a journal. A copy of it was kept; the file itself was not touched.</summary>
public sealed class SyncJournalCorruptException(string backup, string reason)
    : IOException("O diário de sincronização está corrompido (" + reason + "). Uma cópia foi guardada em " + backup + ".")
{
    public string Backup { get; } = backup;
}

/// <summary>The journal was written by a newer version of the app; it is left untouched.</summary>
public sealed class SyncJournalVersionException(int found)
    : InvalidOperationException("O diário de sincronização é de uma versão mais nova (" + found + ").");

/// <summary>The authority answered something the contract does not allow; nothing of it was applied.</summary>
public sealed class SyncProtocolException(string message) : InvalidOperationException(message);
