using System.Text.Json.Nodes;

namespace Institution.Tests;

public class AtomicBudgetTests
{
    [Fact]
    public async Task No_partial_hold_when_instance_refuses_the_step()
    {
        using var lab = new Inst();
        var agent = lab.Agent("A");
        var personal = lab.Id("resources.create_account", new()
            { ["scope"] = "agent:" + agent, ["unit"] = "tokens", ["amount"] = "10000" });
        var shared = lab.Id("resources.create_account", new()
            { ["scope"] = "instance", ["unit"] = "tokens", ["amount"] = "1" });
        var id = lab.Do("executions.start", new() { ["agent_id"] = agent, ["prompt"] = "hi" })!["execution_id"]!.ToString();
        lab.Model.Then(ScriptedModel.Text("ok"));
        await lab.Drain();
        Assert.StartsWith("budget_insufficient", lab.Exec(id)["wait_reason"]!.ToString());
        Assert.Empty(lab.Model.Calls);
        JsonNode Personal() => ((JsonArray)lab.Do("resources.list", new())!).Single(a => a!["id"]!.ToString() == personal)!;
        Assert.Equal("10000", Personal()["available"]!.ToString());
        lab.Do("resources.adjust", new() { ["id"] = shared, ["delta"] = "10000" });
        await lab.Drain();
        Assert.Single(lab.Model.Calls);
        Assert.Equal("completed", lab.Exec(id)["state"]!.ToString());
        Assert.Equal("9880", Personal()["available"]!.ToString());
    }
}
