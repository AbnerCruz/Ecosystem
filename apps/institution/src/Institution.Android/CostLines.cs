using System.Text.Json.Nodes;
using Android.Views;
using static Institution.Android.Ui;

namespace Institution.Android;

public static class CostLines
{
    /// <summary>Cost of the whole mission tree with its source; unknown parts make it "parcial", never a fake zero.</summary>
    public static List<View> Build(MainActivity A, JsonObject? c)
    {
        var o = new List<View>();
        if (c == null || c["model_calls"]?.GetValue<long>() is null or 0) return o;
        o.Add(Section(A, "Consumo"));
        var tokens = (c["input_tokens"]?.GetValue<long>() ?? 0) + (c["output_tokens"]?.GetValue<long>() ?? 0);
        o.Add(Kv(A, "Uso", $"{c["model_calls"]} chamadas ao modelo · {tokens:N0} tokens"));
        var amounts = (c["amounts"] as JsonObject ?? new()).Select(kv => $"{kv.Key} {kv.Value}").ToList();
        var st = ((JsonArray?)c["statuses"] ?? []).Select(x => x!.ToString()).ToHashSet();
        var src = st.Contains("reported") ? "informado pelo provedor" : st.Contains("estimated") ? "estimado pelos preços que você declarou" : st.Contains("declared_free") ? "grátis, conforme você declarou" : "desconhecido";
        var cost = amounts.Count > 0 ? string.Join(" + ", amounts) + " · " + src : st.Contains("declared_free") && !st.Contains("unknown") ? "0 · " + src : "desconhecido: o provedor não informou e não há preço declarado";
        if (c["partial"]?.GetValue<bool>() == true && amounts.Count > 0) cost += $" (parcial: {c["unknown_parts"]} parte(s) sem custo conhecido)";
        o.Add(Kv(A, "Custo", cost));
        foreach (var d in (JsonArray?)c["divergences"] ?? []) { var w = Text(A, "⚠ " + d, 14, bold: true); w.SetTextColor(P.Warn); w.SetPadding(Dp(A, 16), Dp(A, 4), Dp(A, 16), Dp(A, 4)); o.Add(w); }
            return o;
    }

    static View Kv(MainActivity a, string k, string v)
    {
        var c = Col(a); c.SetPadding(Dp(a, 16), Dp(a, 6), Dp(a, 16), Dp(a, 6));
        c.AddView(Text(a, k, 12, muted: true)); c.AddView(Text(a, v, 15));
        return c;
    }
}
