using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Institution.Core.Execution;

/// <summary>
/// Secrets live in a 0600 file next to the database, never in the DB, exports, prompts or logs.
/// Configuration references them by name ("secret_ref"). Values are write-only through the API.
/// </summary>
public sealed class SecretStore(string path)
{
    private readonly object _gate = new();

    public IReadOnlyCollection<string> Names() { lock (_gate) return Load().Keys.ToList(); }
    public string? Get(string name)
    {
        var env = Environment.GetEnvironmentVariable("INSTITUTION_SECRET_" + name.ToUpperInvariant().Replace('-', '_').Replace('.', '_'));
        if (!string.IsNullOrEmpty(env)) return env;
        lock (_gate) return Load().GetValueOrDefault(name);
    }
    public void Set(string name, string value)
    {
        if (!Regex.IsMatch(name, "^[a-zA-Z0-9_.-]{1,64}$")) throw new DomainException("invalid_argument", "Invalid secret name");
        lock (_gate) { var d = Load(); d[name] = value; Save(d); }
    }
    public bool Delete(string name) { lock (_gate) { var d = Load(); var r = d.Remove(name); Save(d); return r; } }

    private Dictionary<string, string> Load()
        => File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? new() : new();

    private void Save(Dictionary<string, string> d)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(d));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(tmp, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        File.Move(tmp, path, true);
    }

    /// <summary>Removes any known secret value from text before it is logged or shown to a model.</summary>
    public string Scrub(string text)
    {
        foreach (var n in Names()) { var v = Get(n); if (!string.IsNullOrEmpty(v) && v.Length >= 6) text = text.Replace(v, "[secret:" + n + "]"); }
        return text;
    }
}

/// <summary>Minimal JSON Schema subset validator (type, required, properties, additionalProperties, enum, items, min/max, maxLength).</summary>
public static class JsonSchema
{
    public static void Validate(JsonNode? schema, JsonNode? value, string path = "$")
    {
        var errors = new List<string>();
        Check(schema as JsonObject, value, path, errors);
        if (errors.Count > 0) throw new DomainException("schema_violation", string.Join("; ", errors.Take(8)));
    }

    public static List<string> Errors(JsonNode? schema, JsonNode? value)
    {
        var errors = new List<string>();
        Check(schema as JsonObject, value, "$", errors);
        return errors;
    }

    private static void Check(JsonObject? s, JsonNode? v, string path, List<string> errors)
    {
        if (s == null) return;
        if (s["type"] is JsonValue tv)
        {
            var t = tv.ToString();
            var ok = t switch
            {
                "object" => v is JsonObject,
                "array" => v is JsonArray,
                "string" => v is JsonValue sv && sv.GetValueKind() == JsonValueKind.String,
                "integer" => v is JsonValue iv && iv.GetValueKind() == JsonValueKind.Number && decimal.TryParse(iv.ToString(), System.Globalization.CultureInfo.InvariantCulture, out var d) && d == Math.Floor(d),
                "number" => v is JsonValue nv && nv.GetValueKind() == JsonValueKind.Number,
                "boolean" => v is JsonValue bv && (bv.GetValueKind() is JsonValueKind.True or JsonValueKind.False),
                "null" => v is null,
                _ => true,
            };
            if (!ok) { errors.Add($"{path}: expected {t}"); return; }
        }
        if (s["enum"] is JsonArray en && !en.Any(e => JsonNode.DeepEquals(e, v))) errors.Add($"{path}: not in enum");
        if (v is JsonValue str && str.GetValueKind() == JsonValueKind.String && s["maxLength"] is JsonValue ml && str.ToString().Length > int.Parse(ml.ToJsonString())) errors.Add($"{path}: too long");
        if (v is JsonValue num && num.GetValueKind() == JsonValueKind.Number)
        {
            var d = double.Parse(num.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture);
            if (s["minimum"] is JsonValue mn && d < double.Parse(mn.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture)) errors.Add($"{path}: below minimum");
            if (s["maximum"] is JsonValue mx && d > double.Parse(mx.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture)) errors.Add($"{path}: above maximum");
        }
        if (v is JsonObject o)
        {
            if (s["required"] is JsonArray req) foreach (var r in req) if (r != null && !o.ContainsKey(r.ToString())) errors.Add($"{path}.{r}: required");
            var props = s["properties"] as JsonObject;
            foreach (var (k, child) in o)
            {
                if (props?[k] is JsonObject ps) Check(ps, child, $"{path}.{k}", errors);
                else if (s["additionalProperties"] is JsonValue ap && ap.GetValueKind() == JsonValueKind.False) errors.Add($"{path}.{k}: not allowed");
            }
        }
        if (v is JsonArray a && s["items"] is JsonObject items) for (int i = 0; i < a.Count; i++) Check(items, a[i], $"{path}[{i}]", errors);
    }
}
