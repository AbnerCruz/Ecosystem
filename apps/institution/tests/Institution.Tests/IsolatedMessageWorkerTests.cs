using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Runtime;
using Institution.Core.Storage;
using static Institution.Tests.ScriptedModel;

namespace Institution.Tests;

public sealed class IsolatedMessageWorkerTests : IDisposable
{
    private readonly Inst lab = new();
    private readonly Actor sender;
    private readonly MessageWorkerProfile policy;
    private bool live = true;

    public IsolatedMessageWorkerTests()
    {
        var org = lab.Org("Test");
        sender = lab.As(lab.Id("principals.create_human", new() { ["name"] = "Numa" }));
        var agent = lab.Agent("Mai", org, "messages.send", "artifacts.create");
        var chat = lab.Id("conversations.create", new() { ["title"] = "Delivery", ["organization_id"] = org,
            ["participants"] = new JsonArray(agent, sender.PrincipalId) });
        foreach (var read in new[] { "executions.read", "artifacts.read" })
            lab.Grant(sender.PrincipalId, read, "org:" + org);
        lab.Grant(agent, "artifacts.create", "org:" + org);
        policy = new(new string('a', 64), sender.PrincipalId, 1, chat, org, agent, lab.ProviderId,
            "http://127.0.0.1:9999/v1", "scripted-1", 12, 256, lab.Clock.Now.AddMinutes(5));
        lab.Do("providers.update", new() { ["id"] = policy.Provider, ["base_url"] = policy.BaseUrl });
        lab.P.BindMessageWorker(policy, () => live);
    }

    public void Dispose() => lab.Dispose();
    private string Budget(string amount, bool hard = true) => lab.Id("resources.create_account", new()
        { ["scope"] = "agent:" + policy.Agent, ["amount"] = amount, ["unit"] = "tokens", ["hard"] = hard });
    private JsonNode Send() => lab.P.ExecuteMessages(sender, "messages.send",
        new() { ["conversation_id"] = policy.Conversation, ["body"] = "Only this" }, "once", _ => { }, true)!;
    private object? Scalar(string sql) => lab.P.Db.Read(c => Db.Scalar(c, null, sql));

    [Theory]
    [InlineData("missing")]
    [InlineData("zero")]
    [InlineData("soft")]
    [InlineData("suspended")]
    [InlineData("provider")]
    [InlineData("expired")]
    public async Task NoInferenceWithoutExplicitCapacity(string reason)
    {
        if (reason != "missing")
        {
            var budget = Budget(reason == "zero" ? "0" : "10000", reason != "soft");
            if (reason == "suspended") lab.Do("resources.adjust", new() { ["id"] = budget, ["state"] = "suspended" });
        }
        Send();
        if (reason == "provider")
            lab.Do("providers.update", new() { ["id"] = policy.Provider, ["base_url"] = "http://127.0.0.1:9998/v1" });
        if (reason == "expired") lab.Clock.Advance(TimeSpan.FromMinutes(6));
        Assert.Equal(1, await lab.Drain());
        Assert.Empty(lab.Model.Calls);
        Assert.Equal("waiting", Scalar("SELECT state FROM executions"));
        Assert.StartsWith(reason is "provider" or "expired" ? "delivery_" : "budget_", (string)Scalar("SELECT wait_reason FROM executions")!);
        Assert.Equal(0L, Scalar("SELECT count(*) FROM reservations"));
    }

    [Fact]
    public async Task LostLeaseAndBudgetAdjustmentResumeOnlyTheOriginalRequest()
    {
        var budget = Budget("0");
        Assert.True(JsonNode.DeepEquals(Send(), Send()));
        Assert.Equal(1, await lab.Drain());
        lab.Do("resources.adjust", new() { ["id"] = budget, ["delta"] = "10000" });
        Assert.NotNull(lab.W.TryClaim());
        lab.Clock.Advance(TimeSpan.FromSeconds(61));
        lab.Model.Then(Text("Done"));

        Platform Restart() => new(new PlatformOptions { DataDir = lab.Dir }, lab.Clock)
            { ModelAdapterFactory = _ => lab.Model };
        using (var ordinary = new Worker(Restart())) Assert.Null(ordinary.TryClaim());
        var changed = Restart();
        changed.BindMessageWorker(policy with { Revision = 3 }, () => true);
        using (var other = new Worker(changed)) Assert.Null(other.TryClaim());

        var recovered = Restart();
        recovered.BindMessageWorker(policy, () => live);
        using var worker = new Worker(recovered);
        Assert.Equal(1, await worker.DrainAsync());
        Assert.Equal(0, await worker.DrainAsync());
        Assert.Single(lab.Model.Calls);
        Assert.Equal("completed", Scalar("SELECT state FROM executions"));
        Assert.Equal(1L, Scalar("SELECT count(*) FROM executions"));
        Assert.Equal(2L, Scalar("SELECT count(*) FROM messages"));
        Assert.Equal("9880", Scalar("SELECT balance FROM resource_accounts"));
    }

