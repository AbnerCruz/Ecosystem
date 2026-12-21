using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Runtime;
using Institution.Core.Storage;
using Microsoft.Data.Sqlite;

namespace Institution.Tests;

public sealed class DurablePrecommitTests
{
    [Fact]
    public async Task Restart_after_uncommitted_model_reply_delivers_only_the_recovered_result()
    {
        using var lab = new Inst();
        var agent = lab.Agent("A", null, "messages.*");
        var conversation = lab.Id("conversations.create", new()
        {
            ["title"] = "interrupted reply",
            ["kind"] = "direct",
            ["participants"] = new JsonArray(agent),
        });
        lab.Do("messages.send", new() { ["conversation_id"] = conversation, ["body"] = "question" });
        var lease = lab.W.TryClaim();
        Assert.NotNull(lease);
        IEnumerable<JsonNode?> Replies() => ((JsonArray)lab.Do("messages.list", new()
            { ["conversation_id"] = conversation })!["items"]!)
            .Where(m => m!["sender_id"]!.ToString() == agent);

        // Fail the first reply transaction in the disposable database after the adapter returns.
        // Leave the prior reservation checkpoint and job untouched, as after an interrupted write.
        lab.Model.Then(ScriptedModel.Text("uncommitted"));
        lab.P.Db.Write((c, tx) => Db.Exec(c, tx, """
            CREATE TRIGGER stop_reply BEFORE UPDATE OF step ON executions
            WHEN NEW.step > OLD.step AND json_extract(NEW.checkpoint, '$.final_reply') = 'uncommitted'
            BEGIN SELECT RAISE(ABORT, 'synthetic stop before reply commit'); END;
            """));
        try
        {
            var error = await Assert.ThrowsAsync<SqliteException>(() =>
                new AgentRunner(lab.P).RunStepAsync(lease, default));
            Assert.Contains("synthetic stop before reply commit", error.Message);
        }
        finally { lab.P.Db.Write((c, tx) => Db.Exec(c, tx, "DROP TRIGGER stop_reply")); }
        Assert.Single(lab.Model.Calls);
        Assert.Empty(Replies());
        Assert.Equal("running", lab.Exec(lease.ExecutionId)["state"]!.ToString());
        Assert.Null(lab.P.Db.Read(c => Db.Scalar(c, null,
            "SELECT json_extract(checkpoint, '$.final_reply') FROM executions WHERE id=$i", ("$i", lease.ExecutionId))));

        var reopened = new Platform(new PlatformOptions { DataDir = lab.Dir }, lab.Clock);
        var retry = new ScriptedModel();
        retry.Then(ScriptedModel.Text("recovered reply"));
        reopened.ModelAdapterFactory = _ => retry;
        using var worker = new Worker(reopened, "wrk_reopened");
        Assert.Null(worker.TryClaim());
        lab.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, await worker.DrainAsync());
        Assert.Single(retry.Calls);
        var execution = lab.Exec(lease.ExecutionId);
        Assert.Equal("completed", execution["state"]!.ToString());
        Assert.Equal("recovered reply", execution["result"]!.ToString());
        var log = (JsonArray)execution["log"]!;
        Assert.Contains(log, entry => entry!["kind"]!.ToString() == "recovered");
        Assert.Single(log, entry => entry!["kind"]!.ToString() == "model_reply");
        Assert.Equal(0, await worker.DrainAsync());
        Assert.Equal("recovered reply", Assert.Single(Replies())!["body"]!.ToString());
    }
}
