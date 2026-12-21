using System.Globalization;
using System.Text.RegularExpressions;
using Urbe.Core.Data.Typed;

namespace Urbe.Core.Data;

/// <summary>What a ```formulario block names: the typed table whose rows it adds.</summary>
public sealed record TableFormSpec(string Table);

/// <summary>One row a reference field can point to: the stable id (what is stored) and a label a person can tell apart.</summary>
public sealed record TableFormOption(string Id, string Label);

/// <summary>What pressing "Salvar" did: the new row's id, or what is wrong with each field (nothing is written then).</summary>
public sealed record TableFormResult(bool Saved, string? RowId, IReadOnlyDictionary<string, string> Errors, string? Message);

/// <summary>
/// P23-a (#1113): a <c>```formulario</c> block — <c>destino: tabela:Estoque</c> — shows the stored fields of that table and adds ONE row when the
/// person presses Salvar. The note keeps only the destination. Authorised by the tap alone: only this table, only an insert, validated by the
/// table's own schema; nothing here can be reached from text, an agent or a plugin.
/// </summary>
public static partial class TableFormBlock
{
    public static bool IsLanguage(string? lang) => lang is not null && lang.Trim().ToLowerInvariant() is "formulario" or "formulário" or "form";

    public static TableFormSpec? Parse(string code)
    {
        foreach (var raw in code.Replace("\r", "").Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith("//", StringComparison.Ordinal)) continue;
            if (DestinationRe().Match(line) is { Success: true } m && TypedTableSource.NameOf(m.Groups[1].Value) is { } name) return new TableFormSpec(name);
        }
        return null;
    }

    /// <summary>The stored (not derived) fields of the table, or null when it does not exist.</summary>
    public static IReadOnlyList<FieldDef>? Fields(ITypedDataStore store, string table) =>
        store.GetType(table) is { } def ? def.Fields.Where(f => f.Kind != FieldKind.Derived).ToList() : null;

    /// <summary>
    /// The rows a reference field can choose from, labelled by the first text column of the referenced table. Rows whose label repeats (or is empty)
    /// carry a short code so two people with the same name can be told apart; nothing is ever chosen for the person.
    /// </summary>
    public static IReadOnlyList<TableFormOption> Options(ITypedDataStore store, FieldDef field)
    {
        if (field.Kind != FieldKind.Reference || field.RefType is not { } target) return [];
        var shown = store.GetType(target)?.Fields.FirstOrDefault(f => f.Kind == FieldKind.Text);
        var rows = store.List(target).Select(r => (r.Id, Name: shown is null ? "" : Plain(r.Values.GetValueOrDefault(shown.Name)).Trim())).ToList();
        var repeated = rows.GroupBy(r => Fold(r.Name)).Where(g => g.Count() > 1 || g.Key.Length == 0).SelectMany(g => g).Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
        return rows.Select(r => new TableFormOption(r.Id, repeated.Contains(r.Id)
                ? (r.Name.Length == 0 ? "(sem nome)" : r.Name) + " · código " + r.Id[..Math.Min(8, r.Id.Length)]
                : r.Name))
            .OrderBy(o => o.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static TableFormResult Submit(ITypedDataStore store, string table, IReadOnlyDictionary<string, string> texts)
    {
        if (store.GetType(table) is not { } def)
            return new(false, null, new Dictionary<string, string>(), "A tabela “" + table + "” não existe no seu banco de dados; crie-a em Tabela de dados.");
        var errors = new Dictionary<string, string>();
        var values = new Dictionary<string, object?>();
        foreach (var (name, raw) in texts)
        {
            var field = def.Fields.FirstOrDefault(f => f.Name == name);
            if (field is null || field.Kind == FieldKind.Derived) { errors[name] = "Esta tabela não tem o campo “" + name + "” para preencher."; continue; }
            var text = raw.Trim();
            if (text.Length == 0) continue;
            try
            {
                values[name] = field.Kind switch
                {
                    FieldKind.Number => DataTable.ParseNumber(text) ?? throw new FormatException("espera um número (por exemplo 12,5)."),
                    FieldKind.Boolean => DataTable.ParseBool(text) ?? throw new FormatException("espera sim ou não."),
                    FieldKind.Date => DataTable.ParseDate(text)?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? throw new FormatException("espera uma data (aaaa-mm-dd ou dd/mm/aaaa)."),
                    FieldKind.Reference => Resolve(store, field, text),
                    _ => text
                };
            }
            catch (FormatException e) { errors[name] = e.Message; }
        }
        foreach (var f in def.Fields.Where(f => f.Required && f.Kind != FieldKind.Derived && !values.ContainsKey(f.Name) && !errors.ContainsKey(f.Name)))
            errors[f.Name] = "Preencha este campo.";
        if (errors.Count > 0) return new(false, null, errors, "Corrija os campos marcados; nada foi salvo.");
        // a filling makes a row; pressing Salvar again with nothing new typed makes nothing (an empty row is never what the person meant)
        if (values.Count == 0) return new(false, null, errors, "Preencha algum campo antes de salvar; nada foi salvo.");
        try
        {
            var id = Guid.NewGuid().ToString("N");
            store.Commit([DataOp.Insert(def.Name, values, id: id)]);
            return new(true, id, errors, null);
        }
        catch (DataStoreException e) { return new(false, null, errors, e.Message); }
    }

    /// <summary>The row a reference field points to, named by what the person sees (the first text column of the referenced table) or by its id.</summary>
    private static string Resolve(ITypedDataStore store, FieldDef field, string text)
    {
        var target = field.RefType!;
        var rows = store.List(target);
        if (rows.Any(r => r.Id == text)) return text;
        var shown = store.GetType(target)?.Fields.FirstOrDefault(f => f.Kind == FieldKind.Text);
        var hits = shown is null ? [] : rows.Where(r => string.Equals(Fold(Plain(r.Values.GetValueOrDefault(shown.Name))), Fold(text), StringComparison.Ordinal)).ToList();
        if (hits.Count == 1) return hits[0].Id;
        if (hits.Count > 1) throw new FormatException("há mais de uma linha “" + text + "” em " + target + "; escreva o código (id) da linha para dizer qual.");
        throw new FormatException("não achei “" + text + "” em " + target + ". Crie essa linha primeiro.");
    }

    private static string Plain(System.Text.Json.Nodes.JsonNode? v) => v is System.Text.Json.Nodes.JsonValue j && j.TryGetValue<string>(out var s) ? s : v?.ToString() ?? "";

    private static string Fold(string s) => new string(s.Normalize(System.Text.NormalizationForm.FormD)
        .Where(c => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(c) != System.Globalization.UnicodeCategory.NonSpacingMark).ToArray()).Trim().ToLowerInvariant();

    [GeneratedRegex(@"^(?:destino|destination|para|to)\s*:\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex DestinationRe();
}
