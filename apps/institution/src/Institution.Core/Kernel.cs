using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Core;

public sealed class DomainException(string code, string message, int status = 400) : Exception(message)
{
    public string Code { get; } = code;
    public int Status { get; } = status;
}

public interface IClock { DateTimeOffset Now { get; } }
public sealed class SystemClock : IClock { public DateTimeOffset Now => DateTimeOffset.UtcNow; }
public sealed class ManualClock(DateTimeOffset start) : IClock
{
    public DateTimeOffset Now { get; set; } = start;
    public void Advance(TimeSpan d) => Now += d;
}

public static class Ids
{
    public static string New(string prefix) => $"{prefix}_{Convert.ToHexString(RandomNumberGenerator.GetBytes(10)).ToLowerInvariant()}";
    public static string Sha256(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();
    public static string Sha256(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();
    public static string Ts(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.fffZ");
}

public static class J
{
    public static readonly JsonSerializerOptions Opts = new() { WriteIndented = false };
    public static string S(JsonNode? n) => n?.ToJsonString(Opts) ?? "null";
    public static JsonNode? P(string? s) => string.IsNullOrEmpty(s) ? null : JsonNode.Parse(s);
    public static JsonObject O(string? s) => (P(s) as JsonObject) ?? new JsonObject();
    public static JsonArray A(string? s) => (P(s) as JsonArray) ?? new JsonArray();

    public static string Req(JsonObject a, string k)
    {
        var v = a[k]?.GetValue<object>()?.ToString();
        if (string.IsNullOrWhiteSpace(v)) throw new DomainException("invalid_argument", $"'{k}' is required");
        return v!;
    }
    public static string? Opt(JsonObject a, string k) => a[k] is JsonValue v ? v.ToString() : null;
    public static bool Bool(JsonObject a, string k, bool d = false) => a[k] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : d;
    public static int Int(JsonObject a, string k, int d) => a[k] is JsonValue v && decimal.TryParse(v.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var i) ? (int)Math.Clamp(i, int.MinValue, int.MaxValue) : d;
    public static long? Ver(JsonObject a) => a["expected_version"] is JsonValue v && long.TryParse(v.ToString(), out var x) ? x : null;

    /// <summary>Canonical JSON (sorted keys) for hashing approvals to exact parameters.</summary>
    public static string Canonical(JsonNode? n) => n switch
    {
        JsonObject o => "{" + string.Join(",", o.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => JsonSerializer.Serialize(p.Key) + ":" + Canonical(p.Value))) + "}",
        JsonArray a => "[" + string.Join(",", a.Select(Canonical)) + "]",
        null => "null",
        _ => n.ToJsonString(),
    };

    public static JsonObject RowToJson(Dictionary<string, object?> row, params string[] jsonColumns)
    {
        var o = new JsonObject();
        foreach (var (k, v) in row)
        {
            if (jsonColumns.Contains(k) && v is string s) o[k] = P(s);
            else o[k] = v switch { null => null, long l => l, double d => d, string s2 => s2, _ => v.ToString() };
        }
        return o;
    }
}

/// <summary>Request context: who is acting, for which correlation and causal depth.</summary>
public sealed record Actor(string PrincipalId, bool IsOwner, string Kind, string? ExecutionId = null, string? CorrelationId = null, int Depth = 0);

/// <summary>Writes events (outbox) and audit inside the caller's transaction.</summary>
public static class Journal
{
    public static long Event(SqliteConnection c, SqliteTransaction tx, IClock clock, string type, Actor? actor, string? subjectId, string? orgId, JsonNode payload)
    {
        // A worker transition has no caller supplied by a command. Recover
        // causality from the execution, without impersonating the current user.
        if (actor == null && subjectId != null && type.StartsWith("execution.", StringComparison.Ordinal) &&
            Db.Row(c, tx, """
                SELECT e.agent_id,e.correlation_id,e.depth,a.home_org_id FROM executions e
                JOIN agents a ON a.id=e.agent_id WHERE e.id=$id
                """, ("$id", subjectId)) is {} run)
        {
            actor = new Actor((string)run["agent_id"]!, false, "agent", subjectId,
                (string)run["correlation_id"]!, checked((int)(long)run["depth"]!));
            orgId = run["home_org_id"] as string;
        }
        Db.Exec(c, tx, "INSERT INTO events(id,type,subject_id,organization_id,actor_id,correlation_id,causation_depth,payload,at) VALUES($i,$t,$s,$o,$a,$c,$d,$p,$at)",
            ("$i", Ids.New("evt")), ("$t", type), ("$s", subjectId), ("$o", orgId), ("$a", actor?.PrincipalId), ("$c", actor?.CorrelationId), ("$d", actor?.Depth ?? 0),
            ("$p", J.S(payload)), ("$at", Ids.Ts(clock.Now)));
        return Convert.ToInt64(Db.Scalar(c, tx, "SELECT last_insert_rowid()"));
    }

    public static void Audit(SqliteConnection c, SqliteTransaction? tx, IClock clock, Actor? actor, string action, string? scope, JsonNode? args, string outcome)
    {
        Db.Exec(c, tx, "INSERT INTO audit(actor_id,action,scope,params,outcome,correlation_id,at) VALUES($a,$ac,$s,$p,$o,$c,$at)",
            ("$a", actor?.PrincipalId), ("$ac", action), ("$s", scope), ("$p", Redact(args)), ("$o", outcome), ("$c", actor?.CorrelationId), ("$at", Ids.Ts(clock.Now)));
    }

    private static readonly string[] SecretKeys = ["value", "secret", "token", "password", "api_key", "key_value"];
    public static string Redact(JsonNode? args)
    {
        if (args is not JsonObject o) return J.S(args);
        var copy = (JsonObject)o.DeepClone();
        foreach (var k in SecretKeys) if (copy.ContainsKey(k)) copy[k] = "[redacted]";
        var s = J.S(copy);
        return s.Length > 4000 ? s[..4000] + "…" : s;
    }
}
