using System.Text.Json.Nodes;
using Android.App;
using Android.Content;
using Android.Views;
using Android.Widget;
using static Institution.Android.Ui;

namespace Institution.Android;

// ================= Trabalho =================
public sealed class WorkScreen(MainActivity a) : ListScreen(a)
{
    private string _filter = "open";
    public override string Title => "Trabalho";
    protected override string[] Watch => ["mission.", "execution."];
    protected override (string label, System.Action act)? Fab => ("Missão", () => A.Push(new MissionEditScreen(A, null, null)));
    protected override async Task Fill()
    {
        var args = _filter switch { "open" => new JsonObject { ["open_only"] = true }, "all" => new JsonObject(), _ => new JsonObject { ["state"] = _filter } };
        var list = await A.Load("missions.list", args) as JsonArray;
        var runs = await A.Load("executions.list", new() { ["limit"] = 15 }) as JsonArray;
        Body.RemoveAllViews();
        Add(Buttons(("Abertas", () => Set("open")), ("Em revisão", () => Set("review")), ("Aguardando", () => Set("waiting_dependency")), ("Concluídas", () => Set("done")), ("Todas", () => Set("all"))));
        Add(Section(A, "Missões · " + _filter switch { "open" => "abertas", "all" => "todas", _ => Label(_filter) }));
        if (list == null || list.Count == 0) Add(Empty("Nenhuma missão neste filtro."));
        foreach (var m in list ?? [])
            Add(ListRow(A, S(m, "title"), $"{(S(m, "assignee_name") is { Length: > 0 } n ? n : "sem responsável")}{(S(m, "organization_name") is { Length: > 0 } o ? " · " + o : "")}", S(m, "state"), () => A.Push(new MissionScreen(A, S(m, "id")))));
        Add(Section(A, "Execuções recentes"));
        if (runs == null || runs.Count == 0) Add(Empty("Nenhuma execução ainda."));
        foreach (var r in runs ?? []) Add(AgentScreen.RunRow(A, r!));
    }
    private void Set(string f) { _filter = f; _ = Refresh(); }
}

public sealed class MissionEditScreen(MainActivity a, string? org, string? parent) : Screen(a)
{
    public override string Title => "Nova missão";
    public override View Build()
    {
        var c = Col(A, 16);
        var title = Field(A, "Título"); var desc = Field(A, "Descrição (entradas, contexto)", multi: true); var acc = Field(A, "Critérios de aceitação", multi: true);
        var ev = new CheckBox(A) { Text = "Exige evidência (artefatos)" }; var human = new CheckBox(A) { Text = "Exige aceitação humana" };
        ev.SetTextColor(P.Fg); human.SetTextColor(P.Fg);
        string? assignee = null, orgId = org; var assLabel = Text(A, "Responsável: nenhum", 14, muted: true); var orgLabel = Text(A, "Organização: " + (org ?? "nenhuma"), 14, muted: true);
        foreach (var v in new View[] { title, desc, acc, ev, human, orgLabel }) c.AddView(v, Wide());
        c.AddView(Action(A, "Escolher organização", async () =>
        {
            var orgs = (await A.Load("organizations.list") as JsonArray) ?? new();
            A.PickOne("Organização", orgs.Select(o => (S(o, "id"), S(o, "name"))).ToArray(), id => { orgId = id; orgLabel.Text = "Organização: " + orgs.First(o => S(o, "id") == id)!["name"]; });
        }));
        c.AddView(assLabel, Wide());
        c.AddView(Action(A, "Escolher responsável", async () =>
        {
            var agents = (await A.Load("agents.list") as JsonArray) ?? new();
            A.PickOne("Responsável", agents.Select(x => (S(x, "id"), S(x, "name"))).ToArray(), id => { assignee = id; assLabel.Text = "Responsável: " + agents.First(x => S(x, "id") == id)!["name"]; });
        }));
        c.AddView(Action(A, "Criar missão", async () =>
        {
            var r = await A.Do("missions.create", new()
            {
                ["title"] = title.Text, ["description"] = desc.Text, ["acceptance"] = acc.Text, ["requires_evidence"] = ev.Checked, ["requires_human_acceptance"] = human.Checked,
                ["organization_id"] = orgId, ["assignee_id"] = assignee, ["parent_id"] = parent,
            }, "Missão criada");
            if (r != null) { A.GoBack(); A.Push(new MissionScreen(A, S(r, "id"))); }
        }, primary: true));
        var s = new ScrollView(A); s.AddView(c); return s;
    }
}

