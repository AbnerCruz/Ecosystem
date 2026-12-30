using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Runtime;
using Institution.Core.Storage;
using static Institution.Tests.ScriptedModel;

namespace Institution.Tests;

public class MaterialProgressTests
{
    private static string Start(Inst t, string agent, string? mission = null) =>
        t.Do("executions.start", new() { ["agent_id"] = agent, ["prompt"] = "Organizar", ["mission_id"] = mission })!["execution_id"]!.ToString();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Repeated_effect_parks_only_its_run_and_keeps_checkpoint(bool cancel)
    {
        using var t = new Inst();
        var org = t.Org("Equipe");
        var agent = t.Agent("A", org, "organizations.create");
        t.Grant(agent, "organizations.create", "org:" + org);
        t.Do("agents.update", new() { ["id"] = agent, ["activation"] = new JsonObject { ["on_mission"] = false } });
        var mission = t.Id("missions.create", new() { ["organization_id"] = org, ["assignee_id"] = agent, ["title"] = "Abrir filial" });
        var id = Start(t, agent, mission);
        t.Model.Then(Calls_(("organizations.create", new JsonObject { ["name"] = "Filial", ["parent_id"] = org })));
        t.Model.Then(Calls_(("organizations.create", new JsonObject { ["parent_id"] = org, ["name"] = "Filial", ["idempotency_key"] = "fresh", ["description"] = null })));
        await t.Drain(1);
        using var next = new Worker(t.P, "second");
        await next.DrainAsync();
        Assert.Equal("progress_required", t.Exec(id)["wait_reason"]?.ToString());
        Assert.Equal(2, t.Model.Calls.Count);
        t.Do("providers.update", new() { ["id"] = t.ProviderId, ["name"] = "Renomeado" });
        var other = Start(t, t.Agent("B"));
        t.Model.Then(Text("independente"));
        await next.DrainAsync();
        Assert.Equal("completed", t.Exec(other)["state"]!.ToString());
        Assert.Equal("waiting", t.Exec(id)["state"]!.ToString());
        if (cancel) t.Do("executions.cancel", new() { ["id"] = id });
        t.Do("missions.assign", new() { ["id"] = mission, ["assignee_id"] = agent });
        t.Model.Then(Text("Conferida"));
        await next.DrainAsync();
        Assert.Equal(cancel ? "cancelled" : "completed", t.Exec(id)["state"]!.ToString());
        Assert.Equal(cancel ? 3 : 4, t.Model.Calls.Count);
        Assert.Single((JsonArray)t.Do("organizations.list", new())!, x => x!["name"]?.ToString() == "Filial");
    }

    [Fact]
    public async Task Explicit_fallback_avoids_two_routes_but_keeps_an_independent_rule()
    {
        using var t = new Inst();
        var a = t.Agent("A");
        t.W.Tick();
        string Rule(string prompt) => t.Id("triggers.create", new() { ["agent_id"] = a, ["kind"] = "event", ["spec"] = "message.created", ["prompt"] = prompt });
        var fallback = Rule("Responder");
        var review = Rule("Revisar");
        t.Do("agents.update", new() { ["id"] = a, ["activation"] = new JsonObject { ["on_message"] = true, ["message_fallback_trigger"] = fallback } });
        var room = t.Id("conversations.create", new() { ["title"] = "Grupo", ["participants"] = new JsonArray(a) });
        var msg = t.Id("messages.send", new() { ["conversation_id"] = room, ["body"] = "Olá" });
        using var second = new Worker(t.P, "second");
        await Task.WhenAll(Task.Run(t.W.Tick), Task.Run(second.Tick));
        string[] Runs() => t.P.Db.Read(c => Db.Rows(c, null, "SELECT trigger FROM executions WHERE agent_id=$a", ("$a", a)).Select(r => (string)r["trigger"]!).ToArray());
        Assert.Contains("message:" + msg, Runs());
        Assert.Contains("trigger:event:" + review, Runs());
        Assert.DoesNotContain("trigger:event:" + fallback, Runs());
        Assert.Equal(2, Runs().Length);
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("priced")]
    [InlineData("soft")]
    [InlineData("zero")]
    public async Task No_unapproved_cost(string kind)
    {
        using var t = new Inst();
        t.Do("providers.update", new() { ["id"] = t.ProviderId, ["cost_policy"] = kind == "unknown" ? kind : "priced",
            ["currency"] = "USD", ["price_in_per_mtok"] = kind == "zero" ? "0" : "1", ["price_out_per_mtok"] = kind == "zero" ? "0" : "2" });
        if (kind == "soft") t.Do("resources.create_account", new() { ["scope"] = "instance", ["unit"] = "USD", ["amount"] = "1", ["hard"] = false });
        var id = Start(t, t.Agent("A"));
        await t.Drain();
        Assert.Empty(t.Model.Calls);
        Assert.StartsWith(kind is "unknown" or "zero" ? "cost_unknown" : "budget_required", t.Exec(id)["wait_reason"]!.ToString());
        Assert.Null(t.P.Db.Read(c => Db.Scalar(c, null, "SELECT 1 FROM reservations")));
    }

