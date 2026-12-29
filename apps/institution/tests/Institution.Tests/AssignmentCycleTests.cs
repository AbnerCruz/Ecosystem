using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Runtime;
using Institution.Core.Application;
using Institution.Core.Storage;

namespace Institution.Tests;

public sealed class AssignmentCycleTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Assignment_cycle_recovered_step_cannot_change_returned_mission(bool submit)
    {
        using var t = new Inst();
        var org = t.Org("Arquivo");
        var a = submit ? t.Agent("Edição", org, "missions.submit") :
            t.Id("agents.create", new() { ["name"] = "Edição", ["home_org_id"] = org });
        t.Do("agents.update", new() { ["id"] = a, ["activation"] = new JsonObject { ["on_mission"] = false } });
        var mid = t.Id("missions.create", new() { ["title"] = "Índice", ["organization_id"] = org, ["assignee_id"] = a });
        var run = t.Do("executions.start", new() { ["agent_id"] = a, ["mission_id"] = mid, ["prompt"] = "Conferir" })!["execution_id"]!.ToString();
        var first = Assert.IsType<AgentRunner.Lease>(t.W.TryClaim());
        if (submit)
        {
            // Persist a pending command only. No model response, execution result or receipt is seeded.
            t.P.Db.Write((c, tx) =>
            {
                var cp = J.O(Db.Scalar(c, tx, "SELECT checkpoint FROM executions WHERE id=$i", ("$i", run)) as string);
                cp["pending"] = new JsonArray(new JsonObject {
                    ["id"] = "draft", ["fn"] = "missions__submit", ["key"] = run + ":0:0", ["state"] = "intent",
                    ["args"] = J.S(new JsonObject { ["id"] = mid, ["result"] = "Índice da primeira atribuição" }) });
                return Db.Exec(c, tx, "UPDATE executions SET checkpoint=$cp WHERE id=$i", ("$cp", J.S(cp)), ("$i", run));
            });
        }
        t.Clock.Advance(TimeSpan.FromMinutes(2));
        using var successor = new Worker(t.P);
        var lease = Assert.IsType<AgentRunner.Lease>(successor.TryClaim());
        Assert.Equal(first.JobId, lease.JobId);
        Assert.Equal(first.Fence + 1, lease.Fence);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task Delayed()
        {
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            await new AgentRunner(t.P).RunStepAsync(lease, default);
        }
        var delayed = Delayed();
        t.Do("missions.assign", new() { ["id"] = mid, ["assignee_id"] = t.Owner.PrincipalId });
        var assigned = t.Do("missions.assign", new() { ["id"] = mid, ["assignee_id"] = a })!;
        release.SetResult();
        await delayed;
        var current = t.Do("missions.get", new() { ["id"] = mid })!;
        Assert.Equal("ready", current["state"]!.ToString());
        Assert.Equal(assigned["version"]!.ToString(), current["version"]!.ToString());
        Assert.Null(current["result"]);
        Assert.Empty(t.Model.Calls);
        Assert.Null(t.P.Db.Read(c => Db.Scalar(c, null, "SELECT 1 FROM idempotency WHERE key=$k", ("$k", run + ":0:0"))));
        if (submit) Assert.Equal("assignment_changed", t.Exec(run)["error"]!.ToString());
        else Assert.StartsWith("no_provider", t.Exec(run)["wait_reason"]!.ToString());
    }

    [Fact]
    public void Assignment_cycle_current_receipt_survives_retry_but_expired_lease_cannot_submit()
    {
        using var t = new Inst();
        var a = t.Id("agents.create", new() { ["name"] = "Edição" });
        var mid = t.Id("missions.create", new() { ["title"] = "Capa", ["assignee_id"] = a, ["requires_human_acceptance"] = true });
        var old = Assert.IsType<AgentRunner.Lease>(t.W.TryClaim());
        t.Clock.Advance(TimeSpan.FromMinutes(2));
        var actor = t.P.ActorFor(a, old.ExecutionId);
        JsonNode? Submit(AgentRunner.Lease l) => t.P.MissionFromWorker(actor, l, "missions.submit",
            new() { ["id"] = mid, ["result"] = "Prova editorial" }, old.ExecutionId + ":0:0");
        Assert.Throws<FenceLostException>(() => Submit(old));
        var live = Assert.IsType<AgentRunner.Lease>(t.W.TryClaim());
        Assert.Throws<FenceLostException>(() => Submit(old));
        t.Do("missions.assign", new() { ["id"] = mid, ["assignee_id"] = a });
        var receipt = Submit(live);
        Assert.Equal("review", receipt!["state"]!.ToString());
        Assert.True(JsonNode.DeepEquals(receipt, Submit(live)));
        Assert.Throws<FenceLostException>(() => Submit(old));
        t.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Throws<FenceLostException>(() => Submit(live));
        Assert.Equal("Prova editorial", t.Do("missions.get", new() { ["id"] = mid })!["result"]!.ToString());
        Assert.Equal(receipt["version"]!.ToString(), t.Do("missions.get", new() { ["id"] = mid })!["version"]!.ToString());
    }

    [Fact]
    public async Task Assignment_cycle_between_reservation_and_dispatch_releases_hold()
    {
        using var t = new Inst();
        var a = t.Agent("Edição", t.Org("Caderno"));
        var account = t.Id("resources.create_account", new() { ["scope"] = "agent:" + a, ["unit"] = "tokens", ["amount"] = "50000" });
        var mid = t.Id("missions.create", new() { ["title"] = "Capa", ["assignee_id"] = a });
        var lease = Assert.IsType<AgentRunner.Lease>(t.W.TryClaim());
        decimal Held() => t.P.Db.Read(c => Platform.Dec(Db.Scalar(c, null, "SELECT reserved FROM resource_accounts WHERE id=$i", ("$i", account))));
        bool switched = false;
        void Switch(long seq)
        {
            t.P.EventAppended -= Switch;
            Assert.True(Held() > 0);
            t.Do("missions.assign", new() { ["id"] = mid, ["assignee_id"] = t.Owner.PrincipalId });
            t.Do("missions.assign", new() { ["id"] = mid, ["assignee_id"] = a });
            switched = true;
        }
        t.P.EventAppended += Switch;
        t.P.ModelAdapterFactory = _ => throw new InvalidOperationException("Unexpected dispatch");
        await new AgentRunner(t.P).RunStepAsync(lease, default);
        Assert.True(switched);
        Assert.Equal(0m, Held());
        Assert.Equal("assignment_changed", t.Exec(lease.ExecutionId)["error"]!.ToString());
        Assert.Equal("ready", t.Do("missions.get", new() { ["id"] = mid })!["state"]!.ToString());
        Assert.NotEqual(lease.ExecutionId, Assert.IsType<AgentRunner.Lease>(t.W.TryClaim()).ExecutionId);
        Assert.Empty(t.Model.Calls);
    }
}
