using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Runtime;
using Institution.Core.Storage;
using static Institution.Tests.ScriptedModel;

namespace Institution.Tests;

public sealed class MissionAgendaTests
{
    static (string Org, string Agent, string Grant) Setup(Inst t)
    {
        var org = t.Org("Ateliê");
        var a = t.Agent("Assistente", org, "missions.create");
        t.Do("providers.update", new() { ["id"] = t.ProviderId, ["base_url"] = "http://127.0.0.1:8080/v1" });
        var grant = t.Id("grants.create", new() { ["subject_id"] = a, ["action"] = "missions.create", ["scope"] = "org:" + org });
        return (org, a, grant);
    }

    static JsonObject Mission(string org, string title) => new() { ["organization_id"] = org, ["title"] = title };
    static long Count(Inst t, string sql) => (long)t.P.Db.Read(c => Db.Scalar(c, null, sql))!;

    [Fact]
    public async Task Dispatch_pause_prevents_leasing_the_next_item()
    {
        using var t = new Inst();
        var (org,a,_) = Setup(t);
        var run = t.P.StartMissionAgenda(t.Owner,a,org,["A","B"],Guid.NewGuid());
        t.Model.Then(Calls_(("missions.create",Mission(org,"A"))));
        t.Model.Then(Calls_(("missions.create",Mission(org,"B"))));
        await t.Drain(1);
        t.Do("instance.set_dispatch",new(){["paused"]=true});
        using var other = new Worker(t.P,"second");
        Assert.Null(other.TryClaim());
        Assert.Single(t.Model.Calls);
        Assert.Equal(1,Count(t,"SELECT count(*) FROM missions"));
        t.Do("instance.set_dispatch",new(){["paused"]=false});
        Assert.Equal(1,await other.DrainAsync());
        Assert.Equal("completed",t.Exec(run)["state"]!.ToString());
        Assert.Equal(2,Count(t,"SELECT count(*) FROM missions"));
    }

    [Fact]
    public async Task One_hundred_and_one_distinct_leases_end_on_last_receipt_without_step_override()
    {
        using var t = new Inst();
        var (org, a, _) = Setup(t);
        var titles = Enumerable.Range(1,101).Select(i => $"Revisar foto {i}").ToArray();
        var intent = Guid.NewGuid();
        var run = t.P.StartMissionAgenda(t.Owner, a, org, titles, intent);
        Assert.Equal(run, t.P.StartMissionAgenda(t.Owner, a, org, titles, intent));
        Assert.Equal("idempotency_conflict", Assert.Throws<DomainException>(() =>
            t.P.StartMissionAgenda(t.Owner, a, org, ["Diferente"], intent)).Code);
        Assert.Equal(12, Count(t, "SELECT max_steps FROM agents"));
        foreach (var title in titles) t.Model.Then(Calls_(("missions.create", Mission(org,title))));
        Assert.Equal(51, await t.Drain(51));
        Assert.Equal(51, Count(t,"SELECT count(*) FROM missions"));
        var restored = new Platform(new PlatformOptions { DataDir=t.Dir }, t.Clock) { ModelAdapterFactory = _ => t.Model };
        using var next = new Worker(restored,"second");
        Assert.Equal(50, await next.DrainAsync());
        Assert.Equal("completed",t.Exec(run)["state"]!.ToString());
        Assert.Equal(101, t.Model.Calls.Count);
        Assert.Equal(101, Count(t,"SELECT step FROM executions"));
        Assert.Equal(101, Count(t,"SELECT fence FROM jobs"));
        Assert.Equal(101, Count(t,"SELECT count(DISTINCT title) FROM missions WHERE state='open' AND assignee_id IS NULL"));
        Assert.Equal(101, Count(t,"SELECT count(DISTINCT json_extract(result,'$.id')) FROM idempotency WHERE command='missions.create'"));
        Assert.Equal(101, Count(t,"SELECT count(*) FROM usage_entries WHERE unit='tokens' AND account_id IS NULL AND kind='consumption'"));
        Assert.Equal(0, Count(t,"SELECT count(*) FROM resource_accounts"));
        Assert.Null(next.TryClaim());
    }

