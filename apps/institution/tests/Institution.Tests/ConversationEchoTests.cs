using System.Text.Json.Nodes;
using Institution.Core.Storage;

namespace Institution.Tests;

public sealed class ConversationEchoTests
{
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Repeated_replies_stop_waking_peers_without_losing_receipts(int count)
    {
        using var t = new Inst();
        var agents = Enumerable.Range(1,count).Select(i => (JsonNode)t.Agent("A"+i,null,"messages.*")).ToArray();
        var room = t.Id("conversations.create",new(){["title"]="Debate",["participants"]=new JsonArray(agents)});
        t.Model.Fallback = () => ScriptedModel.Text("Ainda analisando.");
        var request = new JsonObject { ["conversation_id"]=room, ["body"]="Revisem." };
        string Send(string key) => t.P.Execute(t.Owner,"messages.send",request,key)!["id"]!.ToString();
        long Count(string sql) => (long)t.P.Db.Read(c=>Db.Scalar(c,null,sql))!;
        var first=Send("round-1");
        Assert.Equal(first,Send("round-1"));
        // Each human wake has its own correlation. Its first reply wakes
        // n-1 peers, then at most n*(n-1) distinct directed exchanges
        // can each wake n-1 more peers for a constant script.
        var bound=count*(count+count*(count-1)*(count-1));
        await t.Drain(bound+2);
        Assert.True(t.Model.Calls.Count<=bound,$"agents={count}, calls={t.Model.Calls.Count}, bound={bound}");
        Assert.Equal(0,await t.Drain(1));
        Assert.Equal(1L+t.Model.Calls.Count,Count("SELECT COUNT(*) FROM messages"));
        var stopped=Count("SELECT COUNT(*) FROM exec_log WHERE kind='message_echo_stopped'");
        Assert.True(stopped>0);
        Assert.Equal(stopped,Count("""
            SELECT COUNT(*) FROM exec_log l JOIN idempotency i ON i.key=l.execution_id||':final'
            JOIN messages m ON m.id=json_extract(l.data,'$.message_id')
            WHERE l.kind='message_echo_stopped' AND i.command='messages.send' AND i.principal_id=m.sender_id
              AND json_extract(i.result,'$.id')=m.id AND json_extract(i.result,'$.seq')=m.seq
            """));
        var calls=t.Model.Calls.Count;
        Assert.Equal(first,Send("round-1"));
        Assert.Equal(0,await t.Drain(1));
        Assert.NotEqual(first,Send("round-2"));
        await t.Drain(bound+2);
        Assert.InRange(t.Model.Calls.Count-calls,count,bound);
        Assert.Equal(0,await t.Drain(1));
    }

    [Fact]
    public async Task Same_answer_to_different_questions_still_reaches_the_peer()
    {
        using var t=new Inst();
        var a=t.Agent("A",null,"messages.*");
        var b=t.Agent("B",null,"messages.*");
        var room=t.Id("conversations.create",new(){["participants"]=new JsonArray(a,b),["title"]="Revisão"});
        // Start one branch by enabling the peer only after the human's request.
        void Listen(bool on)=>t.Do("agents.update",new(){["id"]=b,["activation"]=new JsonObject{["on_message"]=on}});
        Listen(false);
        t.Do("messages.send",new(){["conversation_id"]=room,["body"]="Confiram."});
        Listen(true);
        foreach(var response in new[]{"Fotos prontas?","Sim","Legendas prontas?","Sim","Concluído"})
            t.Model.Script.Enqueue(_=>ScriptedModel.Text(response));
        await t.Drain(5);
        Assert.Equal(5,t.Model.Calls.Count);
    }
}
