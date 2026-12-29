using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Runtime;
using Institution.Core.Storage;

namespace Institution.Tests;

public sealed class DurableFinalReplyTests
{
    [Theory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public async Task Restart_finishes_checkpointed_reply_without_inference_or_duplicate_message(bool replyAlreadySent,bool withdraw)
    {
        using var lab = new Inst();
        var agent = lab.Agent("A", null, "messages.*");
        var conversation = lab.Id("conversations.create", new()
        {
            ["title"] = "recovery lab",
            ["kind"] = "direct",
            ["participants"] = new JsonArray(agent),
        });
        lab.Do("messages.send", new() { ["conversation_id"] = conversation, ["body"] = "question" });
        var lease = lab.W.TryClaim();
        Assert.NotNull(lease);
        const string final = "persisted final reply";

        lab.Model.Then(ScriptedModel.Text(final));
        void StopAfterCheckpoint(long _)
        {
            if (lab.Model.Calls.Count > 0) throw new IOException("synthetic stop after final checkpoint");
        }
        lab.P.EventAppended += StopAfterCheckpoint;
        try
        {
            await Assert.ThrowsAsync<IOException>(() => new AgentRunner(lab.P).RunStepAsync(lease, default));
        }
        finally { lab.P.EventAppended -= StopAfterCheckpoint; }
        Assert.Single(lab.Model.Calls);
        if (replyAlreadySent)
        {
            var row = lab.P.Db.Read(c => Db.Row(c, null,
                "SELECT correlation_id, depth FROM executions WHERE id=$id", ("$id", lease.ExecutionId)))!;
            var actor = new Actor(agent, false, "agent", lease.ExecutionId, (string)row["correlation_id"]!, (int)(long)row["depth"]!);
            lab.P.Execute(actor, "messages.send", new() { ["conversation_id"] = conversation, ["body"] = final }, $"{lease.ExecutionId}:final");
        }

        if (withdraw) lab.P.Db.Write((c,tx)=>Db.Exec(c,tx,
            "DELETE FROM participants WHERE conversation_id=$room AND principal_id=$agent",("$room",conversation),("$agent",agent)));
        lab.Clock.Advance(TimeSpan.FromMinutes(2));
        var reopened = new Platform(new PlatformOptions { DataDir = lab.Dir }, lab.Clock);
        var unexpectedModel = new ScriptedModel();
        reopened.ModelAdapterFactory = _ => unexpectedModel;
        using var worker = new Worker(reopened, "wrk_reopened");
        Assert.Equal(1, await worker.DrainAsync());
        var execution=lab.Exec(lease.ExecutionId);
        Assert.Equal(withdraw?"failed":"completed", execution["state"]!.ToString());
        if(withdraw)
        {
            Assert.Null(execution["result"]);
            Assert.Equal("reply_unconfirmed: forbidden",execution["error"]!.ToString());
        }
        else Assert.Equal(final, execution["result"]!.ToString());
        Assert.Empty(unexpectedModel.Calls);

        var messages = (JsonArray)lab.Do("messages.list", new() { ["conversation_id"] = conversation })!["items"]!;
        var reply = Assert.Single(messages.Where(m => m?["body"]?.ToString() == final));
        Assert.Equal(agent, reply!["sender_id"]!.ToString());
        Assert.Equal(0, await worker.DrainAsync());
    }

    [Theory]
    [InlineData("cancelled")]
    [InlineData("stale")]
    [InlineData("expired")]
    public async Task Final_reply_is_not_written_when_execution_loses_authority_after_checkpoint(string loss)
    {
        using var lab = new Inst();
        var agent = lab.Agent("A", null, "messages.*");
        var conversation = lab.Id("conversations.create", new()
        {
            ["title"] = "fence lab", ["kind"] = "direct", ["participants"] = new JsonArray(agent),
        });
        lab.Do("messages.send", new() { ["conversation_id"] = conversation, ["body"] = "question" });
        var lease = lab.W.TryClaim();
        Assert.NotNull(lease);
        lab.Model.Then(ScriptedModel.Text("must not be sent"));
        void RevokeAfterCheckpoint(long _)
        {
            if (lab.Model.Calls.Count == 0) return;
            if (loss == "expired") { lab.Clock.Advance(TimeSpan.FromMinutes(2)); return; }
            lab.P.Db.Write((c, tx) =>
            {
                // Change one invariant at a time, without notifying the running dispatcher.
                if (loss == "cancelled")
                    Db.Exec(c, tx, "UPDATE executions SET state='cancelled' WHERE id=$id", ("$id", lease.ExecutionId));
                else
                    Db.Exec(c, tx, "UPDATE jobs SET fence=fence+1 WHERE id=$id", ("$id", lease.JobId));
                return 0;
            });
        }
        lab.P.EventAppended += RevokeAfterCheckpoint;
        try
        {
            await Assert.ThrowsAsync<FenceLostException>(() => new AgentRunner(lab.P).RunStepAsync(lease, default));
        }
        finally { lab.P.EventAppended -= RevokeAfterCheckpoint; }
        var messages = (JsonArray)lab.Do("messages.list", new() { ["conversation_id"] = conversation })!["items"]!;
        var original = Assert.Single(messages);
        Assert.Equal("question", original!["body"]!.ToString());
    }
}
