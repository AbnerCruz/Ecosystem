using System.Formats.Tar;
using System.IO.Compression;
using System.Net;
using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Execution;
using Institution.Core.Runtime;
using static Institution.Tests.ScriptedModel;

namespace Institution.Tests;

public class SandboxTests
{
    private static bool Available => Sandbox.Detect().Mode == "bwrap";

    [Fact] // A10
    public async Task Runs_real_command_creates_artifact_reports_exit_code_and_times_out()
    {
        Assert.SkipUnless(Available, "bubblewrap not available on this host");
        using var t = new Inst();
        var ag = t.Agent("Dev", null, "exec.run", "files.*", "artifacts.*");
        t.Grant(ag, "exec.run", "instance");
        var a = t.As(ag);
        var r = (JsonObject)t.Do("exec.run", new() { ["argv"] = new JsonArray("sh", "-c", "echo hello > out.txt; echo done; echo err >&2; exit 3") }, a)!;
        Assert.Equal(3, r["exit_code"]!.GetValue<int>());
        Assert.Equal("done\n", r["stdout"]!.ToString());
        Assert.Equal("err\n", r["stderr"]!.ToString());
        Assert.Equal("hello\n", t.Do("files.read", new() { ["path"] = "out.txt" }, a)!["content"]!.ToString());
        var art = (JsonObject)t.Do("artifacts.create", new() { ["name"] = "out.txt", ["from_path"] = "out.txt" }, a)!;
        Assert.Equal(64, art["sha256"]!.ToString().Length);
        var to = (JsonObject)t.Do("exec.run", new() { ["argv"] = new JsonArray("sleep", "30"), ["timeout_seconds"] = 1 }, a)!;
        Assert.True(to["timed_out"]!.GetValue<bool>());
        Assert.Null(to["exit_code"]);
        Ex.Throws(() => t.Do("exec.run", new() { ["argv"] = new JsonArray("true") }, t.As(t.Agent("NoGrant"))), "forbidden");
    }

    [Fact] // A10: cancellation kills the process tree
    public async Task Cancel_terminates_the_sandboxed_process()
    {
        Assert.SkipUnless(Available, "bubblewrap not available on this host");
        var dir = Directory.CreateTempSubdirectory().FullName;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var r = await Sandbox.Detect().RunAsync(dir, ["sh", "-c", "sleep 100 & sleep 100; wait"], ".", new SandboxLimits(TimeoutSeconds: 60), null, cts.Token);
        Assert.True(r.Cancelled);
        Assert.True(r.DurationMs < 10_000);
        await Task.Delay(300);
        var leftovers = System.Diagnostics.Process.GetProcessesByName("sleep").Where(p => { try { return File.ReadAllText($"/proc/{p.Id}/cmdline").Contains("100"); } catch { return false; } });
        Assert.Empty(leftovers);
    }

    [Fact] // A15
    public async Task Escapes_secrets_host_files_network_and_resource_abuse_are_blocked()
    {
        Assert.SkipUnless(Available, "bubblewrap not available on this host");
        using var t = new Inst();
        t.P.Secrets.Set("provider-key", "sk-supersecret-value-123");
        var ag = t.Agent("Dev"); t.Grant(ag, "exec.run", "instance"); var a = t.As(ag);
        JsonObject Run(string sh) => (JsonObject)t.Do("exec.run", new() { ["argv"] = new JsonArray("sh", "-c", sh), ["timeout_seconds"] = 10 }, a)!;
        // host data dir, secrets file, /etc/passwd, docker socket, /root are not visible
        Assert.NotEqual(0, Run($"cat {t.Dir}/secrets.json").Get("exit_code"));
        Assert.NotEqual(0, Run("cat /etc/passwd").Get("exit_code"));
        Assert.NotEqual(0, Run("test -e /var/run/docker.sock || test -e /run/docker.sock && exit 0 || exit 1").Get("exit_code"));
        Assert.DoesNotContain("supersecret", Run("env; ls -la / 2>&1").ToJsonString());
        // no network
        Assert.NotEqual(0, Run("python3 -c \"import socket; socket.create_connection(('1.1.1.1', 80), timeout=3)\"").Get("exit_code"));
        // fork bomb is bounded by nproc and the whole tree dies at timeout
        var fb = Run("f(){ f | f & }; f; sleep 5");
        Assert.True(fb["duration_ms"]!.GetValue<long>() < 20_000);
        // memory cap
        Assert.NotEqual(0, Run("python3 -c \"x = bytearray(2*1024*1024*1024)\"").Get("exit_code"));
        // output cap
        Assert.True(Run("yes | head -c 5000000").Get("output_truncated") == 1);
        // traversal & symlink via file tools
        Ex.Throws(() => t.Do("files.read", new() { ["path"] = "../../secrets.json" }, a), "path_escape");
        Ex.Throws(() => t.Do("files.read", new() { ["path"] = "/etc/passwd" }, a), "path_escape");
        Run($"ln -s /etc/hostname link; ln -s {t.Dir} data");
        Ex.Throws(() => t.Do("files.read", new() { ["path"] = "link" }, a), "path_escape");
        Ex.Throws(() => t.Do("files.read", new() { ["path"] = "data/secrets.json" }, a), "path_escape");
        Ex.Throws(() => t.Do("artifacts.create", new() { ["name"] = "x", ["from_path"] = "data/secrets.json" }, a), "path_escape");
        await Task.CompletedTask;
    }
}

