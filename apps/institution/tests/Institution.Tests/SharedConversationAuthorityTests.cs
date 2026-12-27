using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;

namespace Institution.Tests;

public sealed class SharedConversationAuthorityTests
{
    [Fact]
    public void ParticipantRechecksTheLiveGrantAtWriteAndBeforeReturningAReceipt()
    {
        using var lab = new Inst();
        var person = lab.Do("principals.create_human", new() { ["name"] = "Participante" })!;
        var actor = lab.P.Authenticate(person["token"]!.ToString())!;
        var chat = lab.Id("conversations.create", new() { ["title"] = "Teste",
            ["participants"] = new JsonArray(person["id"]!.ToString()) }, lab.Owner);
        JsonObject message = new() { ["conversation_id"] = chat, ["body"] = "Olá" };
        bool current = true;
        void Recheck(Ctx ctx)
        {
            Assert.NotNull(ctx.Tx);
            if (!current) throw new DomainException("unauthenticated", "Grant withdrawn", 401);
        }
        JsonNode? Send(string key) => lab.P.ExecuteMessages(actor, "messages.send", message, key, Recheck);
        var receipt = Send("once");
        Assert.NotNull(receipt);
        current = false;
        Assert.Equal(401, Assert.Throws<DomainException>(() => Send("once")).Status);
        Assert.Equal(401, Assert.Throws<DomainException>(() => Send("other")).Status);
        var history = lab.P.Execute(actor, "messages.list", new() { ["conversation_id"] = chat });
        Assert.Single(history!["items"]!.AsArray());
    }

    [Fact]
    public void TwoAuthenticatedConsumersSeeOneOrderedHistoryAfterRestart()
    {
        using var lab = new Inst();
        var a = lab.Do("principals.create_human", new() { ["name"] = "Autora A" })!;
        var b = lab.Do("principals.create_human", new() { ["name"] = "Autora B" })!;
        var outsider = lab.Do("principals.create_human", new() { ["name"] = "Não membro" })!;
        var aToken = a["token"]!.ToString();
        var bToken = b["token"]!.ToString();
        var firstActor = lab.P.Authenticate(aToken)!;
        var conversation = lab.Id("conversations.create", new() {
            ["title"] = "Histórico compartilhado", ["participants"] = new JsonArray(b["id"]!.ToString()),
        }, firstActor);

        JsonObject Message(string body) => new() { ["conversation_id"] = conversation, ["body"] = body };
        JsonObject History(long after = 0) => new() {
            ["conversation_id"] = conversation, ["after_seq"] = after, ["limit"] = 1,
        };

        var first = lab.P.Execute(firstActor, "messages.send", Message("Primeira"), "surface-a-1")!;
        var second = lab.P.Execute(lab.P.Authenticate(bToken)!, "messages.send", Message("Segunda"), "surface-b-1")!;

        var restarted = new Platform(new PlatformOptions { DataDir = lab.Dir }, lab.Clock);
        var actorA = restarted.Authenticate(aToken)!;
        var actorB = restarted.Authenticate(bToken)!;
        Assert.True(JsonNode.DeepEquals(first, restarted.Execute(actorA, "messages.send", Message("Primeira"), "surface-a-1")));

        var pageA = restarted.Execute(actorA, "messages.list", History())!;
        var pageB = restarted.Execute(actorB, "messages.list", History())!;
        Assert.True(JsonNode.DeepEquals(pageA, pageB));
        Assert.True(pageA["has_more"]!.GetValue<bool>());
        var itemA = Assert.Single(Assert.IsType<JsonArray>(pageA["items"]))!;
        Assert.Equal(first["id"]!.ToString(), itemA["id"]!.ToString());
        Assert.Equal(a["id"]!.ToString(), itemA["sender_id"]!.ToString());

        var cursor = itemA["seq"]!.GetValue<long>();
        var next = restarted.Execute(actorB, "messages.list", History(cursor))!;
        Assert.True(JsonNode.DeepEquals(next, restarted.Execute(actorA, "messages.list", History(cursor))));
        Assert.False(next["has_more"]!.GetValue<bool>());
        var itemB = Assert.Single(Assert.IsType<JsonArray>(next["items"]))!;
        Assert.Equal(second["id"]!.ToString(), itemB["id"]!.ToString());
        Assert.Equal(b["id"]!.ToString(), itemB["sender_id"]!.ToString());

        Ex.Throws(() => restarted.Execute(restarted.Authenticate(outsider["token"]!.ToString())!, "messages.list", History()), "forbidden");
        var tokens = Assert.IsType<JsonArray>(restarted.Execute(restarted.Authenticate(lab.OwnerToken)!, "tokens.list", new()));
        var bSession = Assert.Single(tokens.Where(x => x!["principal_id"]!.ToString() == b["id"]!.ToString()))!;
        restarted.Execute(restarted.Authenticate(lab.OwnerToken)!, "tokens.revoke", new() { ["token_id"] = bSession["id"]!.ToString() });
        Assert.Null(restarted.Authenticate(bToken));
        Assert.NotNull(restarted.Authenticate(aToken));
    }
}
