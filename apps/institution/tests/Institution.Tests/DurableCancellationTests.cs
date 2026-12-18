using System.Text.Json.Nodes;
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