internal static class JExt { public static int Get(this JsonObject o, string k) => o[k] is JsonValue v && v.TryGetValue<int>(out var i) ? i : o[k] is JsonValue b && b.TryGetValue<bool>(out var bb) ? (bb ? 1 : 0) : -999; }

public class EgressTests
{
    [Theory] // A15 SSRF
    [InlineData("127.0.0.1")] [InlineData("10.1.2.3")] [InlineData("172.16.0.1")] [InlineData("192.168.1.1")] [InlineData("169.254.169.254")]
    [InlineData("100.64.0.1")] [InlineData("0.0.0.0")] [InlineData("::1")] [InlineData("fd00::1")] [InlineData("fe80::1")] [InlineData("::ffff:127.0.0.1")]
    public void Private_and_metadata_addresses_are_not_public(string ip) => Assert.False(Egress.IsPublic(IPAddress.Parse(ip)));

    [Fact]
    public async Task Localhost_names_and_bad_ports_are_refused()
    {
        await Assert.ThrowsAsync<DomainException>(() => Egress.ResolvePublic("localhost", default));
        await Assert.ThrowsAsync<DomainException>(() => Egress.ResolvePublic("169.254.169.254", default));
        Assert.Throws<DomainException>(() => Egress.CheckUrl(new Uri("http://example.com:22/")));
        Assert.Throws<DomainException>(() => Egress.CheckUrl(new Uri("file:///etc/passwd")));
        Assert.True(Egress.IsPublic(IPAddress.Parse("93.184.216.34")));
    }

    [Fact]
    public void Provider_endpoints_must_be_https()
    {
        using var t = new Inst();
        Ex.Throws(() => t.Do("providers.create", new() { ["name"] = "x", ["base_url"] = "http://example.com/v1" }), "insecure_endpoint");
        t.Do("providers.create", new() { ["name"] = "local", ["base_url"] = "http://127.0.0.1:11434/v1" });
    }

    [Fact] // A12 negative: no connector configured is reported, never simulated
    public void Search_without_connector_reports_unavailability()
    {
        using var t = new Inst();
        var ag = t.Agent("R"); t.Grant(ag, "web.*", "instance");
        Ex.Throws(() => t.Do("web.search", new() { ["query"] = "x" }, t.As(ag)), "search_unavailable");
    }
}

public class ExtensionTests
{
    private const string MetricsTool = """
        import json, sys
        req = json.load(sys.stdin)
        docs = req["documents"]
        keys = {}
        for d in docs:
            for k in d: keys[k] = keys.get(k, 0) + 1
        nums = [v for d in docs for v in d.values() if isinstance(v, (int, float)) and not isinstance(v, bool)]
        out = {"count": len(docs), "key_frequency": keys, "numeric_sum": sum(nums), "numeric_mean": (sum(nums)/len(nums) if nums else None)}
        print(json.dumps(out))
        """;

    [Fact] // A11: an agent builds a new tool, tests it, activation needs approval, another agent uses it
    public async Task Agent_creates_tests_and_activates_tool_and_another_agent_uses_it()
    {
        Assert.SkipUnless(Sandbox.Detect().Mode == "bwrap", "bubblewrap not available on this host");
        using var t = new Inst();
        var builder = t.Agent("Toolsmith", null, "tools.*", "files.*");
        var user = t.Agent("Analyst", null, "custom.*", "tools.list");
        t.Grant(builder, "tools.register", "instance"); t.Grant(builder, "tools.test", "instance");
        t.Grant(builder, "tools.activate", "instance", approval: true);
        t.Grant(user, "tools.invoke", "instance");
        var input = new JsonObject { ["type"] = "object", ["required"] = new JsonArray("documents"), ["properties"] = new JsonObject { ["documents"] = new JsonObject { ["type"] = "array", ["items"] = new JsonObject { ["type"] = "object" } } } };
        var output = new JsonObject { ["type"] = "object", ["required"] = new JsonArray("count", "key_frequency", "numeric_sum"), ["properties"] = new JsonObject { ["count"] = new JsonObject { ["type"] = "integer" }, ["numeric_sum"] = new JsonObject { ["type"] = "number" } } };
        var e1 = t.Do("executions.start", new() { ["agent_id"] = builder, ["prompt"] = "Build a JSON metrics tool" })!["execution_id"]!.ToString();
        t.Model.Then(Calls_(("tools.register", new JsonObject { ["name"] = "json.metrics", ["description"] = "Metrics over JSON documents", ["kind"] = "script", ["input_schema"] = input, ["output_schema"] = output, ["spec"] = new JsonObject { ["runtime"] = "python3", ["source"] = MetricsTool } })));
        t.Model.Then(Calls_(("tools.test", new JsonObject { ["name"] = "json.metrics", ["version"] = 1, ["input"] = new JsonObject { ["documents"] = new JsonArray(new JsonObject { ["a"] = 1, ["b"] = "x" }, new JsonObject { ["a"] = 2 }) } })));
        t.Model.Then(m => { Assert.True(LastToolResult(m)["passed"]!.GetValue<bool>()); return Calls_(("tools.activate", new JsonObject { ["name"] = "json.metrics", ["version"] = 1 })); });
        t.Model.Then(m => Text("activated: " + LastToolResult(m).ToJsonString()));
        await t.Drain();
        Assert.Equal("waiting", t.Exec(e1)["state"]!.ToString()); // activation requires approval by policy
        var apr = ((JsonArray)t.Do("approvals.list", new())!)[0]!["id"]!.ToString();
        t.Do("approvals.decide", new() { ["id"] = apr, ["decision"] = "approved" });
        await t.Drain();
        Assert.Equal("completed", t.Exec(e1)["state"]!.ToString());

        var e2 = t.Do("executions.start", new() { ["agent_id"] = user, ["prompt"] = "Analyse" })!["execution_id"]!.ToString();
        t.Model.Then(Calls_(("custom.json_metrics", new JsonObject { ["documents"] = new JsonArray(new JsonObject { ["v"] = 10 }, new JsonObject { ["v"] = 5, ["w"] = 1 }) })));
        JsonObject? seen = null;
        t.Model.Then(m => { seen = LastToolResult(m); return Text("sum is " + seen["output"]!["numeric_sum"]); });
        await t.Drain();
        Assert.Equal(16, seen!["output"]!["numeric_sum"]!.GetValue<int>());
        Assert.Equal("sum is 16", t.Exec(e2)["result"]!.ToString());
        Assert.Contains(t.Model.Calls.Last().tools!, x => x!["function"]!["name"]!.ToString() == "custom__json_metrics");
    }