public sealed class MissionScreen(MainActivity a, string id) : ListScreen(a)
{
    private string _t = "Missão";
    public override string Title => _t;
    protected override string[] Watch => ["mission.", "execution.", "artifact."];
    protected override async Task Fill()
    {
        var m = await A.Load("missions.get", new() { ["id"] = id }) as JsonObject;
        Body.RemoveAllViews();
        if (m == null) { Add(Empty("Indisponível.")); return; }
        _t = S(m, "title"); A.SetTitle(_t);
        var st = Row(A); st.SetPadding(Dp(A, 16), 0, 0, 0); st.AddView(Badge(A, S(m, "state"))); Add(st);
        Line("Responsável", S(m, "assignee_name"));
        Line("Descrição", S(m, "description"));
        Line("Critérios de aceitação", S(m, "acceptance"));
        Line("Resultado", S(m, "result"));
        var state = S(m, "state");
        var actions = new List<(string, System.Action)> { ("Atribuir", Assign), ("Dependência", AddDep), ("Exportar p/ agente externo", Export), ("Importar resultado", Import) };
        if (state == "review") { actions.Insert(0, ("Aceitar", () => Review("accept"))); actions.Insert(1, ("Rejeitar", () => Review("reject"))); }
        if (state is not ("done" or "cancelled" or "failed")) actions.Add(("Cancelar", () => A.Confirm("Cancelar missão", "As execuções em andamento serão interrompidas.", async () => { await A.Do("missions.cancel", new() { ["id"] = id }, "Cancelada"); _ = Refresh(); })));
        Add(Buttons(actions.ToArray()));
        var subs = (JsonArray?)m["subtasks"] ?? [];
        if (subs.Count > 0)
        {
            var pr = m["progress"];
            Add(Section(A, $"Subtarefas · {pr?["done"]} de {pr?["total"]} concluídas"));
            foreach (var sm in subs)
                Add(ListRow(A, S(sm, "title"), (S(sm, "assignee_name") is { Length: > 0 } who ? "por " + who : "sem responsável") + (S(sm, "result") is { Length: > 0 } res ? " · " + (res.Length > 80 ? res[..80] + "…" : res) : ""), S(sm, "state"), () => A.Push(new MissionScreen(A, S(sm, "id")))));
            if (state is not ("done" or "cancelled" or "failed") && subs.Count > 0 && pr?["open"]?.GetValue<int>() == 0 && pr?["in_review"]?.GetValue<int>() == 0)
                Add(Empty("Todas as subtarefas terminaram. Esta missão não fecha sozinha: revise o conjunto e registre o resultado."));
        }
        AddCost(m["cost"] as JsonObject);
        var deps = (JsonArray?)m["depends_on"] ?? [];
        if (deps.Count > 0) { Add(Section(A, "Depende de")); foreach (var d in deps) Add(ListRow(A, S(d, "title"), null, S(d, "state"), () => A.Push(new MissionScreen(A, S(d, "id"))))); }
        Add(Section(A, "Evidências e artefatos"));
        var arts = (JsonArray?)m["artifacts"] ?? [];
        if (arts.Count == 0) Add(Empty("Nenhum artefato."));
        foreach (var x in arts) Add(ListRow(A, S(x, "name") + " v" + S(x, "version"), $"{S(x, "size")} bytes · sha256 {S(x, "sha256")[..12]}… · {S(x, "source")}", null, () => A.Push(new ArtifactScreen(A, S(x, "id")))));
        Add(Section(A, "Execuções"));
        foreach (var r in (JsonArray?)m["executions"] ?? []) Add(ListRow(A, Label(S(r, "state")), $"{TriggerLabel(S(r, "trigger"))} · {When(S(r, "updated_at"))}{(S(r, "wait_reason").Length > 0 ? " · " + WaitLabel(S(r, "wait_reason")) : "")}", S(r, "state"), () => A.Push(new RunLogScreen(A, S(r, "id")))));
    }
    private void AddCost(JsonObject? c) { foreach (var v in CostLines.Build(A, c)) Add(v); }

    public static string TriggerLabel(string t) => t switch { "manual" => "iniciada por você", "mission.assigned" => "missão atribuída", "mission.rejected" => "entrega devolvida", "message" => "mensagem", _ => t.StartsWith("trigger:") ? "agendamento" : t };

