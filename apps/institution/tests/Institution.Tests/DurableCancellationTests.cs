using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Runtime;

namespace Institution.Tests;

public sealed class DurableCancellationTests
{
    [Fact]
    public async Task Late_provider_failure_does_not_resurrect_suspended_execution()
    {
        using var lab = new Inst();
        var adapter = new PendingModel();
        lab.P.ModelAdapterFactory = _ => adapter;
        var agent = lab.Agent("A");
        var id = lab.Do("executions.start", new() { ["agent_id"] = agent, ["prompt"] = "synthetic" })!["execution_id"]!.ToString();

        var running = lab.Drain();
        try
        {
            await adapter.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            lab.Do("agents.set_state", new() { ["id"] = agent, ["state"] = "suspended" });
            Assert.Equal("cancelled", lab.Exec(id)["state"]!.ToString());
        }
        finally
        {
            adapter.Release.TrySetException(new HttpRequestException("synthetic delayed failure"));
            await running.WaitAsync(TimeSpan.FromSeconds(10));
        }

        Assert.Equal("cancelled", lab.Exec(id)["state"]!.ToString());
        lab.Do("agents.set_state", new() { ["id"] = agent, ["state"] = "active" });
        Assert.Equal(0, await lab.Drain().WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(1, adapter.Calls);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public async Task Cancelled_job_stays_terminal_after_late_error_and_worker_restart(int interruptedAttempts)
    {
        using var lab = new Inst();
        var adapter = new PendingModel();
        lab.P.ModelAdapterFactory = _ => adapter;
        var id = lab.Do("executions.start", new() { ["agent_id"] = lab.Agent("A"), ["prompt"] = "synthetic" })!["execution_id"]!.ToString();
        for (var i = 0; i < interruptedAttempts; i++)
        {
            Assert.Equal(id, lab.W.TryClaim()!.ExecutionId);
            lab.Clock.Advance(TimeSpan.FromMinutes(2));
        }

        var running = lab.Drain();
        try
        {
            await adapter.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            lab.Do("executions.cancel", new() { ["id"] = id });
            Assert.Equal("cancelled", lab.Exec(id)["state"]!.ToString());
        }
        finally
        {
            adapter.Release.TrySetException(new IOException("synthetic late worker error"));
            await running.WaitAsync(TimeSpan.FromSeconds(10));
        }

        lab.Clock.Advance(TimeSpan.FromMinutes(2));
        var reopened = new Platform(new PlatformOptions { DataDir = lab.Dir }, lab.Clock);
        reopened.ModelAdapterFactory = _ => adapter;
        using var worker = new Worker(reopened, "wrk_reopened");
        Assert.Equal("cancelled", lab.Exec(id)["state"]!.ToString());
        Assert.Equal(0, await worker.DrainAsync());
        Assert.Equal(1, adapter.Calls);
    }

    [Theory]
    [InlineData("reply")]
    [InlineData("unknown")]
    [InlineData("cancelled")]
    [InlineData("rate_limited")]
    public async Task Cancelled_job_accounts_for_in_flight_model_call_without_delivering_reply(string outcome)
    {
        using var lab = new Inst();
        var adapter = new PendingModel();
        lab.P.ModelAdapterFactory = _ => adapter;
        var agent = lab.Agent("A", null, "messages.*");
        lab.Do("providers.update", new() { ["id"] = lab.ProviderId, ["cost_policy"] = "priced",
            ["currency"] = "USD", ["price_in_per_mtok"] = "1", ["price_out_per_mtok"] = "2" });
        lab.Do("resources.create_account", new() { ["scope"] = "agent:" + agent, ["unit"] = "tokens", ["amount"] = "10000" });
        lab.Do("resources.create_account", new() { ["scope"] = "instance", ["unit"] = "USD", ["amount"] = "1" });
        var conversation = lab.Id("conversations.create", new()
        {
            ["title"] = "cancel while model runs", ["participants"] = new JsonArray(agent),
        });
        lab.Do("messages.send", new() { ["conversation_id"] = conversation, ["body"] = "question" });
        var lease = lab.W.TryClaim()!;
        var id = lease.ExecutionId;
        var running = new AgentRunner(lab.P).RunStepAsync(lease, default);
        var reserved = new Dictionary<string, decimal>();
        try
        {
            await adapter.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            foreach (var account in (JsonArray)lab.Do("resources.list", new())!)
            {
                var unit = account!["unit"]!.ToString();
                var hold = decimal.Parse(account["reserved"]!.ToString(), System.Globalization.CultureInfo.InvariantCulture);
                Assert.True(hold > 0);
                reserved.Add(unit, hold);
            }
            lab.Do("executions.cancel", new() { ["id"] = id });
            Assert.Equal("cancelled", lab.Exec(id)["state"]!.ToString());
        }
        finally
        {
            switch (outcome)
            {
                case "reply": adapter.Release.TrySetResult(ScriptedModel.Text("discard late reply") with { ReportedCost = 0.00014m }); break;
                case "unknown": adapter.Release.TrySetException(new IOException("synthetic late failure")); break;
                case "cancelled": adapter.Release.TrySetCanceled(); break;
                case "rate_limited": adapter.Release.TrySetException(new ProviderException(ProviderFailure.RateLimited, "synthetic rate limit")); break;
            }
            if (outcome == "unknown") await Assert.ThrowsAsync<IOException>(() => running.WaitAsync(TimeSpan.FromSeconds(10)));
            else await running.WaitAsync(TimeSpan.FromSeconds(10));
        }

        var restarted = new Platform(new PlatformOptions { DataDir = lab.Dir }, lab.Clock);
        restarted.ModelAdapterFactory = _ => adapter;
        using var worker = new Worker(restarted, "wrk_reopened");
        lab.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(0, await worker.DrainAsync());
        Assert.Equal(1, adapter.Calls);
        var execution = lab.Exec(id);
        Assert.Equal("cancelled", execution["state"]!.ToString());
        Assert.Null(execution["result"]);
        Assert.Single((JsonArray)lab.Do("messages.list", new() { ["conversation_id"] = conversation })!["items"]!);

        var usage = execution["usage"]!;
        var entries = (JsonArray)lab.Do("resources.usage", new() { ["execution_id"] = id })!;
        var known = outcome == "reply";
        var charged = known || outcome is "unknown" or "cancelled";
        Assert.Equal(charged ? 2 : 0, entries.Count);
        Assert.Equal(charged ? 1 : 0, usage["model_calls"]?.GetValue<long>() ?? 0);
        Assert.Equal(charged && !known ? 1 : 0, usage["unknown_usage_calls"]?.GetValue<long>() ?? 0);
        foreach (var account in (JsonArray)lab.Do("resources.list", new())!)
        {
            var unit = account!["unit"]!.ToString();
            Assert.Equal(0m, decimal.Parse(account["reserved"]!.ToString(), System.Globalization.CultureInfo.InvariantCulture));
            var initial = unit == "tokens" ? 10000m : 1m;
            var spent = !charged ? 0 : known ? (unit == "tokens" ? 120m : 0.00014m) : reserved[unit];
            Assert.Equal(initial - spent, decimal.Parse(account["available"]!.ToString(), System.Globalization.CultureInfo.InvariantCulture));
            if (charged)
            {
                var entry = Assert.Single(entries, e => e!["unit"]!.ToString() == unit)!;
                Assert.Equal(known ? "consumption" : "consumption_unknown", entry["kind"]!.ToString());
                Assert.Equal(-spent, decimal.Parse(entry["amount"]!.ToString(), System.Globalization.CultureInfo.InvariantCulture));
            }
        }
        if (known) Assert.Equal("0.00014", usage["reported_cost"]!.ToString());
        else Assert.Null(usage["reported_cost"]);
    }

    [Fact]
    public async Task Cancellation_before_dispatch_releases_reservation_without_recording_a_call()
    {
        using var lab = new Inst();
        lab.Do("resources.create_account", new() { ["scope"] = "instance", ["unit"] = "tokens", ["amount"] = "10000" });
        var id = lab.Do("executions.start", new() { ["agent_id"] = lab.Agent("A"), ["prompt"] = "synthetic" })!["execution_id"]!.ToString();
        var lease = lab.W.TryClaim()!;
        void Cancel(long _)
        {
            lab.P.EventAppended -= Cancel;
            lab.Do("executions.cancel", new() { ["id"] = id });
        }
        lab.P.EventAppended += Cancel;
        try { await new AgentRunner(lab.P).RunStepAsync(lease, default); }
        finally { lab.P.EventAppended -= Cancel; }

        Assert.Empty(lab.Model.Calls);
        Assert.Empty((JsonArray)lab.Do("resources.usage", new() { ["execution_id"] = id })!);
        var account = Assert.Single((JsonArray)lab.Do("resources.list", new())!)!;
        Assert.Equal("10000", account["available"]!.ToString());
        Assert.Equal(0m, decimal.Parse(account["reserved"]!.ToString(), System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("cancelled", lab.Exec(id)["state"]!.ToString());
        Assert.Null(lab.Exec(id)["usage"]!["model_calls"]);
        Assert.Equal(0, await lab.Drain());
    }

    [Fact]
    public async Task Cancelled_job_refuses_accounting_from_an_obsolete_fence()
    {
        using var lab = new Inst();
        var adapter = new PendingModel();
        lab.P.ModelAdapterFactory = _ => adapter;
        lab.Do("resources.create_account", new() { ["scope"] = "instance", ["unit"] = "tokens", ["amount"] = "10000" });
        var id = lab.Do("executions.start", new() { ["agent_id"] = lab.Agent("A"), ["prompt"] = "synthetic" })!["execution_id"]!.ToString();
        var oldLease = lab.W.TryClaim()!;
        var running = new AgentRunner(lab.P).RunStepAsync(oldLease, default);
        try
        {
            await adapter.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            lab.Clock.Advance(TimeSpan.FromMinutes(2));
            using var successor = new Worker(lab.P, "wrk_successor");
            var current = successor.TryClaim()!;
            Assert.Equal(id, current.ExecutionId);
            Assert.True(current.Fence > oldLease.Fence);
            lab.Do("executions.cancel", new() { ["id"] = id });
        }
        finally
        {
            adapter.Release.TrySetResult(ScriptedModel.Text("stale reply"));
            await Assert.ThrowsAsync<FenceLostException>(() => running.WaitAsync(TimeSpan.FromSeconds(10)));
        }
        // R12: reclaiming the expired lease settled the in-flight hold as uncertain usage.
        // The obsolete fence still cannot account; cancel remains terminal.
        var usage = (JsonArray)lab.Do("resources.usage", new() { ["execution_id"] = id })!;
        Assert.Contains(usage, e => e!["kind"]!.ToString() == "consumption_unknown");
        Assert.Equal(1, lab.Exec(id)["usage"]!["unknown_usage_calls"]!.GetValue<long>());
        Assert.Equal("cancelled", lab.Exec(id)["state"]!.ToString());
        var account = Assert.Single((JsonArray)lab.Do("resources.list", new())!)!;
        Assert.Equal(0m, decimal.Parse(account["reserved"]!.ToString(), System.Globalization.CultureInfo.InvariantCulture));
    }

    private sealed class PendingModel : IModelAdapter
    {
        public readonly TaskCompletionSource<bool> Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<ModelReply> Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Calls;
        public AdapterCapabilities Capabilities { get; } = new(true, false, false, null, false);
        public Task<ModelReply> CompleteAsync(string model, JsonArray messages, JsonArray? tools, int maxTokens, CancellationToken ct)
        {
            Interlocked.Increment(ref Calls);
            Entered.TrySetResult(true);
            return Release.Task;
        }
    }
}
