using System.Text.Json.Nodes;
using Institution.Core.Storage;

namespace Institution.Tests;

public sealed class ReplyDispatchTests
{
    [Theory]
    [InlineData("chain_limit")]
    [InlineData("fanout_limit")]
    public async Task Declined_followup_preserves_the_message_and_receipt(string reason)
    {
        using var t=new Inst();
        var a=t.Agent("A"); var b=t.Agent("B");
        var room=t.Id("conversations.create",new(){["participants"]=new JsonArray(a,b),["title"]="Revisão"});
        if(reason=="chain_limit") t.P.Options.MaxChainDepth=0;
        else t.P.Options.MaxFanOutPerRun=0;
        t.Model.Fallback=()=>ScriptedModel.Text("Fotos verificadas.");
        t.Do("messages.send",new(){["conversation_id"]=room,["body"]="Confiram as fotos."});
        Assert.Equal(2,await t.Drain(3));
        Assert.Equal(3L,t.P.Db.Read(c=>Db.Scalar(c,null,"SELECT COUNT(*) FROM messages")));
        Assert.Equal(2L,t.P.Db.Read(c=>Db.Scalar(c,null,"""
            SELECT COUNT(*) FROM executions e JOIN idempotency i ON i.key=e.id||':final'
            JOIN exec_log l ON l.execution_id=e.id AND l.kind='message_wake_skipped'
            WHERE e.state='completed' AND json_extract(l.data,'$.reason')=$reason
              AND json_extract(i.result,'$.id')=json_extract(l.data,'$.message_id')
            """,("$reason",reason))));
    }

    [Fact]
    public async Task Lost_participation_during_reply_is_not_success()
    {
        using var t=new Inst();
        var agent=t.Agent("Revisor");
        var room=t.Id("conversations.create",new(){["participants"]=new JsonArray(agent),["title"]="Revisão"});
        t.Do("messages.send",new(){["conversation_id"]=room,["body"]="Parecer?"});
        t.Model.Script.Enqueue(_=>{
            t.P.Db.Write((c,tx)=>Db.Exec(c,tx,"DELETE FROM participants WHERE conversation_id=$room AND principal_id=$agent",("$room",room),("$agent",agent)));
            return ScriptedModel.Text("Resposta retida");
        });
        Assert.Equal(1,await t.Drain());
        Assert.Equal("failed",t.P.Db.Read(c=>Db.Scalar(c,null,"SELECT state FROM executions")));
        Assert.Equal("reply_failed: forbidden",t.P.Db.Read(c=>Db.Scalar(c,null,"SELECT error FROM executions")));
        Assert.Equal(1L,t.P.Db.Read(c=>Db.Scalar(c,null,"SELECT COUNT(*) FROM messages")));
        Assert.Equal(0L,t.P.Db.Read(c=>Db.Scalar(c,null,"SELECT COUNT(*) FROM idempotency WHERE key LIKE '%:final'")));
    }
}
