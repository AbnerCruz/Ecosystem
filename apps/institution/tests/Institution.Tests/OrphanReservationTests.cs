using System.Diagnostics;
using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Runtime;
using Institution.Core.Storage;

namespace Institution.Tests;

/// <summary>
/// F1 R12: held reservations left behind when a process dies between reserve and settle
/// must be reconciled on expired-lease recovery without touching still-active leases.
/// </summary>
public sealed class OrphanReservationTests
{
    // Same barrier as DurableProcessTests: block inside the post-reply settlement transaction
    // so kill -9 leaves the earlier reserve committed and the hold still 'held'.
    private sealed class BarrierClock(DateTimeOffset now, string ready) : IClock
    {
        public bool Armed;
        public DateTimeOffset Now
        {
            get
            {
                if (Armed)
                {
                    File.WriteAllText(ready, "reply returned");
                    Thread.Sleep(TimeSpan.FromSeconds(60));
                    throw new TimeoutException("Parent did not stop worker");
                }
                return now;
            }
        }
    }

    [Fact]
    public async Task Killed_worker_between_reserve_and_settle_reconciles_orphaned_holds_on_recovery()
    {
        const string flag = "R12_ORPHAN_CHILD";
        const string marker = "orphan-ready";
        if (Environment.GetEnvironmentVariable(flag) is { } root)
        {
            var clock = new BarrierClock(DateTimeOffset.FromUnixTimeSeconds(
                long.Parse(Environment.GetEnvironmentVariable("R12_CLOCK")!)), Path.Combine(root, marker));
            var platform = new Platform(new PlatformOptions { DataDir = root }, clock);
            var model = new ScriptedModel();
            model.Then(_ =>
            {
                Assert.Single(model.Calls);
                var reply = ScriptedModel.Text("lost reply");
                clock.Armed = true;
                return reply;
            });
            platform.ModelAdapterFactory = _ => model;
            using var worker = new Worker(platform, "wrk_orphan_child");
            var lease = worker.TryClaim();
            Assert.NotNull(lease);
            await new AgentRunner(platform).RunStepAsync(lease, default);
            Assert.Fail("Child passed the barrier");
            return;
        }

        using var lab = new Inst();
        lab.Do("resources.create_account", new() { ["scope"] = "instance", ["unit"] = "tokens", ["amount"] = "10000" });
        var agent = lab.Agent("A", null, "messages.*");
        var conversation = lab.Id("conversations.create", new()
        {
            ["title"] = "orphan reservation", ["kind"] = "direct", ["participants"] = new JsonArray(agent)
        });
        lab.Do("messages.send", new() { ["conversation_id"] = conversation, ["body"] = "question" });
        object? Query(string sql) => lab.P.Db.Read(c => Db.Scalar(c, null, sql));
        JsonNode Account() => ((JsonArray)lab.Do("resources.list", new())!)[0]!;
        var execution = Assert.IsType<string>(Query("SELECT id FROM executions"));

        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            UseShellExecute = false,
            ArgumentList = { typeof(OrphanReservationTests).Assembly.Location, "-method",
                $"{typeof(OrphanReservationTests).FullName}.{nameof(Killed_worker_between_reserve_and_settle_reconciles_orphaned_holds_on_recovery)}" }
        };
        start.Environment[flag] = lab.Dir;
        start.Environment["R12_CLOCK"] = lab.Clock.Now.ToUnixTimeSeconds().ToString();
        using var child = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            while (!File.Exists(Path.Combine(lab.Dir, marker)))
            {
                Assert.False(child.HasExited, "Worker exited before reserve/reply barrier");
                await Task.Delay(25, timeout.Token);
            }
            child.Kill();
            await child.WaitForExitAsync(timeout.Token);
            Assert.NotEqual(0, child.ExitCode);
        }
        finally
        {
            if (!child.HasExited) child.Kill();
            await child.WaitForExitAsync();
        }

        Assert.True((long)Query("SELECT count(*) FROM reservations WHERE state='held'")! >= 1);
        Assert.NotEqual("0", Account()["reserved"]!.ToString());
        Assert.Equal("running", lab.Exec(execution)["state"]!.ToString());

        var reopened = new Platform(new PlatformOptions { DataDir = lab.Dir }, lab.Clock);
        var retry = new ScriptedModel();
        retry.Then(ScriptedModel.Text("recovered reply"));
        reopened.ModelAdapterFactory = _ => retry;
        using var replacement = new Worker(reopened, "wrk_orphan_reopened");
        Assert.Null(replacement.TryClaim());
        lab.Clock.Advance(TimeSpan.FromMinutes(2));

        var recovered = replacement.TryClaim();
        Assert.NotNull(recovered);
        Assert.Equal(0L, Query("SELECT count(*) FROM reservations WHERE state='held'"));
        Assert.Equal("0", Account()["reserved"]!.ToString());
        var unknown = (JsonArray)lab.Do("resources.usage", new() { ["execution_id"] = execution })!;
        Assert.Contains(unknown, e => e!["kind"]!.ToString() == "consumption_unknown");

        // Finish the recovered lease under the same fence TryClaim just took.
        await new AgentRunner(reopened).RunStepAsync(recovered, default);
        Assert.Equal(0, await replacement.DrainAsync());
        Assert.Single(retry.Calls);
        Assert.Equal(0L, Query("SELECT count(*) FROM reservations WHERE state='held'"));
        Assert.Equal("0", Account()["reserved"]!.ToString());
        Assert.Equal("completed", lab.Exec(execution)["state"]!.ToString());
    }

    [Fact]
    public async Task Active_lease_with_valid_hold_is_not_reconciled_by_another_worker()
    {
        using var lab = new Inst();
        using var stop = new CancellationTokenSource();
        lab.Do("resources.create_account", new() { ["scope"] = "instance", ["unit"] = "tokens", ["amount"] = "10000" });
        var id = lab.Do("executions.start", new() { ["agent_id"] = lab.Agent("A"), ["prompt"] = "hi" })!["execution_id"]!.ToString();
        JsonNode Account() => ((JsonArray)lab.Do("resources.list", new())!)[0]!;
        object? Query(string sql) => lab.P.Db.Read(c => Db.Scalar(c, null, sql));

        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lab.Model.Then(_ =>
        {
            gate.TrySetResult();
            stop.Token.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
            throw new OperationCanceledException(stop.Token);
        });

        var lease = lab.W.TryClaim()!;
        var run = Task.Run(() => new AgentRunner(lab.P).RunStepAsync(lease, stop.Token));
        await gate.Task.WaitAsync(TimeSpan.FromSeconds(10));

        Assert.Equal(1L, Query("SELECT count(*) FROM reservations WHERE state='held'"));
        var reservedWhileActive = Account()["reserved"]!.ToString();
        Assert.NotEqual("0", reservedWhileActive);

        using var other = new Worker(lab.P, "wrk_other");
        Assert.Null(other.TryClaim());
        Assert.Equal(1L, Query("SELECT count(*) FROM reservations WHERE state='held'"));
        Assert.Equal(reservedWhileActive, Account()["reserved"]!.ToString());
        Assert.Equal("running", lab.Exec(id)["state"]!.ToString());

        stop.Cancel();
        await run;
    }

    [Fact]
    public async Task Cancel_of_running_execution_with_held_reservation_reconciles_immediately()
    {
        using var lab = new Inst();
        var adapter = new PendingModel();
        lab.P.ModelAdapterFactory = _ => adapter;
        lab.Do("resources.create_account", new() { ["scope"] = "instance", ["unit"] = "tokens", ["amount"] = "10000" });
        var id = lab.Do("executions.start", new() { ["agent_id"] = lab.Agent("A"), ["prompt"] = "hi" })!["execution_id"]!.ToString();
        JsonNode Account() => ((JsonArray)lab.Do("resources.list", new())!)[0]!;
        object? Query(string sql) => lab.P.Db.Read(c => Db.Scalar(c, null, sql));

        var lease = lab.W.TryClaim()!;
        var running = new AgentRunner(lab.P).RunStepAsync(lease, default);
        try
        {
            await adapter.Entered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(1L, Query("SELECT count(*) FROM reservations WHERE state='held'"));
            Assert.NotEqual("0", Account()["reserved"]!.ToString());

            // Simulate a dead worker: DB still running/held, but no in-process runner will settle.
            // Without CancelExecution reconciling, TryClaim would never reclaim a cancelled job.
            Assert.True(lab.P.Running.TryRemove(id, out _));
            lab.Do("executions.cancel", new() { ["id"] = id });

            // Immediate: cancel itself reconciles — does not wait for lease expiry or TryClaim.
            Assert.Equal("cancelled", lab.Exec(id)["state"]!.ToString());
            Assert.Equal(0L, Query("SELECT count(*) FROM reservations WHERE state='held'"));
            Assert.Equal("0", Account()["reserved"]!.ToString());
            var entries = (JsonArray)lab.Do("resources.usage", new() { ["execution_id"] = id })!;
            Assert.Contains(entries, e => e!["kind"]!.ToString() == "consumption_unknown");
            Assert.Equal(1, lab.Exec(id)["usage"]!["unknown_usage_calls"]!.GetValue<long>());
        }
        finally
        {
            adapter.Release.TrySetCanceled();
            try { await running.WaitAsync(TimeSpan.FromSeconds(10)); }
            catch (FenceLostException) { /* obsolete fence after cancel reconcile */ }
            catch (OperationCanceledException) { }
        }

        Assert.Equal(0L, Query("SELECT count(*) FROM reservations WHERE state='held'"));
        Assert.Equal("0", Account()["reserved"]!.ToString());
        Assert.Equal("cancelled", lab.Exec(id)["state"]!.ToString());
    }

    private sealed class PendingModel : IModelAdapter
    {
        public readonly TaskCompletionSource<bool> Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly TaskCompletionSource<ModelReply> Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public AdapterCapabilities Capabilities { get; } = new(true, false, false, null, false);
        public Task<ModelReply> CompleteAsync(string model, JsonArray messages, JsonArray? tools, int maxTokens, CancellationToken ct)
        {
            Entered.TrySetResult(true);
            return Release.Task;
        }
    }
}
