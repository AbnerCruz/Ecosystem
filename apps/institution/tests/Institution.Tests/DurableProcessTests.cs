using System.Diagnostics;
using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Runtime;
using Institution.Core.Storage;

namespace Institution.Tests;

public sealed class DurableProcessTests
{
    // The runner reads time inside its fenced transaction after CompleteAsync returns.
    private sealed class BarrierClock(DateTimeOffset now, string ready) : IClock
    {
        public bool Armed;
        public DateTimeOffset Now
        {
            get
            {
                if (Armed)
                {
                    File.WriteAllText(ready, "reply returned");
                    Thread.Sleep(TimeSpan.FromSeconds(60));
                    throw new TimeoutException("Parent did not stop worker");
                }
                return now;
            }
        }
    }

    [Fact]
    public async Task Killed_worker_resumes_same_job_before_reply_commit()
    {
        const string flag = "P31_PRECOMMIT_CHILD";
        const string marker = "reply-ready";
        if (Environment.GetEnvironmentVariable(flag) is { } root)
        {
            var clock = new BarrierClock(DateTimeOffset.FromUnixTimeSeconds(
                long.Parse(Environment.GetEnvironmentVariable("P31_CLOCK")!)), Path.Combine(root, marker));
            var platform = new Platform(new PlatformOptions { DataDir = root }, clock);
            var model = new ScriptedModel();
            model.Then(_ =>
            {
                Assert.Single(model.Calls);
                var reply = ScriptedModel.Text("lost reply");
                clock.Armed = true;
                return reply;
            });
            platform.ModelAdapterFactory = _ => model;
            using var worker = new Worker(platform, "wrk_child");
            var lease = worker.TryClaim();
            Assert.NotNull(lease);
            await new AgentRunner(platform).RunStepAsync(lease, default);
            Assert.Fail("Child passed the barrier");
            return;
        }

        using var lab = new Inst();
        var agent = lab.Agent("A", null, "messages.*");
        var conversation = lab.Id("conversations.create", new()
        {
            ["title"] = "worker interruption", ["kind"] = "direct", ["participants"] = new JsonArray(agent)
        });
        lab.Do("messages.send", new() { ["conversation_id"] = conversation, ["body"] = "question" });
        object? Query(string sql) => lab.P.Db.Read(c => Db.Scalar(c, null, sql));
        var job = Assert.IsType<string>(Query("SELECT id FROM jobs"));
        var execution = Assert.IsType<string>(Query("SELECT id FROM executions"));
        IEnumerable<JsonNode?> Replies() => ((JsonArray)lab.Do("messages.list", new()
            { ["conversation_id"] = conversation })!["items"]!).Where(m => m!["sender_id"]!.ToString() == agent);

        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            UseShellExecute = false,
            ArgumentList = { typeof(DurableProcessTests).Assembly.Location, "-method",
                $"{typeof(DurableProcessTests).FullName}.{nameof(Killed_worker_resumes_same_job_before_reply_commit)}" }
        };
        start.Environment[flag] = lab.Dir;
        start.Environment["P31_CLOCK"] = lab.Clock.Now.ToUnixTimeSeconds().ToString();
        using var child = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            while (!File.Exists(Path.Combine(lab.Dir, marker)))
            {
                Assert.False(child.HasExited, "Worker exited before reply");
                await Task.Delay(25, timeout.Token);
            }
            child.Kill();
            await child.WaitForExitAsync(timeout.Token);
            Assert.NotEqual(0, child.ExitCode);
        }
        finally
        {
            if (!child.HasExited) child.Kill();
            await child.WaitForExitAsync();
        }

        Assert.Empty(Replies());
        Assert.Equal("running", lab.Exec(execution)["state"]!.ToString());
        Assert.Null(Query("SELECT json_extract(checkpoint, '$.final_reply') FROM executions"));
        var reopened = new Platform(new PlatformOptions { DataDir = lab.Dir }, lab.Clock);
        var retry = new ScriptedModel();
        retry.Then(ScriptedModel.Text("recovered reply"));
        reopened.ModelAdapterFactory = _ => retry;
        using var replacement = new Worker(reopened, "wrk_reopened");
        Assert.Null(replacement.TryClaim());
        lab.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, await replacement.DrainAsync());
        Assert.Equal(0, await replacement.DrainAsync());
        Assert.Single(retry.Calls);
        Assert.Equal(1L, Query("SELECT count(*) FROM jobs"));
        Assert.Equal(1L, Query("SELECT count(*) FROM executions"));
        Assert.Equal(job, Query("SELECT id FROM jobs WHERE state='done' AND attempts=2"));
        Assert.Equal("completed", lab.Exec(execution)["state"]!.ToString());
        Assert.Equal("recovered reply", Assert.Single(Replies())!["body"]!.ToString());
    }
}