    private async void Assign()
    {
        var agents = (await A.Load("agents.list") as JsonArray) ?? new();
        A.PickOne("Atribuir a", agents.Select(x => (S(x, "id"), S(x, "name"))).ToArray(), async who => { await A.Do("missions.assign", new() { ["id"] = id, ["assignee_id"] = who }, "Atribuída"); _ = Refresh(); });
    }
    private async void AddDep()
    {
        var ms = (await A.Load("missions.list", new() { ["open_only"] = false }) as JsonArray) ?? new();
        A.PickOne("Depende de", ms.Where(x => S(x, "id") != id).Select(x => (S(x, "id"), S(x, "title"))).ToArray(), async d => { await A.Do("missions.add_dependency", new() { ["id"] = id, ["depends_on"] = d }, "Dependência registrada"); _ = Refresh(); });
    }
    private void Review(string decision) => A.Form(decision == "accept" ? "Aceitar entrega" : "Rejeitar entrega", [("feedback", "Comentário", null, true)], async v =>
    {
        await A.Do("missions.review", new() { ["id"] = id, ["decision"] = decision, ["feedback"] = v["feedback"] }, decision == "accept" ? "Aceita" : "Devolvida ao responsável"); _ = Refresh();
    });
    private async void Export()
    {
        var r = await A.Do("missions.export_package", new() { ["id"] = id });
        if (r == null) return;
        var file = S(r, "file");
        var bytes = await A.Api.Download("/api/v1/files/handoff/" + file);
        SaveAs(A, file, "application/zip", bytes, "Pacote salvo. Envie-o ao Claude Code/Codex e importe o resultado depois.");
    }
    private void Import()
    {
        var i = new Intent(Intent.ActionOpenDocument); i.AddCategory(Intent.CategoryOpenable); i.SetType("application/zip");
        A.PendingResult = async (code, res, data) =>
        {
            if (res != Result.Ok || data?.Data == null) return;
            using var s = A.ContentResolver!.OpenInputStream(data.Data)!; using var ms = new MemoryStream(); await s.CopyToAsync(ms);
            try { await A.Api.Upload("/api/v1/missions/import_result?label=externo", ms.ToArray()); A.Toast("Resultado importado; missão em revisão."); _ = Refresh(); }
            catch (ApiException ex) { A.Toast(ex.Human); }
        };
        A.StartActivityForResult(i, 41);
    }

    public static void SaveAs(MainActivity a, string name, string mime, byte[] bytes, string ok)
    {
        var i = new Intent(Intent.ActionCreateDocument); i.AddCategory(Intent.CategoryOpenable); i.SetType(mime); i.PutExtra(Intent.ExtraTitle, name);
        a.PendingResult = (code, res, data) =>
        {
            if (res != Result.Ok || data?.Data == null) return;
            using var o = a.ContentResolver!.OpenOutputStream(data.Data)!; o.Write(bytes); a.Toast(ok);
        };
        a.StartActivityForResult(i, 42);
    }
}

public sealed class ArtifactScreen(MainActivity a, string id) : ListScreen(a)
{
    public override string Title => "Artefato";
    protected override async Task Fill()
    {
        var x = await A.Load("artifacts.read", new() { ["id"] = id }) as JsonObject;
        Body.RemoveAllViews();
        if (x == null) { Add(Empty("Indisponível.")); return; }
        A.SetTitle(S(x, "name"));
        Line("Versão", S(x, "version")); Line("SHA-256", S(x, "sha256") + (x["hash_verified"]?.GetValue<bool>() == true ? "  ✓ verificado" : "  ✗ divergente"));
        Line("Origem (proveniência)", S(x, "source")); Line("Criado", When(S(x, "created_at")));
        var mt = S(x, "media_type");
        if (mt.StartsWith("image/"))
        {
            // Images are shown as images, from the verified bytes (never decoded as text).
            try
            {
                var bytes = await A.Api.Download("/api/v1/artifacts/" + id + "/content");
                var bmp = global::Android.Graphics.BitmapFactory.DecodeByteArray(bytes, 0, bytes.Length);
                if (bmp != null)
                {
                    var img = new global::Android.Widget.ImageView(A) { ContentDescription = S(x, "name") };
                    img.SetAdjustViewBounds(true); img.SetImageBitmap(bmp); img.SetPadding(Dp(A, 16), Dp(A, 8), Dp(A, 16), Dp(A, 8));
                    Add(img); return;
                }
            }
            catch (ApiException) { }
            Add(Empty("Não foi possível mostrar a imagem."));
            return;
        }
        if (!mt.StartsWith("text/") && mt.Length > 0 && mt != "application/json") { Add(Empty($"Arquivo binário ({mt}). Use Exportar na missão para baixá-lo.")); return; }
        var content = Text(A, "", 13); content.SetTextIsSelectable(true); content.Typeface = global::Android.Graphics.Typeface.Monospace;
        content.SetPadding(Dp(A, 16), Dp(A, 8), Dp(A, 16), Dp(A, 8));
        if (mt == "text/markdown") SetMarkdown(content, S(x, "content")); else content.Text = S(x, "content");
        Add(content);
    }
}

