using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Institution.Core;
using Institution.Core.Application;
using Institution.Core.Runtime;

namespace Institution.Tests;

/// <summary>
/// The test company of deploy/equipe-de-teste/equipe.json, applied exactly as the deploy script applies it.
/// The model here is SIMULATED (role-scripted) and the web is a fake handler: this proves the orchestration,
/// permissions, persistence and evidence trail — never the quality of real AI (that needs the real provider run).
/// </summary>
public class TeamProofTests
{
    private static string Root([System.Runtime.CompilerServices.CallerFilePath] string f = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(f)!, "../.."));
    internal static JsonObject Team() => (JsonObject)JsonNode.Parse(File.ReadAllText(Path.Combine(Root(), "deploy/equipe-de-teste/equipe.json")))!;

    /// <summary>Same substitution rule as aplicar-equipe.sh: ${name} → variable or id captured with "como".</summary>
    internal static Dictionary<string, string> Apply(Platform p, Actor owner, JsonObject team)
    {
        var vars = ((JsonObject)team["variaveis"]!).ToDictionary(k => k.Key, v => v.Value!.ToString());
        foreach (var step in (JsonArray)team["passos"]!)
        {
            var json = Regex.Replace(step!["params"]!.ToJsonString(), @"\$\{(\w+)\}", m => vars.TryGetValue(m.Groups[1].Value, out var v) ? v : throw new InvalidOperationException("unknown var " + m.Value));
            var r = p.Execute(owner, step["comando"]!.ToString(), (JsonObject)JsonNode.Parse(json)!);
            if (step["como"]?.ToString() is string name) vars[name] = r!["id"]!.ToString();
        }
        return vars;
    }

    [Fact]
    public void Team_definition_is_least_privilege_and_read_only()
    {
        var team = Team();
        var text = team.ToJsonString();
        Assert.DoesNotContain("gsk_", text); // never a key in the definition
        foreach (var step in (JsonArray)team["passos"]!)
        {
            var action = step!["params"]?["action"]?.ToString();
            if (action != null) Assert.DoesNotMatch(@"^\*$|files\.write|exec\.|tools\.(register|activate)|grants\.|secrets\.|providers\.", action);
            if (step["comando"]!.ToString() == "agents.create")
                foreach (var tool in (JsonArray)step["params"]!["tools"]!)
                    Assert.Matches(@"^(web\.fetch|artifacts\.(create|read)|missions\.(create|get|submit))$", tool!.ToString());
        }
        Assert.Equal("declared_free", ((JsonArray)team["passos"]!)[0]!["params"]!["cost_policy"]!.ToString());
    }

    [Fact]
    public async Task One_owner_order_is_distributed_researched_reviewed_and_reported_by_the_team_across_a_restart()
    {
        var t = new Inst();
        var sim = new RoleSimulation();
        t.P.ModelAdapterFactory = _ => sim;
        t.P.HttpHandlerFactory = () => new FakeWeb();
        var ids = Apply(t.P, t.Owner, Team());
        t.Do("secrets.set", new() { ["name"] = "groq", ["value"] = "test-not-a-key" });

        // The single order: the owner creates one mission for the Coordination and assigns nothing else.
        var order = (JsonObject)Team()["ordem_do_proprietario"]!;
        var root = t.Id("missions.create", new()
        {
            ["title"] = order["titulo"]!.ToString(), ["description"] = order["descricao"]!.ToString(), ["acceptance"] = order["aceitacao"]!.ToString(),
            ["organization_id"] = ids["org"], ["assignee_id"] = ids[order["responsavel"]!.ToString()],
        });

        await t.Drain(6); // part of the work, then the server restarts (the phone app plays no part in execution)
        t.W.Dispose();
        var p2 = new Platform(new PlatformOptions { DataDir = t.Dir }, t.Clock) { ModelAdapterFactory = _ => sim, HttpHandlerFactory = () => new FakeWeb() };
        using (var w2 = new Worker(p2)) await w2.DrainAsync(200);
        var owner = p2.Authenticate(t.OwnerToken)!;
        JsonNode? Do(string c, JsonObject a) => p2.Execute(owner, c, a);

        var all = ((JsonArray)Do("missions.list", new() { ["organization_id"] = ids["org"], ["limit"] = 50 })!).Select(m => (JsonObject)m!).ToList();
        var children = all.Where(m => m["parent_id"]?.ToString() == root).ToList();
        Assert.Equal(5, children.Count); // 3 research + review + final report
        Assert.All(children, m => Assert.Equal(ids["coordenacao"], m["created_by"]!.ToString())); // distributed by the team, not the owner
        Assert.All(children, m => Assert.Equal("done", m["state"]!.ToString()));
        var research = children.Where(m => m["title"]!.ToString().StartsWith("Pesquisa:")).ToList();
        Assert.Equal(3, research.Count);
        Assert.Contains(research, m => m["assignee_id"]!.ToString() == ids["pesquisa_a"]);
        Assert.Contains(research, m => m["assignee_id"]!.ToString() == ids["pesquisa_b"]);
        Assert.Single(children, m => m["assignee_id"]!.ToString() == ids["revisao"]);

        // Status, per-agent history, source evidence and the final report, as the app reads them on reopening.
        var rootM = (JsonObject)Do("missions.get", new() { ["id"] = root })!;
        Assert.Equal("done", rootM["state"]!.ToString());
        var reportId = ((JsonArray)rootM["evidence"]!)[0]!.ToString();
        var report = Do("artifacts.read", new() { ["id"] = reportId })!;
        Assert.Contains("Lunet", report["content"]!.ToString());
        Assert.Contains("https://203.0.113.", report["content"]!.ToString());
        foreach (var r in research)
        {
            var ev = (JsonArray)r["evidence"]!;
            Assert.Contains(ev, e => e!.ToString().StartsWith("art_"));
            Assert.Contains(ev, e => e!.ToString().StartsWith("https://"));
        }
        foreach (var who in new[] { "coordenacao", "pesquisa_a", "pesquisa_b", "revisao" })
        {
            var runs = (JsonArray)Do("executions.list", new() { ["agent_id"] = ids[who] })!;
            Assert.NotEmpty(runs);
            Assert.All(runs, e => Assert.Equal("completed", e!["state"]!.ToString()));
        }
        // Only the owner's single mission was created by a human.
        var humanMade = all.Where(m => !m["created_by"]!.ToString().StartsWith("agt_")).ToList();
        Assert.Single(humanMade);
        // Least privilege held: researchers cannot write files or create missions.
        Ex.Throws(() => p2.Execute(p2.ActorFor(ids["pesquisa_a"]), "missions.create", new() { ["title"] = "x", ["organization_id"] = ids["org"] }), "forbidden");
        // Optional: keep the populated instance to inspect the journey in the app (data marked as simulated).
        if (Environment.GetEnvironmentVariable("INSTITUTION_KEEP_PROOF_DIR") is { Length: > 0 } keep)
        {
            p2.Execute(owner, "settings.set", new() { ["key"] = "instance.name", ["value"] = "SIMULAÇÃO roteirizada (não é IA real)" });
            Directory.CreateDirectory(keep);
            foreach (var f in Directory.GetFiles(t.Dir, "*", SearchOption.AllDirectories)) { var d = Path.Combine(keep, Path.GetRelativePath(t.Dir, f)); Directory.CreateDirectory(Path.GetDirectoryName(d)!); File.Copy(f, d, true); }
            File.WriteAllText(Path.Combine(keep, "owner-token.txt"), t.OwnerToken);
        }
        Directory.Delete(t.Dir, true);
    }

    [Fact]
    public async Task Groq_malformed_tool_call_is_retried_and_413_is_definitive()
    {
        async Task<ProviderException> Fail(HttpStatusCode code, string body)
        {
            var a = new ChatCompletionsAdapter(new HttpClient(new Canned(code, body)), "https://api.groq.com/openai/v1", "k", true);
            return await Assert.ThrowsAsync<ProviderException>(() => a.CompleteAsync("openai/gpt-oss-20b", new JsonArray(), null, 10, CancellationToken.None));
        }
        Assert.Equal(ProviderFailure.Transient, (await Fail(HttpStatusCode.BadRequest, """{"error":{"code":"tool_use_failed","message":"Failed to call a function"}}""")).Kind);
        Assert.Equal(ProviderFailure.BadRequest, (await Fail(HttpStatusCode.BadRequest, """{"error":{"code":"invalid_request_error"}}""")).Kind);
        Assert.Equal(ProviderFailure.BadRequest, (await Fail(HttpStatusCode.RequestEntityTooLarge, """{"error":{"message":"Request too large for model: tokens per minute"}}""")).Kind);
        Assert.Equal(ProviderFailure.RateLimited, (await Fail(HttpStatusCode.TooManyRequests, "{}")).Kind);
    }

    private sealed class Canned(HttpStatusCode code, string body) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(code) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
    }

    private sealed class FakeWeb : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken ct)
            => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent($"<html><body><h1>Guia {r.RequestUri!.AbsolutePath}</h1><p>Use alvos de toque de 48dp e navegação inferior.</p></body></html>", Encoding.UTF8, "text/html") });
    }

    /// <summary>SIMULATED agents: each role follows its configured procedure deterministically. Not AI.</summary>
    private sealed class RoleSimulation : IModelAdapter
    {
        public AdapterCapabilities Capabilities { get; } = new(true, false, false, null, false);

        public Task<ModelReply> CompleteAsync(string model, JsonArray messages, JsonArray? tools, int maxTokens, CancellationToken ct) => Task.FromResult(Reply(messages));

        private static ModelReply Reply(JsonArray messages)
        {
            var system = messages[0]!["content"]!.ToString();
            var user = messages[1]!["content"]!.ToString();
            var me = Regex.Match(system, @"principal id (agt_\w+)").Groups[1].Value;
            var mission = Regex.Match(user, @"Mission (mis_\w+): (.*?) \(state").Groups;
            var (mid, title) = (mission[1].Value, mission[2].Value);
            var results = messages.Where(m => m!["role"]!.ToString() == "tool").Select(m => JsonNode.Parse(m!["content"]!.ToString())).ToList();
            var step = messages.Count(m => m!["role"]!.ToString() == "assistant");
            JsonNode? R(int back) => results[^back] is JsonObject o && o.ContainsKey("ok") && o["result"] is { } inner ? inner : results[^back];

            if (system.Contains("Your identity: Coordenação"))
            {
                var org = Regex.Match(system, @"organização (org_\w+)").Groups[1].Value;
                if (!title.StartsWith("Relatório final"))
                {
                    var a = Regex.Match(system, @"Pesquisa A \((agt_\w+)\)").Groups[1].Value;
                    var b = Regex.Match(system, @"Pesquisa B \((agt_\w+)\)").Groups[1].Value;
                    var rev = Regex.Match(system, @"Revisão \((agt_\w+)\)").Groups[1].Value;
                    JsonObject Research(string name, string who, int n) => new()
                    { ["title"] = "Pesquisa: " + name, ["description"] = $"Referência: {name}. URL: https://203.0.113.{n}/guia", ["organization_id"] = org, ["parent_id"] = mid, ["requires_evidence"] = true, ["assignee_id"] = who };
                    return step switch
                    {
                        0 => Calls(("missions.create", Research("Material Design 3", a, 1)), ("missions.create", Research("Human Interface Guidelines", b, 2)), ("missions.create", Research("Fluent 2", a, 3))),
                        1 => Calls(("missions.create", new() { ["title"] = "Revisão das fontes", ["organization_id"] = org, ["parent_id"] = mid, ["assignee_id"] = rev,
                            ["depends_on"] = new JsonArray(R(3)!["id"]!.ToString(), R(2)!["id"]!.ToString(), R(1)!["id"]!.ToString()) })),
                        2 => Calls(("missions.create", new() { ["title"] = "Relatório final", ["description"] = "Missão do proprietário: " + mid, ["organization_id"] = org, ["parent_id"] = mid,
                            ["assignee_id"] = me, ["depends_on"] = new JsonArray(R(1)!["id"]!.ToString()) })),
                        _ => Text("Distribuí três pesquisas, uma revisão e o relatório final."),
                    };
                }
                var parent = Regex.Match(user, @"Missão do proprietário: (mis_\w+)").Groups[1].Value;
                return step switch
                {
                    0 => Calls(("missions.get", new() { ["id"] = mid })),
                    1 => Calls(("missions.get", new() { ["id"] = R(1)!["depends_on"]![0]!["id"]!.ToString() })),
                    2 => Calls(("artifacts.create", new() { ["name"] = "relatorio-final.md", ["mission_id"] = parent, ["media_type"] = "text/markdown",
                        ["content"] = "# Recomendação para o Lunet\n\nRevisão: " + R(1)!["result"] + "\n\nFontes: https://203.0.113.1/guia https://203.0.113.2/guia https://203.0.113.3/guia" })),
                    3 => Calls(("missions.submit", new() { ["id"] = mid, ["result"] = "Relatório escrito.", ["evidence"] = new JsonArray(R(1)!["id"]!.ToString()) }),
                               ("missions.submit", new() { ["id"] = parent, ["result"] = "Relatório final entregue.", ["evidence"] = new JsonArray(R(1)!["id"]!.ToString()) })),
                    _ => Text("Relatório entregue."),
                };
            }
            if (system.Contains("Your identity: Pesquisa"))
            {
                var url = Regex.Match(user, @"URL: (\S+)").Groups[1].Value;
                return step switch
                {
                    0 => Calls(("web.fetch", new() { ["url"] = url, ["max_chars"] = 2500, ["save"] = true })),
                    1 => Calls(("artifacts.create", new() { ["name"] = "pesquisa.md", ["mission_id"] = mid, ["content"] = $"# {title}\n\nFonte: {url}\n\n- alvos de toque de 48dp" })),
                    2 => Calls(("missions.submit", new() { ["id"] = mid, ["result"] = "Princípios extraídos de " + url, ["evidence"] = new JsonArray(R(1)!["id"]!.ToString(), url) })),
                    _ => Text("Entregue."),
                };
            }
            // Revisão
            return step switch
            {
                0 => Calls(("missions.get", new() { ["id"] = mid })),
                1 => Calls(("artifacts.create", new() { ["name"] = "revisao.md", ["mission_id"] = mid, ["content"] = "Três pesquisas: fontes confirmadas." })),
                2 => Calls(("missions.submit", new() { ["id"] = mid, ["result"] = "Fontes confirmadas nas três pesquisas.", ["evidence"] = new JsonArray(R(1)!["id"]!.ToString()) })),
                _ => Text("Revisado."),
            };
        }

        private static ModelReply Text(string s) => ScriptedModel.Text(s);
        private static ModelReply Calls(params (string tool, JsonObject args)[] c) => ScriptedModel.Calls_(c);
    }
}
