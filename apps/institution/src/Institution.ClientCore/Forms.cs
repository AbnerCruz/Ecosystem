namespace Institution.ClientCore;

/// <summary>Opção que o app conhece: aparece por nome e descrição, nunca como id digitado (docs/ux/CRITERIOS-E-ALTERNATIVAS.md C1).</summary>
public sealed record Choice(string Id, string Name, string? Description = null, string? Badge = null);

/// <summary>Campo de um formulário de perguntas. Texto só para intenção/nomes; opções conhecidas são listas; avançados ficam em "Mais opções".</summary>
public abstract record Q(string Key, string Label, string? Help = null, bool Optional = false, bool Advanced = false);
public sealed record QText(string Key, string Label, string? Value = null, bool Multi = false, bool Secret = false, string? Help = null, bool Optional = false, bool Advanced = false, string? Example = null) : Q(Key, Label, Help, Optional, Advanced);
public sealed record QOne(string Key, string Label, IReadOnlyList<Choice> Choices, string? Value = null, string? Help = null, bool Optional = false, bool Advanced = false, string? EmptyHelp = null) : Q(Key, Label, Help, Optional, Advanced);
public sealed record QMany(string Key, string Label, IReadOnlyList<Choice> Choices, IReadOnlyList<string>? Value = null, string? Help = null, bool Optional = false, bool Advanced = false) : Q(Key, Label, Help, Optional, Advanced);
public sealed record QToggle(string Key, string Label, bool Value = false, string? Help = null, bool Advanced = false) : Q(Key, Label, Help, true, Advanced);

public sealed record Validation(bool Ok, IReadOnlyDictionary<string, string> Errors, string Summary, bool OpenAdvanced);

public static class FormRules
{
    public static string LabelOf(Q q) => q.Label + (q.Optional && q is not QToggle ? " (opcional)" : "");

    /// <summary>Campos obrigatórios vazios: mensagem ao lado do campo e resumo no topo (padrão do resumo de erros do GOV.UK).</summary>
    public static Validation Validate(IReadOnlyList<Q> qs, IReadOnlyDictionary<string, string> values)
    {
        var missing = qs.Where(q => !q.Optional && string.IsNullOrEmpty(values.GetValueOrDefault(q.Key, ""))).ToList();
        if (missing.Count == 0) return new(true, new Dictionary<string, string>(), "", false);
        var errs = missing.ToDictionary(q => q.Key, q => q is QText ? $"Preencha “{q.Label}”." : $"Escolha “{q.Label}”.");
        return new(false, errs, "Há um problema: " + string.Join("; ", missing.Select(q => q.Label)) + ".", missing.Any(q => q.Advanced));
    }
}

public static class ChoiceSearch
{
    static bool Has(string? s, string q) => s != null && s.Contains(q, StringComparison.OrdinalIgnoreCase);

    public static IReadOnlyList<Choice> Filter(IReadOnlyList<Choice> all, string? query)
    {
        var q = query?.Trim() ?? "";
        return all.Where(c => q.Length == 0 || Has(c.Name, q) || Has(c.Description, q) || Has(c.Badge, q)).ToList();
    }

    public static string Summary(Choice? c) => c == null ? "Escolher ›" : c.Name + (c.Badge != null ? $" · {c.Badge}" : "") + "  ›";

    public static string SummaryMany(IReadOnlyList<Choice> all, IReadOnlyCollection<string> set)
        => set.Count == 0 ? "Nenhuma escolhida ›" : string.Join(", ", all.Where(c => set.Contains(c.Id)).Select(c => c.Name).Take(4)) + (set.Count > 4 ? $" e mais {set.Count - 4}" : "") + "  ›";
}
