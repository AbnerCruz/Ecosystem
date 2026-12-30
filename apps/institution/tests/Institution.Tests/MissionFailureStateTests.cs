using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Runtime;
using Institution.Core.Storage;
using static Institution.Tests.ScriptedModel;

namespace Institution.Tests;

/// <summary>R10 / MAI-R10: execution failure or wait updates the mission state with an explicit cause, without wiping progress.</summary>
public class MissionFailureStateTests
{
    [Fact]
    public async Task Recovered_manual_wait_does_not_block_the_new_assignee()
    {
        using var t = new Inst();
        var org = t.Org("Jornal");
        var agent = t.Id("agents.create", new() { ["name"] = "Edição", ["home_org_id"] = org });
        t.Do("agents.update", new() { ["id"] = agent, ["activation"] = new JsonObject { ["on_mission"] = false } });
        var mid = t.Id("missions.create", new() { ["title"] = "Capa", ["organization_id"] = org, ["assignee_id"] = agent });
        var run = t.Do("executions.start", new() { ["agent_id"] = agent, ["mission_id"] = mid, ["prompt"] = "Revisar" })!["execution_id"]!.ToString();
        var original = Assert.IsType<AgentRunner.Lease>(t.W.TryClaim());
        Assert.Equal(run, original.ExecutionId);
        t.Clock.Advance(TimeSpan.FromMinutes(2));

        var reopened = new Platform(new PlatformOptions { DataDir = t.Dir }, t.Clock);
        using var successor = new Worker(reopened);
        var recovered = Assert.IsType<AgentRunner.Lease>(successor.TryClaim());
        Assert.Equal(original.JobId, recovered.JobId);
        Assert.Equal(original.Fence + 1, recovered.Fence);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task DelayedStep()
        {
            await release.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            await new AgentRunner(reopened).RunStepAsync(recovered, default);
        }
        var pending = DelayedStep();
        var assigned = t.Do("missions.assign", new() { ["id"] = mid, ["assignee_id"] = t.Owner.PrincipalId })!;
        Assert.Equal("ready", assigned["state"]!.ToString());
        release.SetResult();
        await pending;
        var old = t.Exec(run);
        Assert.StartsWith("no_provider", old["wait_reason"]!.ToString());
        Assert.Single(old["log"]!.AsArray(), e => e!["kind"]!.ToString() == "recovered");
        Assert.DoesNotContain(old["log"]!.AsArray(), e => e!["kind"]!.ToString() == "model_call");
        var current = Mission(t, mid);
        Assert.Equal(t.Owner.PrincipalId, current["assignee_id"]!.ToString());
        Assert.Equal("ready", current["state"]!.ToString());
        Assert.Equal(assigned["version"]!.ToString(), current["version"]!.ToString());
        Assert.Null(current["result"]);
        Assert.Single(current["executions"]!.AsArray());
        Assert.Null(successor.TryClaim());
    }