public sealed class RunLogScreen(MainActivity a, string id) : ListScreen(a)
{
    public override string Title => "Execução";
    protected override string[] Watch => ["execution."];
    protected override async Task Fill()
    {
        var x = await A.Load("executions.log", new() { ["id"] = id }) as JsonObject;
        Body.RemoveAllViews();
        if (x == null) { Add(Empty("Indisponível.")); return; }
        var st = Row(A); st.SetPadding(Dp(A, 16), 0, 0, 0); st.AddView(Badge(A, S(x, "state"))); Add(st);
        if (S(x, "wait_reason").Length > 0) Line("Aguardando", WaitLabel(S(x, "wait_reason")) + " — " + S(x, "wait_reason"));
        Line("Gatilho", S(x, "trigger")); Line("Modelo", S(x, "model")); Line("Passos", S(x, "step"));
        Line("Uso", x["usage"]?.ToJsonString()); Line("Erro", S(x, "error")); Line("Resultado", S(x, "result"));
        if (S(x, "state") is "queued" or "acquired" or "running" or "waiting")
            Add(Buttons(("Cancelar execução", () => A.Confirm("Cancelar", "Interromper esta execução e seus processos?", async () => { await A.Do("executions.cancel", new() { ["id"] = id }, "Cancelada"); _ = Refresh(); }))));
        Add(Section(A, "Registro público (ações, não raciocínio)"));
        foreach (var l in (JsonArray?)x["log"] ?? [])
        {
            var kind = S(l, "kind"); var d = l!["data"];
            var text = kind switch
            {
                "model_call" => $"chamada ao modelo {S(d, "model")} (reserva {d?["reserved"]?.ToJsonString()})",
                "model_reply" => (S(d, "text").Length > 0 ? S(d, "text") : "") + (d?["tool_calls"] is JsonArray tc && tc.Count > 0 ? "\n→ " + string.Join(", ", tc.Select(t => S(t, "name"))) : "") + $"\n{S(d, "input_tokens")}+{S(d, "output_tokens")} tokens · {S(d, "latency_ms")} ms",
                "tool_call" => $"{S(d, "tool")} {d?["args"]?.ToJsonString()}",
                "tool_result" => $"{S(d, "tool")}: {S(d, "status")}\n{Trunc(d?["output"]?.ToJsonString() ?? "", 600)}",
                _ => Trunc(d?.ToJsonString() ?? "", 600),
            };
            var row = Col(A); row.SetPadding(Dp(A, 16), Dp(A, 6), Dp(A, 16), Dp(A, 6));
            row.AddView(Text(A, $"{When(S(l, "at"))} · {kind}", 12, bold: true, muted: true));
            var body = Text(A, text, 13); body.SetTextIsSelectable(true); row.AddView(body);
            Add(row);
        }
    }
    private static string Trunc(string s, int n) => s.Length > n ? s[..n] + "…" : s;
}

