using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Ecosystem.Sync.Server;
using static Ecosystem.Sync.Tests.CourseEndToEndTests;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// Prova D (fatia 3): um consumidor independente do contrato de jobs (IndependentJobClient, sem classe do Numa nem da Mai) contra o
/// REAL: processo do servidor da Mai (`institution serve`, SQLite, fila com lease, worker) e servidor eco-sync (Kestrel/loopback).
/// SIMULADO: o modelo — um endpoint HTTP local compatível com chat/completions que responde por roteiro. Isto é integração de bancada:
/// prova o contrato e o ciclo submissão → execução → recebimento → verificação; NÃO é prova com IA real, provedor real, credencial
/// real ou rede real (token de laboratório, loopback, sem TLS).
/// </summary>
[Collection("mai-process")]
public sealed class IndependentJobConsumerTests : IAsyncDisposable
{
    private const string MaiSyncToken = "mai-writer-token";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly string _dir = Directory.CreateTempSubdirectory("job-consumer-").FullName;
    private readonly List<IAsyncDisposable> _toDispose = [];

    public async ValueTask DisposeAsync()
    {
        foreach (var d in Enumerable.Reverse(_toDispose)) { try { await d.DisposeAsync(); } catch { } }
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private sealed class World
    {
        public required TestHost Sync; public required ScriptedProvider Model; public required MaiProcess Mai;
        public required string Org, Agent, Link, ClientToken, StrangerToken;
        public IndependentJobClient Client(string? token = null)
        {
            var http = new HttpClient { BaseAddress = Mai.BaseAddress, Timeout = TimeSpan.FromSeconds(20) };
            return new IndependentJobClient(http, token ?? ClientToken);
        }
    }

    private async Task<World> SetupAsync()
    {
        var sync = await TestHost.StartAsync(); _toDispose.Add(sync);
        sync.Tokens.Add(MaiSyncToken, "mai-writer", ("space-a", SpaceAccess.ReadWrite));
        var model = new ScriptedProvider(); _toDispose.Add(model);
        var mai = new MaiProcess(Path.Combine(_dir, "mai-data")); _toDispose.Add(mai);
        await mai.StartAsync(Ct);
        var org = await mai.Id("organizations.create", new() { ["name"] = "Casa" });
        await mai.Cmd("secrets.set", new() { ["name"] = "numa-sync-token", ["value"] = MaiSyncToken });
        await mai.Cmd("settings.set", new() { ["key"] = "runs.default_max_tokens", ["value"] = "100" });
        var provider = await mai.Id("providers.create", new() { ["name"] = "simulado", ["base_url"] = $"http://127.0.0.1:{model.Port}/v1", ["default_model"] = "scripted-1", ["cost_policy"] = "declared_free" });
        var agent = await mai.Id("agents.create", new() { ["name"] = "Escriba", ["home_org_id"] = org, ["provider_id"] = provider, ["tools"] = new JsonArray("numa.notes.write") });
        await mai.Cmd("grants.create", new() { ["subject_id"] = agent, ["action"] = "numa.notes.write", ["scope"] = "org:" + org, ["requires_approval"] = false });
        var link = await mai.Id("numa.links.create", new() { ["organization_id"] = org, ["base_url"] = sync.BaseAddress.ToString(), ["space"] = "space-a", ["secret_ref"] = "numa-sync-token" });
        // the consumer's own principal: it may submit and read jobs of this organization and nothing else
        var client = await mai.Cmd("principals.create_human", new() { ["name"] = "Consumidor independente" });
        foreach (var action in new[] { "numa.jobs.submit", "numa.jobs.read" })
            await mai.Cmd("grants.create", new() { ["subject_id"] = client["id"]!.ToString(), ["action"] = action, ["scope"] = "org:" + org });
        var stranger = await mai.Cmd("principals.create_human", new() { ["name"] = "Sem concessão" });
        return new World { Sync = sync, Model = model, Mai = mai, Org = org, Agent = agent, Link = link, ClientToken = client["token"]!.ToString(), StrangerToken = stranger["token"]!.ToString() };
    }

    private static async Task<JsonObject> WaitAsync(IndependentJobClient c, string id, Func<JsonObject, bool> done, int seconds = 60)
    {
        var until = DateTime.UtcNow.AddSeconds(seconds); JsonObject? last = null;
        while (DateTime.UtcNow < until)
        {
            last = await c.GetAsync(id, Ct);
            if (done(last)) return last;
            await Task.Delay(300, Ct);
        }
        throw new TimeoutException("job não chegou ao estado esperado; último: " + last?["state"] + " " + last?["error"]);
    }

    private static readonly string[] Paths = ["Mai/Consumidor/Um.md", "Mai/Consumidor/Dois.md", "Mai/Consumidor/Tres.md"];
    private static string Body(int i) => $"# Nota {i + 1}\n\n> SIMULADO: texto de um modelo roteirizado, não de IA real.\n";
    private static string Sha(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();

    private static async Task<Dictionary<string, JsonObject>> CurrentNotes(TestHost host)
    {
        var (_, page) = await W.Pull(host.Http, TestHost.TokenA, "space-a", "?limit=500&type=numa.note");
        return page!["deltas"]!.AsArray().GroupBy(d => (string)d!["recordId"]!).Select(g => g.Last()!.AsObject())
            .Where(d => !(bool)d["deleted"]!).ToDictionary(d => (string)d["key"]!, d => d);
    }

    [Fact]
    public async Task SubmitRunReceiveAndVerify_AnArtifactSetThroughTheRealServicesWithAScriptedModel()
    {
        var w = await SetupAsync();
        w.Model.Reply = n => n < 3 ? ScriptedProvider.Write_(w.Link, Paths[n], Body(n)) : ScriptedProvider.Text("Escrevi as três notas.");
        var c = w.Client();

        var submitted = await c.SubmitAsync(w.Link, w.Agent, "consumidor-1", "Escreva três notas de teste", Paths, Ct);
        Assert.Equal(IndependentJobClient.Contract, (string)submitted["contract"]!);
        var id = (string)submitted["id"]!;
        Assert.Contains((string)submitted["state"]!, new[] { "queued", "running" });

        var done = await WaitAsync(c, id, j => (string)j["state"]! is "done" or "failed");
        Assert.Equal("done", (string)done["state"]!);
        Assert.Empty(done["missing_artifacts"]!.AsArray());
        var artifacts = done["artifacts"]!.AsArray().Select(a => a!.AsObject()).ToList();
        Assert.Equal(Paths.Order(), artifacts.Where(a => (string)a["outcome"]! == "written").Select(a => (string)a["path"]!).Order());

        // received and verified by the consumer on its own: what the shared space holds is what the job reported, byte for byte
        var held = await CurrentNotes(w.Sync);
        Assert.Equal(Paths.Order(), held.Keys.Order());
        for (var i = 0; i < Paths.Length; i++)
        {
            Assert.Equal(Body(i), (string)held[Paths[i]]["body"]!);
            var reported = artifacts.Single(a => (string)a["path"]! == Paths[i]);
            Assert.Equal(Sha(Body(i)), (string)reported["content_sha256"]!);
        }
        Assert.Equal(4, w.Model.Requests);                       // three tool calls and the closing text: the simulated endpoint was the only "model"
    }

    [Fact]
    public async Task AModelThatClaimsSuccessWithoutWritingAnything_IsNotReportedAsDone()
    {
        var w = await SetupAsync();
        w.Model.Reply = _ => ScriptedProvider.Text("Pronto, escrevi tudo.");
        var c = w.Client();
        var id = (string)(await c.SubmitAsync(w.Link, w.Agent, "sem-escrever", "Escreva", Paths, Ct))["id"]!;
        var j = await WaitAsync(c, id, j => (string)j["state"]! is "done" or "failed");
        Assert.Equal("failed", (string)j["state"]!);
        Assert.StartsWith("artifacts_unconfirmed", (string)j["error"]!);
        Assert.Equal(Paths.Order(), j["missing_artifacts"]!.AsArray().Select(p => (string)p!).Order());
        Assert.Empty(await CurrentNotes(w.Sync));
    }

    [Fact]
    public async Task AJobWithNoDeclaredSetThatWritesNothing_IsNotReportedAsDone()
    {
        var w = await SetupAsync();
        w.Model.Reply = _ => ScriptedProvider.Text("Pronto, escrevi tudo.");
        var c = w.Client();
        var id = (string)(await c.SubmitAsync(w.Link, w.Agent, "sem-conjunto", "Escreva", null, Ct))["id"]!;   // expected_paths omitted: the contract allows it
        var j = await WaitAsync(c, id, j => (string)j["state"]! is "done" or "failed");
        Assert.Equal("failed", (string)j["state"]!);
        Assert.StartsWith("artifacts_unconfirmed", (string)j["error"]!);
        Assert.Empty(j["artifacts"]!.AsArray());
        Assert.Empty(await CurrentNotes(w.Sync));
    }

    [Fact]
    public async Task ResubmittingTheSameKeyIsTheSameJob_AndTheModelRunsOnce()
    {
        var w = await SetupAsync();
        w.Model.Reply = n => n < 1 ? ScriptedProvider.Write_(w.Link, Paths[0], Body(0)) : ScriptedProvider.Text("ok");
        var c = w.Client();
        var first = await c.SubmitAsync(w.Link, w.Agent, "mesma-chave", "Escreva uma nota", Paths[..1], Ct);
        var again = await c.SubmitAsync(w.Link, w.Agent, "mesma-chave", "Escreva uma nota", Paths[..1], Ct);
        Assert.Equal((string)first["id"]!, (string)again["id"]!);
        Assert.True((bool)again["duplicate"]!);
        await WaitAsync(c, (string)first["id"]!, j => (string)j["state"]! == "done");
        Assert.Equal(2, w.Model.Requests);
        var e = await Assert.ThrowsAsync<IndependentJobClient.Failure>(() => c.SubmitAsync(w.Link, w.Agent, "mesma-chave", "Outra coisa", Paths[..1], Ct));
        Assert.Equal("idempotency_conflict", e.Code);
    }

    [Fact]
    public async Task TheConsumersGrantIsNarrow_ItCannotWriteNotesNorManageAgentsNorReadWithoutAGrant()
    {
        var w = await SetupAsync();
        var c = w.Client();
        var write = await Assert.ThrowsAsync<IndependentJobClient.Failure>(() => c.CommandAsync("numa.notes.write", new() { ["link_id"] = w.Link, ["path"] = Paths[0], ["body"] = "x" }, Ct));
        Assert.Equal("forbidden", write.Code);
        var agents = await Assert.ThrowsAsync<IndependentJobClient.Failure>(() => c.CommandAsync("agents.create", new() { ["name"] = "intruso", ["home_org_id"] = w.Org }, Ct));
        Assert.Equal("forbidden", agents.Code);
        Assert.Empty(await CurrentNotes(w.Sync));

        w.Model.Reply = n => n < 1 ? ScriptedProvider.Write_(w.Link, Paths[0], Body(0)) : ScriptedProvider.Text("ok");
        var id = (string)(await c.SubmitAsync(w.Link, w.Agent, "leitura", "Escreva", Paths[..1], Ct))["id"]!;
        await WaitAsync(c, id, j => (string)j["state"]! == "done");
        var stranger = w.Client(w.StrangerToken);
        var read = await Assert.ThrowsAsync<IndependentJobClient.Failure>(() => stranger.GetAsync(id, Ct));
        Assert.Equal("forbidden", read.Code);
        var noToken = await Assert.ThrowsAsync<IndependentJobClient.Failure>(() => w.Client("token-inexistente").GetAsync(id, Ct));
        Assert.Equal("unauthenticated", noToken.Code);
    }

    [Fact]
    public void TheIndependentClientReferencesOnlyTheFrameworkInCode()
    {
        var code = File.ReadAllLines(Path.Combine(CourseEndToEndTests.Repo(), "tests", "eco-sync-mai-numa", "IndependentJobClient.cs"))
            .Where(l => !l.TrimStart().StartsWith("///")).ToList();
        Assert.All(code.Where(l => System.Text.RegularExpressions.Regex.IsMatch(l.Trim(), @"^using [A-Za-z0-9_.]+;$")), l => Assert.StartsWith("using System", l.TrimStart()));
        foreach (var banned in new[] { "Urbe", "Institution", "Ecosystem.Sync.Server", "NoteSync", "HttpMaiClient" })
            Assert.DoesNotContain(code, l => l.Contains(banned));
    }
}
