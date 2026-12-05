using System.Text.Json.Nodes;

namespace Institution.ClientCore;

public static class Options
{
    public static readonly Choice[] Currencies = [new("USD", "Dólar (USD)"), new("BRL", "Real (BRL)"), new("EUR", "Euro (EUR)")];

    public static readonly Choice[] CostPolicies =
    [
        new("priced", "Tem preço", "Informe o preço por 1M de tokens; o custo é estimado a partir dele."),
        new("declared_free", "Grátis, eu confirmo", "Você declara que não há cobrança. Se o provedor informar custo, o app avisa."),
        new("unknown", "Não sei ainda", "Agentes não usam este provedor até o preço ser definido."),
    ];
}

public static class ModelChoices
{
    static string S(JsonNode? n, string k) => n?[k]?.ToString() ?? "";

    /// <summary>Modelo listado pelo provedor, com o preço que o catálogo informa ("preço desconhecido", nunca "grátis" por palpite).</summary>
    public static Choice From(JsonNode m)
    {
        var p = m["price"];
        var badge = S(p, "status") == "reported"
            ? (p?["free"]?.GetValue<bool>() == true ? "grátis (informado)" : $"US$ {S(p, "in_per_mtok")} / {S(p, "out_per_mtok")} por 1M (informado)")
            : "preço desconhecido";
        var tools = m["tools"] is JsonValue tv && tv.GetValue<bool>() ? "usa ferramentas" : m["tools"] is JsonValue ? "sem ferramentas" : null;
        var ctx = m["context"] is JsonValue cv ? $"contexto {cv}" : null;
        var desc = string.Join(" · ", new[] { tools, ctx, S(m, "description") is { Length: > 0 } d ? d : null }.Where(x => x != null));
        return new Choice(S(m, "id"), S(m, "name") is { Length: > 0 } n ? n : S(m, "id"), desc.Length > 0 ? desc : null, badge);
    }
}