    [Fact]
    public void Untested_tool_cannot_be_activated_and_contract_violations_fail_the_test()
    {
        Assert.SkipUnless(Sandbox.Detect().Mode == "bwrap", "bubblewrap not available on this host");
        using var t = new Inst();
        t.Do("tools.register", new() { ["name"] = "bad.tool", ["description"] = "returns wrong shape", ["kind"] = "script", ["input_schema"] = new JsonObject { ["type"] = "object" },
            ["output_schema"] = new JsonObject { ["type"] = "object", ["required"] = new JsonArray("n") }, ["spec"] = new JsonObject { ["runtime"] = "bash", ["source"] = "echo '{\"x\":1}'" } });
        Ex.Throws(() => t.Do("tools.activate", new() { ["name"] = "bad.tool", ["version"] = 1 }), "not_tested");
        var r = (JsonObject)t.Do("tools.test", new() { ["name"] = "bad.tool", ["version"] = 1, ["input"] = new JsonObject() })!;
        Assert.False(r["passed"]!.GetValue<bool>());
        Assert.Equal("contract_violation", r["error"]!.ToString());
        Ex.Throws(() => t.Do("tools.register", new() { ["name"] = "messages.send", ["description"] = "x", ["kind"] = "script", ["input_schema"] = new JsonObject(), ["output_schema"] = new JsonObject(), ["spec"] = new JsonObject { ["runtime"] = "bash", ["source"] = "true" } }), "name_taken");
    }
}

public class KnowledgeTests
{
    [Fact] // A13
    public void Memory_persists_acl_filters_search_and_artifacts_are_hashed_and_versioned()
    {
        using var t = new Inst();
        var o1 = t.Org("Org1"); var o2 = t.Org("Org2");
        var a1 = t.Agent("A1", o1); var a2 = t.Agent("A2", o2);
        t.Grant(a1, "knowledge.write", "org:" + o1);
        t.Do("knowledge.write", new() { ["key"] = "segredo-o1", ["title"] = "Plano confidencial", ["content"] = "Roadmap confidencial zebra", ["scope"] = "org:" + o1 }, t.As(a1));
        t.Do("knowledge.write", new() { ["key"] = "nota-a2", ["title"] = "Nota pessoal", ["content"] = "zebra lembrete privado" }, t.As(a2));
        Assert.Single((JsonArray)t.Do("knowledge.search", new() { ["q"] = "zebra" }, t.As(a2))!);
        Assert.Equal("nota-a2", ((JsonArray)t.Do("knowledge.search", new() { ["q"] = "zebra" }, t.As(a2))!)[0]!["key"]!.ToString());
        Assert.Single((JsonArray)t.Do("knowledge.search", new() { ["q"] = "zebra" }, t.As(a1))!);
        Ex.Throws(() => t.Do("knowledge.read", new() { ["key"] = "segredo-o1" }, t.As(a2)), "not_found");
        Ex.Throws(() => t.Do("knowledge.write", new() { ["key"] = "x", ["title"] = "x", ["content"] = "x", ["scope"] = "org:" + o1 }, t.As(a2)), "forbidden");
        t.Do("knowledge.write", new() { ["key"] = "nota-a2", ["title"] = "Nota pessoal", ["content"] = "versão 2" }, t.As(a2));
        Assert.Equal(2, t.Do("knowledge.read", new() { ["key"] = "nota-a2" }, t.As(a2))!["version"]!.GetValue<long>());
        Assert.Equal("zebra lembrete privado", t.Do("knowledge.read", new() { ["key"] = "nota-a2", ["version"] = 1 }, t.As(a2))!["content"]!.ToString());
        // Persistence across a new process/session
        var reopened = new Platform(new PlatformOptions { DataDir = t.Dir }, t.Clock);
        Assert.Equal("versão 2", reopened.Execute(reopened.ActorFor(a2), "knowledge.read", new() { ["key"] = "nota-a2" })!["content"]!.ToString());
        var v1 = t.Do("artifacts.create", new() { ["name"] = "doc.md", ["content"] = "a", ["organization_id"] = o1 })!;
        var v2 = t.Do("artifacts.create", new() { ["name"] = "doc.md", ["content"] = "b", ["organization_id"] = o1 })!;
        Assert.Equal(2, v2["version"]!.GetValue<long>());
        Assert.NotEqual(v1["sha256"]!.ToString(), v2["sha256"]!.ToString());
        Ex.Throws(() => t.Do("artifacts.read", new() { ["id"] = v1["id"]!.ToString() }, t.As(a2)), "forbidden");
        Assert.True(t.Do("artifacts.read", new() { ["id"] = v1["id"]!.ToString() }, t.As(a1))!["hash_verified"]!.GetValue<bool>());
    }
}

