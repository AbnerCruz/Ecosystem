using System.Diagnostics;
using System.Net;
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

    /// <summary>
    /// MAI-R03 (proof B): real SIGKILL while a Mode.External web.fetch is in flight. The local HTTP
    /// server must see at most one request; resume marks indeterminate and never repeats the fetch.
    /// </summary>
    [Fact]
    public async Task Killed_worker_does_not_repeat_web_fetch_on_resume()
    {
        const string flag = "R03_FETCH_CHILD";
        const string ready = "fetch-inflight";
        if (Environment.GetEnvironmentVariable(flag) is { } root)
        {
            var clock = new ManualClock(DateTimeOffset.FromUnixTimeSeconds(
                long.Parse(Environment.GetEnvironmentVariable("R03_CLOCK")!)));
            var platform = new Platform(new PlatformOptions { DataDir = root }, clock);
            var local = Environment.GetEnvironmentVariable("R03_LOCAL")!;
            platform.HttpHandlerFactory = () => new ForwardThenHoldHandler(local, Path.Combine(root, ready));
            var model = new ScriptedModel();
            model.Then(ScriptedModel.Calls_(("web.fetch", new JsonObject { ["url"] = "https://example.com/r03-kill" })));
            platform.ModelAdapterFactory = _ => model;
            using var worker = new Worker(platform, "wrk_r03_child");
            var lease = worker.TryClaim();
            Assert.NotNull(lease);
            await new AgentRunner(platform).RunStepAsync(lease, default);
            Assert.Fail("Child completed despite held fetch");
            return;
        }

        var hits = 0;
        using var hold = new CancellationTokenSource();
        using var listener = new HttpListener();
        var portListener = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        portListener.Start();
        var port = ((IPEndPoint)portListener.LocalEndpoint).Port;
        portListener.Stop();
        var prefix = $"http://127.0.0.1:{port}/";
        listener.Prefixes.Add(prefix);
        listener.Start();
        var serve = Task.Run(async () =>
        {
            while (listener.IsListening)
            {
                HttpListenerContext ctx;
                try { ctx = await listener.GetContextAsync(); }
                catch (HttpListenerException) { break; }
                catch (ObjectDisposedException) { break; }
                Interlocked.Increment(ref hits);
                // Hold the response so the child stays inside Execute until the parent kills it.
                try { await Task.Delay(TimeSpan.FromSeconds(60), hold.Token); }
                catch (OperationCanceledException) { /* parent released the hold */ }
                try
                {
                    var buf = System.Text.Encoding.UTF8.GetBytes("late");
                    ctx.Response.StatusCode = 200;
                    await ctx.Response.OutputStream.WriteAsync(buf);
                    ctx.Response.Close();
                }
                catch { /* client gone */ }
            }
        });

        using var lab = new Inst();
        lab.P.HttpHandlerFactory = () => new ForwardThenHoldHandler(prefix, Path.Combine(lab.Dir, ready));
        var agent = lab.Agent("Fetcher", null, "web.*");
        lab.Grant(agent, "web.fetch", "instance");
        var execution = lab.Do("executions.start", new() { ["agent_id"] = agent, ["prompt"] = "fetch" })!["execution_id"]!.ToString();
        object? Query(string sql) => lab.P.Db.Read(c => Db.Scalar(c, null, sql));

        var start = new ProcessStartInfo(Environment.GetEnvironmentVariable("DOTNET_HOST_PATH") ?? "dotnet")
        {
            UseShellExecute = false,
            ArgumentList = { typeof(DurableProcessTests).Assembly.Location, "-method",
                $"{typeof(DurableProcessTests).FullName}.{nameof(Killed_worker_does_not_repeat_web_fetch_on_resume)}" }
        };
        start.Environment[flag] = lab.Dir;
        start.Environment["R03_CLOCK"] = lab.Clock.Now.ToUnixTimeSeconds().ToString();
        start.Environment["R03_LOCAL"] = prefix;
        using var child = Process.Start(start)!;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        try
        {
            while (!File.Exists(Path.Combine(lab.Dir, ready)) || Volatile.Read(ref hits) < 1)
            {
                Assert.False(child.HasExited, "Worker exited before fetch was in flight");
                await Task.Delay(25, timeout.Token);
            }
            Assert.Equal(1, Volatile.Read(ref hits));
            child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync(timeout.Token);
            Assert.NotEqual(0, child.ExitCode);
        }
        finally
        {
            hold.Cancel();
            if (!child.HasExited) child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync();
        }

        Assert.Equal(1, Volatile.Read(ref hits));
        Assert.Equal("running", lab.Exec(execution)["state"]!.ToString());
        var pending = Query("SELECT json_extract(checkpoint, '$.pending[0].state') FROM executions") as string;
        Assert.Equal("started", pending);

        var reopened = new Platform(new PlatformOptions { DataDir = lab.Dir }, lab.Clock);
        reopened.HttpHandlerFactory = () => new ForwardThenHoldHandler(prefix, Path.Combine(lab.Dir, "should-not-hit"));
        var retry = new ScriptedModel();
        retry.Then(ScriptedModel.Text("reconciled"));
        reopened.ModelAdapterFactory = _ => retry;
        using var replacement = new Worker(reopened, "wrk_r03_reopened");
        Assert.Null(replacement.TryClaim());
        lab.Clock.Advance(TimeSpan.FromMinutes(2));
        // DrainAsync runs to quiescence: resume pending tool (indeterminate) then the model turn.
        Assert.Equal(2, await replacement.DrainAsync());
        Assert.Equal(0, await replacement.DrainAsync());
        Assert.Equal(1, Volatile.Read(ref hits));
        Assert.Equal("completed", lab.Exec(execution)["state"]!.ToString());
        var log = (JsonArray)lab.Exec(execution)["log"]!;
        Assert.Contains(log, l => l!["kind"]!.ToString() == "tool_result" && l["data"]?["status"]?.ToString() == "indeterminate" && l["data"]?["tool"]?.ToString() == "web.fetch");
        var events = (JsonArray)lab.Do("events.list", new())!;
        Assert.Single(events, ev => ev!["type"]!.ToString() == "execution.reconcile_required" && ev["subject_id"]?.ToString() == execution);
        listener.Stop();
        try { await serve; } catch { /* closed */ }
    }

    private sealed class ForwardThenHoldHandler(string localPrefix, string readyPath) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            File.WriteAllText(readyPath, "fetch in flight");
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(90) };
            using var resp = await http.GetAsync(localPrefix, cancellationToken);
            var body = await resp.Content.ReadAsByteArrayAsync(cancellationToken);
            var copy = new HttpResponseMessage(resp.StatusCode) { Content = new ByteArrayContent(body) };
            if (resp.Content.Headers.ContentType is { } ct) copy.Content.Headers.ContentType = ct;
            return copy;
        }
    }
}
