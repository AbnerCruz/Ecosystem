using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Institution.Core.Integration;

/// <summary>
/// The record profile a writer must honour so that the Numa receives a note as a normal, editable note by its ordinary sync
/// (eco-sync wire v1, record type <c>numa.note</c>). Followed from the contract and the Numa sync documentation only: Mai has no
/// project reference to the Numa or to the sync server (NN-002, NN-007). The profile is stable data, not code shared with the Numa:
/// a Numa pull rejects a delta whose revision does not match <see cref="Revision"/>, so a drift is caught by the real-vault tests.
/// </summary>
public static class NumaNoteProfile
{
    public const string RecordType = "numa.note";

    public static string Sha256Hex(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();

    /// <summary>Revision is content addressed: SHA-256 of ("urbe-sync-rev-v1" NUL path NUL contentHash).</summary>
    public static string Revision(string path, string contentHash) => Sha256Hex("urbe-sync-rev-v1\0" + path + "\0" + contentHash);

    /// <summary>Stable record id for (space, job, path): the same artifact of the same job is always the same note, never a second one.</summary>
    public static string RecordId(string space, string jobId, string path)
    {
        var d = SHA256.HashData(Encoding.UTF8.GetBytes("mai-numa-note-v1\0" + space + "\0" + jobId + "\0" + path));
        return "doc_" + new Guid(d.AsSpan(0, 16));
    }

    /// <summary>Idempotency key of one write: repeating the same artifact content never makes a second revision.</summary>
    public static string OpId(string recordId, string contentHash) => Sha256Hex("mai-op-v1\0" + recordId + "\0" + contentHash)[..48];

    /// <summary>A note path the Numa accepts: normalized, relative, no dot segments, no control characters, not inside .urbe/.</summary>
    public static string? PathProblem(string path)
    {
        if (string.IsNullOrEmpty(path) || path.Length > 1024) return "path is empty or longer than 1024";
        if (path.StartsWith('/') || path.Contains('\\') || path.Contains("//") || path.EndsWith('/')) return "path must be relative, with '/' separators and no empty segments";
        if (path.Any(char.IsControl)) return "path has control characters";
        if (path.Split('/').Any(s => s is "." or ".." || s.Length == 0 || s != s.Trim())) return "path has dot or blank segments";
        if (path.StartsWith(".urbe/", StringComparison.Ordinal)) return "path is inside the reserved .urbe/ folder";
        if (!path.EndsWith(".md", StringComparison.Ordinal)) return "a note path ends in .md";
        return null;
    }
}

public enum EcoPushOutcome { Accepted, Duplicate, Conflict, Rejected }

public sealed record EcoPushResult(EcoPushOutcome Outcome, long Seq, string? Revision, string? CanonicalRevision, string? Reason, string? Message);

/// <summary>The sync server did not take the call (no answer, 5xx, 401/403/404): the write did not happen.</summary>
public sealed class EcoSyncUnavailableException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>Minimal eco-sync wire v1 writer (push of one <c>put</c>). The bearer token is read by the caller on every write.</summary>
public sealed class EcoSyncWriter(HttpClient http, string space, string token)
{
    public EcoPushResult Put(string replicaId, string opId, string recordId, string? expectedRevision, string revision, string key, string body, string bodyHash)
    {
        var wire = new JsonObject
        {
            ["replicaId"] = replicaId, ["opId"] = opId, ["recordType"] = NumaNoteProfile.RecordType, ["recordId"] = recordId, ["kind"] = "put",
            ["expectedRevision"] = expectedRevision, ["revision"] = revision, ["key"] = key, ["body"] = body, ["bodyHash"] = bodyHash,
        };
        using var msg = new HttpRequestMessage(HttpMethod.Post, $"eco-sync/v1/spaces/{Uri.EscapeDataString(space)}/push")
        { Content = new StringContent(wire.ToJsonString(), Encoding.UTF8, "application/json") };
        msg.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        HttpResponseMessage res;
        try { res = http.Send(msg); }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or IOException)
        { throw new EcoSyncUnavailableException("numa_unreachable", "The sync server did not answer: " + e.Message); }
        using (res)
        {
            var text = res.Content.ReadAsStringAsync().GetAwaiter().GetResult();
            if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
                throw new EcoSyncUnavailableException("numa_access_denied", $"The sync server refused the write ({(int)res.StatusCode}): the token is revoked or the space is not granted for writing.");
            if (res.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.RequestEntityTooLarge)
                return new EcoPushResult(EcoPushOutcome.Rejected, 0, null, null, "invalid", $"the server refused the request ({(int)res.StatusCode})");
            if (res.StatusCode != HttpStatusCode.OK) throw new EcoSyncUnavailableException("numa_unreachable", $"The sync server answered {(int)res.StatusCode}.");
            var j = JsonNode.Parse(text) as JsonObject ?? throw new EcoSyncUnavailableException("numa_protocol", "The sync server answer is not a JSON object.");
            var receipt = j["receipt"] as JsonObject;
            long Seq() => receipt?["seq"]?.GetValue<long>() ?? 0;
            string? Rev() => receipt?["revision"]?.GetValue<string>();
            return j["outcome"]?.GetValue<string>() switch
            {
                "accepted" => new EcoPushResult(EcoPushOutcome.Accepted, Seq(), Rev(), null, null, null),
                "duplicate" => new EcoPushResult(EcoPushOutcome.Duplicate, Seq(), Rev(), null, null, null),
                "conflict" => new EcoPushResult(EcoPushOutcome.Conflict, 0, null, j["canonicalRevision"]?.GetValue<string>(), null, null),
                "rejected" => new EcoPushResult(EcoPushOutcome.Rejected, 0, null, null, j["reason"]?.GetValue<string>(), j["message"]?.GetValue<string>()),
                _ => throw new EcoSyncUnavailableException("numa_protocol", "Unknown outcome from the sync server."),
            };
        }
    }
}
