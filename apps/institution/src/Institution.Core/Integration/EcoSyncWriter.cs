using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace Institution.Core.Integration;

/// <summary>
/// A write profile (<c>eco-sync-write-profile</c> v1), loaded as data: the record type, how a revision is computed, which paths are
/// acceptable and which areas are reserved, as the provider of the record type published them. Mai carries no convention of any
/// provider in code: what the provider's reader checks (a pull rejects a delta whose revision does not match) lives in the profile
/// file, which the host configures (NN-002, NN-006, NN-007). Without a profile no note is written.
/// </summary>
public sealed class WriteProfile
{
    private static readonly string[] KnownRules = ["length", "relative", "separator", "emptySegments", "dotSegments", "controlCharacters", "paddedSegments", "requiredSuffix", "reservedPrefixes"];
    private readonly string _domain, _separator, _suffix, _pathSeparator;
    private readonly string[] _parts, _reserved, _rules;
    private readonly int _maxLength;

    /// <summary>The profile exactly as published (what a link stores, so that it keeps following the version it was made with).</summary>
    public string Json { get; }
    public string Id { get; }
    public string Version { get; }
    public string RecordType { get; }

    private WriteProfile(JsonObject j, string json)
    {
        Json = json;
        string S(JsonNode? n, string what) => n is JsonValue v && v.TryGetValue<string>(out var s) ? s : throw new InvalidDataException($"write profile: '{what}' is missing");
        if (S(j["wire"], "wire") != "eco-sync/v1") throw new InvalidDataException("write profile: unsupported wire version");
        Id = S(j["profile"], "profile"); Version = S(j["version"], "version"); RecordType = S(j["recordType"], "recordType");
        var ch = j["contentHash"] as JsonObject ?? throw new InvalidDataException("write profile: 'contentHash' is missing");
        if (S(ch["algorithm"], "contentHash.algorithm") != "sha256" || S(ch["encoding"], "contentHash.encoding") != "hex-lowercase" || S(ch["input"], "contentHash.input") != "utf8-body")
            throw new InvalidDataException("write profile: unsupported content hash");
        var rv = j["revision"] as JsonObject ?? throw new InvalidDataException("write profile: 'revision' is missing");
        if (S(rv["algorithm"], "revision.algorithm") != "sha256" || S(rv["encoding"], "revision.encoding") != "hex-lowercase") throw new InvalidDataException("write profile: unsupported revision scheme");
        _domain = S(rv["domain"], "revision.domain"); _separator = S(rv["separator"], "revision.separator");
        _parts = (rv["parts"] as JsonArray)?.Select(p => S(p, "revision.parts")).ToArray() ?? throw new InvalidDataException("write profile: 'revision.parts' is missing");
        if (_parts.Length == 0 || _parts.Any(p => p is not ("path" or "contentHash"))) throw new InvalidDataException("write profile: unsupported revision parts");
        if (S((j["key"] as JsonObject)?["source"], "key.source") != "path") throw new InvalidDataException("write profile: unsupported key source");
        var p = j["path"] as JsonObject ?? throw new InvalidDataException("write profile: 'path' is missing");
        _maxLength = p["maxLength"]?.GetValue<int>() ?? throw new InvalidDataException("write profile: 'path.maxLength' is missing");
        _pathSeparator = S(p["separator"], "path.separator"); _suffix = S(p["requiredSuffix"], "path.requiredSuffix");
        _reserved = (p["reservedPrefixes"] as JsonArray)?.Select(x => S(x, "path.reservedPrefixes")).ToArray() ?? throw new InvalidDataException("write profile: 'path.reservedPrefixes' is missing");
        _rules = (p["rules"] as JsonArray)?.Select(x => S(x, "path.rules")).ToArray() ?? throw new InvalidDataException("write profile: 'path.rules' is missing");
        if (_rules.Any(r => !KnownRules.Contains(r))) throw new InvalidDataException("write profile: unknown path rule (a newer profile version?)");
        var g = j["grant"] as JsonObject;
        if (S(g?["scope"], "grant.scope") != "space" || S(g?["pathPrefix"], "grant.pathPrefix") != "required") throw new InvalidDataException("write profile: unsupported grant scope");
    }

    public static WriteProfile Parse(string json)
        => new(JsonNode.Parse(json) as JsonObject ?? throw new InvalidDataException("write profile: not a JSON object"), json);

    public static WriteProfile Load(string file) => Parse(File.ReadAllText(file, Encoding.UTF8));

