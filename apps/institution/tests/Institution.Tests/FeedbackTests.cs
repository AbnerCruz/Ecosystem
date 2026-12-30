using System.Text.Json.Nodes;
using Institution.Core.Runtime;
using Institution.Core.Storage;

namespace Institution.Tests;

public sealed class FeedbackTests
{
    [Fact]
    public async Task Competing_ticks_cannot_feed_queue_events_back_to_the_same_rule()
    {
        using var t=new Inst();
        using var other=new Worker(t.P,"competitor");
        t.W.Tick();
        var root=t.Agent("Raiz");
        foreach(var name in new[]{"A","B"})
            t.Id("triggers.create",new(){["agent_id"]=t.Agent(name),["kind"]="event",
                ["spec"]="execution.queued",["prompt"]="Observar pedido"});
        void Start()=>t.Do("executions.start",new(){["agent_id"]=root,["prompt"]="Novo pedido"});
        long Runs()=>(long)t.P.Db.Read(c=>Db.Scalar(c,null,"SELECT COUNT(*) FROM executions"))!;
        Start();
        await Task.WhenAll(Task.Run(t.W.Tick),Task.Run(other.Tick));
        Assert.InRange(Runs(),3L,5L); // ticks may overlap or serialize
        t.W.Tick(); // A → B and B → A
        Assert.Equal(5,Runs());
        other.Tick();
        Assert.Equal(5,Runs());
        var pairs=t.P.Db.Read(c=>Db.Rows(c,null,"""
            SELECT origin.agent_id, child.agent_id AS peer FROM executions child
            JOIN executions origin ON origin.id=json_extract(child.checkpoint,'$.input.event.subject_id')
            WHERE origin.trigger LIKE 'trigger:event:%'
            """));
        Assert.Equal(2,pairs.Count);
        Assert.All(pairs,r=>Assert.NotEqual(r["agent_id"],r["peer"]));
        Assert.NotEqual(pairs[0]["agent_id"],pairs[1]["agent_id"]);
        Start();
        other.Tick();
        Assert.Equal(8,Runs());
        Assert.Empty(t.Model.Calls);
    }

    [Fact]
    public async Task Different_acknowledgements_without_a_request_leave_the_worker_idle()
    {
        using var t=new Inst();
        var a=t.Agent("A"); var b=t.Agent("B");
        var room=t.Id("conversations.create",new(){["participants"]=new JsonArray(a,b),["title"]="Equipe"});
        foreach(var text in new[]{"Entendido.","Recebido!","Ciente","OK"})
            t.Model.Script.Enqueue(_=>ScriptedModel.Text(text));
        t.Do("messages.send",new(){["conversation_id"]=room,["body"]="Confirmem o recebimento."});
        await t.Drain(4);
        Assert.Equal(0,await t.Drain(1));
        Assert.Equal(4,t.Model.Calls.Count);
        Assert.Equal(5L,t.P.Db.Read(c=>Db.Scalar(c,null,"SELECT COUNT(*) FROM messages")));
        t.Do("messages.send",new(){["conversation_id"]=room,["body"]="Há novidades?"});
        Assert.Equal(1,await t.Drain(1));
    }

    [Fact]
    public void Spawned_manual_child_cannot_restart_its_ancestor_rule()
    {
        using var t=new Inst();
        t.W.Tick();
        var observer=t.Agent("Observador");
        var child=t.Agent("Auxiliar");
        t.Grant(observer,"executions.start","instance");
        t.Id("triggers.create",new(){["agent_id"]=observer,["kind"]="event",
            ["spec"]="execution.queued",["prompt"]="Acompanhar"});
        t.Do("executions.start",new(){["agent_id"]=child,["prompt"]="Pedido"});
        t.W.Tick();
        var run=t.P.Db.Read(c=>Db.Row(c,null,"SELECT id,correlation_id FROM executions WHERE agent_id=$a",("$a",observer)))!;
        var actor=t.P.ActorFor(observer,(string)run["id"]!,(string)run["correlation_id"]!);
        t.Do("executions.start",new(){["agent_id"]=child,["prompt"]="Etapa"},actor);
        t.W.Tick();
        Assert.Equal(3L,t.P.Db.Read(c=>Db.Scalar(c,null,"SELECT COUNT(*) FROM executions")));
        Assert.Empty(t.Model.Calls);
    }
}
