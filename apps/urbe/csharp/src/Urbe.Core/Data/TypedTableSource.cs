using System.Text;
using System.Text.Json.Nodes;
using Urbe.Core.Data.Typed;

namespace Urbe.Core.Data;

/// <summary>
/// P22 (#1113): a table of the user's typed database as the source of a note's <c>```dados</c> block —
/// <c>fonte: tabela:Estoque</c>. The block keeps the name and its steps, never a copy of the rows: every render reads the
/// table again, so an edit of a field shows in the next render of every note that uses it. Derived fields come with their
/// computed value; reading never writes.
/// </summary>
public static class TypedTableSource
{
    public const string Prefix = "tabela:";

    /// <summary>The table name when <paramref name="source"/> is a typed-table source (<c>tabela:Nome</c>), else null.</summary>
    public static string? NameOf(string? source)
    {
        if (source is null) return null;
        var s = source.Trim();
        return s.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) && s[Prefix.Length..].Trim() is { Length: > 0 } name ? name : null;
    }

    /// <summary>The table as CSV text (the one reader every <c>```dados</c> source shares), or null when <paramref name="source"/> is not a table source or no such table exists.</summary>
    public static string? TryRead(ITypedDataStore store, string source)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (NameOf(source) is not { } name || store.GetType(name) is not { } type) return null;
        var sb = new StringBuilder();
        sb.AppendJoin(',', type.Fields.Select(f => Quote(f.Name))).Append('\n');
        foreach (var row in store.List(type.Name).OrderBy(r => r.Id, StringComparer.Ordinal))
            sb.AppendJoin(',', type.Fields.Select(f => Quote(Text(row.Values.GetValueOrDefault(f.Name))))).Append('\n');
        return sb.ToString();
    }

    private static string Text(JsonNode? v) => v switch
    {
        null => "",
        JsonValue j when j.TryGetValue<string>(out var s) => s,
        JsonValue j when j.TryGetValue<bool>(out var b) => b ? "true" : "false",
        JsonValue j when j.TryGetValue<double>(out var d) => d.ToString("R", System.Globalization.CultureInfo.InvariantCulture),
        _ => v.ToJsonString()
    };

    private static string Quote(string s) => s.IndexOfAny([',', '"', '\n', '\r', ';']) >= 0 || s.Length != s.Trim().Length ? "\"" + s.Replace("\"", "\"\"") + "\"" : s;
}
