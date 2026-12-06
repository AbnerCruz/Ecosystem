using System.Globalization;
using System.Text.Json.Nodes;

namespace Institution.Core.Application;

/// <summary>
/// One way to read the cost of model usage, used by every view and rollup (lesson from Langfuse #15109).
/// Status: "reported" (the provider returned a cost), "estimated" (tokens × prices the owner declared),
/// "declared_free" (owner asserts zero and the provider reported nothing contradicting it), "unknown" (never shown as zero).
/// A divergence is flagged when the provider's reported cost contradicts the declared policy or the estimate.
/// This is a display rule: it never changes balances or billing.
/// </summary>
public static class CostView
{
    /// <summary>Relative difference between reported and estimated cost above which they are flagged as divergent.</summary>
    public const decimal Tolerance = 0.10m;

    public static JsonObject Resolve(string? policy, string? currency, string? priceInPerMTok, string? priceOutPerMTok, long? inTok, long? outTok, decimal? reported, long reportedCalls = 1, long totalCalls = 1)
    {
        var o = new JsonObject();
        decimal? estimate = null;
        if (policy == "priced" && inTok != null && outTok != null && TryDec(priceInPerMTok, out var pi) && TryDec(priceOutPerMTok, out var po))
            estimate = (pi * inTok.Value + po * outTok.Value) / 1_000_000m;

        if (reported != null)
        {
            o["status"] = "reported"; o["amount"] = S(reported.Value); o["currency"] = policy == "priced" ? currency : "USD";
            o["source"] = "provider";
            if (reportedCalls < totalCalls)
            {
                // Some calls reported a cost and others did not: the reported value is not the confirmed total.
                o["partial"] = true; o["unreported_calls"] = totalCalls - reportedCalls;
                o["note"] = $"{totalCalls - reportedCalls} de {totalCalls} chamadas sem custo informado; o valor informado não é o total.";
            }
            if (policy == "declared_free" && reported.Value > 0)
                o["divergence"] = $"O provedor informou custo {S(reported.Value)}, mas ele foi declarado grátis. Confira o plano antes de continuar.";
            else if (reportedCalls >= totalCalls && estimate is { } e && Math.Abs(reported.Value - e) > Math.Max(e, reported.Value) * Tolerance)
                o["divergence"] = $"O provedor informou {S(reported.Value)}; pelos preços declarados seriam {S(e)}.";
            if (estimate != null) o["estimated"] = S(estimate.Value);
        }
        else if (estimate != null) { o["status"] = "estimated"; o["amount"] = S(estimate.Value); o["currency"] = currency; o["source"] = "declared_prices"; }
        else if (policy == "declared_free" && inTok != null) { o["status"] = "declared_free"; o["amount"] = "0"; o["source"] = "owner_declaration"; }
        else { o["status"] = "unknown"; o["source"] = inTok == null ? "usage_not_reported" : "price_not_declared"; }
        return o;
    }

    /// <summary>Sums execution usage objects into one view. Any unknown part makes the total partial, never a fake total.</summary>
    public static JsonObject Summarize(IEnumerable<JsonObject> usages)
    {
        long inTok = 0, outTok = 0, calls = 0; int unknownParts = 0; var amounts = new Dictionary<string, decimal>(); var statuses = new HashSet<string>(); var divCount = new Dictionary<string, int>();
        foreach (var u in usages)
        {
            inTok += u["input_tokens"]?.GetValue<long>() ?? 0; outTok += u["output_tokens"]?.GetValue<long>() ?? 0; calls += u["model_calls"]?.GetValue<long>() ?? 0;
            if (u["cost"] is not JsonObject c) { if ((u["model_calls"]?.GetValue<long>() ?? 0) > 0) { unknownParts++; statuses.Add("unknown"); } continue; }
            var st = c["status"]?.ToString() ?? "unknown"; statuses.Add(st);
            if (st == "unknown") { unknownParts++; continue; }
            if (st == "declared_free") continue;
            var cur = c["currency"]?.ToString() ?? "USD";
            if (TryDec(c["amount"]?.ToString(), out var a)) amounts[cur] = amounts.GetValueOrDefault(cur) + a;
            if (c["partial"]?.GetValue<bool>() == true) unknownParts++;
            if (c["divergence"] is JsonNode d) divCount[d.ToString()] = divCount.GetValueOrDefault(d.ToString()) + 1;
        }
        return new JsonObject
        {
            ["model_calls"] = calls, ["input_tokens"] = inTok, ["output_tokens"] = outTok,
            ["amounts"] = new JsonObject(amounts.Select(kv => KeyValuePair.Create(kv.Key, (JsonNode?)S(kv.Value)))),
            ["statuses"] = new JsonArray(statuses.OrderBy(s => s).Select(s => (JsonNode)s).ToArray()),
            ["partial"] = unknownParts > 0, ["unknown_parts"] = unknownParts, ["divergences"] = new JsonArray(divCount.Select(kv => (JsonNode)(kv.Value > 1 ? $"{kv.Key} (em {kv.Value} execuções)" : kv.Key)).ToArray()),
        };
    }

    /// <summary>Per-token prices from a model catalog converted to per-1M with their status; missing means unknown, not free.</summary>
    public static JsonObject CatalogPrice(string? promptPerToken, string? completionPerToken)
    {
        if (TryDec(promptPerToken, out var p) && TryDec(completionPerToken, out var c))
            return new JsonObject { ["status"] = "reported", ["in_per_mtok"] = S(p * 1_000_000m), ["out_per_mtok"] = S(c * 1_000_000m), ["currency"] = "USD", ["free"] = p == 0 && c == 0 };
        return new JsonObject { ["status"] = "unknown" };
    }

    static bool TryDec(string? s, out decimal d) => decimal.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && d >= 0;
    static string S(decimal d) => d.ToString("0.##########", CultureInfo.InvariantCulture);
}