// ================= Recursos =================
public sealed class ResourcesScreen(MainActivity a) : ListScreen(a)
{
    public override string Title => "Recursos";
    protected override string[] Watch => ["provider.", "resource.", "tool."];
    protected override async Task Fill()
    {
        var prov = await A.Load("providers.list") as JsonArray; var acc = await A.Load("resources.list") as JsonArray;
        var tools = await A.Load("tools.list") as JsonObject; var nodes = await A.Load("nodes.list") as JsonArray;
        Body.RemoveAllViews();
        Add(Section(A, "Provedores de modelo"));
        if (prov == null || prov.Count == 0) Add(Empty("Nenhum provedor. Sem provedor a interface manual funciona; agentes aguardam até haver um."));
        foreach (var p in prov ?? [])
            Add(ListRow(A, S(p, "name"), $"{S(p, "base_url")} · {S(p, "default_model")} · custo: {S(p, "cost_policy")}{(p?["secret_configured"]?.GetValue<bool>() == true ? " · chave ok" : " · sem chave")}{(S(p, "last_error").Length > 0 ? " · último erro: " + S(p, "last_error") : "")}",
                S(p, "state"), () => EditProvider(p!)));
        if (A.IsOwner) Add(Buttons(("Adicionar provedor", AddProvider)));
        Add(Section(A, "Orçamentos"));
        if (acc == null || acc.Count == 0) Add(Empty("Sem orçamento: o uso é registrado, mas não há teto. Crie um antes de usar um provedor pago."));
        foreach (var x in acc ?? []) Add(ListRow(A, $"{S(x, "scope")} · {S(x, "unit")}", $"saldo {S(x, "balance")} · reservado {S(x, "reserved")} · disponível {S(x, "available")} · {S(x, "kind")}{(S(x, "hard") == "1" ? " · rígido" : "")}", S(x, "state"), () => Adjust(x!)));
        if (A.IsOwner) Add(Buttons(("Novo orçamento", NewAccount), ("Histórico de uso", () => A.Push(new UsageScreen(A)))));
        Add(Section(A, "Ferramentas personalizadas"));
        var custom = (JsonArray?)tools?["custom"] ?? [];
        if (custom.Count == 0) Add(Empty("Nenhuma. Agentes autorizados podem criar, testar e pedir ativação de ferramentas."));
        foreach (var t in custom) Add(ListRow(A, S(t, "name"), S(t, "description"), S(t, "state")));
        Add(Section(A, $"Ferramentas nativas ({((JsonArray?)tools?["builtin"])?.Count ?? 0})"));
        Add(ListRow(A, "Ver catálogo", "comandos disponíveis para humanos e agentes", null, () => A.Push(new CatalogScreen(A, (JsonArray?)tools?["builtin"] ?? []))));
        Add(Section(A, "Nós de execução"));
        foreach (var n in nodes ?? []) Add(ListRow(A, S(n, "name") == "local" ? "Este servidor" : S(n, "name"),
            (n?["capabilities"]?["executor"]?["mode"]?.ToString() == "bwrap" ? "Executa programas em área isolada" : "Sem área isolada: agentes não executam programas") + (S(n, "health").StartsWith("healthy") ? "" : " · com problemas"),
            S(n, "health").StartsWith("healthy") ? "ok" : "error"));
    }
    private void AddProvider() => AssistantSetup.NewProvider(A, id => AssistantSetup.ChooseModel(A, id, () => { A.Toast("Provedor pronto."); _ = Refresh(); }));
    private void EditProvider(JsonNode p)
    {
        if (!A.IsOwner) return;
        A.Menu(S(p, "name"),
            ("Testar conexão (lista modelos, sem custo)", async () => { var r = await A.Do("providers.test", new() { ["id"] = S(p, "id") }); if (r != null) A.Toast($"OK: {S(r, "count")} modelos visíveis"); }),
            ("Trocar modelo e preço", () => AssistantSetup.ChooseModel(A, S(p, "id"), () => { A.Toast("Salvo"); _ = Refresh(); })),
            ("Trocar endereço", () => Forms.Ask(A, "Endereço da API", [new QText("base_url", "Endereço", S(p, "base_url"))], async v => await A.Do("providers.update", new() { ["id"] = S(p, "id"), ["base_url"] = v["base_url"] }, "Salvo") is { } && Ok())),
            ("Trocar chave", () => A.Form("Nova chave", [("secret", "Chave da API", null, false)], async v =>
            {
                var name = S(p, "secret_ref") is { Length: > 0 } sr ? sr : "provider-" + Guid.NewGuid().ToString("N")[..6];
                if (await A.Do("secrets.set", new() { ["name"] = name, ["value"] = v["secret"] }) != null) { await A.Do("providers.update", new() { ["id"] = S(p, "id"), ["secret_ref"] = name }, "Chave atualizada"); _ = Refresh(); }
            })),
            (S(p, "state") == "active" ? "Desativar" : "Ativar", async () => { await A.Do("providers.update", new() { ["id"] = S(p, "id"), ["state"] = S(p, "state") == "active" ? "disabled" : "active" }); _ = Refresh(); }));
    }
    private async void NewAccount()
    {
        var scopes = await Choices.Scopes(A, agents: true);
        Forms.Ask(A, "Novo orçamento",
        [
            new QOne("scope", "Vale para", scopes, "instance"),
            new QOne("unit", "Em quê", [.. Choices.Currencies, new Choice("tokens", "Tokens", "Quantidade de texto processada pelo modelo.")], "USD", Help: "Dinheiro é o recomendado: é o que você paga."),
            new QText("amount", "Valor", Example: "20", Help: "Número exato. Use vírgula ou ponto."),
            new QOne("kind", "Tipo", [new Choice("limit", "Teto", "Bloqueia quando acaba."), new Choice("credit", "Crédito", "Saldo pré-pago."), new Choice("quota", "Cota", "Limite do período."), new Choice("subscription_quota", "Cota da assinatura", "Incluído no plano do provedor.")], "limit", Advanced: true),
        ], async v => await A.Do("resources.create_account", new() { ["scope"] = v["scope"], ["unit"] = v["unit"], ["amount"] = v["amount"].Replace(',', '.'), ["kind"] = v["kind"] }, "Orçamento criado") is { } && Ok(), "Criar");
    }
    private bool Ok() { _ = Refresh(); return true; }
    private void Adjust(JsonNode x)
    {
        if (!A.IsOwner) return;
        A.Menu($"{S(x, "scope")} · {S(x, "unit")}",
            ("Ajustar saldo", () => A.Form("Ajuste", [("delta", "Variação (ex.: 1000 ou -500)", null, false), ("note", "Motivo", null, false)], async v => { await A.Do("resources.adjust", new() { ["id"] = S(x, "id"), ["delta"] = v["delta"], ["note"] = v["note"] }, "Ajustado"); _ = Refresh(); })),
            (S(x, "state") == "active" ? "Suspender" : "Retomar", async () => { await A.Do("resources.adjust", new() { ["id"] = S(x, "id"), ["state"] = S(x, "state") == "active" ? "suspended" : "active" }); _ = Refresh(); }));
    }
}

