using System.Text.Json.Nodes;
using Institution.Core.Application;
using Institution.Core.Runtime;

namespace Institution.Tests;

public sealed class LocalMissionCostTests : IDisposable
{
    private readonly Inst lab = new();
    private readonly LocalMissionProfile profile;
    private readonly string agent, mission, execution, org;

    public LocalMissionCostTests()
    {
        profile = new(lab.ProviderId, "http://127.0.0.1:9999/v1", "scripted-1", 256);
        lab.Do("providers.update", new() { ["id"] = profile.Provider, ["base_url"] = profile.BaseUrl });
        lab.P.BindLocalMissions(profile);
        org = lab.Org("Equipe");
        agent = lab.Agent("Redação", org, "missions.submit");
        mission = lab.Id("missions.create", new()
        {
            ["title"] = "Revisar resumo", ["organization_id"] = org,
            ["assignee_id"] = agent, ["requires_human_acceptance"] = true
        });
        execution = Mission()["executions"]![0]!["id"]!.ToString();
    }

    private JsonNode Mission() => lab.Do("missions.get", new() { ["id"] = mission })!;
    private void Budget(string amount = "10000", bool hard = true) =>
        lab.Do("resources.create_account", new()
        {
            ["scope"] = "agent:" + agent, ["unit"] = "tokens", ["amount"] = amount,
            ["kind"] = "limit", ["hard"] = hard
        });

    [Fact]
    public async Task MissingLimitWaitsThenResumesSameMissionForHumanReview()
    {
        Assert.Equal(1, await lab.Drain());
        Assert.Equal("blocked", Mission()["state"]!.ToString());
        Assert.Equal("waiting", lab.Exec(execution)["state"]!.ToString());
        Assert.StartsWith("budget_required", lab.Exec(execution)["wait_reason"]!.ToString());
        Assert.Empty(lab.Model.Calls);

        Budget();
        var restored = new Platform(new PlatformOptions { DataDir = lab.Dir }, lab.Clock)
            { ModelAdapterFactory = _ => lab.Model };
        using var worker = new Worker(restored);
        Assert.Null(worker.TryClaim()); // No legacy adoption across restart.
        restored.BindLocalMissions(profile);
        lab.Model.Then(ScriptedModel.Calls_(("missions.submit",
            new JsonObject { ["id"] = mission, ["result"] = "Resumo revisado" })));
        Assert.Equal(1, await worker.DrainAsync());
        Assert.Single(lab.Model.Calls);
        Assert.Equal("review", Mission()["state"]!.ToString());
        Assert.Equal("completed", lab.Exec(execution)["state"]!.ToString());
        var usage = Assert.Single(lab.Do("resources.usage", new() { ["execution_id"] = execution })!.AsArray())!;
        Assert.Equal("tokens", usage["unit"]!.ToString());
        Assert.Equal("-240", usage["amount"]!.ToString());
        Assert.Equal("consumption", usage["kind"]!.ToString());
        Assert.Equal("9760", lab.Do("resources.list", new())![0]!["available"]!.ToString());
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("10000", false)]
    public async Task RequiresPositiveHardLimit(string balance, bool hard)
    {
        Budget(balance, hard);
        await lab.Drain();
        Assert.Empty(lab.Model.Calls);
        Assert.StartsWith("budget_", lab.Exec(execution)["wait_reason"]!.ToString());
    }

    [Theory]
    [InlineData("unknown", "http://127.0.0.1:9999/v1")]
    [InlineData("priced", "http://127.0.0.1:9999/v1")]
    [InlineData("declared_free", "https://other.invalid/v1")]
    public async Task OnlyTheApprovedLocalFreeProviderCanRun(string policy, string url)
    {
        Budget();
        lab.Do("providers.update", new() { ["id"] = profile.Provider, ["cost_policy"] = policy,
            ["base_url"] = url, ["currency"] = "USD", ["price_in_per_mtok"] = "1", ["price_out_per_mtok"] = "2" });
        await lab.Drain();
        Assert.Empty(lab.Model.Calls);
        Assert.Equal("mission_provider", lab.Exec(execution)["wait_reason"]!.ToString());
    }

    [Fact]
    public async Task ProviderErrorReleasesReservationAndNeverSelectsAlternative()
    {
        Budget();
        lab.Do("providers.create", new() { ["name"] = "other", ["base_url"] = "https://other.invalid/v1",
            ["cost_policy"] = "priced", ["currency"] = "USD", ["price_in_per_mtok"] = "1", ["price_out_per_mtok"] = "2" });
        lab.Model.Then(_ => throw new ProviderException(ProviderFailure.NoCredits, "unavailable"));
        Assert.Equal(1, await lab.Drain());
        Assert.Equal(profile.Model, Assert.Single(lab.Model.Calls).model);
        Assert.StartsWith("provider_no_credits", lab.Exec(execution)["wait_reason"]!.ToString());
        Assert.Equal("10000", lab.Do("resources.list", new())![0]!["available"]!.ToString());
        Assert.Empty(lab.Do("resources.usage", new() { ["execution_id"] = execution })!.AsArray());
    }

    [Theory]
    [InlineData("suspend-org")]
    [InlineData("zero-instance")]
    [InlineData("new-org-limit")]
    [InlineData("other-team")]
    public async Task DispatchRechecksApplicableTokenAccounts(string change)
    {
        Budget();
        var scope = change switch
        {
            "zero-instance" => "instance",
            "other-team" => "org:" + lab.Org("Outra equipe"),
            _ => "org:" + org
        };
        string Limit(string amount) => lab.Id("resources.create_account", new()
            { ["scope"] = scope, ["unit"] = "tokens", ["amount"] = amount, ["hard"] = true });
        var account = change is "new-org-limit" or "other-team" ? null : Limit("10000");
        var lease = Assert.IsType<AgentRunner.Lease>(lab.W.TryClaim());
        bool changed = false;
        void Adjust(long seq)
        {
            lab.P.EventAppended -= Adjust;
            Assert.All(lab.Do("resources.list", new())!.AsArray(), row => Assert.True(Platform.Dec(row!["reserved"]!.ToString()) > 0));
            if (account == null) Limit("0");
            else if (change == "suspend-org") lab.Do("resources.adjust", new() { ["id"] = account, ["state"] = "suspended" });
            else lab.Do("resources.adjust", new() { ["id"] = account, ["delta"] = "-10000" });
            changed = true;
        }
        lab.P.EventAppended += Adjust;
        // Stop even the positive control at adapter selection, before any inference.
        var stop = new InvalidOperationException("Reached adapter selection after budget change");
        lab.P.ModelAdapterFactory = _ => throw stop;
        var step = new AgentRunner(lab.P).RunStepAsync(lease, default);
        if (change == "other-team")
            Assert.Same(stop, await Assert.ThrowsAsync<InvalidOperationException>(() => step));
        else
        {
            await step;
            Assert.Equal("waiting", lab.Exec(execution)["state"]!.ToString());
            Assert.Equal("budget_unavailable", lab.Exec(execution)["wait_reason"]!.ToString());
            Assert.Equal("blocked", Mission()["state"]!.ToString());
        }
        Assert.True(changed);
        Assert.All(lab.Do("resources.list", new())!.AsArray(), row => Assert.Equal("0", row!["reserved"]!.ToString()));
        Assert.Empty(lab.Do("resources.usage", new() { ["execution_id"] = execution })!.AsArray());
        Assert.Empty(lab.Model.Calls);
    }

    public void Dispose() => lab.Dispose();
}