    [Theory]
    [InlineData("repeat")]
    [InlineData("claim")]
    [InlineData("extra")]
    [InlineData("cancel")]
    [InlineData("revoke")]
    [InlineData("offline")]
    public async Task Unmet_items_never_complete_or_spin(string change)
    {
        using var t = new Inst();
        var (org, a, grant) = Setup(t);
        var run = t.P.StartMissionAgenda(t.Owner, a, org, ["A","B"], Guid.NewGuid());
        t.Model.Then(Calls_(("missions.create", Mission(org,"A"))));
        await t.Drain(1);
        if(change=="cancel") t.Do("executions.cancel",new(){["id"]=run});
        if(change=="revoke") t.Do("grants.revoke",new(){["id"]=grant});
        if(change=="offline") t.P.ModelAdapterFactory=null;
        t.Model.Then(change switch {
            "claim" => Text("Tudo concluído."),
            "extra" => Calls_(("missions.create",Mission(org,"B")),("missions.create",Mission(org,"C"))),
            _ => Calls_(("missions.create",Mission(org,"A")))
        });
        await t.Drain();
        Assert.Equal(change=="cancel"?"cancelled":"waiting",t.Exec(run)["state"]!.ToString());
        Assert.Equal(change is "cancel" or "revoke" or "offline" ? 1 : 2,t.Model.Calls.Count);
        Assert.Equal(1,Count(t,"SELECT count(*) FROM missions"));
        Assert.Null(t.W.TryClaim());
    }

    [Fact]
    public async Task Adapter_replacement_before_dispatch_does_not_spend_or_advance()
    {
        using var t = new Inst();
        var (org,a,_) = Setup(t);
        var id = t.P.StartMissionAgenda(t.Owner,a,org,["A"],Guid.NewGuid());
        var replacement = new ScriptedModel();
        void Swap(long seq)
        {
            if (Count(t, "SELECT count(*) FROM executions WHERE state='running'")==0) return;
            t.P.EventAppended -= Swap;
            t.P.ModelAdapterFactory = _ => replacement;
        }
        t.P.EventAppended += Swap;
        await t.Drain();
        Assert.Equal("waiting",t.Exec(id)["state"]!.ToString());
        Assert.Empty(t.Model.Calls);
        Assert.Empty(replacement.Calls);
        Assert.Equal(0,Count(t,"SELECT count(*) FROM missions"));
    }

    [Fact]
    public async Task Revoked_during_step_keeps_unmet_item_without_replaying_completed_call()
    {
        using var t = new Inst();
        var (org,a,grant) = Setup(t);
        var id = t.P.StartMissionAgenda(t.Owner,a,org,["A"],Guid.NewGuid());
        t.Model.Then(_ => {
            t.Do("grants.revoke",new(){["id"]=grant});
            return Calls_(("missions.create",Mission(org,"A")));
        });
        await t.Drain();
        Assert.Equal("waiting",t.Exec(id)["state"]!.ToString());
        Assert.Equal(0,Count(t,"SELECT count(*) FROM missions"));
        Assert.Equal(1,Count(t,"SELECT count(*) FROM executions WHERE json_type(checkpoint,'$.pending') IS NULL AND json_extract(checkpoint,'$.agenda.remaining[0]')='A'"));
    }

    [Theory]
    [InlineData("priced")]
    [InlineData("unknown")]
    public void No_unapproved_dispatch_or_delegated_opt_in(string policy)
    {
        using var t = new Inst();
        var (org,a,_) = Setup(t);
        Assert.Throws<UnauthorizedAccessException>(()=>t.P.StartMissionAgenda(t.As(a),a,org,["A"],Guid.NewGuid()));
        t.Do("providers.update",new(){["id"]=t.ProviderId,["cost_policy"]=policy,["currency"]="USD",
            ["price_in_per_mtok"]="1",["price_out_per_mtok"]="1"});
        Assert.Throws<DomainException>(()=>t.P.StartMissionAgenda(t.Owner,a,org,["A"],Guid.NewGuid()));
        Assert.Empty(t.Model.Calls);
        Assert.Null(t.W.TryClaim());
    }
}
