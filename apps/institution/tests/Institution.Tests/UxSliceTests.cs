using System.IO.Compression;
using System.Text.Json.Nodes;
using Institution.Core.Application;
using Institution.Core.Runtime;

namespace Institution.Tests;

/// <summary>UX slice 1 (docs/ux/PLANO.md): cost is shown as reported/estimated/unknown with divergence, missions show who did what, and the readable export carries result and review.
/// Uses the SIMULATED model only; not evidence of real AI.</summary>
public class UxSliceTests
{
    [Fact]
    public void Declared_free_but_provider_reports_cost_is_flagged_not_hidden()
    {
        var c = CostView.Resolve("declared_free", null, null, null, 1000, 200, 0.0021m);
        Assert.Equal("reported", c["status"]!.ToString());
        Assert.Equal("0.0021", c["amount"]!.ToString());
        Assert.NotNull(c["divergence"]);
    }

    [Fact]
    public void Unknown_price_is_never_zero_and_estimate_is_labelled()
    {
        var u = CostView.Resolve("unknown", null, null, null, 1000, 200, null);
        Assert.Equal("unknown", u["status"]!.ToString());
        Assert.Null(u["amount"]);
        var e = CostView.Resolve("priced", "USD", "1", "2", 1_000_000, 500_000, null);
        Assert.Equal("estimated", e["status"]!.ToString());
        Assert.Equal("2", e["amount"]!.ToString());
        var noUsage = CostView.Resolve("declared_free", null, null, null, null, null, null);
        Assert.Equal("unknown", noUsage["status"]!.ToString());
    }

    [Fact]
    public void Reported_cost_far_from_declared_prices_is_divergent_and_close_is_not()
    {
        Assert.NotNull(CostView.Resolve("priced", "USD", "1", "1", 1_000_000, 0, 3m)["divergence"]);
        Assert.Null(CostView.Resolve("priced", "USD", "1", "1", 1_000_000, 0, 1.05m)["divergence"]);
    }

    [Fact]
    public void Summary_with_an_unknown_part_is_partial()
    {
        var s = CostView.Summarize([
            new JsonObject { ["model_calls"] = 1L, ["input_tokens"] = 10L, ["output_tokens"] = 5L, ["cost"] = CostView.Resolve("priced", "USD", "1", "1", 10, 5, null) },
            new JsonObject { ["model_calls"] = 1L, ["input_tokens"] = 10L, ["output_tokens"] = 5L, ["cost"] = CostView.Resolve("unknown", null, null, null, 10, 5, null) },
        ]);
        Assert.True(s["partial"]!.GetValue<bool>());
        Assert.Equal(30, s["input_tokens"]!.GetValue<long>() + s["output_tokens"]!.GetValue<long>());
    }

    [Fact]
    public void Catalog_price_missing_or_variable_is_unknown_and_zero_is_reported_free()
    {
        Assert.Equal("unknown", CostView.CatalogPrice(null, null)["status"]!.ToString());
        Assert.Equal("unknown", CostView.CatalogPrice("-1", "-1")["status"]!.ToString());
        var f = CostView.CatalogPrice("0", "0");
        Assert.True(f["free"]!.GetValue<bool>());
        Assert.Equal("0.15", CostView.CatalogPrice("0.00000015", "0.0000006")["in_per_mtok"]!.ToString());
    }

    [Fact]
    public async Task Run_on_declared_free_provider_that_reports_cost_shows_divergence_in_mission()
    {
        using var t = new Inst();
        var ag = t.Agent("Mai", null, "missions.*");
        var mid = t.Id("missions.create", new() { ["title"] = "Pesquisa", ["assignee_id"] = ag });
        t.Model.Then(new ModelReply(new JsonObject { ["role"] = "assistant", ["content"] = "ok" }, 100, 20, 0.0003m, "stop", "scripted", 1));
        t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "faça", ["mission_id"] = mid });
        await t.Drain();
        var m = (JsonObject)t.Do("missions.get", new() { ["id"] = mid })!;
        var cost = (JsonObject)m["cost"]!;
        Assert.True(cost["model_calls"]!.GetValue<long>() >= 1);
        Assert.Single((JsonArray)cost["divergences"]!);
        Assert.Equal("0.0003", cost["amounts"]!["USD"]!.ToString());
    }

    [Fact]
    public void Parent_mission_shows_subtasks_with_author_and_export_has_result_and_review()
    {
        using var t = new Inst();
        var ag = t.Agent("Pesquisadora", null, "missions.*");
        t.Grant(ag, "missions.*", "instance");
        var parent = t.Id("missions.create", new() { ["title"] = "Recomendação", ["description"] = "d" });
        var child = t.Id("missions.create", new() { ["title"] = "Pesquisa A", ["parent_id"] = parent, ["assignee_id"] = ag });
        t.Do("missions.submit", new() { ["id"] = child, ["result"] = "Três fontes confirmadas." }, t.As(ag));
        var c = (JsonObject)t.Do("missions.get", new() { ["id"] = child })!;
        if (c["state"]!.ToString() == "review") t.Do("missions.review", new() { ["id"] = child, ["decision"] = "accept", ["feedback"] = "Fontes conferidas." });

        var m = (JsonObject)t.Do("missions.get", new() { ["id"] = parent })!;
        var sub = Assert.Single((JsonArray)m["subtasks"]!)!;
        Assert.Equal("Pesquisadora", sub["assignee_name"]!.ToString());
        Assert.Equal(1, m["progress"]!["done"]!.GetValue<int>());
        Assert.Equal("open", m["state"]!.ToString()); // closing the parent is not automatic

        var zip = t.P.ExportHandoff(child, null, t.Owner);
        using var z = ZipFile.OpenRead(zip);
        using var r = new StreamReader(z.GetEntry("MISSION.md")!.Open());
        var md = r.ReadToEnd();
        Assert.Contains("Três fontes confirmadas.", md);
        Assert.Contains("## Revisão", md);
        if (c["state"]!.ToString() == "review") Assert.Contains("Fontes conferidas.", md);
        Assert.Contains("Concluída", md);
    }
}