    public static string Sha256Hex(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();

    /// <summary>Content hash of a body, as the profile defines it.</summary>
    public string ContentHash(string body) => Sha256Hex(body);

    /// <summary>The revision the provider's reader expects for (path, contentHash).</summary>
    public string Revision(string path, string contentHash)
        => Sha256Hex(string.Join(_separator, new[] { _domain }.Concat(_parts.Select(p => p == "path" ? path : contentHash))));

    /// <summary>The first path rule violated, or null when the profile accepts the path.</summary>
    public string? PathProblem(string path) => PathViolation(path) is { } r ? Describe(r) : null;

    /// <summary>Name of the first violated rule (profile order), or null.</summary>
    public string? PathViolation(string path)
    {
        foreach (var rule in _rules)
        {
            var bad = rule switch
            {
                "length" => path.Length == 0 || path.Length > _maxLength,
                "relative" => path.StartsWith(_pathSeparator, StringComparison.Ordinal) || path.EndsWith(_pathSeparator, StringComparison.Ordinal),
                "separator" => path.Any(c => c == '\\' && _pathSeparator != "\\"),
                "emptySegments" => path.Contains(_pathSeparator + _pathSeparator, StringComparison.Ordinal),
                "dotSegments" => path.Split(_pathSeparator[0]).Any(s => s is "." or ".."),
                "controlCharacters" => path.Any(char.IsControl),
                "paddedSegments" => path.Split(_pathSeparator[0]).Any(s => s != s.Trim()),
                "requiredSuffix" => !path.EndsWith(_suffix, StringComparison.Ordinal),
                "reservedPrefixes" => _reserved.Any(r => path.StartsWith(r, StringComparison.OrdinalIgnoreCase)),
                _ => false,
            };
            if (bad) return rule;
        }
        return null;
    }

    /// <summary>The designated folder of a link: ends with the separator and every note path under it is acceptable.</summary>
    public string? PrefixProblem(string prefix)
        => !prefix.EndsWith(_pathSeparator, StringComparison.Ordinal) ? $"must end with '{_pathSeparator}'"
            : PathProblem(prefix + "x" + _suffix);

    private string Describe(string rule) => rule switch
    {
        "length" => $"path is empty or longer than {_maxLength}",
        "relative" => "path must be relative (no leading or trailing separator)",
        "separator" => $"path must use '{_pathSeparator}' as separator",
        "emptySegments" => "path has empty segments",
        "dotSegments" => "path has dot segments",
        "controlCharacters" => "path has control characters",
        "paddedSegments" => "path has segments with leading or trailing blanks",
        "requiredSuffix" => $"a note path ends in {_suffix}",
        "reservedPrefixes" => $"path is inside a reserved area ({string.Join(", ", _reserved)})",
        _ => rule,
    };
}

/// <summary>Mai's own bookkeeping identities for notes it writes (not a provider convention).</summary>
public static class NoteLedgerIds
{
    /// <summary>Stable record id for (space, job, path): the same artifact of the same job is always the same note, never a second one.</summary>
    public static string RecordId(string space, string jobId, string path)
    {
        var d = SHA256.HashData(Encoding.UTF8.GetBytes("mai-numa-note-v1\0" + space + "\0" + jobId + "\0" + path));
        return "doc_" + new Guid(d.AsSpan(0, 16));
    }

    /// <summary>Idempotency key of one write: repeating the same artifact content never makes a second revision.</summary>
    public static string OpId(string recordId, string contentHash) => WriteProfile.Sha256Hex("mai-op-v1\0" + recordId + "\0" + contentHash)[..48];
}

public enum EcoPushOutcome { Accepted, Duplicate, Conflict, Rejected }

public sealed record EcoPushResult(EcoPushOutcome Outcome, long Seq, string? Revision, string? CanonicalRevision, string? Reason, string? Message);

/// <summary>The sync server did not take the call (no answer, 5xx, 401/403/404): the write did not happen.</summary>
public sealed class EcoSyncUnavailableException(string code, string message) : Exception(message)
{
    public string Code { get; } = code;
}

/// <summary>Minimal eco-sync wire v1 writer (push of one <c>put</c>). The bearer token is read by the caller on every write.</summary>
public sealed class EcoSyncWriter(HttpClient http, string space, string token, WriteProfile profile)
{
    public EcoPushResult Put(string replicaId, string opId, string recordId, string? expectedRevision, string revision, string key, string body, string bodyHash)
    {
        var wire = new JsonObject
        {
            ["replicaId"] = replicaId, ["opId"] = opId, ["recordType"] = profile.RecordType, ["recordId"] = recordId, ["kind"] = "put",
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
