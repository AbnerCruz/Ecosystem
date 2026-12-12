using System.Globalization;
using System.Text.RegularExpressions;
using Urbe.Core.Data.Typed;

namespace Urbe.Core.Data;

/// <summary>What a ```formulario block names: the typed table whose rows it adds.</summary>
public sealed record TableFormSpec(string Table);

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
                    FieldKind.Reference => throw new FormatException("campo de referência ainda não é aceito neste formulário; use a tela de tabelas."),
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

    [GeneratedRegex(@"^(?:destino|destination|para|to)\s*:\s*(.+)$", RegexOptions.IgnoreCase)]
    private static partial Regex DestinationRe();
}
