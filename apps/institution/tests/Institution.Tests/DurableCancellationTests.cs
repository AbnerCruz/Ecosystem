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