    [Fact]
    public async Task Provider_rejection_marks_mission_failed_with_cause()
    {
        using var t = new Inst();
        var org = t.Org("Equipe");
        var ag = t.Agent("A", org);
        t.Do("agents.update", new() { ["id"] = ag, ["activation"] = new JsonObject { ["on_mission"] = false } });
        var mid = t.Id("missions.create", new() { ["title"] = "Relatório", ["organization_id"] = org, ["assignee_id"] = ag });
        Assert.Equal("ready", Mission(t, mid)["state"]!.ToString());

        var failing = new FailingModel { Next = new ProviderException(ProviderFailure.BadRequest, "context overflow") };
        t.P.ModelAdapterFactory = _ => failing;
        var e = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "trabalhe", ["mission_id"] = mid })!["execution_id"]!.ToString();
        await t.Drain();

        Assert.Equal("failed", t.Exec(e)["state"]!.ToString());
        Assert.StartsWith("provider_rejected_request", t.Exec(e)["error"]!.ToString());
        var m = Mission(t, mid);
        Assert.Equal("failed", m["state"]!.ToString());
        Assert.Contains("provider_rejected_request", m["result"]!.ToString());
    }

    [Fact]
    public async Task Step_limit_marks_mission_failed_preserving_progress_for_reassignment()
    {
        using var t = new Inst();
        var org = t.Org("Equipe");
        var a1 = t.Agent("A1", org, "organizations.*");
        var a2 = t.Agent("A2", org);
        t.Grant(a1, "organizations.create", "org:" + org);
        t.Do("agents.update", new() { ["id"] = a1, ["max_steps"] = 1, ["activation"] = new JsonObject { ["on_mission"] = false } });
        t.Do("agents.update", new() { ["id"] = a2, ["activation"] = new JsonObject { ["on_mission"] = false } });
        var mid = t.Id("missions.create", new() { ["title"] = "Longa", ["organization_id"] = org, ["assignee_id"] = a1 });

        // One tool step increments `step` to 1; the next lease hits step_limit without finishing.
        t.Model.Then(Calls_(("organizations.create", new JsonObject { ["name"] = "Parcial", ["parent_id"] = org })));
        var e = t.Do("executions.start", new() { ["agent_id"] = a1, ["prompt"] = "continue", ["mission_id"] = mid })!["execution_id"]!.ToString();
        await t.Drain();
        Assert.Equal("failed", t.Exec(e)["state"]!.ToString());
        Assert.StartsWith("step_limit", t.Exec(e)["error"]!.ToString());
        Assert.Equal("failed", Mission(t, mid)["state"]!.ToString());
        Assert.Contains("step_limit", Mission(t, mid)["result"]!.ToString());
        var kept = J.O(t.P.Db.Read(c => Db.Scalar(c, null, "SELECT checkpoint FROM executions WHERE id=$i", ("$i", e)) as string)!);
        Assert.True((kept["messages"] as JsonArray)!.Count >= 2); // system/user + assistant tool call (+ tool result)

        // Reassignment after failure opens the mission again; the failed execution's progress remains readable.
        t.Do("missions.assign", new() { ["id"] = mid, ["assignee_id"] = a2 });
        Assert.Equal("ready", Mission(t, mid)["state"]!.ToString());
        t.Model.Then(Text("retomado por A2"));
        var e2 = t.Do("executions.start", new() { ["agent_id"] = a2, ["prompt"] = "retome", ["mission_id"] = mid })!["execution_id"]!.ToString();
        await t.Drain();
        Assert.Equal("completed", t.Exec(e2)["state"]!.ToString());
        Assert.True((J.O(t.P.Db.Read(c => Db.Scalar(c, null, "SELECT checkpoint FROM executions WHERE id=$i", ("$i", e)) as string)!)["messages"] as JsonArray)!.Count >= 2);
    }

    [Fact]
    public async Task Budget_wait_blocks_mission_and_resume_continues_same_execution()
    {
        using var t = new Inst();
        t.Do("providers.update", new() { ["id"] = t.ProviderId, ["cost_policy"] = "priced", ["currency"] = "USD", ["price_in_per_mtok"] = "1", ["price_out_per_mtok"] = "2" });
        t.Do("resources.create_account", new() { ["scope"] = "instance", ["unit"] = "USD", ["amount"] = "1" });
        var org = t.Org("Equipe");
        var ag = t.Agent("A", org);
        t.Do("agents.update", new() { ["id"] = ag, ["activation"] = new JsonObject { ["on_mission"] = false } });
        var acc = t.Id("resources.create_account", new() { ["scope"] = "agent:" + ag, ["unit"] = "tokens", ["amount"] = "5000" });
        var mid = t.Id("missions.create", new() { ["title"] = "Orçada", ["organization_id"] = org, ["assignee_id"] = ag });

        t.Model.Then(Text("rascunho orçado"));
        var warm = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "comece", ["mission_id"] = mid })!["execution_id"]!.ToString();
        await t.Drain();
        Assert.Equal("completed", t.Exec(warm)["state"]!.ToString());

        t.Do("resources.adjust", new() { ["id"] = acc, ["delta"] = "-4800" });
        t.Model.Then(Text("depois do crédito"));
        var e = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "continue", ["mission_id"] = mid })!["execution_id"]!.ToString();
        await t.Drain();
        Assert.StartsWith("budget_insufficient", t.Exec(e)["wait_reason"]!.ToString());
        Assert.Equal("blocked", Mission(t, mid)["state"]!.ToString());
        Assert.Contains("budget_insufficient", Mission(t, mid)["result"]!.ToString());

        t.Do("resources.adjust", new() { ["id"] = acc, ["delta"] = "10000" });
        await t.Drain();
        Assert.Equal("completed", t.Exec(e)["state"]!.ToString());
        Assert.Equal("depois do crédito", t.Exec(e)["result"]!.ToString());
        Assert.DoesNotContain(Mission(t, mid)["state"]!.ToString(), (string[])["blocked", "waiting_approval", "failed"]);
    }

    [Fact]
    public async Task Approval_wait_sets_waiting_approval_and_resume_keeps_pending_tool_progress()
    {
        using var t = new Inst();
        var org = t.Org("Equipe");
        var ag = t.Agent("A", org, "organizations.*");
        t.Do("agents.update", new() { ["id"] = ag, ["activation"] = new JsonObject { ["on_mission"] = false } });
        t.Grant(ag, "organizations.create", "org:" + org, approval: true);
        var mid = t.Id("missions.create", new() { ["title"] = "Aprovar", ["organization_id"] = org, ["assignee_id"] = ag });

        var e = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "crie org", ["mission_id"] = mid })!["execution_id"]!.ToString();
        t.Model.Then(Calls_(("organizations.create", new JsonObject { ["name"] = "Nova", ["parent_id"] = org })));
        t.Model.Then(m => Text("criada: " + LastToolResult(m).ToJsonString()));
        await t.Drain();

        Assert.Equal("waiting", t.Exec(e)["state"]!.ToString());
        Assert.StartsWith("approval:", t.Exec(e)["wait_reason"]!.ToString());
        Assert.Equal("waiting_approval", Mission(t, mid)["state"]!.ToString());
        Assert.Contains("approval:", Mission(t, mid)["result"]!.ToString());
        var cp = J.O(t.P.Db.Read(c => Db.Scalar(c, null, "SELECT checkpoint FROM executions WHERE id=$i", ("$i", e)) as string)!);
        Assert.NotNull(cp["pending"]);

        var apr = ((JsonArray)t.Do("approvals.list", new())!)[0]!["id"]!.ToString();
        t.Do("approvals.decide", new() { ["id"] = apr, ["decision"] = "approved" });
        await t.Drain();
        Assert.Equal("completed", t.Exec(e)["state"]!.ToString());
        Assert.Contains(((JsonArray)t.Do("organizations.list", new())!).Select(o => o!["name"]!.ToString()), n => n == "Nova");
        Assert.NotEqual("waiting_approval", Mission(t, mid)["state"]!.ToString());
    }

    [Theory]
    [InlineData("blocked", false)]
    [InlineData("blocked", true)]
    [InlineData("waiting_approval", false)]
    [InlineData("waiting_approval", true)]
    public async Task Reassign_blocked_or_waiting_approval_resumes_same_agent_and_wakes_other(string kind, bool otherAgent)
    {
        using var t = new Inst();
        var org = t.Org("Equipe");
        var a1 = t.Agent("A1", org, "organizations.*");
        var a2 = t.Agent("A2", org);
        t.Grant(a1, "organizations.create", "org:" + org, approval: kind == "waiting_approval");
        // a1 never auto-wakes on assign (manual start); a2 wakes via Refresh when otherAgent.
        t.Do("agents.update", new() { ["id"] = a1, ["activation"] = new JsonObject { ["on_mission"] = false } });
        t.Do("agents.update", new() { ["id"] = a2, ["activation"] = new JsonObject { ["on_mission"] = true } });

        string? acc = null;
        if (kind == "blocked")
        {
            t.Do("providers.update", new() { ["id"] = t.ProviderId, ["cost_policy"] = "priced", ["currency"] = "USD", ["price_in_per_mtok"] = "1", ["price_out_per_mtok"] = "2" });
            t.Do("resources.create_account", new() { ["scope"] = "instance", ["unit"] = "USD", ["amount"] = "1" });
            acc = t.Id("resources.create_account", new() { ["scope"] = "agent:" + a1, ["unit"] = "tokens", ["amount"] = "5000" });
            t.Model.Then(Text("warm"));
            var warm = t.Do("executions.start", new() { ["agent_id"] = a1, ["prompt"] = "warm" })!["execution_id"]!.ToString();
            await t.Drain();
            Assert.Equal("completed", t.Exec(warm)["state"]!.ToString());
            t.Do("resources.adjust", new() { ["id"] = acc, ["delta"] = "-4800" });
        }

        var mid = t.Id("missions.create", new() { ["title"] = "Reatribuir", ["organization_id"] = org, ["assignee_id"] = a1 });
        var e = t.Do("executions.start", new() { ["agent_id"] = a1, ["prompt"] = "trabalhe", ["mission_id"] = mid })!["execution_id"]!.ToString();
        // Budget wait happens before the model call — do not enqueue an unused reply that a later run would consume.
        if (kind == "waiting_approval")
            t.Model.Then(Calls_(("organizations.create", new JsonObject { ["name"] = "Filial", ["parent_id"] = org })));
        await t.Drain();

        Assert.Equal("waiting", t.Exec(e)["state"]!.ToString());
        Assert.Equal(kind, Mission(t, mid)["state"]!.ToString());

        var target = otherAgent ? a2 : a1;
        t.Do("missions.assign", new() { ["id"] = mid, ["assignee_id"] = target });

        if (otherAgent)
        {
            Assert.Equal("cancelled", t.Exec(e)["state"]!.ToString());
            Assert.Equal("ready", Mission(t, mid)["state"]!.ToString());
            Assert.Equal(a2, Mission(t, mid)["assignee_id"]!.ToString());
            // After cancel: free the priced provider so the new assignee is not blocked by a1's empty account.
            if (kind == "blocked")
                t.Do("providers.update", new() { ["id"] = t.ProviderId, ["cost_policy"] = "declared_free" });
            t.Model.Then(Text("acordado no novo assignee"));
            await t.Drain();
            var runs = (JsonArray)t.Do("executions.list", new() { ["agent_id"] = a2, ["limit"] = 10 })!;
            var woke = Assert.Single(runs, r => r!["mission_id"]?.ToString() == mid);
            Assert.Equal("completed", woke!["state"]!.ToString());
            Assert.Equal("acordado no novo assignee", t.Exec(woke["id"]!.ToString())["result"]!.ToString());
        }
        else
        {
            Assert.Equal(kind == "blocked" ? "queued" : "waiting", t.Exec(e)["state"]!.ToString());
            Assert.Equal(kind == "blocked" ? "in_progress" : "waiting_approval", Mission(t, mid)["state"]!.ToString());
            if (kind == "blocked")
            {
                t.Model.Then(Text("depois do crédito"));
                t.Do("resources.adjust", new() { ["id"] = acc!, ["delta"] = "10000" });
            }
            else
            {
                t.Model.Then(m => Text("ok " + LastToolResult(m).ToJsonString()));
                var apr = ((JsonArray)t.Do("approvals.list", new())!)[0]!["id"]!.ToString();
                t.Do("approvals.decide", new() { ["id"] = apr, ["decision"] = "approved" });
            }
            await t.Drain();
            Assert.Equal("completed", t.Exec(e)["state"]!.ToString());
        }
    }

    private static JsonObject Mission(Inst t, string id) => (JsonObject)t.Do("missions.get", new() { ["id"] = id })!;
}
