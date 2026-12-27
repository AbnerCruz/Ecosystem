using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Runtime;
using Institution.Core.Storage;
using static Institution.Tests.ScriptedModel;

namespace Institution.Tests;

// Invoked once by tests/P32Numa/keycloak.py after the UI process lost its acknowledgement.
// The service has no model adapter or background worker in isolated mode.
public sealed class MessageDeliveryLab
{
    [Fact]
    public async Task DeliveryRequiresItsRequesterAndLiveScopedGrants()
    {
        using var lab = new Inst();
        var org = lab.Org("Sala");
        var agent = lab.Agent("Mai", org, "artifacts.create", "messages.send");
        var user = lab.As(lab.Id("principals.create_human", new() { ["name"] = "Pedido" }));
        var peer = lab.As(lab.Id("principals.create_human", new() { ["name"] = "Outro" }));
        var chat = lab.Id("conversations.create", new() { ["title"] = "Entrega", ["organization_id"] = org,
            ["participants"] = new JsonArray(agent, user.PrincipalId, peer.PrincipalId) });
        lab.Grant(agent, "artifacts.create", "org:" + org);
        foreach (var person in new[] { user, peer })
            lab.Grant(person.PrincipalId, "executions.read", "org:" + org);
        lab.Grant(peer.PrincipalId, "artifacts.read", "org:" + org);
        lab.Grant(user.PrincipalId, "artifacts.read", "org:" + org, approval: true);

        var message = lab.P.ExecuteMessages(user, "messages.send", new() { ["conversation_id"] = chat,
            ["body"] = "conferir" }, "work", _ => { })!;
        JsonArray Work(Actor actor, bool enabled = true) => lab.P.ExecuteMessages(actor,
            "executions.list", new(), null, _ => { }, enabled)!.AsArray();
        Assert.Equal(403, Assert.Throws<DomainException>(() => Work(user, false)).Status);
        Assert.Empty(Work(peer));
        Assert.Equal("message:" + message["id"], Assert.Single(Work(user))!["trigger"]!.ToString());

        var model = lab.Model;
        model.Then(Calls_(("artifacts.create", new JsonObject { ["name"] = "nota.txt", ["content"] = "teste",
            ["media_type"] = "text/plain", ["organization_id"] = org })));
        string? artifact = null;
        model.Then(m =>
        {
            artifact = LastToolResult(m)["id"]!.ToString();
            return Calls_(("messages.send", new JsonObject { ["conversation_id"] = chat, ["body"] = "Entrega",
                ["refs"] = new JsonArray(artifact) }));
        });
        model.Then(Text(""));
        await lab.Drain();
        Assert.NotNull(artifact);
        JsonObject FileFor(Actor actor) => lab.P.ExecuteMessages(actor, "artifacts.read",
            new() { ["id"] = artifact }, null, _ => { }, true)!.AsObject();
        Assert.Equal(403, Assert.Throws<DomainException>(() => FileFor(peer)).Status);
        Assert.Equal(403, Assert.Throws<DomainException>(() => FileFor(user)).Status);
        var grant = lab.Id("grants.create", new() { ["subject_id"] = user.PrincipalId,
            ["action"] = "artifacts.read", ["scope"] = "org:" + org });
        var file = FileFor(user);
        Assert.Equal("teste", file["content"]!.ToString());
        Assert.False(file.ContainsKey("blob"));
        lab.Do("grants.revoke", new() { ["id"] = grant });
        Assert.Equal(403, Assert.Throws<DomainException>(() => FileFor(user)).Status);
    }

    [Fact(Explicit = true)]
    public async Task DrainLabRequest()
    {
        var root = new DirectoryInfo(Path.GetTempPath());
        Assert.StartsWith("p32-kc-", root.Name);
        var dir = Path.Combine(root.FullName, "data");
        Assert.True(File.Exists(Path.Combine(dir, "institution.db")));
        var p = new Platform(new PlatformOptions { DataDir = dir });
        var model = new ScriptedModel();
        p.ModelAdapterFactory = _ => model;
        var request = Assert.Single(p.Db.Read(c => Db.Rows(c, null,
            "SELECT m.conversation_id,m.body,c.organization_id FROM messages m JOIN conversations c ON c.id=m.conversation_id")));
        Assert.Equal("Conferir a entrega", request["body"]);
        model.Then(Calls_(("artifacts.create", new JsonObject
        {
            ["name"] = "entrega.txt", ["media_type"] = "text/plain", ["content"] = "Resultado editável",
            ["organization_id"] = (string)request["organization_id"]!
        })));
        model.Then(m => Calls_(("messages.send", new JsonObject
        {
            ["conversation_id"] = (string)request["conversation_id"]!, ["body"] = "Segue a entrega",
            ["refs"] = new JsonArray(LastToolResult(m)["id"]!.DeepClone())
        })));
        model.Then(Text(""));
        using var worker = new Worker(p, "lab_delivery");
        await worker.DrainAsync(10);
        Assert.Equal(3, model.Calls.Count);
        Assert.Equal("completed", Assert.Single(p.Db.Read(c => Db.Rows(c, null, "SELECT state FROM executions")))["state"]);
        Assert.Single(p.Db.Read(c => Db.Rows(c, null, "SELECT id FROM artifacts")));
        Assert.Equal(2L, p.Db.Read(c => Db.Scalar(c, null, "SELECT count(*) FROM messages")));
    }
}
