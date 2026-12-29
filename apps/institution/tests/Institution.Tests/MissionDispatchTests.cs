using System.Text.Json.Nodes;
using Institution.Core.Application;
using Institution.Core.Runtime;

namespace Institution.Tests;

public sealed class MissionDispatchTests
{
    private sealed class ClaimClock(Institution.Core.IClock clock) : Institution.Core.IClock
    {
        public Action? BeforeClaim;
        public DateTimeOffset Now
        {
            get
            {
                Interlocked.Exchange(ref BeforeClaim, null)?.Invoke();
                return clock.Now;
            }
        }
    }

    [Fact]
    public async Task Pause_committed_during_claim_keeps_released_mission_queued()
    {
        using var lab = new Inst();
        var org = lab.Org("Catálogo");
        var agent = lab.Id("agents.create", new() { ["name"] = "Revisão", ["home_org_id"] = org });
        var first = lab.Id("missions.create", new() { ["title"] = "Índice", ["organization_id"] = org });
        var next = lab.Id("missions.create", new() { ["title"] = "Conferir", ["organization_id"] = org, ["assignee_id"] = agent });
        lab.Do("missions.add_dependency", new() { ["id"] = next, ["depends_on"] = first });
        var id = Assert.Single(lab.Do("missions.get", new() { ["id"] = next })!["executions"]!.AsArray())!["id"]!.ToString();
        Assert.Equal("mission_dependency", lab.Exec(id)["wait_reason"]!.ToString());
        lab.Do("missions.submit", new() { ["id"] = first, ["result"] = "Índice revisado" });
        Assert.Equal("queued", lab.Exec(id)["state"]!.ToString());

        var clock = new ClaimClock(lab.Clock);
        var server = new Platform(new PlatformOptions { DataDir = lab.Dir }, clock);
        using var worker = new Worker(server);
        using var resume = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        // Hold TryClaim before its write, after the dispatch loop's optimistic read.
        clock.BeforeClaim = () =>
        {
            entered.SetResult();
            if (!resume.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException();
        };
        var claim = Task.Run(worker.TryClaim);
        try
        {
            await entered.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
            Assert.True(lab.Do("instance.set_dispatch", new() { ["paused"] = true })!["paused"]!.GetValue<bool>());
        }
        finally { resume.Set(); }
        Assert.Null(await claim);
        Assert.Equal("queued", lab.Exec(id)["state"]!.ToString());
        Assert.Null(worker.TryClaim());

        lab.Do("instance.set_dispatch", new() { ["paused"] = false });
        Assert.Equal(1, await worker.DrainAsync());
        Assert.StartsWith("no_provider", lab.Exec(id)["wait_reason"]!.ToString());
        Assert.Null(worker.TryClaim());
        Assert.Empty(lab.Model.Calls);
    }

    [Fact]
    public async Task Late_dependencies_survive_restart_and_release_the_original_job_once()
    {
        using var lab = new Inst();
        var org = lab.Org("Edição");
        // No provider. Exercise the real scheduler and its durable no_provider boundary.
        var agent = lab.Id("agents.create", new() { ["name"] = "Revisão", ["home_org_id"] = org });
        string Stage(string title) => lab.Id("missions.create", new() { ["title"] = title, ["organization_id"] = org });
        var first = Stage("Texto");
        var second = Stage("Fotos");
        var work = lab.Id("missions.create", new() { ["title"] = "Edição", ["organization_id"] = org, ["assignee_id"] = agent });
        var original = Assert.IsType<AgentRunner.Lease>(lab.W.TryClaim());
        lab.Do("missions.assign", new() { ["id"] = work, ["assignee_id"] = agent });
        foreach (var dep in new[] { first, second, first })
            lab.Do("missions.add_dependency", new() { ["id"] = work, ["depends_on"] = dep });
        Assert.Null(lab.W.TryClaim());
        await Assert.ThrowsAsync<FenceLostException>(() => new AgentRunner(lab.P).RunStepAsync(original, default));
        Assert.Equal("mission_dependency", lab.Exec(original.ExecutionId)["wait_reason"]!.ToString());
        lab.W.Dispose();

        Platform Reopen() => new(new PlatformOptions { DataDir = lab.Dir }, lab.Clock);
        var server = Reopen();
        var manager = server.Authenticate(lab.OwnerToken)!;
        using (var worker = new Worker(server))
        {
            lab.Clock.Advance(TimeSpan.FromMinutes(2));
            Assert.Null(worker.TryClaim());
            foreach (var stage in new[] { first, second })
            {
                var submission = new JsonObject { ["id"] = stage, ["result"] = "Material conferido" };
                server.Execute(manager, "missions.submit", submission, "delivery-" + stage);
                server.Execute(manager, "missions.submit", submission, "delivery-" + stage);
                if (stage == first) Assert.Null(worker.TryClaim());
            }
            var released = Assert.IsType<AgentRunner.Lease>(worker.TryClaim());
            Assert.Equal(original.JobId, released.JobId);
            Assert.Equal(original.ExecutionId, released.ExecutionId);
            Assert.True(released.Fence > original.Fence);
            Assert.Null(worker.TryClaim());
        }

        // The client is gone and the second lease expired before dispatch.
        lab.Clock.Advance(TimeSpan.FromMinutes(2));
        using (var worker = new Worker(Reopen()))
            Assert.Equal(1, await worker.DrainAsync());
        var reopened = Reopen();
        var viewer = reopened.Authenticate(lab.OwnerToken)!;
        var mission = reopened.Execute(viewer, "missions.get", new() { ["id"] = work })!;
        Assert.Equal("blocked", mission["state"]!.ToString());
        var execution = Assert.Single(mission["executions"]!.AsArray())!;
        Assert.Equal(original.ExecutionId, execution["id"]!.ToString());
        Assert.Equal("waiting", execution["state"]!.ToString());
        Assert.StartsWith("no_provider", execution["wait_reason"]!.ToString());
        var log = reopened.Execute(viewer, "executions.log", new() { ["id"] = original.ExecutionId })!["log"]!.AsArray();
        Assert.Single(log, e => e!["kind"]!.ToString() == "resumed");
        Assert.Single(log, e => e!["kind"]!.ToString() == "recovered");
        Assert.DoesNotContain(log, e => e!["kind"]!.ToString() == "model_call");
    }

    [Fact]
    public void Provider_refresh_cannot_bypass_dependency_or_revive_a_superseded_assignment()
    {
        using var lab = new Inst();
        var org = lab.Org("Oficina");
        var old = lab.Agent("Antes", org);
        var next = lab.Agent("Depois", org);
        var dep = lab.Id("missions.create", new() { ["title"] = "Dados", ["organization_id"] = org });
        var work = lab.Id("missions.create", new() { ["title"] = "Relatório", ["organization_id"] = org, ["assignee_id"] = old });
        JsonNode Runs() => lab.Do("missions.get", new() { ["id"] = work })!["executions"]!;
        var id = Runs()[0]!["id"]!.ToString();
        lab.Do("missions.add_dependency", new() { ["id"] = work, ["depends_on"] = dep });
        lab.Do("providers.update", new() { ["id"] = lab.ProviderId, ["name"] = "Local" });
        Assert.Null(lab.W.TryClaim());
        lab.Do("missions.assign", new() { ["id"] = work, ["assignee_id"] = next });
        Assert.Equal("cancelled", lab.Exec(id)["state"]!.ToString());
        lab.Do("missions.submit", new() { ["id"] = dep, ["result"] = "Dados reunidos" });
        var lease = Assert.IsType<AgentRunner.Lease>(lab.W.TryClaim());
        Assert.Equal(next, lab.Exec(lease.ExecutionId)["agent_id"]!.ToString());
        Assert.Equal(2, Runs().AsArray().Count);
        Assert.Null(lab.W.TryClaim());
        Assert.Empty(lab.Model.Calls);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Dependency_release_respects_original_worker_and_current_activation(bool enabled)
    {
        using var lab = new Inst();
        var profile = new LocalMissionProfile(lab.ProviderId, "http://127.0.0.1:9999/v1", "scripted-1", 256);
        lab.P.BindLocalMissions(profile);
        var org = lab.Org("Acervo");
        var agent = lab.Agent("Montagem", org);
        var stage = lab.Id("missions.create", new() { ["title"] = "Triagem", ["organization_id"] = org });
        var work = lab.Id("missions.create", new() { ["title"] = "Montagem", ["organization_id"] = org, ["assignee_id"] = agent });
        var original = lab.Do("missions.get", new() { ["id"] = work })!["executions"]![0]!["id"]!.ToString();
        lab.Do("missions.add_dependency", new() { ["id"] = work, ["depends_on"] = stage });
        lab.Do("agents.update", new() { ["id"] = agent, ["activation"] = new JsonObject { ["on_mission"] = enabled } });

        // The managing process does not carry the dedicated worker's profile.
        var manager = new Platform(new PlatformOptions { DataDir = lab.Dir }, lab.Clock);
        manager.Execute(manager.Authenticate(lab.OwnerToken)!, "missions.submit", new() { ["id"] = stage, ["result"] = "Separado" });
        using var generic = new Worker(manager);
        Assert.Null(generic.TryClaim());
        if (enabled)
            Assert.Equal(original, Assert.IsType<AgentRunner.Lease>(lab.W.TryClaim()).ExecutionId);
        else
        {
            Assert.Null(lab.W.TryClaim());
            Assert.Equal("cancelled", lab.Exec(original)["state"]!.ToString());
        }
        Assert.Empty(lab.Model.Calls);
    }
}
