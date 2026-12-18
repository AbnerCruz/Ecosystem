using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Runtime;
using Institution.Core.Storage;

namespace Institution.Tests;

public sealed class DurableFinalReplyTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Restart_finishes_checkpointed_reply_without_inference_or_duplicate_message(bool replyAlreadySent)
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

        // Represent a process stop after settling/checkpointing the provider result,
        // either before or after the idempotent conversation write.
        lab.P.Db.Write((c, tx) =>
        {
            Db.Exec(c, tx, """
                UPDATE executions SET checkpoint=json_set(checkpoint,'$.final_reply',$reply),
                                      state='running', step=step+1 WHERE id=$id
                """, ("$reply", final), ("$id", lease.ExecutionId));
            return 0;
        });
        if (replyAlreadySent)
        {
            var row = lab.P.Db.Read(c => Db.Row(c, null,
                "SELECT correlation_id, depth FROM executions WHERE id=$id", ("$id", lease.ExecutionId)))!;
            var actor = new Actor(agent, false, "agent", lease.ExecutionId, (string)row["correlation_id"]!, (int)(long)row["depth"]!);
            lab.P.Execute(actor, "messages.send", new() { ["conversation_id"] = conversation, ["body"] = final }, $"{lease.ExecutionId}:final");
        }

        lab.Clock.Advance(TimeSpan.FromMinutes(2));
        var reopened = new Platform(new PlatformOptions { DataDir = lab.Dir }, lab.Clock);
        var unexpectedModel = new ScriptedModel();
        reopened.ModelAdapterFactory = _ => unexpectedModel;
        using var worker = new Worker(reopened, "wrk_reopened");
        Assert.Equal(1, await worker.DrainAsync());
        Assert.Equal("completed", lab.Exec(lease.ExecutionId)["state"]!.ToString());
        Assert.Equal(final, lab.Exec(lease.ExecutionId)["result"]!.ToString());
        Assert.Empty(unexpectedModel.Calls);

        var messages = (JsonArray)lab.Do("messages.list", new() { ["conversation_id"] = conversation })!["items"]!;
        var reply = Assert.Single(messages.Where(m => m?["body"]?.ToString() == final));
        Assert.Equal(agent, reply!["sender_id"]!.ToString());
        Assert.Equal(0, await worker.DrainAsync());
    }
}
