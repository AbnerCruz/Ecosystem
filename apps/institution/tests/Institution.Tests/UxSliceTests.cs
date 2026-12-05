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

/// <summary>QA (static review, 05/12): subtask visibility and partial reported cost.</summary>
public class UxSliceQaTests
{
    [Fact]
    public void Reported_cost_from_some_calls_only_is_partial_not_a_confirmed_total()
    {
        var c = CostView.Resolve("priced", "USD", "1", "1", 1000, 1000, 0.5m, reportedCalls: 1, totalCalls: 2);
        Assert.True(c["partial"]!.GetValue<bool>());
        Assert.Null(c["divergence"]); // no comparison of a partial value with a full estimate
        var s = CostView.Summarize([new JsonObject { ["model_calls"] = 2L, ["input_tokens"] = 1000L, ["output_tokens"] = 1000L, ["cost"] = c }]);
        Assert.True(s["partial"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Run_where_only_one_call_reports_cost_is_partial_in_the_mission()
    {
        using var t = new Inst();
        // A priced provider: on a provider declared free, a reported charge pauses it before the 2nd call (balance protection).
        t.Do("providers.update", new() { ["id"] = t.ProviderId, ["cost_policy"] = "priced", ["currency"] = "USD", ["price_in_per_mtok"] = "0.4", ["price_out_per_mtok"] = "1.6" });
        var ag = t.Agent("Mai", null, "missions.*", "knowledge.*");
        var mid = t.Id("missions.create", new() { ["title"] = "x" }); // no assignee: no automatic run competes for the scripted replies
        var withCost = ScriptedModel.Calls_(("knowledge.search", new JsonObject { ["query"] = "a" }));
        t.Model.Then(withCost with { ReportedCost = 0.001m });
        t.Model.Then(ScriptedModel.Text("fim")); // no reported cost
        var e = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "faça", ["mission_id"] = mid })!["execution_id"]!.ToString();
        await t.Drain();
        var usage = t.Exec(e)["usage"]!;
        Assert.Equal(2, usage["model_calls"]!.GetValue<long>()); // both calls of this run happened; the provider was not paused
        Assert.Equal(1, usage["reported_cost_calls"]!.GetValue<long>());
        var cost = (JsonObject)((JsonObject)t.Do("missions.get", new() { ["id"] = mid })!)["cost"]!;
        Assert.True(cost["partial"]!.GetValue<bool>(), cost.ToJsonString());
    }

    [Fact]
    public void Subtask_link_is_not_authorization_for_rows_results_counts_or_export()
    {
        using var t = new Inst();
        var lead = t.Agent("Líder", null, "missions.*");
        var other = t.Agent("Outro", null, "missions.*");
        var orgSecret = t.Org("Restrita");
        t.Grant(lead, "missions.create", "instance");
        var parent = t.Id("missions.create", new() { ["title"] = "Mãe", ["assignee_id"] = lead });
        // A subtask in an org the lead cannot read, created by the owner and assigned to someone else.
        var hidden = t.Id("missions.create", new() { ["title"] = "Segredo", ["parent_id"] = parent, ["organization_id"] = orgSecret, ["assignee_id"] = other });
        t.Do("missions.submit", new() { ["id"] = hidden, ["result"] = "conteúdo sigiloso" }, t.As(other));
        var visible = t.Id("missions.create", new() { ["title"] = "Aberta", ["parent_id"] = parent, ["assignee_id"] = lead });

        var m = (JsonObject)t.Do("missions.get", new() { ["id"] = parent }, t.As(lead))!;
        var subs = (JsonArray)m["subtasks"]!;
        Assert.Single(subs);
        Assert.Equal(visible, subs[0]!["id"]!.ToString());
        Assert.Equal(1, m["progress"]!["total"]!.GetValue<int>());
        Assert.DoesNotContain("sigiloso", m.ToJsonString());

        var zip = t.P.ExportHandoff(parent, null, t.As(lead));
        using var z = ZipFile.OpenRead(zip);
        foreach (var e in z.Entries.Where(e => e.Name.EndsWith(".md") || e.Name.EndsWith(".json")))
        {
            using var r = new StreamReader(e.Open());
            var text = r.ReadToEnd();
            Assert.DoesNotContain("sigiloso", text);
            Assert.DoesNotContain("Segredo", text);
        }
        // The owner still sees both.
        Assert.Equal(2, ((JsonArray)((JsonObject)t.Do("missions.get", new() { ["id"] = parent })!)["subtasks"]!).Count);
    }
}
