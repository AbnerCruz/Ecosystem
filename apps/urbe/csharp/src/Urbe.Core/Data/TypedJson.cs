using System.Text.Json;
using System.Text.Json.Nodes;

namespace Urbe.Core.Data.Typed;

/// <summary>Stable JSON form of ops and types: the log line, the snapshot and any future sync body all use it.</summary>
public static class TypedJson
{
    public static JsonNode? ToNode(object? value) => value switch
    {
        null => null,
        JsonNode node => node.DeepClone(),
        string s => JsonValue.Create(s),
        bool b => JsonValue.Create(b),
        int i => JsonValue.Create((double)i),
        long l => JsonValue.Create((double)l),
        double d => JsonValue.Create(d),
        float f => JsonValue.Create((double)f),
        decimal m => JsonValue.Create((double)m),
        DateOnly date => JsonValue.Create(date.ToString("yyyy-MM-dd")),
        _ => throw new DataStoreException(DataErrorCode.Invalid, $"Valor de tipo {value.GetType().Name} não é suportado."),
    };

    public static JsonObject FieldToJson(FieldDef f)
    {
        var o = new JsonObject { ["name"] = f.Name, ["kind"] = f.Kind.ToString() };
        if (f.Required) o["required"] = true;
        if (f.Unique) o["unique"] = true;
        if (f.RefType is not null) o["refType"] = f.RefType;
        if (f.Expression is not null) o["expression"] = f.Expression;
        if (f.Default is not null) o["default"] = ToNode(f.Default);
        return o;
    }

    public static FieldDef FieldFromJson(JsonNode n)
    {
        var o = n.AsObject();
        return new FieldDef(
            (string)o["name"]!, Enum.Parse<FieldKind>((string)o["kind"]!),
            o["required"]?.GetValue<bool>() ?? false, o["unique"]?.GetValue<bool>() ?? false,
            (string?)o["refType"], (string?)o["expression"], o["default"]?.DeepClone());
    }

    public static JsonObject TypeToJson(TypeDef t) => new()
    {
        ["name"] = t.Name, ["version"] = t.Version,
        ["fields"] = new JsonArray(t.Fields.Select(f => (JsonNode)FieldToJson(f)).ToArray()),
    };

    public static TypeDef TypeFromJson(JsonNode n)
    {
        var o = n.AsObject();
        return new TypeDef((string)o["name"]!, o["version"]!.GetValue<int>(),
            o["fields"]!.AsArray().Select(f => FieldFromJson(f!)).ToList());
    }

    public static JsonObject OpToJson(DataOp op)
    {
        var o = new JsonObject { ["opId"] = op.OpId, ["kind"] = op.Kind.ToString(), ["type"] = op.Type };
        if (op.Id is not null) o["id"] = op.Id;
        if (op.ExpectedRevision is { } r) o["expectedRevision"] = r;
        if (op.ExpectedVersion is { } v) o["expectedVersion"] = v;
        if (op.TypeDef is not null) o["typeDef"] = TypeToJson(op.TypeDef);
        if (op.Steps is not null)
            o["steps"] = new JsonArray(op.Steps.Select(s =>
            {
                var j = new JsonObject { ["kind"] = s.Kind.ToString() };
                if (s.Field is not null) j["field"] = FieldToJson(s.Field);
                if (s.Name is not null) j["name"] = s.Name;
                if (s.NewName is not null) j["newName"] = s.NewName;
                return (JsonNode)j;
            }).ToArray());
        if (op.Values is not null)
        {
            var vals = new JsonObject();
            foreach (var kv in op.Values.OrderBy(k => k.Key, StringComparer.Ordinal)) vals[kv.Key] = ToNode(kv.Value);
            o["values"] = vals;
        }
        return o;
    }

    public static DataOp OpFromJson(JsonNode n)
    {
        var o = n.AsObject();
        Dictionary<string, object?>? values = null;
        if (o["values"] is JsonObject vo)
        {
            values = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var kv in vo) values[kv.Key] = kv.Value?.DeepClone();
        }
        return new DataOp(
            (string)o["opId"]!, Enum.Parse<OpKind>((string)o["kind"]!), (string)o["type"]!, (string?)o["id"],
            o["expectedRevision"]?.GetValue<long>(), o["expectedVersion"]?.GetValue<int>(),
            o["typeDef"] is { } td ? TypeFromJson(td) : null,
            o["steps"] is JsonArray sa
                ? sa.Select(s => new MigrationStep(Enum.Parse<MigrationKind>((string)s!["kind"]!),
                    s["field"] is { } f ? FieldFromJson(f) : null, (string?)s["name"], (string?)s["newName"])).ToList()
                : null,
            values);
    }

    /// <summary>Parses text that must be JSON; maps parse failures to Corrupt.</summary>
    public static JsonNode ParseOrCorrupt(string text)
    {
        try { return JsonNode.Parse(text) ?? throw new JsonException("null"); }
        catch (JsonException e) { throw new DataStoreException(DataErrorCode.Corrupt, "JSON ilegível: " + e.Message, inner: e); }
    }
}
