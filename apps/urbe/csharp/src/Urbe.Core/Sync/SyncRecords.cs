namespace Urbe.Core.Sync;

/// <summary>What a record push does (the wire kinds put, rekey and delete).</summary>
public enum RecordPushKind { Put, Rekey, Delete }

/// <summary>
/// One push of an opaque record: the generic face of the eco-sync contract that folders and attachments use (notes have their
/// own, richer <see cref="SyncPushRequest"/>). The revision is chosen by the caller; the body is UTF-8 text.
/// </summary>
public sealed record RecordPush(
    string ReplicaId, Guid OpId, string RecordType, string RecordId, RecordPushKind Kind,
    string? ExpectedRevision, string Revision, string? Key, string? Body, string? BodyHash);

public abstract record RecordPushResult
{
    private RecordPushResult() { }
    public sealed record Accepted(long Seq, string Revision) : RecordPushResult;
    public sealed record Duplicate(long Seq, string Revision) : RecordPushResult;
    public sealed record Conflict(string CanonicalRevision) : RecordPushResult;
    public sealed record Rejected(SyncRejection Reason, string Message) : RecordPushResult;
}

/// <summary>One change of one record type. <see cref="Body"/> is null for a tombstone.</summary>
public sealed record RecordDelta(long Seq, string RecordType, string RecordId, string Revision, string? Key, bool Deleted, string? Body)
{
    /// <summary>Only the optional principal stamped by the authority on a pulled record.</summary>
    public string? Author { get; init; }
}

public sealed record RecordPage(IReadOnlyList<RecordDelta> Deltas, string? NextCursor, bool HasMore);

/// <summary>
/// The generic record face of an authority (folders, attachments and their content-addressed pieces). Transport trouble is
/// <see cref="IOException"/>, <see cref="TimeoutException"/> or <see cref="HttpRequestException"/>, as for <see cref="ISyncAuthority"/>.
/// </summary>
public interface ISyncRecordAuthority
{
    /// <summary>The largest body of one record, in UTF-8 bytes, as the server states it (GET /info for the real server).</summary>
    long MaxBodyBytes();
    RecordPushResult PushRecord(RecordPush push);
    /// <summary>The deltas of one record type after the opaque cursor (null: from the start), at most <paramref name="limit"/>.</summary>
    RecordPage PullRecords(string recordType, string? cursor, int limit);
}
