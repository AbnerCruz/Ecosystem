using System.Text.Json.Nodes;
using Ecosystem.Sync.Server;
using Urbe.Core.Mai;

namespace Ecosystem.Sync.Tests;

/// <summary>
/// Laboratório da Prova B pelo aplicativo (opt-in): sobe, em loopback e com dados de laboratório, o eco-sync real, o servidor real da Mai
/// e o modelo HTTP roteirizado (o mesmo dos testes), e fica de pé até o arquivo <c>stop</c> aparecer. Quem dirige é uma pessoa/driver X11
/// no aplicativo Urbe.Desktop: este código NÃO escreve notas, NÃO fala com o cliente do Numa e NÃO contorna a interface. Sem a variável
/// <c>ECO_PROVAB_DIR</c> o teste não faz nada. O modelo é simulado (nunca IA real); tokens são de desenvolvimento em loopback.
/// </summary>
[Collection("mai-process")]
public sealed class ProvaBHarness
{
    [Fact]
    public async Task Lab_ServicesForTheRealApp_UntilStopFile()
    {
        var dir = Environment.GetEnvironmentVariable("ECO_PROVAB_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        Directory.CreateDirectory(dir);
        var ct = TestContext.Current.CancellationToken;
        await using var sync = await TestHost.StartAsync();
        const string maiSyncToken = "mai-writer-token";
        sync.Tokens.Add(maiSyncToken, "mai-writer", ("space-a", SpaceAccess.ReadWrite));
        await using var model = new CourseEndToEndTests.ScriptedProvider();
        await using var mai = new CourseEndToEndTests.MaiProcess(Path.Combine(dir, "mai-data"));
        await mai.StartAsync(ct);
        var org = await mai.Id("organizations.create", new() { ["name"] = "Casa" });
        await mai.Cmd("secrets.set", new() { ["name"] = "numa-sync-token", ["value"] = maiSyncToken });
        await mai.Cmd("settings.set", new() { ["key"] = "runs.default_max_tokens", ["value"] = "100" });
        var priced = Environment.GetEnvironmentVariable("ECO_PROVAB_PRICED") == "1";
        var provider = await mai.Id("providers.create", new() { ["name"] = "simulado", ["base_url"] = $"http://127.0.0.1:{model.Port}/v1", ["default_model"] = "scripted-1", ["cost_policy"] = "declared_free" });
        if (priced) provider = await mai.Id("providers.create", new() { ["name"] = "simulado-pago", ["base_url"] = $"http://127.0.0.1:{model.Port}/v1", ["default_model"] = "scripted-1", ["cost_policy"] = "priced", ["currency"] = "USD", ["price_in_per_mtok"] = "10", ["price_out_per_mtok"] = "20" });   // simulated prices only: the model is the scripted one, nothing is billed
        var agent = await mai.Id("agents.create", new() { ["name"] = "Escriba", ["home_org_id"] = org, ["provider_id"] = provider, ["tools"] = new JsonArray("numa.notes.write") });
        await mai.Cmd("grants.create", new() { ["subject_id"] = agent, ["action"] = "numa.notes.write", ["scope"] = "org:" + org, ["requires_approval"] = Environment.GetEnvironmentVariable("ECO_PROVAB_APPROVAL") == "1" });
        var link = await mai.Id("numa.links.create", new() { ["organization_id"] = org, ["base_url"] = sync.BaseAddress.ToString(), ["space"] = "space-a", ["secret_ref"] = "numa-sync-token" });

        // the model writes one note per topic of the course the person asked for. The course is read at every call from lab/course.json
        // ({"subject":..., "topics":[...]}; the same text the person types in the form), default: the first scenario (4 topics).
        string[] Paths()
        {
            var f = Path.Combine(dir, "course.json");
            var (subject, topics) = File.Exists(f) && JsonNode.Parse(File.ReadAllText(f)) is JsonObject o
                ? (o["subject"]!.ToString(), o["topics"]!.AsArray().Select(t => t!.ToString()).ToArray())
                : ("Fotossíntese", new[] { "A luz", "Cloroplastos", "As duas etapas", "Revisão" });
            return new MaiCourseRequest(subject, "Iniciante", topics, null, null, "lab").ExpectedPaths("Mai/").ToArray();
        }
        string Body(string path, int i) => $"# {Path.GetFileNameWithoutExtension(path)}\n\n> SIMULADO: texto de um modelo roteirizado nos testes, não de IA real.\n\nConteúdo da aula {i + 1}.\n";
        model.Reply = n => { var ps = Paths(); return n < ps.Length ? CourseEndToEndTests.ScriptedProvider.Write_(link, ps[n], Body(ps[n], n)) : CourseEndToEndTests.ScriptedProvider.Text("Escrevi as notas do curso."); };
        var paths = Paths();
        var gate = Environment.GetEnvironmentVariable("ECO_PROVAB_APPROVAL") == "1" || priced ? Task.CompletedTask : model.GateAt(2);   // held before the third note until the file "open-gate" appears

        File.WriteAllText(Path.Combine(dir, "info.json"), new JsonObject
        {
            ["sync_url"] = sync.BaseAddress.ToString(), ["sync_space"] = "space-a", ["sync_token"] = TestHost.TokenA,
            ["mai_url"] = mai.BaseAddress.ToString(), ["mai_token"] = mai.OwnerToken, ["mai_link"] = link, ["mai_agent"] = agent,
            ["paths"] = new JsonArray(paths.Select(p => (JsonNode)p).ToArray()),
        }.ToJsonString(new() { WriteIndented = true }));
        File.WriteAllText(Path.Combine(dir, "ready"), "1");

        var until = DateTime.UtcNow.AddMinutes(45);
        var hitLogged = false;
        while (!File.Exists(Path.Combine(dir, "stop")) && DateTime.UtcNow < until && !ct.IsCancellationRequested)
        {
            if (!hitLogged && gate.IsCompleted && Environment.GetEnvironmentVariable("ECO_PROVAB_APPROVAL") != "1" && !priced) { File.WriteAllText(Path.Combine(dir, "gate-hit"), "1"); hitLogged = true; }
            if (File.Exists(Path.Combine(dir, "open-gate"))) model.Open();
            if (File.Exists(Path.Combine(dir, "kill-mai"))) { File.Delete(Path.Combine(dir, "kill-mai")); mai.Kill(); File.WriteAllText(Path.Combine(dir, "mai-killed"), "1"); }      // kill -9 of the Mai process (server and worker)
            if (File.Exists(Path.Combine(dir, "raise-budget")))      // the owner of the Mai raises the job limit (same command the HTTP test uses; the Numa has no control for it)
            {
                File.Delete(Path.Combine(dir, "raise-budget"));
                var accounts = await mai.Cmd("resources.list");
                foreach (var a in accounts.AsArray().Where(a => a!["scope"]!.ToString().StartsWith("job:")))
                    await mai.Cmd("resources.adjust", new() { ["id"] = a!["id"]!.ToString(), ["delta"] = "1.00", ["note"] = "mais orçamento" });
                File.WriteAllText(Path.Combine(dir, "budget-raised"), "1");
            }
            if (File.Exists(Path.Combine(dir, "restart-mai"))) { File.Delete(Path.Combine(dir, "restart-mai")); await mai.StartAsync(ct); File.WriteAllText(Path.Combine(dir, "mai-restarted"), "1"); }   // same data directory, same port
            await Task.Delay(300, CancellationToken.None);
        }
    }
}