public sealed class UsageScreen(MainActivity a) : ListScreen(a)
{
    public override string Title => "Uso de recursos";
    protected override async Task Fill()
    {
        var u = await A.Load("resources.usage", new() { ["limit"] = 200 }) as JsonArray;
        Body.RemoveAllViews();
        foreach (var e in u ?? []) Add(ListRow(A, $"{S(e, "amount")} {S(e, "unit")}", $"{S(e, "kind")} · {S(e, "source")} · {When(S(e, "at"))}{(S(e, "note").Length > 0 ? " · " + S(e, "note") : "")}", null));
    }
}

public sealed class CatalogScreen(MainActivity a, JsonArray items) : ListScreen(a)
{
    public override string Title => "Catálogo";
    protected override Task Fill() { Body.RemoveAllViews(); foreach (var t in items) Add(ListRow(A, S(t, "name"), S(t, "description"), null)); return Task.CompletedTask; }
}

// ================= Gestão =================
public sealed class ManagementScreen(MainActivity a) : ListScreen(a)
{
    public override string Title => "Gestão";
    protected override string[] Watch => ["approval.", "instance.", "grant."];
    protected override async Task Fill()
    {
        var status = await A.Load("instance.status") as JsonObject;
        var approvals = await A.Load("approvals.list") as JsonArray;
        Body.RemoveAllViews();
        Add(Section(A, "Servidor"));
        if (status != null)
        {
            Line("Instância", S(status, "instance_id"));
            Line("Despacho", status["dispatch_paused"]?.GetValue<bool>() == true ? "PAUSADO — nenhum trabalho novo é iniciado" : "ativo");
            Line("Executor", $"{status["sandbox"]?["mode"]} {(S(status["sandbox"], "reason") is { Length: > 0 } r ? "(" + r + ")" : "")}");
            Line("Totais", $"{S(status, "organizations")} organizações · {S(status, "agents")} agentes · {S(status, "missions")} missões · {S(status, "messages")} mensagens · {S(status, "executions")} execuções");
        }
        if (A.IsOwner)
        {
            var paused = status?["dispatch_paused"]?.GetValue<bool>() == true;
            Add(Buttons((paused ? "Retomar despacho" : "Pausar tudo", () => A.Confirm(paused ? "Retomar" : "Pausa global", paused ? "Retomar o despacho de trabalho?" : "Interrompe execuções em andamento e não inicia novas. Dados são preservados.", async () => { await A.Do("instance.set_dispatch", new() { ["paused"] = !paused }, paused ? "Retomado" : "Pausado"); _ = Refresh(); })),
                ("Backup", Backup), ("Auditoria", () => A.Push(new AuditScreen(A))), ("Permissões", () => A.Push(new GrantsScreen(A, null))), ("Acessos", () => A.Push(new AccessScreen(A))), ("Pesquisa web", Search)));
        }
        Add(Section(A, "Aprovações pendentes"));
        if (approvals == null || approvals.Count == 0) Add(Empty("Nada aguardando decisão."));
        foreach (var ap in approvals ?? []) Add(ListRow(A, $"{S(ap, "requester_name")}: {S(ap, "action")}", $"{S(ap, "reason")} · {ap?["params"]?.ToJsonString()}", "pending", () => Decide(A, ap!, () => _ = Refresh())));
        Add(Section(A, "Sessão"));
        Add(Buttons(("Sair deste aparelho", () => A.Confirm("Sair", "Remove o token deste aparelho. A instância continua no servidor.", () => { SecureStore.ClearToken(A); A.Cache.Clear(); A.ShowSetup(A.Api.BaseUrl); }))));
    }