public class BudgetTests
{
    [Fact] // A16
    public async Task Concurrent_reservations_never_exceed_balance_and_usage_reconciles()
    {
        using var t = new Inst();
        t.Do("providers.update", new() { ["id"] = t.ProviderId, ["cost_policy"] = "priced", ["currency"] = "USD", ["price_in_per_mtok"] = "1", ["price_out_per_mtok"] = "2" });
        t.Do("resources.create_account", new() { ["scope"] = "instance", ["unit"] = "USD", ["amount"] = "1" });
        var ag = t.Agent("A");
        t.Do("resources.create_account", new() { ["scope"] = "instance", ["unit"] = "tokens", ["amount"] = "10000" });
        var prov = t.P.Db.Read(c => Institution.Core.Storage.Db.Row(c, null, "SELECT * FROM providers WHERE id=$i", ("$i", t.ProviderId)))!;
        var ok = 0;
        Parallel.For(0, 20, i =>
        {
            var (h, _) = t.P.Db.Write((c, tx) => t.P.Reserve(c, tx, "exe_x" + i, ag, prov, 1000, 1000));
            if (h != null) Interlocked.Increment(ref ok);
        });
        Assert.Equal(5, ok); // 5 × 2000 = 10000; never more
        var acc = ((JsonArray)t.Do("resources.list", new())!).Single(x => x!["unit"]!.ToString() == "tokens")!;
        Assert.Equal("0", acc["available"]!.ToString());
        // Fresh accounts: a run reserves, then reconciles to actual usage (120 tokens) and releases the rest.
        using var t2 = new Inst();
        var ag2 = t2.Agent("B");
        var accId = t2.Id("resources.create_account", new() { ["scope"] = "agent:" + ag2, ["unit"] = "tokens", ["amount"] = "5000" });
        t2.Do("executions.start", new() { ["agent_id"] = ag2, ["prompt"] = "hi" });
        t2.Model.Then(Text("ok"));
        await t2.Drain();
        var a2 = ((JsonArray)t2.Do("resources.list", new())!)[0]!;
        Assert.Equal("4880", a2["balance"]!.ToString());
        Assert.Equal("0", a2["reserved"]!.ToString());
        // Insufficient → waiting; owner tops up → resumes.
        t2.Do("resources.adjust", new() { ["id"] = accId, ["delta"] = "-4800" });
        var e = t2.Do("executions.start", new() { ["agent_id"] = ag2, ["prompt"] = "again" })!["execution_id"]!.ToString();
        await t2.Drain();
        Assert.StartsWith("budget_insufficient", t2.Exec(e)["wait_reason"]!.ToString());
        t2.Do("resources.adjust", new() { ["id"] = accId, ["delta"] = "10000" });
        t2.Model.Then(Text("ok2"));
        await t2.Drain();
        Assert.Equal("completed", t2.Exec(e)["state"]!.ToString());
    }
}