    [Fact]
    public async Task WithdrawalAfterReservationDoesNotSpendOrDispatch()
    {
        Budget("10000");
        Send();
        lab.P.EventAppended += _ => live = false;
        Assert.Equal(1, await lab.Drain());
        Assert.Empty(lab.Model.Calls);
        Assert.Equal("released", Scalar("SELECT state FROM reservations"));
        Assert.Equal("10000", Scalar("SELECT balance FROM resource_accounts"));
        Assert.Equal("waiting", Scalar("SELECT state FROM executions"));
    }

    [Fact]
    public async Task WithdrawalDuringInferencePreservesAccountingButStopsEffects()
    {
        Budget("10000");
        Send();
        lab.Model.Then(_ =>
        {
            live = false;
            return Text("Must not be posted");
        });
        Assert.Equal(1, await lab.Drain());
        Assert.Single(lab.Model.Calls);
        Assert.Equal("waiting", Scalar("SELECT state FROM executions"));
        Assert.Equal("delivery_authority", Scalar("SELECT wait_reason FROM executions"));
        Assert.Equal("9880", Scalar("SELECT balance FROM resource_accounts"));
        Assert.Equal(1L, Scalar("SELECT count(*) FROM messages"));
    }

    [Fact]
    public async Task DeliveryReceiptEndsTheRunWithoutDuplicateToolsOrExtraInference()
    {
        Budget("10000");
        Send();
        var note = new JsonObject { ["name"] = "Delivery", ["content"] = "Text",
            ["organization_id"] = policy.Organization, ["media_type"] = "text/plain" };
        lab.Model.Then(Calls_(("artifacts.create", note), ("artifacts.create", note)));
        lab.Model.Then(m =>
        {
            var result = m.First(row => row?["role"]?.ToString() == "tool")!;
            var id = JsonNode.Parse(result["content"]!.ToString())!["id"]!.ToString();
            var send = new JsonObject { ["conversation_id"] = policy.Conversation,
                ["body"] = "Delivery", ["refs"] = new JsonArray(id) };
            return Calls_(("messages.send", send), ("messages.send", send));
        });
        await lab.Drain(4);
        Assert.Equal(2, lab.Model.Calls.Count);
        Assert.Equal("completed", Scalar("SELECT state FROM executions"));
        Assert.Equal(2L, Scalar("SELECT count(*) FROM messages"));
        Assert.Equal(1L, Scalar("SELECT count(*) FROM artifacts"));
    }

    [Fact]
    public async Task NoManualWorkOrFileImportsAndNoProviderFallback()
    {
        Budget("10000");
        lab.Do("executions.start", new() { ["agent_id"] = policy.Agent, ["prompt"] = "Unrelated" });
        Assert.Null(lab.W.TryClaim());
        Send();
        lab.Model.Then(Calls_(("artifacts.create", new JsonObject { ["organization_id"] = policy.Organization,
            ["name"] = "file", ["media_type"] = "text/plain", ["from_path"] = "not-a-note" })));
        lab.Model.Then(m => Text(LastToolResult(m)["error"]!.ToString()));
        await lab.Drain();
        Assert.Equal(0L, Scalar("SELECT count(*) FROM artifacts"));
        Assert.Equal("outside_delivery", Scalar("SELECT body FROM messages WHERE seq=2"));
        Assert.Equal("queued", Scalar("SELECT state FROM executions WHERE trigger='manual'"));
    }
}