    public static void Decide(MainActivity a, JsonNode ap, System.Action after)
        => new AlertDialog.Builder(a).SetTitle("Decidir: " + S(ap, "action"))!.SetMessage($"Solicitante: {S(ap, "requester_name")}\nMotivo: {S(ap, "reason")}\nParâmetros exatos: {ap["params"]?.ToJsonString()}\n\nA aprovação vale apenas para estes parâmetros, uma vez.")!
            .SetPositiveButton("Aprovar", async (_, _) => { await a.Do("approvals.decide", new() { ["id"] = S(ap, "id"), ["decision"] = "approved" }, "Aprovado"); after(); })!
            .SetNegativeButton("Rejeitar", async (_, _) => { await a.Do("approvals.decide", new() { ["id"] = S(ap, "id"), ["decision"] = "rejected" }, "Rejeitado"); after(); })!
            .SetNeutralButton("Depois", (_, _) => { })!.Show();

    private void Backup() => A.Form("Exportar instituição", [("pass", "Senha para criptografar (recomendado; guarde-a)", null, false)], async v =>
    {
        var r = await A.Do("backups.export", new() { ["passphrase"] = v["pass"].Length > 0 ? v["pass"] : null });
        if (r == null) return;
        var bytes = await A.Api.Download("/api/v1/files/backups/" + S(r, "file"));
        MissionScreen.SaveAs(A, S(r, "file"), "application/octet-stream", bytes, $"Backup salvo (sha256 {S(r, "sha256")[..12]}…). Segredos não são incluídos.");
    }, "Exportar");

    private void Search() => A.Form("Conector de pesquisa", [("kind", "searxng ou brave", null, false), ("url", "URL da instância SearXNG (se searxng)", null, false), ("key", "Chave Brave (se brave)", null, false)], async v =>
    {
        if (v["kind"] == "brave" && v["key"].Length > 0) { await A.Do("secrets.set", new() { ["name"] = "brave", ["value"] = v["key"] }); await A.Do("settings.set", new() { ["key"] = "search.secret_ref", ["value"] = "brave" }); }
        if (v["url"].Length > 0) await A.Do("settings.set", new() { ["key"] = "search.url", ["value"] = v["url"] });
        await A.Do("settings.set", new() { ["key"] = "search.kind", ["value"] = v["kind"] }, "Pesquisa configurada");
    });
}

