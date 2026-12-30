using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Runtime;
using Institution.Core.Storage;
using static Institution.Tests.ScriptedModel;

namespace Institution.Tests;

public class ApprovalBindingTests
{
    [Fact]
    public void Same_action_in_independent_runs_has_independent_decisions()
    {
        using var t = new Inst();
        var org = t.Org("Equipe");
        var ag = t.Agent("A", org, "organizations.*");
        t.Grant(ag, "organizations.create", "org:" + org, approval: true);
        string Start(string text) => t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = text })!["execution_id"]!.ToString();
        var a = t.P.ActorFor(ag, Start("um"));
        var b = t.P.ActorFor(ag, Start("dois"));
        JsonObject Args() => new() { ["name"] = "Nova", ["parent_id"] = org };
        string Ask(Actor actor) => t.P.RequestApproval(actor, "organizations.create", "org:" + org, Args(), "pedido");
        var id = Ask(a);
        Assert.Equal(id, Ask(a));
        Assert.NotEqual(id, Ask(b));
        t.Do("approvals.decide", new() { ["id"] = id, ["decision"] = "approved" });
        var args = Args();
        args["approval_id"] = id;
        Assert.Equal("approval_mismatch", Assert.Throws<DomainException>(() => t.Do("organizations.create", args, b)).Code);
        t.Do("organizations.create", args, a);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Unrelated_wait_keeps_job_and_mission(bool expire)
    {
        using var t = new Inst();
        var org = t.Org("Equipe");
        var ag = t.Agent("A", org);
        var mid = t.Id("missions.create", new() { ["title"] = "Espera", ["organization_id"] = org, ["assignee_id"] = ag });
        var e = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "pedido", ["mission_id"] = mid })!["execution_id"]!.ToString();
        var id = t.P.RequestApproval(t.P.ActorFor(ag, e), "organizations.create", "org:" + org, new() { ["name"] = "X", ["parent_id"] = org }, "pedido");
        t.P.Db.Write((c, tx) =>
        {
            Db.Exec(c, tx, "UPDATE executions SET state='waiting', wait_reason='budget' WHERE id=$i", ("$i", e));
            return Db.Exec(c, tx, "UPDATE jobs SET state='waiting' WHERE json_extract(payload,'$.execution_id')=$i", ("$i", e));
        });
        string Snapshot() => t.P.Db.Read(c => (string)Db.Scalar(c, null, """
            SELECT j.state||e.state||e.wait_reason||m.version FROM jobs j
            JOIN executions e ON json_extract(j.payload,'$.execution_id')=e.id JOIN missions m ON m.id=e.mission_id WHERE e.id=$i
            """, ("$i", e))!);
        var before = Snapshot();
        if (expire) { t.Clock.Advance(TimeSpan.FromDays(8)); Assert.Equal(1, t.P.ExpireDueApprovals()); }
        else t.Do("approvals.decide", new() { ["id"] = id, ["decision"] = "approved" });
        Assert.Equal(before, Snapshot());
    }

    [Fact]
    public async Task Immediate_decision_at_first_notification_does_not_strand_the_checkpoint()
    {
        using var t = new Inst();
        var org = t.Org("Equipe");
        var ag = t.Agent("A", org, "organizations.*");
        t.Grant(ag, "organizations.create", "org:" + org, approval: true);
        var e = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "crie org" })!["execution_id"]!.ToString();
        bool decided = false;
        t.P.EventAppended += _ =>
        {
            if (decided) return;
            if (t.P.Db.Read(c => Db.Scalar(c, null, "SELECT id FROM approvals WHERE execution_id=$i", ("$i", e))) is not string id) return;
            decided = true;
            t.Do("approvals.decide", new() { ["id"] = id, ["decision"] = "approved" });
        };
        t.Model.Then(Calls_(("organizations.create", new JsonObject { ["name"] = "Nova", ["parent_id"] = org })));
        t.Model.Then(Text("fim"));
        await t.Drain();
        Assert.True(decided);
        Assert.Equal("completed", t.Exec(e)["state"]!.ToString());
        Assert.Single((JsonArray)t.Do("organizations.list", new())!, o => o!["name"]!.ToString() == "Nova");
    }
}
