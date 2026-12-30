using System.Text.Json.Nodes;
using Institution.Core.Storage;

namespace Institution.Tests;

public sealed class EventLineageTests
{
    [Theory]
    [InlineData("*")]
    [InlineData("custom.notice")]
    public void Only_events_in_the_agents_organization_can_enter_its_checkpoint(string spec)
    {
        using var t=new Inst();
        var a=t.Org("A"); var b=t.Org("B");
        var agent=t.Agent("Observador",a);
        t.Id("triggers.create",new(){["agent_id"]=agent,["kind"]="event",["spec"]=spec,["prompt"]="Acompanhar"});
        t.W.Tick();
        foreach(var org in new[]{b,a})
            t.Do("events.emit",new(){["type"]="notice",["organization_id"]=org,["payload"]=new JsonObject{["origin"]=org}});
        t.W.Tick();
        var received=t.P.Db.Read(c=>Db.Rows(c,null,"""
            SELECT json_extract(checkpoint,'$.input.event.payload.origin') AS origin FROM executions
            WHERE agent_id=$agent AND json_extract(checkpoint,'$.input.event.type')='custom.notice'
            """,("$agent",agent)));
        Assert.Equal(a,Assert.Single(received)["origin"]);
        Assert.Empty(t.Model.Calls);
    }

    [Fact]
    public async Task Disabled_rule_cannot_consume_queued_input()
    {
        using var t=new Inst();
        var org=t.Org("Equipe");
        var agent=t.Agent("Observador",org);
        var rule=t.Id("triggers.create",new(){["agent_id"]=agent,["kind"]="event",["spec"]="custom.notice",["prompt"]="Acompanhar"});
        t.W.Tick();
        t.Do("events.emit",new(){["type"]="notice",["organization_id"]=org});
        t.W.Tick();
        Assert.Equal(1L,t.P.Db.Read(c=>Db.Scalar(c,null,"SELECT COUNT(*) FROM executions")));
        t.Do("triggers.set_enabled",new(){["id"]=rule,["enabled"]=false});
        await t.Drain();
        Assert.Empty(t.Model.Calls);
        Assert.Equal("waiting",t.P.Db.Read(c=>Db.Scalar(c,null,"SELECT state FROM executions")));
    }

    [Fact]
    public async Task Terminal_event_keeps_the_persisted_identity_and_chain()
    {
        using var t=new Inst();
        var org=t.Org("Equipe");
        var agent=t.Agent("Observador",org);
        t.Do("executions.start",new(){["agent_id"]=agent,["prompt"]="Pedido"});
        await t.Drain();
        Assert.Equal(1L,t.P.Db.Read(c=>Db.Scalar(c,null,"""
            SELECT COUNT(*) FROM events v JOIN executions e ON v.subject_id=e.id
            WHERE v.type='execution.completed' AND v.actor_id=e.agent_id AND v.organization_id=$org
              AND v.correlation_id=e.correlation_id AND v.causation_depth=e.depth
            """,("$org",org))));
    }
}