public sealed class GrantsScreen(MainActivity a, string? subject) : ListScreen(a)
{
    public override string Title => "Permissões";
    protected override string[] Watch => ["grant."];
    protected override (string label, System.Action act)? Fab => ("Conceder", Grant);
    protected override async Task Fill()
    {
        var list = await A.Load("grants.list", subject == null ? new() : new() { ["subject_id"] = subject }) as JsonArray;
        Body.RemoveAllViews();
        Add(Empty("Um agente só faz o que alguém concedeu aqui. Cargos e descrições não dão permissão. Toque numa permissão para revogar."));
        foreach (var g in list ?? [])
            Add(ListRow(A, $"{S(g, "subject_name")}: {ActionName(S(g, "action"))}", $"{(S(g, "scope") == "instance" ? "toda a instituição" : "uma organização")}{(S(g, "delegable") == "1" ? " · pode repassar" : "")}{(S(g, "requires_approval") == "1" ? " · exige aprovação" : "")}{(S(g, "revoked_at").Length > 0 ? " · revogada" : "")}",
                g?["valid"]?.GetValue<bool>() == true ? "active" : "disabled", null, () => A.Confirm("Revogar", "Revogar esta concessão (e as delegadas a partir dela)? Vale também para trabalho já enfileirado.", async () => { await A.Do("grants.revoke", new() { ["id"] = S(g, "id") }, "Revogada"); _ = Refresh(); })));
    }
    public static string ActionName(string act) { var parts = act.Split('.'); var (f, _) = Choices.Family(parts[0]); return act == "*" ? "tudo" : parts.Length > 1 && parts[1] != "*" ? f + ": " + parts[1].Replace('_', ' ') : f; }
    private async void Grant()
    {
        var who = await Choices.Agents(A);
        var actions = await Choices.Actions(A);
        var scopes = await Choices.Scopes(A, agents: false);
        Forms.Ask(A, "Conceder permissão",
        [
            new QOne("who", "Para quem", who, subject, EmptyHelp: "Ainda não há agentes. Crie um em Sede → Criar → Agente, ou configure seu assistente."),
            new QMany("actions", "O que pode fazer", actions, Help: "Escolha famílias inteiras (por exemplo “Missões: tudo”) ou ações específicas."),
            new QOne("scope", "Onde", scopes, "instance", Help: "Numa organização, vale também para as unidades dentro dela."),
            new QToggle("approval", "Cada uso exige aprovação", false, Help: "Você aprova em Gestão antes de a ação acontecer."),
            new QToggle("delegable", "Pode repassar a outros agentes", false, Advanced: true, Help: "Nunca além do que ele mesmo recebeu."),
        ], async v =>
        {
            foreach (var act in v["actions"].Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (await A.Do("grants.create", new() { ["subject_id"] = v["who"], ["action"] = act, ["scope"] = v["scope"], ["delegable"] = v["delegable"] == "true", ["requires_approval"] = v["approval"] == "true" }) == null) return false;
            A.Toast("Permissão concedida"); _ = Refresh(); return true;
        }, "Conceder");
    }
}

public sealed class AuditScreen(MainActivity a) : ListScreen(a)
{
    private long _before = int.MaxValue;
    public override string Title => "Auditoria";
    protected override async Task Fill()
    {
        var list = await A.Load("audit.list", new() { ["before"] = _before, ["limit"] = 100 }) as JsonArray;
        if (_before == int.MaxValue) Body.RemoveAllViews();
        if (Body.ChildCount > 0 && Body.GetChildAt(Body.ChildCount - 1) is Button) Body.RemoveViewAt(Body.ChildCount - 1);
        foreach (var e in list ?? []) Add(ListRow(A, $"{S(e, "action")} · {S(e, "outcome")}", $"{(S(e, "actor_name") is { Length: > 0 } n ? n : "sistema")} · {When(S(e, "at"))} · {S(e, "params")}", S(e, "outcome") == "ok" ? null : "error"));
        if (list is { Count: 100 }) { _before = list[^1]!["seq"]!.GetValue<long>(); Body.AddView(Action(A, "Carregar mais", () => _ = Refresh())); }
    }
}

public sealed class AccessScreen(MainActivity a) : ListScreen(a)
{
    public override string Title => "Acessos";
    protected override async Task Fill()
    {
        var list = await A.Load("tokens.list") as JsonArray;
        Body.RemoveAllViews();
        Add(Buttons(("Novo colaborador humano", () => A.Form("Colaborador", [("name", "Nome", null, false)], async v =>
        {
            var r = await A.Do("principals.create_human", new() { ["name"] = v["name"] });
            if (r != null) new AlertDialog.Builder(A).SetTitle("Token de " + v["name"])!.SetMessage("Mostrado uma única vez. Entregue por canal seguro:\n\n" + S(r, "token"))!.SetPositiveButton("OK", (_, _) => _ = Refresh())!.Show();
        }))));
        foreach (var t in list ?? [])
            Add(ListRow(A, $"{S(t, "label")} · {S(t, "principal_id")}", $"criado {When(S(t, "created_at"))} · último uso {When(S(t, "last_used_at"))}", S(t, "revoked_at").Length > 0 ? "rejected" : "active", null,
                () => A.Confirm("Revogar token", "Este acesso deixa de funcionar imediatamente.", async () => { await A.Do("tokens.revoke", new() { ["token_id"] = S(t, "id") }, "Revogado"); _ = Refresh(); })));
    }
}
