using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Storage;

namespace Institution.Tests;

public sealed class ConversationEventScopeTests
{
    [Theory]
    [InlineData("conversation.created")]
    [InlineData("message.created")]
    [InlineData("*")]
    public void Conversation_events_do_not_wake_an_agent_outside_the_conversation(string pattern)
    {
        using var lab = new Inst();
        var owner = lab.Owner;
        var other = lab.Agent("Fora da conversa");
        var inside = lab.Agent("Participante");
        var human = lab.Id("principals.create_human", new() { ["name"] = "Autora" });
        var creator = lab.As(human);
        DisableMessageActivation(lab, inside);

        lab.W.Tick(); // establish the event cursor before configuring the rules
        var denied = Trigger(lab, other, pattern, owner);
        var allowed = Trigger(lab, inside, pattern, owner);
        var conv = Conversation(lab, creator, inside);
        lab.Do("messages.send", new() { ["conversation_id"] = conv, ["body"] = "Texto privado" }, creator);
        lab.W.Tick();

        Assert.Empty(Runs(lab, other, denied));
        Assert.Equal(pattern == "*" ? 2 : 1, Runs(lab, inside, allowed).Length);
        // A second scheduler tick is not a second delivery.
        var observed = Runs(lab, inside, allowed).Length;
        lab.W.Tick();
        Assert.Equal(observed, Runs(lab, inside, allowed).Length);
    }

    [Theory]
    [InlineData("conversation.created")]
    [InlineData("message.created")]
    public void A_scoped_trigger_grant_does_not_grant_its_creator_conversation_visibility(string pattern)
    {
        using var lab = new Inst();
        var org = lab.Org("Equipe");
        var agent = lab.Agent("Agente participante", org);
        var attacker = lab.As(lab.Id("principals.create_human", new() { ["name"] = "Fora" }));
        var member = lab.As(lab.Id("principals.create_human", new() { ["name"] = "Membro" }));
        DisableMessageActivation(lab, agent);
        foreach (var actor in new[] { attacker, member })
        {
            lab.Grant(actor.PrincipalId, "triggers.create", "org:" + org);
            lab.Grant(actor.PrincipalId, "triggers.fire", "org:" + org);
        }
        lab.W.Tick();
        var denied = Trigger(lab, agent, pattern, attacker);
        var allowed = Trigger(lab, agent, pattern, member);
        var conv = Conversation(lab, member, agent);
        lab.Do("messages.send", new() { ["conversation_id"] = conv, ["body"] = "Texto privado" }, member);
        lab.W.Tick();

        Assert.Empty(Runs(lab, agent, denied));
        Assert.Single(Runs(lab, agent, allowed));
    }

    private static void DisableMessageActivation(Inst lab, string agent)
        => lab.Do("agents.update", new() { ["id"] = agent, ["activation"] = new JsonObject { ["on_message"] = false } });

    private static string Trigger(Inst lab, string agent, string pattern, Actor actor)
        => lab.Id("triggers.create", new() { ["agent_id"] = agent, ["kind"] = "event", ["spec"] = pattern, ["prompt"] = "Evento autorizado" }, actor);

    private static string Conversation(Inst lab, Actor creator, string agent)
        => lab.Id("conversations.create", new() { ["title"] = "Conversa privada", ["participants"] = new JsonArray(agent) }, creator);

    private static string[] Runs(Inst lab, string agent, string trigger)
        => lab.P.Db.Read(c => Db.Rows(c, null, """
            SELECT id FROM executions
            WHERE agent_id=$a AND trigger=$t
              AND json_extract(checkpoint,'$.input.event.type') IN ('conversation.created','message.created')
            """, ("$a", agent), ("$t", $"trigger:event:{trigger}")).Select(r => (string)r["id"]!).ToArray());
}
