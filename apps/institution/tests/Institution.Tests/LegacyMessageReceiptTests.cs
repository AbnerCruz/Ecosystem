using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Storage;

namespace Institution.Tests;

public sealed class LegacyMessageReceiptTests
{
    private static JsonObject Message(string conversation, string body) => new()
    {
        ["conversation_id"] = conversation, ["body"] = body,
    };

    [Fact]
    public async Task LostAcknowledgementReturnsTheSameReceiptAfterRestart()
    {
        using var t = new Inst();
        var agent = t.Agent("Leitora", null, "messages.*");
        var conv = t.Id("conversations.create", new() { ["title"] = "Estudo", ["participants"] = new JsonArray(agent) });
        var content = Message(conv, "Mensagem de teste");
        var first = t.P.Execute(t.Owner, "messages.send", content, "header-1");
        var restarted = new Platform(new PlatformOptions { DataDir = t.Dir }, t.Clock);
        var actor = restarted.Authenticate(t.OwnerToken)!;
        var replays = Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
            restarted.Execute(actor, "messages.send", Message(conv, "Mensagem de teste"), "header-1")));
        foreach (var replay in await Task.WhenAll(replays)) Assert.True(JsonNode.DeepEquals(first, replay));
        var history = restarted.Execute(restarted.ActorFor(agent), "messages.list", new() { ["conversation_id"] = conv });
        Assert.Equal(first!["id"]!.ToString(), Assert.Single(Assert.IsType<JsonArray>(history!["items"]))!["id"]!.ToString());
        Assert.Equal(1L, restarted.Db.Read(c => (long)Db.Scalar(c, null, "SELECT COUNT(*) FROM jobs")!));
    }

    [Fact]
    public void DifferentPayloadDoesNotConfirmAnEarlierMessage()
    {
        using var t = new Inst();
        var conv = t.Id("conversations.create", new() { ["title"] = "Estudo", ["participants"] = new JsonArray() });
        var original = Message(conv, "Original");
        original["refs"] = new JsonArray("ref-1");
        t.P.Execute(t.Owner, "messages.send", original, "header-2");
        var revised = Message(conv, "Original");
        revised["refs"] = new JsonArray("ref-2");
        Ex.Throws(() => t.P.Execute(t.Owner, "messages.send", revised, "header-2"), "idempotency_conflict");
        Ex.Throws(() => t.P.Execute(t.Owner, "messages.send", Message(conv, "Nova"), "header-2"), "idempotency_conflict");
        var history = t.P.Execute(t.Owner, "messages.list", new() { ["conversation_id"] = conv });
        Assert.Single(Assert.IsType<JsonArray>(history!["items"]));
    }

    [Fact]
    public void ExistingDirectMessageReceiptRemainsCompatibleWithoutCopyingTheBodyIntoAudit()
    {
        using var t = new Inst();
        var recipient = t.Id("principals.create_human", new() { ["name"] = "Leitora" });
        var args = new JsonObject
        {
            ["to_principal_id"] = recipient,
            ["body"] = "Conteúdo privado de teste",
            ["refs"] = new JsonArray("ref-privada-de-teste"),
        };
        var first = t.P.Execute(t.Owner, "messages.send", args, "header-3");
        Assert.True(JsonNode.DeepEquals(first, t.P.Execute(t.Owner, "messages.send", args, "header-3")));
        var audit = t.P.Db.Read(c => (string)Db.Scalar(c, null, "SELECT params FROM audit WHERE action='messages.send'")!);
        var metadata = Assert.IsType<JsonObject>(JsonNode.Parse(audit));
        Assert.False(metadata.ContainsKey("body"));
        Assert.False(metadata.ContainsKey("refs"));
        Assert.False(metadata.ContainsKey("idempotency_key"));
        Assert.True(metadata["has_references"]!.GetValue<bool>());
    }
}