public class RecoveryTests
{
    [Fact] // A17: fencing — a stale worker cannot write after its lease was taken over
    public async Task Expired_lease_is_taken_over_and_stale_worker_is_fenced()
    {
        using var t = new Inst();
        var ag = t.Agent("A");
        var e = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "hi" })!["execution_id"]!.ToString();
        var w1 = new Worker(t.P, "wrk_1"); var w2 = new Worker(t.P, "wrk_2");
        var l1 = w1.TryClaim()!;
        Assert.Null(w2.TryClaim());               // lease held
        t.Clock.Advance(TimeSpan.FromMinutes(2)); // worker 1 "crashed"
        var l2 = w2.TryClaim()!;
        Assert.Equal(l1.Fence + 1, l2.Fence);
        t.Model.Then(Text("from new worker")); // the stale worker is refused before it can even call the model
        var runner = new AgentRunner(t.P);
        await Assert.ThrowsAsync<FenceLostException>(() => runner.RunStepAsync(l1, default));
        await runner.RunStepAsync(l2, default);
        Assert.Equal("completed", t.Exec(e)["state"]!.ToString());
        Assert.Equal("from new worker", t.Exec(e)["result"]!.ToString());
    }

    [Fact] // A17/A18: crash between tool intent and result: mutating tool deduplicated, external effect marked for reconciliation
    public async Task Crash_mid_tool_call_never_duplicates_or_blindly_repeats_effects()
    {
        using var t = new Inst();
        var ag = t.Agent("A", null, "organizations.*", "tools.invoke");
        t.Grant(ag, "organizations.create", "instance"); t.Grant(ag, "tools.invoke", "instance");
        var e = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "x" })!["execution_id"]!.ToString();
        t.Model.Then(Calls_(("organizations.create", new JsonObject { ["name"] = "Once" })));
        var w = new Worker(t.P, "wrk_c"); var lease = w.TryClaim()!;
        // Simulate: the step got the model reply and executed the tool, then the process died before recording the result.
        var runnerTask = new AgentRunner(t.P).RunStepAsync(lease, default);
        await runnerTask; // completes normally here; now rewind the checkpoint to "started" to emulate the crash window
        t.P.Db.Write((c, tx) =>
        {
            var cp = J.O(Institution.Core.Storage.Db.Scalar(c, tx, "SELECT checkpoint FROM executions WHERE id=$i", ("$i", e)) as string);
            var msgs = (JsonArray)cp["messages"]!; var toolMsg = msgs.Last()!; msgs.Remove(toolMsg);
            var call = ((JsonObject)msgs.Last()!["tool_calls"]![0]!);
            cp["pending"] = new JsonArray(new JsonObject { ["id"] = call["id"]!.ToString(), ["fn"] = "organizations__create", ["args"] = "{\"name\":\"Once\"}", ["key"] = $"{e}:0:0", ["state"] = "started" });
            Institution.Core.Storage.Db.Exec(c, tx, "UPDATE executions SET checkpoint=$c, state='running' WHERE id=$i", ("$c", J.S(cp)), ("$i", e));
            Institution.Core.Storage.Db.Exec(c, tx, "UPDATE jobs SET state='leased', lease_owner='dead', lease_until='2000-01-01T00:00:00.000Z' WHERE json_extract(payload,'$.execution_id')=$i", ("$i", e));
            return 0;
        });
        t.Model.Then(Text("done"));
        await t.Drain();
        Assert.Single((JsonArray)t.Do("organizations.list", new())!); // idempotency key prevented a duplicate
        Assert.Equal("completed", t.Exec(e)["state"]!.ToString());
        Assert.Contains(((JsonArray)t.Exec(e)["log"]!), l => l!["kind"]!.ToString() == "recovered");
    }

    [Fact] // MAI-R03: a built-in external effect cut between effect and record is marked indeterminate, never re-run
    public async Task Crash_after_builtin_external_effect_is_not_repeated_on_resume()
    {
        using var t = new Inst();
        var ag = t.Agent("W", null, "files.*");
        var a = t.As(ag);
        var e = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "x" })!["execution_id"]!.ToString();
        t.Model.Then(Calls_(("files.write", new JsonObject { ["path"] = "nota.txt", ["content"] = "v1" })));
        var w = new Worker(t.P, "wrk_r03"); var lease = w.TryClaim()!;
        await new AgentRunner(t.P).RunStepAsync(lease, default);
        Assert.Equal("v1", t.Do("files.read", new() { ["path"] = "nota.txt" }, a)!["content"]!.ToString());
        // Emulate the crash window: the write happened, the result was never recorded.
        RewindToolToStarted(t, e, "files__write", "{\"path\":\"nota.txt\",\"content\":\"v1\"}");
        // Someone changes the file in the meantime: a silent repeat would overwrite it back to "v1".
        t.Do("files.write", new() { ["path"] = "nota.txt", ["content"] = "editado depois" }, a);
        t.Model.Then(Text("done"));
        await t.Drain();
        Assert.Equal("editado depois", t.Do("files.read", new() { ["path"] = "nota.txt" }, a)!["content"]!.ToString());
        AssertIndeterminateReported(t, e, "files.write");
        // Boundary (D-05-03, owner decision pending): the run is not paused for a decision; it completes after reporting.
        Assert.Equal("completed", t.Exec(e)["state"]!.ToString());
    }

    [Fact] // MAI-R03: exec.run (bwrap) cut between effect and record is not repeated
    public async Task Crash_after_exec_run_is_not_repeated_on_resume()
    {
        Assert.SkipUnless(Sandbox.Detect().Mode == "bwrap", "bubblewrap not available on this host");
        using var t = new Inst();
        var ag = t.Agent("Shell", null, "exec.run", "files.*");
        t.Grant(ag, "exec.run", "instance");
        var a = t.As(ag);
        var e = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "x" })!["execution_id"]!.ToString();
        var args = new JsonObject { ["argv"] = new JsonArray("sh", "-c", "echo once >> tally.txt") };
        t.Model.Then(Calls_(("exec.run", args)));
        var w = new Worker(t.P, "wrk_r03_exec"); var lease = w.TryClaim()!;
        await new AgentRunner(t.P).RunStepAsync(lease, default);
        Assert.Equal("once\n", t.Do("files.read", new() { ["path"] = "tally.txt" }, a)!["content"]!.ToString());
        RewindToolToStarted(t, e, "exec__run", args.ToJsonString());
        t.Do("files.write", new() { ["path"] = "tally.txt", ["content"] = "once\nedited\n" }, a);
        t.Model.Then(Text("done"));
        await t.Drain();
        Assert.Equal("once\nedited\n", t.Do("files.read", new() { ["path"] = "tally.txt" }, a)!["content"]!.ToString());
        AssertIndeterminateReported(t, e, "exec.run");
        Assert.Equal("completed", t.Exec(e)["state"]!.ToString());
    }

    [Fact] // MAI-R03: web.fetch against an in-process local HTTP server is received at most once
    public async Task Crash_after_web_fetch_hits_local_server_at_most_once()
    {
        using var t = new Inst();
        var hits = 0;
        using var listener = new HttpListener();
        var prefix = $"http://127.0.0.1:{FreeTcpPort()}/";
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
                var buf = System.Text.Encoding.UTF8.GetBytes("probe-body");
                ctx.Response.StatusCode = 200;
                ctx.Response.ContentType = "text/plain";
                await ctx.Response.OutputStream.WriteAsync(buf);
                ctx.Response.Close();
            }
        });
        // SSRF refuses loopback URLs; the handler forwards a public URL to the local listener.
        t.P.HttpHandlerFactory = () => new LocalForwardHandler(prefix);
        var ag = t.Agent("Net", null, "web.*");
        t.Grant(ag, "web.fetch", "instance");
        var e = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "x" })!["execution_id"]!.ToString();
        var fetchArgs = new JsonObject { ["url"] = "https://example.com/r03-probe" };
        t.Model.Then(Calls_(("web.fetch", fetchArgs)));
        var w = new Worker(t.P, "wrk_r03_web"); var lease = w.TryClaim()!;
        await new AgentRunner(t.P).RunStepAsync(lease, default);
        Assert.Equal(1, Volatile.Read(ref hits));
        RewindToolToStarted(t, e, "web__fetch", fetchArgs.ToJsonString());
        t.Model.Then(Text("done"));
        await t.Drain();
        Assert.Equal(1, Volatile.Read(ref hits));
        AssertIndeterminateReported(t, e, "web.fetch");
        Assert.Equal("completed", t.Exec(e)["state"]!.ToString());
        listener.Stop();
        try { await serve; } catch { /* listener closed */ }
    }

    private static void RewindToolToStarted(Inst t, string executionId, string fn, string argsJson)
    {
        t.P.Db.Write((c, tx) =>
        {
            var cp = J.O(Institution.Core.Storage.Db.Scalar(c, tx, "SELECT checkpoint FROM executions WHERE id=$i", ("$i", executionId)) as string);
            var msgs = (JsonArray)cp["messages"]!; var toolMsg = msgs.Last()!; msgs.Remove(toolMsg);
            var call = ((JsonObject)msgs.Last()!["tool_calls"]![0]!);
            cp["pending"] = new JsonArray(new JsonObject { ["id"] = call["id"]!.ToString(), ["fn"] = fn, ["args"] = argsJson, ["key"] = $"{executionId}:0:0", ["state"] = "started" });
            Institution.Core.Storage.Db.Exec(c, tx, "UPDATE executions SET checkpoint=$c, state='running' WHERE id=$i", ("$c", J.S(cp)), ("$i", executionId));
            Institution.Core.Storage.Db.Exec(c, tx, "UPDATE jobs SET state='leased', lease_owner='dead', lease_until='2000-01-01T00:00:00.000Z' WHERE json_extract(payload,'$.execution_id')=$i", ("$i", executionId));
            return 0;
        });
    }

    private static void AssertIndeterminateReported(Inst t, string executionId, string tool)
    {
        var log = (JsonArray)t.Exec(executionId)["log"]!;
        Assert.Contains(log, l => l!["kind"]!.ToString() == "tool_result" && l["data"]?["status"]?.ToString() == "indeterminate" && l["data"]?["tool"]?.ToString() == tool);
        var events = (JsonArray)t.Do("events.list", new())!;
        Assert.Single(events, ev => ev!["type"]!.ToString() == "execution.reconcile_required" && ev["subject_id"]?.ToString() == executionId && ev["payload"]?["tool"]?.ToString() == tool);
    }

    private static int FreeTcpPort()
    {
        var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }

    private sealed class LocalForwardHandler(string localPrefix) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            using var http = new HttpClient();
            using var resp = await http.GetAsync(localPrefix, cancellationToken);
            var body = await resp.Content.ReadAsByteArrayAsync(cancellationToken);
            var copy = new HttpResponseMessage(resp.StatusCode) { Content = new ByteArrayContent(body) };
            if (resp.Content.Headers.ContentType is { } ct) copy.Content.Headers.ContentType = ct;
            return copy;
        }
    }

    [Fact] // A18: server restart keeps history and resumes queued work
    public async Task Restart_preserves_state_and_resumes()
    {
        var t = new Inst();
        var ag = t.Agent("A");
        var e = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "hi" })!["execution_id"]!.ToString();
        t.W.Dispose();
        var p2 = new Platform(new PlatformOptions { DataDir = t.Dir }, t.Clock) { ModelAdapterFactory = _ => t.Model };
        t.Model.Then(Text("after restart"));
        using var w2 = new Worker(p2);
        await w2.DrainAsync();
        var log = (JsonObject)p2.Execute(p2.Authenticate(t.OwnerToken)!, "executions.log", new() { ["id"] = e })!;
        Assert.Equal("completed", log["state"]!.ToString());
        Directory.Delete(t.Dir, true);
    }
}

