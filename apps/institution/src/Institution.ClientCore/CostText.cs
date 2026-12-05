using System.Text.Json.Nodes;

namespace Institution.ClientCore;

/// <summary>Consumo e custo prontos para exibir. Parte desconhecida torna o custo "parcial"; nunca vira zero inventado.</summary>
public sealed record CostSummary(string Usage, string Cost, IReadOnlyList<string> Divergences);

public static class CostText
{
    public static CostSummary? Build(JsonObject? c)
    {
        if (c == null || c["model_calls"]?.GetValue<long>() is null or 0) return null;
        var tokens = (c["input_tokens"]?.GetValue<long>() ?? 0) + (c["output_tokens"]?.GetValue<long>() ?? 0);
        var usage = $"{c["model_calls"]} chamadas ao modelo · {tokens:N0} tokens";
        var amounts = (c["amounts"] as JsonObject ?? new()).Select(kv => $"{kv.Key} {kv.Value}").ToList();
        var st = ((JsonArray?)c["statuses"] ?? []).Select(x => x!.ToString()).ToHashSet();
        var src = st.Contains("reported") ? "informado pelo provedor" : st.Contains("estimated") ? "estimado pelos preços que você declarou" : st.Contains("declared_free") ? "grátis, conforme você declarou" : "desconhecido";
        var cost = amounts.Count > 0 ? string.Join(" + ", amounts) + " · " + src : st.Contains("declared_free") && !st.Contains("unknown") ? "0 · " + src : "desconhecido: o provedor não informou e não há preço declarado";
        if (c["partial"]?.GetValue<bool>() == true && amounts.Count > 0) cost += $" (parcial: {c["unknown_parts"]} parte(s) sem custo conhecido)";
        var div = ((JsonArray?)c["divergences"] ?? []).Select(d => d?.ToString() ?? "").ToList();
        return new CostSummary(usage, cost, div);
    }
}
