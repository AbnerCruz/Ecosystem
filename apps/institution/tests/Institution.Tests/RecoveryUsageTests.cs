using System.Text.Json.Nodes;
using Institution.Core.Application;
using Institution.Core.Runtime;

namespace Institution.Tests;

public sealed class RecoveryUsageTests
{
    [Theory]
    [InlineData("provider")]
    [InlineData("shutdown")]
    [InlineData("io")]
    public async Task Retry_keeps_unreported_attempt_separate_from_measured_usage(string interruption)
    {
        using var lab = new Inst();
        using var stop = new CancellationTokenSource();
        var agent = lab.Agent("A");
        lab.Do("providers.update", new() { ["id"] = lab.ProviderId, ["cost_policy"] = "priced",
            ["currency"] = "USD", ["price_in_per_mtok"] = "1", ["price_out_per_mtok"] = "2" });
        lab.Do("resources.create_account", new() { ["scope"] = "agent:" + agent, ["unit"] = "tokens", ["amount"] = "10000" });
        lab.Do("resources.create_account", new() { ["scope"] = "instance", ["unit"] = "USD", ["amount"] = "1" });
        var id = lab.Do("executions.start", new() { ["agent_id"] = agent, ["prompt"] = "hi" })!["execution_id"]!.ToString();
        JsonArray Ledger() => (JsonArray)lab.Do("resources.usage", new() { ["execution_id"] = id })!;
        lab.Model.Then(_ =>
        {
            if (interruption == "io") throw new IOException("synthetic response read failure");
            if (interruption == "provider") throw new ProviderException(ProviderFailure.UnknownOutcome, "synthetic lost response");
            stop.Cancel();
            throw new OperationCanceledException(stop.Token);
        });
        var lease = lab.W.TryClaim()!;
        Task Run() => new AgentRunner(lab.P).RunStepAsync(lease, stop.Token);
        if (interruption == "io") await Assert.ThrowsAsync<IOException>(Run);
        else await Run();
        var first = Ledger();
        Assert.Equal(2, first.Count);
        Assert.All(first, entry => Assert.Equal("consumption_unknown", entry!["kind"]!.ToString()));
        var before = lab.Exec(id)["usage"]!;

        lab.Clock.Advance(TimeSpan.FromMinutes(2));
        var reopened = new Platform(new PlatformOptions { DataDir = lab.Dir }, lab.Clock);
        reopened.ModelAdapterFactory = _ => lab.Model;
        lab.Model.Then(ScriptedModel.Text("done") with { ReportedCost = 0.00014m });
        using var worker = new Worker(reopened, "wrk_reopened");
        Assert.Equal(1, await worker.DrainAsync());
        Assert.Equal(0, await worker.DrainAsync());
        Assert.Equal(2, lab.Model.Calls.Count);
        var entries = Ledger();
        Assert.Equal(4, entries.Count);
        Assert.All(first, old => Assert.Contains(entries, e => JsonNode.DeepEquals(e, old)));
        Assert.Contains(entries, e => e!["unit"]!.ToString() == "tokens" && e["amount"]!.ToString() == "-120");
        Assert.Contains(entries, e => e!["unit"]!.ToString() == "USD" && e["amount"]!.ToString() == "-0.00014");
        var usage = lab.Exec(id)["usage"]!;
        Assert.Equal(2, usage["model_calls"]!.GetValue<long>());
        Assert.Equal(1, usage["unknown_usage_calls"]!.GetValue<long>());
        Assert.Equal(1, before["model_calls"]!.GetValue<long>());
        Assert.Null(before["reported_cost"]);
        Assert.Equal("0.00014", usage["reported_cost"]!.ToString());
        Assert.Equal(100, usage["input_tokens"]!.GetValue<long>());
        Assert.Equal(20, usage["output_tokens"]!.GetValue<long>());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Interruption_between_reservation_and_dispatch_does_not_charge_a_call(bool failedNotification)
    {
        using var lab = new Inst();
        using var stop = new CancellationTokenSource();
        lab.Do("resources.create_account", new() { ["scope"] = "instance", ["unit"] = "tokens", ["amount"] = "10000" });
        var id = lab.Do("executions.start", new() { ["agent_id"] = lab.Agent("A"), ["prompt"] = "hi" })!["execution_id"]!.ToString();
        JsonNode Account() => ((JsonArray)lab.Do("resources.list", new())!)[0]!;
        var lease = lab.W.TryClaim()!;
        void Interrupt(long _)
        {
            if (failedNotification) throw new IOException("synthetic failure before dispatch");
            stop.Cancel();
        }
        lab.Model.Then(_ => throw new OperationCanceledException(stop.Token));
        lab.P.EventAppended += Interrupt;
        try
        {
            Task Run() => new AgentRunner(lab.P).RunStepAsync(lease, stop.Token);
            if (failedNotification) await Assert.ThrowsAsync<IOException>(Run);
            else { await Run(); Assert.True(stop.IsCancellationRequested); }
        }
        finally { lab.P.EventAppended -= Interrupt; }
        Assert.Equal("10000", Account()["available"]!.ToString());
        Assert.Empty((JsonArray)lab.Do("resources.usage", new() { ["execution_id"] = id })!);
        Assert.Empty(lab.Model.Calls);
        Assert.Null(lab.Exec(id)["usage"]!["model_calls"]);

        lab.Clock.Advance(TimeSpan.FromMinutes(2));
        var retry = new ScriptedModel();
        retry.Then(ScriptedModel.Text("done"));
        lab.P.ModelAdapterFactory = _ => retry;
        Assert.Equal(1, await lab.Drain());
        Assert.Single(retry.Calls);
        Assert.Equal("9880", Account()["available"]!.ToString());
        Assert.Equal(1, lab.Exec(id)["usage"]!["model_calls"]!.GetValue<long>());
    }
}