public class OperationsTests
{
    [Fact]
    public void Data_directory_is_owner_only()
    {
        if (OperatingSystem.IsWindows()) return;
        using var t = new Inst();
        Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute, File.GetUnixFileMode(t.Dir));
    }

    [Fact] // A20
    public void Backup_restore_into_new_instance_preserves_ids_hashes_and_excludes_secrets()
    {
        using var t = new Inst();
        t.P.Secrets.Set("openrouter", "sk-or-very-secret");
        var o = t.Org("Holding"); var ag = t.Agent("A", o);
        var conv = t.Id("conversations.create", new() { ["title"] = "c", ["participants"] = new JsonArray(ag) });
        t.P.Execute(t.Owner, "agents.update", new() { ["id"] = ag, ["activation"] = new JsonObject { ["on_message"] = false } });
        t.Do("messages.send", new() { ["conversation_id"] = conv, ["body"] = "olá" });
        var art = t.Do("artifacts.create", new() { ["name"] = "a.txt", ["content"] = "conteúdo", ["organization_id"] = o })!;
        var file = t.P.ExportBackup("senha-forte");
        var bytes = File.ReadAllBytes(file);
        Assert.DoesNotContain("sk-or-very-secret", System.Text.Encoding.UTF8.GetString(bytes));
        var target = Path.Combine(Directory.CreateTempSubdirectory().FullName, "restored");
        Assert.Throws<DomainException>(() => Platform.Restore(file, target, "errada"));
        if (Directory.Exists(target)) Directory.Delete(target, true);
        var res = Platform.Restore(file, target, "senha-forte");
        Assert.True(res["dispatch_paused"]!.GetValue<bool>());
        var p2 = new Platform(new PlatformOptions { DataDir = target });
        Assert.False(File.Exists(Path.Combine(target, "secrets.json")));
        var owner2 = p2.Authenticate(t.OwnerToken)!; // identities and tokens survive
        Assert.Equal(o, p2.Execute(owner2, "organizations.get", new() { ["id"] = o })!["id"]!.ToString());
        Assert.True(p2.Execute(owner2, "artifacts.read", new() { ["id"] = art["id"]!.ToString() })!["hash_verified"]!.GetValue<bool>());
        Assert.Equal("olá", ((JsonArray)p2.Execute(owner2, "messages.list", new() { ["conversation_id"] = conv })!["items"]!)[0]!["body"]!.ToString());
        Assert.Equal("true", p2.Setting("dispatch.paused"));
        Assert.Throws<DomainException>(() => Platform.Restore(file, target, "senha-forte")); // never over a non-empty instance
        // Single scheduler per data dir
        using var w1 = new Worker(p2); w1.AcquireSingleton();
        using var w2 = new Worker(p2); Assert.Throws<InvalidOperationException>(() => w2.AcquireSingleton());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void Failed_restore_never_leaves_a_partial_target_that_blocks_retry(bool initiallyEmpty, bool trailingSeparator)
    {
        using var t = new Inst();
        var backup = t.P.ExportBackup(null);
        var root = Path.Combine(t.Dir, "restore-failure");
        var unpacked = Path.Combine(root, "unpacked");
        Directory.CreateDirectory(unpacked);
        using (var input = File.OpenRead(backup))
        using (var gzip = new GZipStream(input, CompressionMode.Decompress))
            TarFile.ExtractToDirectory(gzip, unpacked, overwriteFiles: false);

        var database = Path.Combine(unpacked, "db", "institution.db");
        File.WriteAllText(database, "not a sqlite database");
        var manifestPath = Path.Combine(unpacked, "manifest.json");
        var manifest = JsonNode.Parse(File.ReadAllText(manifestPath))!.AsObject();
        var databaseEntry = manifest["files"]!.AsArray().Single(file =>
            file!["path"]!.ToString() == "db/institution.db")!.AsObject();
        databaseEntry["sha256"] = Ids.Sha256(File.ReadAllBytes(database));
        databaseEntry["size"] = new FileInfo(database).Length;
        File.WriteAllText(manifestPath, manifest.ToJsonString());

        var corrupt = Path.Combine(root, "corrupt.tar.gz");
        using (var output = File.Create(corrupt))
        using (var gzip = new GZipStream(output, CompressionLevel.NoCompression))
            TarFile.CreateFromDirectory(unpacked, gzip, includeBaseDirectory: false);

        var target = Path.Combine(root, "restored");
        if (trailingSeparator) target += Path.DirectorySeparatorChar;
        if (initiallyEmpty) Directory.CreateDirectory(target);
        var failure = Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => Platform.Restore(corrupt, target, null));
        Assert.Equal(26, failure.SqliteErrorCode); // SQLITE_NOTADB: the manifest matched, SQLite rejected the file.
        Assert.Equal(initiallyEmpty, Directory.Exists(target));
        if (initiallyEmpty) Assert.Empty(Directory.EnumerateFileSystemEntries(target));
        Assert.Empty(Directory.EnumerateDirectories(root, ".restored.restore-*"));

        // Retry at the same path without cleaning or recreating it.
        var receipt = Platform.Restore(backup, target, null);
        Assert.True(receipt["restored"]!.GetValue<bool>());
        var restoredDb = Path.Combine(target, "institution.db");
        Assert.True(File.Exists(restoredDb));
        var restored = new Platform(new PlatformOptions { DataDir = target });
        Assert.Equal(t.P.Setting("instance.id"), restored.Setting("instance.id"));
        Assert.Equal(t.Owner.PrincipalId, restored.Authenticate(t.OwnerToken)?.PrincipalId);
        Assert.Equal("true", restored.Setting("dispatch.paused"));

        var marker = Path.Combine(target, "keep.txt");
        File.WriteAllText(marker, "keep");
        var before = File.ReadAllBytes(restoredDb);
        Ex.Throws(() => Platform.Restore(backup, target, null), "target_not_empty");
        Assert.Equal("keep", File.ReadAllText(marker));
        Assert.Equal(before, File.ReadAllBytes(restoredDb));
    }

    [Fact] // A24
    public void Mission_handoff_package_round_trip_with_provenance()
    {
        using var t = new Inst();
        var o = t.Org("Eng");
        var m = t.Id("missions.create", new() { ["title"] = "Implementar parser", ["organization_id"] = o, ["acceptance"] = "testes passam" });
        t.Do("artifacts.create", new() { ["name"] = "spec.md", ["content"] = "# Spec", ["mission_id"] = m });
        var file = Path.Combine(t.P.HandoffDir, t.Do("missions.export_package", new() { ["id"] = m })!["file"]!.ToString());
        string pid;
        using (var z = ZipFile.OpenRead(file))
        {
            Assert.NotNull(z.GetEntry("MISSION.md")); Assert.NotNull(z.GetEntry("context/spec.md"));
            pid = JsonNode.Parse(new StreamReader(z.GetEntry("mission.json")!.Open()).ReadToEnd())!["package_id"]!.ToString();
        }
        var ms = new MemoryStream();
        using (var z = new ZipArchive(ms, ZipArchiveMode.Create, true))
        {
            using (var w = new StreamWriter(z.CreateEntry("result.json").Open())) w.Write(new JsonObject { ["package_id"] = pid, ["mission_id"] = m, ["summary"] = "parser feito" }.ToJsonString());
            using (var w = new StreamWriter(z.CreateEntry("outputs/parser.py").Open())) w.Write("def parse(): pass\n");
        }
        ms.Position = 0;
        var r = t.P.ImportHandoffResult(t.Owner, ms, "claude-code");
        Assert.Equal("review", r["state"]!.ToString());
        var arts = (JsonArray)t.Do("artifacts.list", new() { ["mission_id"] = m })!;
        Assert.Contains(arts, a => a!["source"]!.ToString() == $"external:claude-code:{pid}" && a["name"]!.ToString() == "parser.py");
        var forged = new MemoryStream();
        using (var z = new ZipArchive(forged, ZipArchiveMode.Create, true)) using (var w = new StreamWriter(z.CreateEntry("result.json").Open())) w.Write(new JsonObject { ["package_id"] = "hof_fake", ["mission_id"] = m }.ToJsonString());
        forged.Position = 0;
        Assert.Throws<DomainException>(() => t.P.ImportHandoffResult(t.Owner, forged, "x"));
    }

    [Fact]
    public void Install_code_is_single_use_and_tokens_are_revocable()
    {
        using var t = new Inst();
        Assert.False(File.Exists(t.P.InstallCodePath));
        Ex.Throws(() => t.P.Bootstrap("aaaa-bbbb", "x", "y"), "already_installed");
        var h = t.Do("principals.create_human", new() { ["name"] = "Colaborador" })!;
        var tok = h["token"]!.ToString();
        Assert.NotNull(t.P.Authenticate(tok));
        var tokId = ((JsonArray)t.Do("tokens.list", new())!).First(x => x!["principal_id"]!.ToString() == h["id"]!.ToString())!["id"]!.ToString();
        t.Do("tokens.revoke", new() { ["token_id"] = tokId });
        Assert.Null(t.P.Authenticate(tok));
        Assert.DoesNotContain(tok, File.ReadAllText(Path.Combine(t.Dir, "institution.db"), System.Text.Encoding.Latin1));
    }
}

public class CatalogSweepTests
{
    /// <summary>Every read-only command without required inputs must answer on a populated instance (owner and agent),
    /// so a query bug (e.g. ambiguous SQL column) cannot hide behind filters the tests happen to pass.</summary>
    [Fact]
    public void Every_query_without_required_inputs_answers_on_a_populated_instance()
    {
        using var t = new Inst();
        var o = t.Org("Holding"); var ag = t.Agent("A", o);
        t.Do("missions.create", new() { ["title"] = "m", ["organization_id"] = o, ["assignee_id"] = ag });
        t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "p" });
        var agentActor = new Actor(ag, false, "agent");
        foreach (var c in t.P.Commands.Values.Where(c => c.Mode == Mode.Query && c.Schema["required"] is not JsonArray { Count: > 0 }))
        {
            try { Assert.True(t.P.Execute(t.Owner, c.Name, new JsonObject()) != null, c.Name); }
            catch (DomainException ex) { Assert.True(ex.Code is "workspace_required" or "unavailable", $"{c.Name}: {ex.Code} {ex.Message}"); }
            try { t.P.Execute(agentActor, c.Name, new JsonObject()); }
            catch (DomainException) { } // refusal is fine; a crash is not
        }
    }
}
