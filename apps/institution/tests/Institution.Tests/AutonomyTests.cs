using System.Text.Json.Nodes;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Execution;
using Institution.Core.Runtime;
using static Institution.Tests.ScriptedModel;

namespace Institution.Tests;

/// <summary>
/// Autonomy proof (docs/autonomia/): one order → scheduled wake → real code and tests in the isolated executor → review that reads the test artifacts.
/// Inference is the SIMULATED ScriptedModel; program execution (bwrap, python3 unittest) is real. Never evidence of real AI.
/// </summary>
public class AutonomyTests
{
    private static bool Bwrap => Sandbox.Detect().Mode == "bwrap";

    [Fact] // G1: a program that was running when the service died is not run again blindly
    public async Task Exec_run_interrupted_by_restart_is_not_repeated()
    {
        Assert.SkipUnless(Bwrap, "bubblewrap not available on this host");
        using var t = new Inst();
        var ag = t.Agent("Dev", null, "exec.run", "files.*");
        t.Grant(ag, "exec.run", "instance");
        var e = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "x" })!["execution_id"]!.ToString();
        var argv = new JsonArray("sh", "-c", "echo linha >> registro.txt");
        t.Model.Then(Calls_(("exec.run", new JsonObject { ["argv"] = argv })));
        var w = new Worker(t.P, "wrk_c"); var lease = w.TryClaim()!;
        await new AgentRunner(t.P).RunStepAsync(lease, default); // the program ran once (registro.txt has 1 line)
        // Emulate the crash window: the result was never recorded, the call is still "started".
        t.P.Db.Write((c, tx) =>
        {
            var cp = J.O(Institution.Core.Storage.Db.Scalar(c, tx, "SELECT checkpoint FROM executions WHERE id=$i", ("$i", e)) as string);
            var msgs = (JsonArray)cp["messages"]!; msgs.Remove(msgs.Last()!);
            var call = (JsonObject)msgs.Last()!["tool_calls"]![0]!;
            cp["pending"] = new JsonArray(new JsonObject { ["id"] = call["id"]!.ToString(), ["fn"] = "exec__run", ["args"] = new JsonObject { ["argv"] = argv.DeepClone() }.ToJsonString(), ["key"] = $"{e}:9:0", ["state"] = "started" });
            Institution.Core.Storage.Db.Exec(c, tx, "UPDATE executions SET checkpoint=$c, state='running' WHERE id=$i", ("$c", J.S(cp)), ("$i", e));
            Institution.Core.Storage.Db.Exec(c, tx, "UPDATE jobs SET state='leased', lease_owner='dead', lease_until='2000-01-01T00:00:00.000Z' WHERE json_extract(payload,'$.execution_id')=$i", ("$i", e));
            return 0;
        });
        JsonArray? seen = null;
        t.Model.Then(m => { seen = (JsonArray)m.DeepClone(); return Text("vou conferir o arquivo antes de repetir"); });
        await t.Drain();
        var content = t.Do("files.read", new() { ["path"] = "registro.txt" }, t.As(ag))!["content"]!.ToString();
        Assert.Equal("linha\n", content); // not appended twice
        var toolMsg = seen!.Last(m => m?["role"]?.ToString() == "tool")!["content"]!.ToString();
        Assert.Contains("interrupted", toolMsg);
        Assert.Equal("completed", t.Exec(e)["state"]!.ToString());
    }

    [Fact] // G2: a designated reviewer (an agent) receives the delivery in review and decides using the test artifacts
    public async Task Designated_agent_reviewer_gets_the_delivery_and_can_decide()
    {
        using var t = new Inst();
        var dev = t.Agent("Dev", null, "missions.*", "artifacts.*");
        var rev = t.Agent("Revisora", null, "missions.*", "artifacts.*");
        t.Grant(rev, "missions.review", "instance"); t.Grant(rev, "artifacts.read", "instance"); t.Grant(dev, "artifacts.create", "instance");
        var mid = t.Id("missions.create", new() { ["title"] = "Calculadora", ["assignee_id"] = dev, ["reviewer_id"] = rev, ["requires_evidence"] = true });
        var art = t.Do("artifacts.create", new() { ["name"] = "relatorio-testes.txt", ["content"] = "Ran 2 tests\n\nOK", ["mission_id"] = mid }, t.As(dev))!["id"]!.ToString();
        await t.Drain(); // dev's assignment run (simulated reply)
        t.Do("missions.submit", new() { ["id"] = mid, ["result"] = "Pronto", ["evidence"] = new JsonArray(art) }, t.As(dev));
        var m = (JsonObject)t.Do("missions.get", new() { ["id"] = mid })!;
        Assert.Equal("review", m["state"]!.ToString());
        Assert.Equal("Revisora", m["reviewer_name"]!.ToString());
        // The reviewer is woken and reviews with the artifact.
        t.Model.Then(Calls_(("artifacts.read", new JsonObject { ["id"] = art })));
        t.Model.Then(msgs => LastToolResult(msgs).ToJsonString().Contains("OK")
            ? Calls_(("missions.review", new JsonObject { ["id"] = mid, ["decision"] = "accept", ["feedback"] = "Testes passaram (relatorio-testes.txt)." }))
            : Calls_(("missions.review", new JsonObject { ["id"] = mid, ["decision"] = "reject", ["feedback"] = "Sem prova." })));
        t.Model.Then(Text("revisado"));
        await t.Drain();
        var runs = (JsonArray)((JsonObject)t.Do("missions.get", new() { ["id"] = mid })!)["executions"]!;
        var log = string.Join("\n", runs.Select(r => t.Exec(r!["id"]!.ToString()).ToJsonString()));
        Assert.True(((JsonObject)t.Do("missions.get", new() { ["id"] = mid })!)["state"]!.ToString() == "done", log);
        // The assignee still cannot review its own delivery, even if named reviewer.
        var m2 = t.Id("missions.create", new() { ["title"] = "x", ["assignee_id"] = dev, ["reviewer_id"] = dev });
        Ex.Throws(() => t.Do("missions.submit", new() { ["id"] = m2, ["result"] = "r" }, t.As(dev)), "invalid_reviewer");
    }

    [Fact] // Being named reviewer is not authority: without a review grant the decision is refused
    public void Reviewer_designation_does_not_grant_authority()
    {
        using var t = new Inst();
        var dev = t.Agent("Dev", null, "missions.*");
        var rev = t.Agent("SemPermissao", null, "missions.*");
        var mid = t.Id("missions.create", new() { ["title"] = "x", ["assignee_id"] = dev, ["reviewer_id"] = rev });
        t.Do("missions.submit", new() { ["id"] = mid, ["result"] = "r" }, t.As(dev));
        Ex.Throws(() => t.Do("missions.review", new() { ["id"] = mid, ["decision"] = "accept" }, t.As(rev)), "forbidden");
    }

    [Fact] // G3: an interval trigger does not start a second run while the previous one of the same trigger is unfinished (overlap: skip)
    public async Task Interval_trigger_skips_while_previous_run_is_unfinished()
    {
        using var t = new Inst();
        var ag = t.Agent("A", null, "missions.*");
        t.Do("triggers.create", new() { ["agent_id"] = ag, ["kind"] = "interval", ["spec"] = "60", ["prompt"] = "trabalhe" });
        t.Clock.Advance(TimeSpan.FromSeconds(61));
        t.W.Tick();
        var first = ((JsonArray)t.Do("executions.list", new() { ["agent_id"] = ag })!).Single()!["id"]!.ToString();
        // The first run is still unfinished (e.g. waiting for approval or mid-step) when the next firing is due.
        t.P.Db.Write((c, tx) => { Institution.Core.Storage.Db.Exec(c, tx, "UPDATE executions SET state='waiting', wait_reason='approval: x' WHERE id=$i", ("$i", first)); return 0; });
        t.Clock.Advance(TimeSpan.FromSeconds(61));
        t.W.Tick();
        Assert.Single((JsonArray)t.Do("executions.list", new() { ["agent_id"] = ag })!);
        // Once it finishes, the next firing runs again.
        t.P.Db.Write((c, tx) => { Institution.Core.Storage.Db.Exec(c, tx, "UPDATE executions SET state='completed' WHERE id=$i", ("$i", first)); return 0; });
        t.Clock.Advance(TimeSpan.FromSeconds(61));
        t.W.Tick();
        Assert.Equal(2, ((JsonArray)t.Do("executions.list", new() { ["agent_id"] = ag })!).Count);
        await Task.CompletedTask;
    }

    [Fact] // G4: a helper created by an agent without a provider would wait forever ("no_provider"); it shares its creator's model
    public void Helper_agent_created_by_agent_shares_creator_provider()
    {
        using var t = new Inst();
        var mai = t.Agent("Mai", null, "agents.create");
        t.Grant(mai, "agents.create", "instance");
        var rev = t.Do("agents.create", new() { ["name"] = "Revisora", ["tools"] = new JsonArray("missions.*") }, t.As(mai))!["id"]!.ToString();
        var g = (JsonObject)t.Do("agents.get", new() { ["id"] = rev })!;
        Assert.Equal(t.ProviderId, g["provider_id"]!.ToString());
        Assert.Empty((JsonArray)g["grants"]!); // shares the model, not authority
    }

    [Fact] // Blender proof: memory above 512 MB only up to the ceiling the server owner set; default unchanged
    public void Exec_memory_is_capped_by_owner_ceiling()
    {
        Assert.SkipUnless(Bwrap, "bubblewrap not available on this host");
        using var t = new Inst();
        var ag = t.Agent("Dev", null, "exec.run"); t.Grant(ag, "exec.run", "instance");
        string Limit(int? mb) { var a = new JsonObject { ["argv"] = new JsonArray("sh", "-c", "ulimit -v") }; if (mb != null) a["memory_mb"] = mb; return t.Do("exec.run", a, t.As(ag))!["stdout"]!.ToString().Trim(); }
        var old = Environment.GetEnvironmentVariable("INSTITUTION_EXEC_MAX_MEMORY_MB");
        try
        {
            Environment.SetEnvironmentVariable("INSTITUTION_EXEC_MAX_MEMORY_MB", null);
            Assert.Equal("524288", Limit(null));
            Assert.Equal("524288", Limit(4096)); // no ceiling set: request ignored
            Environment.SetEnvironmentVariable("INSTITUTION_EXEC_MAX_MEMORY_MB", "4096");
            Assert.Equal("524288", Limit(null));
            Assert.Equal("4194304", Limit(4096));
            Assert.Equal("4194304", Limit(99999));
        }
        finally { Environment.SetEnvironmentVariable("INSTITUTION_EXEC_MAX_MEMORY_MB", old); }
    }

    [Fact] // Balance protection: a model declared free that reports a charge stops the run and pauses the provider (no further calls)
    public async Task Charge_on_declared_free_provider_pauses_it()
    {
        using var t = new Inst();
        t.Do("providers.update", new() { ["id"] = t.ProviderId, ["cost_policy"] = "declared_free" });
        var ag = t.Agent("A", null, "missions.*");
        var e = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "x" })!["execution_id"]!.ToString();
        t.Model.Then(new ModelReply(Calls_(("missions.list", new JsonObject())).Message, 100, 20, 0.0005m, "tool_calls", "scripted", 1));
        t.Model.Then(Text("nunca chamado"));
        await t.Drain();
        var x = t.Exec(e);
        Assert.Equal("waiting", x["state"]!.ToString());
        Assert.StartsWith("provider_charged_while_free", x["wait_reason"]!.ToString());
        var prov = ((JsonArray)t.Do("providers.list", new())!).First(p => p!["id"]!.ToString() == t.ProviderId)!;
        Assert.Equal("disabled", prov["state"]!.ToString());
        Assert.Single(t.Model.Calls);
    }

    [Fact] // Real-AI finding (Nemotron free): tool calls written as JSON text must not end the run as "completed" with nothing done
    public async Task Tool_call_written_as_text_is_not_accepted_as_done()
    {
        using var t = new Inst();
        var ag = t.Agent("Dev", null, "files.*");
        var fake = "{\"jsonrpc\": \"2.0\", \"method\": \"files.write\", \"params\": {\"path\": \"a.py\", \"content\": \"x\"}}";
        // Nudged, then the model calls natively and finishes.
        var e = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "x" })!["execution_id"]!.ToString();
        t.Model.Then(Text(fake));
        t.Model.Then(Calls_(("files.write", new JsonObject { ["path"] = "a.py", ["content"] = "x" })));
        t.Model.Then(Text("pronto"));
        await t.Drain();
        Assert.Equal("completed", t.Exec(e)["state"]!.ToString());
        Assert.Equal("x", t.Do("files.read", new() { ["path"] = "a.py" }, t.As(ag))!["content"]!.ToString());
        // Keeps writing text: fails with the reason, never "completed".
        var e2 = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "y" })!["execution_id"]!.ToString();
        t.Model.Then(Text(fake)); t.Model.Then(Text(fake)); t.Model.Then(Text("<tool_call>files.write</tool_call>"));
        await t.Drain();
        var x = t.Exec(e2);
        Assert.Equal("failed", x["state"]!.ToString());
        Assert.StartsWith("tool_call_as_text", x["error"]!.ToString());
        // Plain prose that mentions a tool name is not a call.
        Assert.False(AgentRunner.WritesToolCallAsText("Vou usar files.write para salvar.", new JsonArray(new JsonObject { ["function"] = new JsonObject { ["name"] = "files__write" } })));
    }

    [Fact] // Real-AI finding (round 6): the model replied "Missions created ... mis_80bb..." with zero tool calls; nothing existed
    public async Task Reply_claiming_ids_that_no_tool_returned_is_not_accepted_as_done()
    {
        using var t = new Inst();
        var ag = t.Agent("Dev", null, "files.*");
        var fake = "Missões criadas: mis_80bb2c380a900781251c, revisão mis_643f4893116c724199dd.";
        var e = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "x" })!["execution_id"]!.ToString();
        t.Model.Then(Text(fake)); t.Model.Then(Text(fake)); t.Model.Then(Text(fake));
        await t.Drain();
        var x = t.Exec(e);
        Assert.Equal("failed", x["state"]!.ToString());
        Assert.StartsWith("unverified_claim", x["error"]!.ToString());
        // An id the owner gave, or that a tool returned, may be cited.
        var e2 = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "revise mis_643f4893116c724199dd" })!["execution_id"]!.ToString();
        t.Model.Then(Calls_(("files.write", new JsonObject { ["path"] = "a.py", ["content"] = "x" })));
        t.Model.Then(Text("feito para mis_643f4893116c724199dd"));
        await t.Drain();
        Assert.Equal("completed", t.Exec(e2)["state"]!.ToString());
        Assert.Empty(AgentRunner.UnseenIds("ok mis_80bb2c380a900781251c", new JsonArray(new JsonObject { ["role"] = "tool", ["content"] = "{\"id\":\"mis_80bb2c380a900781251c\"}" })));
    }

    [Fact] // Real-AI finding: any files.write over ~4 KB crashed the run ("internal"), because the audit copy was cut mid-JSON
    public async Task Large_file_write_and_invalid_arguments_do_not_crash_the_run()
    {
        using var t = new Inst();
        var ag = t.Agent("Dev", null, "files.*");
        var big = new string('a', 9000);
        var e = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "x" })!["execution_id"]!.ToString();
        t.Model.Then(Calls_(("files.write", new JsonObject { ["path"] = "grande.py", ["content"] = big })));
        // A reply cut by the output limit: arguments are not valid JSON. The model is told; nothing runs.
        t.Model.Then(new ModelReply(new JsonObject { ["role"] = "assistant", ["content"] = null, ["tool_calls"] = new JsonArray(new JsonObject { ["id"] = "c1", ["type"] = "function", ["function"] = new JsonObject { ["name"] = "files__write", ["arguments"] = "{\"path\": \"b.py\", \"content\": \"abc" } }) }, 10, 10, null, "length", "s", 1));
        JsonArray? seen = null;
        t.Model.Then(m => { seen = (JsonArray)m.DeepClone(); return Text("ok"); });
        await t.Drain();
        Assert.Equal("completed", t.Exec(e)["state"]!.ToString());
        Assert.Equal(9000, t.Do("files.read", new() { ["path"] = "grande.py" }, t.As(ag))!["content"]!.ToString().Length);
        Assert.Contains("invalid_arguments", seen!.Last(m => m?["role"]?.ToString() == "tool")!["content"]!.ToString());
        Ex.Throws(() => t.Do("files.read", new() { ["path"] = "b.py" }, t.As(ag)), "not_found");
    }

    [Fact] // Real-AI run 4: a timed wake must not start a second run while the same agent is still working (e.g. on its assigned mission)
    public void Timed_trigger_skips_while_the_agent_is_busy_with_another_activation()
    {
        using var t = new Inst();
        var ag = t.Agent("Dev", null, "missions.*");
        t.Do("triggers.create", new() { ["agent_id"] = ag, ["kind"] = "interval", ["spec"] = "60", ["prompt"] = "trabalhe" });
        t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "missão em andamento" });
        t.Clock.Advance(TimeSpan.FromSeconds(61)); t.W.Tick();
        Assert.Single((JsonArray)t.Do("executions.list", new() { ["agent_id"] = ag })!);
    }

    [Fact] // Real-AI run 4: the model repeated files.write without content for minutes. Guidance after 2, failure with reason at 5.
    public async Task Repeated_identical_failing_call_gets_guidance_then_stops()
    {
        using var t = new Inst();
        var ag = t.Agent("Dev", null, "files.*");
        var e = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "x" })!["execution_id"]!.ToString();
        JsonArray? third = null;
        for (var i = 0; i < 6; i++)
        {
            var n = i;
            t.Model.Then(m => { if (n == 3) third = (JsonArray)m.DeepClone(); return Calls_(("files.write", new JsonObject { ["path"] = "t.py" })); });
        }
        await t.Drain();
        Assert.Contains("append=true", third!.Last(m => m?["role"]?.ToString() == "tool")!["content"]!.ToString());
        var x = t.Exec(e);
        Assert.Equal("failed", x["state"]!.ToString());
        Assert.StartsWith("stuck_repeating", x["error"]!.ToString());
        // Writing in parts works.
        var e2 = t.Do("executions.start", new() { ["agent_id"] = ag, ["prompt"] = "y" })!["execution_id"]!.ToString();
        t.Model.Then(Calls_(("files.write", new JsonObject { ["path"] = "p.py", ["content"] = "a\n" })));
        t.Model.Then(Calls_(("files.write", new JsonObject { ["path"] = "p.py", ["content"] = "b\n", ["append"] = true })));
        t.Model.Then(Text("ok"));
        await t.Drain();
        Assert.Equal("a\nb\n", t.Do("files.read", new() { ["path"] = "p.py" }, t.As(ag))!["content"]!.ToString());
    }
}