    [Fact]
    public async Task Restore_is_valid_but_repeated_transition_is_not_new_evidence()
    {
        using var t = new Inst();
        var org = t.Org("Equipe");
        var a = t.Agent("A", org, "organizations.update");
        t.Grant(a, "organizations.update", "org:" + org);
        var id = Start(t, a);
        foreach (var title in new[] { "A", "B", "A", "B" })
            t.Model.Then(Calls_(("organizations.update", new JsonObject { ["id"] = org, ["name"] = title })));
        await t.Drain(3);
        Assert.Equal("A", t.Do("organizations.get", new() { ["id"] = org })!["name"]!.ToString());
        await t.Drain();
        Assert.Equal(4, t.Model.Calls.Count);
        Assert.Equal("A", t.Do("organizations.get", new() { ["id"] = org })!["name"]!.ToString());
        Assert.Equal("progress_required", t.Exec(id)["wait_reason"]?.ToString());
    }

    [Fact]
    public async Task Same_read_can_advance_only_with_changed_evidence()
    {
        using var t = new Inst();
        var org = t.Org("Equipe");
        var a = t.Agent("A", org, "organizations.get");
        t.Grant(a, "organizations.get", "org:" + org);
        var id = Start(t, a);
        for (var i = 0; i < 3; i++) t.Model.Then(Calls_(("organizations.get", new JsonObject { ["id"] = org })));
        await t.Drain(1);
        t.Do("organizations.update", new() { ["id"] = org, ["name"] = "Revisada" });
        await t.Drain();
        Assert.Equal(3, t.Model.Calls.Count);
        Assert.Equal("progress_required", t.Exec(id)["wait_reason"]?.ToString());
    }

    [Fact]
    public async Task Monetary_suspension_between_reservation_and_dispatch_releases_every_hold()
    {
        using var t = new Inst();
        t.Do("providers.update", new() { ["id"] = t.ProviderId, ["cost_policy"] = "priced", ["currency"] = "USD",
            ["price_in_per_mtok"] = "1", ["price_out_per_mtok"] = "2" });
        var account = t.Id("resources.create_account", new() { ["scope"] = "instance", ["unit"] = "USD", ["amount"] = "1" });
        var id = Start(t, t.Agent("A"));
        void Suspend(long seq)
        {
            if (t.P.Db.Read(c => Db.Scalar(c, null, "SELECT 1 FROM reservations WHERE state='held'")) == null) return;
            t.P.EventAppended -= Suspend;
            t.Do("resources.adjust", new() { ["id"] = account, ["state"] = "suspended" });
        }
        t.P.EventAppended += Suspend;
        await t.Drain();
        Assert.Empty(t.Model.Calls);
        Assert.Equal("budget_unavailable", t.Exec(id)["wait_reason"]?.ToString());
        Assert.Equal("released", t.P.Db.Read(c => Db.Scalar(c, null, "SELECT state FROM reservations")));
    }

    [Fact]
    public async Task Local_free_measures_usage_without_credits_for_101_distinct_writes()
    {
        using var t = new Inst();
        t.Do("providers.update", new() { ["id"] = t.ProviderId, ["base_url"] = "http://127.0.0.1:8080/v1" });
        var org = t.Org("Equipe");
        var a = t.Agent("A", org, "organizations.create");
        t.Grant(a, "organizations.create", "org:" + org);
        t.Do("agents.update", new() { ["id"] = a, ["max_steps"] = 20 });
        foreach (var batch in Enumerable.Range(1, 101).Chunk(6))
            t.Model.Then(Calls_(batch.Select(i => ("organizations.create", new JsonObject { ["name"] = "Filial " + i, ["parent_id"] = org })).ToArray()));
        t.Model.Then(Text("Conferido"));
        var id = Start(t, a);
        await t.Drain();
        Assert.Equal("completed", t.Exec(id)["state"]!.ToString());
        Assert.Equal(18, t.Model.Calls.Count);
        Assert.Equal(101L, t.P.Db.Read(c => Db.Scalar(c, null, "SELECT COUNT(*) FROM organizations WHERE parent_id=$o", ("$o", org))));
        Assert.Null(t.P.Db.Read(c => Db.Scalar(c, null, "SELECT 1 FROM resource_accounts")));
        Assert.Equal(18L, t.P.Db.Read(c => Db.Scalar(c, null, "SELECT COUNT(*) FROM usage_entries WHERE execution_id=$e AND unit='tokens' AND kind='consumption' AND account_id IS NULL", ("$e", id))));
    }
}
