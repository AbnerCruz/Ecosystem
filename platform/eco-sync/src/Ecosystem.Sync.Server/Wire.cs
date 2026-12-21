using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ecosystem.Sync.Server;

/// <summary>
/// Wire contract eco-sync v1 (JSON over HTTP). The authoritative description is
/// <c>platform/eco-sync/contract/eco-sync-wire.v1.schema.json</c>; these records are only this server's reading of it.
/// Unknown members are refused, so a client speaking a newer contract fails loudly instead of being half understood.
/// </summary>
public static class Wire
{
    public const string ContractName = "eco-sync";
    public const string ContractVersion = "1.0";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        PropertyNameCaseInsensitive = false,
    };

    public static string Sha256Hex(string text) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text))).ToLowerInvariant();
}

public static class PushKind
{
    /// <summary>Creates or replaces the record (body required).</summary>
    public const string Put = "put";
    /// <summary>Changes only the unique key of the record, keeping its body (bodyHash of the stored body required).</summary>
    public const string Rekey = "rekey";
    /// <summary>Tombstones the record; final.</summary>
    public const string Delete = "delete";
}

public static class PushOutcome
{
    public const string Accepted = "accepted";
    public const string Duplicate = "duplicate";
    public const string Conflict = "conflict";
    public const string Rejected = "rejected";
}

public static class RejectReason
{
    public const string KeyMismatch = "keyMismatch";
    public const string Tombstoned = "tombstoned";
    public const string KeyCollision = "keyCollision";
    public const string Invalid = "invalid";
}

public sealed record PushRequest
{
    public string? ReplicaId { get; init; }
    public string? OpId { get; init; }
    public string? RecordType { get; init; }
    public string? RecordId { get; init; }
    public string? Kind { get; init; }
    /// <summary>The revision the change was made on; null means "a new record".</summary>
    public string? ExpectedRevision { get; init; }
    /// <summary>The revision this operation produces. Opaque to the server, chosen by the client (content addressed or not).</summary>
    public string? Revision { get; init; }
    /// <summary>Optional unique key among the live records of the same type in the space (compared ignoring case).</summary>
    public string? Key { get; init; }
    public string? Body { get; init; }
    public string? BodyHash { get; init; }

    /// <summary>Same idempotency key with a different fingerprint is a changed payload.</summary>
    public string Fingerprint() => Wire.Sha256Hex(string.Join('\0', "eco-sync-op-v1", OpId, RecordType, RecordId, Kind,
        ExpectedRevision ?? "", Revision, Key ?? "", BodyHash ?? ""));
}

/// <param name="Author">Optional, additive (1.x): the authenticated principal that wrote the revision, set by the server from the bearer token only.</param>
public sealed record Receipt(string OpId, string RecordId, string Revision, long Seq, string? Author = null);

public sealed record PushResponse
{
    public required string Outcome { get; init; }
    public Receipt? Receipt { get; init; }
    public string? CanonicalRevision { get; init; }
    public string? Reason { get; init; }
    public string? Message { get; init; }
}

/// <param name="Author">Optional, additive (1.x): the authenticated principal that wrote this revision (server-assigned from the token; null for rows written before authorship existed).</param>
public sealed record Delta(long Seq, string RecordType, string RecordId, string Revision, string? Key, bool Deleted, string? Body, string? Author = null);

public sealed record PullResponse(IReadOnlyList<Delta> Deltas, string? NextCursor, bool HasMore);

public sealed record ErrorBody(string Code, string Message);
public sealed record ErrorResponse(ErrorBody Error);

public sealed record InfoResponse(string Contract, string Version, long MaxBodyBytes, int MaxPullLimit);

public sealed class EcoSyncOptions
{
    internal bool RequireExistingHistory { get; init; }
    public required string DatabasePath { get; init; }
    /// <summary>Listen address. Loopback by default: there is no TLS here, see README.</summary>
    public string Url { get; init; } = "http://127.0.0.1:0";
    /// <summary>Largest record body in UTF-8 bytes.</summary>
    public long MaxBodyBytes { get; init; } = 1024 * 1024;
    public int MaxPullLimit { get; init; } = 500;
    public int DefaultPullLimit { get; init; } = 100;
    /// <summary>Largest request, JSON escaping included.</summary>
    public long MaxRequestBytes => MaxBodyBytes * 2 + 64 * 1024;
}

public static class Validation
{
    public static bool Token(string? s, int max) =>
        !string.IsNullOrEmpty(s) && s.Length <= max && s.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or ':');

    public static bool Free(string? s, int max) =>
        !string.IsNullOrEmpty(s) && s.Length <= max && !s.Any(char.IsControl);

    public static bool Hash(string? s) => s is { Length: 64 } && s.All(c => char.IsAsciiHexDigitLower(c) || char.IsAsciiDigit(c));

    /// <summary>Returns a problem description, or null when the request is well formed.</summary>
    public static string? Check(PushRequest r, long maxBody)
    {
        if (!Token(r.ReplicaId, 64)) return "replicaId inválido";
        if (!Token(r.OpId, 64)) return "opId inválido";
        if (!Token(r.RecordType, 64)) return "recordType inválido";
        if (!Free(r.RecordId, 128)) return "recordId inválido";
        if (!Free(r.Revision, 128)) return "revision inválida";
        if (r.ExpectedRevision is not null && !Free(r.ExpectedRevision, 128)) return "expectedRevision inválida";
        if (r.Key is not null && !Free(r.Key, 1024)) return "key inválida";
        switch (r.Kind)
        {
            case PushKind.Put:
                if (r.Body is null || r.BodyHash is null) return "put exige body e bodyHash";
                if (Encoding.UTF8.GetByteCount(r.Body) > maxBody) return "body acima do limite";
                break;
            case PushKind.Rekey:
                if (r.Body is not null || r.BodyHash is null) return "rekey exige bodyHash e não aceita body";
                if (r.Key is null) return "rekey exige key";
                break;
            case PushKind.Delete:
                if (r.Body is not null || r.BodyHash is not null) return "delete não aceita body";
                break;
            default: return "kind inválido";
        }
        if (r.BodyHash is not null && !Hash(r.BodyHash)) return "bodyHash deve ser SHA-256 hexadecimal minúsculo";
        return null;
    }
}
