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

    private Platform WithCancellation()
    {
        var instance = new Platform(new PlatformOptions { DataDir = lab.Dir, AllowOwnMessageCancellation = true },
            lab.Clock) { ModelAdapterFactory = _ => lab.Model };
        instance.BindMessageWorker(policy, () => live);
        return instance;
    }

    [Fact]
    public async Task ParticipantCancellationRequiresOwnLiveRequestEvenOnReplay()
    {
        var message = Send()["id"]!.ToString();
        var id = (string)Scalar("SELECT id FROM executions")!;
        var scope = "org:" + policy.Organization;
        var enabled = WithCancellation();
        JsonNode? Cancel(Platform p, Actor who, string key, Action<Ctx>? check = null) =>
            p.ExecuteMessages(who, "executions.cancel", new() { ["id"] = id }, key, check ?? (_ => { }), true);
        bool Offered(Platform p) => p.ExecuteMessages(sender, "executions.list", new(), null,
            _ => { }, true)![0]!["can_cancel"]?.GetValue<bool>() == true;
        var key = $"numa-stop:{message}:{id}";
        void Denied(Action action) => Assert.Equal(403, Assert.Throws<DomainException>(action).Status);

        Assert.False(Offered(enabled));
        Denied(() => Cancel(enabled, sender, key));
        var grant = lab.Id("grants.create", new() { ["subject_id"] = sender.PrincipalId,
            ["action"] = "executions.cancel", ["scope"] = scope });
        Assert.False(Offered(lab.P));
        Denied(() => Cancel(lab.P, sender, key));
        Assert.True(Offered(enabled));
        Denied(() => Cancel(enabled, sender, "numa-stop:other:" + id));
        var peer = lab.As(lab.Id("principals.create_human", new() { ["name"] = "Peer" }));
        foreach (var action in new[] { "executions.read", "executions.cancel" })
            lab.Grant(peer.PrincipalId, action, scope);
        Denied(() => Cancel(enabled, peer, key));
        Denied(() => Cancel(enabled, sender, key, x => { if (x.Tx != null) live = false; }));
        live = true;
        Assert.Equal("queued", Scalar("SELECT state FROM executions"));

        var receipt = Cancel(enabled, sender, key)!;
        Assert.Equal(id, receipt["id"]!.ToString());
        Assert.True(receipt["cancelled"]!.GetValue<bool>());
        Assert.False(Offered(enabled));
        Assert.True(JsonNode.DeepEquals(receipt, Cancel(WithCancellation(), sender, key)));
        lab.Do("grants.revoke", new() { ["id"] = grant });
        Denied(() => Cancel(enabled, sender, key));
        Assert.Equal(1L, Scalar("SELECT count(*) FROM exec_log WHERE kind='cancelled'"));
        Assert.Equal("cancelled", Scalar("SELECT state FROM jobs"));
        Assert.Equal(0, await lab.Drain());
        Assert.Empty(lab.Model.Calls);
    }

    [Fact]
    public async Task ParticipantCancellationNeverClaimsCompletionOrApprovesItself()
    {
        Budget("10000");
        var message = Send()["id"]!.ToString();
        var id = (string)Scalar("SELECT id FROM executions")!;
        var enabled = WithCancellation();
        void Cancel() => enabled.ExecuteMessages(sender, "executions.cancel", new() { ["id"] = id },
            $"numa-stop:{message}:{id}", _ => { }, true);
        lab.Grant(sender.PrincipalId, "executions.cancel", "org:" + policy.Organization, approval: true);
        Assert.Equal(403, Assert.Throws<DomainException>(Cancel).Status);
        lab.Model.Then(Text("Done"));
        Assert.Equal(1, await lab.Drain());
        lab.Grant(sender.PrincipalId, "executions.cancel", "org:" + policy.Organization);
        Assert.Equal(409, Assert.Throws<DomainException>(Cancel).Status);
        Assert.Equal("completed", Scalar("SELECT state FROM executions"));
        Assert.Equal(0L, Scalar("SELECT count(*) FROM exec_log WHERE kind='cancelled'"));
    }

    [Fact]
    public async Task ParticipantCancellationFencesAnInFlightReply()
    {
        Budget("10000");
        lab.Grant(sender.PrincipalId, "executions.cancel", "org:" + policy.Organization);
        var enabled = WithCancellation();
        using var worker = new Worker(enabled);
        var message = Send()["id"]!.ToString();
        var id = (string)Scalar("SELECT id FROM executions")!;
        JsonNode? receipt = null;
        lab.Model.Then(_ =>
        {
            receipt = enabled.ExecuteMessages(sender, "executions.cancel", new() { ["id"] = id },
                $"numa-stop:{message}:{id}", _ => { }, true);
            return Text("Too late");
        });
        Assert.Equal(1, await worker.DrainAsync());
        Assert.Equal(id, receipt?["id"]?.ToString());
        Assert.Equal("cancelled", Scalar("SELECT state FROM executions"));
        Assert.Equal("cancelled", Scalar("SELECT state FROM jobs"));
        Assert.Equal(1L, Scalar("SELECT count(*) FROM messages"));
        Assert.Equal(0L, Scalar("SELECT count(*) FROM artifacts"));
        Assert.Equal(0, await worker.DrainAsync());
        Assert.Single(lab.Model.Calls);
    }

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
