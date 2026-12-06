using System.Text.Json.Nodes;
using Android.App;
using Android.Content;
using Android.Graphics;
using Android.Views;
using Android.Widget;
using static Institution.Android.Ui;

namespace Institution.Android;

/// <summary>Scrolling screen whose body is (re)filled from the server; refresh is coalesced on events.</summary>
public abstract class ListScreen(MainActivity a) : Screen(a)
{
    protected LinearLayout Body = null!;
    private bool _busy, _again;
    protected virtual string[] Watch => [];
    public override View Build()
    {
        var scroll = new ScrollView(A) { FillViewport = true };
        Body = Col(A); Body.SetPadding(0, 0, 0, Dp(A, 24));
        scroll.AddView(Body);
        var frame = new FrameLayout(A);
        frame.AddView(scroll);
        if (Fab != null)
        {
            var fab = Action(A, "+  " + Fab.Value.label, Fab.Value.act, primary: true);
            var lp = new FrameLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, Dp(A, 48), GravityFlags.Bottom | GravityFlags.End) { RightMargin = Dp(A, 16), BottomMargin = Dp(A, 16) };
            frame.AddView(fab, lp);
        }
        _ = Refresh();
        return frame;
    }
    protected virtual (string label, System.Action act)? Fab => null;
    public async Task Refresh()
    {
        if (_busy) { _again = true; return; }
        _busy = true;
        try { do { _again = false; await Fill(); } while (_again); }
        catch (ApiException ex) { Body.RemoveAllViews(); Body.AddView(Empty(ex.Human)); }
        finally { _busy = false; }
    }
    protected abstract Task Fill();
    public override void OnEvent(JsonObject e)
    {
        var t = S(e, "type");
        if (Watch.Any(w => t.StartsWith(w))) _ = Refresh();
    }
    protected View Empty(string text) { var t = Text(A, text, 14, muted: true); t.SetPadding(Dp(A, 16), Dp(A, 24), Dp(A, 16), Dp(A, 24)); return t; }
    protected void Add(View v) => Body.AddView(v, Wide());
    protected void Line(string label, string? value)
    {
        if (string.IsNullOrEmpty(value)) return;
        var r = Col(A); r.SetPadding(Dp(A, 16), Dp(A, 6), Dp(A, 16), Dp(A, 6));
        r.AddView(Text(A, label, 12, muted: true)); var v = Text(A, value, 15); v.SetTextIsSelectable(true); r.AddView(v);
        Add(r);
    }
    protected LinearLayout Buttons(params (string label, System.Action act)[] actions)
    {
        var flow = new HorizontalScrollView(A); var row = Row(A); row.SetPadding(Dp(A, 12), Dp(A, 4), Dp(A, 12), Dp(A, 4));
        foreach (var (l, act) in actions) row.AddView(Action(A, l, act));
        flow.AddView(row); var wrap = Col(A); wrap.AddView(flow); return wrap;
    }
}

// ================= Entrada =================
public sealed class SetupScreen(MainActivity a, string? server) : Screen(a)
{
    // One question per step (GOV.UK question pages); the server decides which step follows (installed or not).
    private string _step = server == null ? "start" : "server";
    private string _url = server ?? "";
    private string? _version;
    public override string Title => "Entrar na Instituição";
    public override View Build()
    {
        var c = Col(A, 20);
        var err = Text(A, "", 14, bold: true); err.SetTextColor(P.Bad); err.Visibility = ViewStates.Gone;
        void Fail(string m) { err.Text = m; err.Visibility = ViewStates.Visible; err.AnnounceForAccessibility(m); }
        void Go(string step) { _step = step; A.ShowSetupStep(this); }
        TextView Q(string t) { var q = Text(A, t, 20, bold: true); q.SetPadding(0, Dp(A, 4), 0, Dp(A, 8)); return q; }
        void Back(string to) { var b = Text(A, "‹ Voltar", 15, bold: true); b.SetTextColor(P.Accent); b.SetMinHeight(Dp(A, 44)); b.Clickable = true; b.Click += (_, _) => Go(to); c.AddView(b); }
        switch (_step)
        {
            case "start":
                c.AddView(Q("Como você quer entrar?"));
                c.AddView(Text(A, "Seus dados e seu trabalho ficam num servidor. A IA é escolhida depois, por você.", 14, muted: true));
                var acct = Col(A, 14); acct.Alpha = 0.6f; acct.AddView(Text(A, "Conta da Instituição", 16, bold: true));
                acct.AddView(Text(A, "Servidor hospedado pela Instituição. Ainda não disponível no beta.", 13, muted: true));
                acct.ContentDescription = "Conta da Instituição: ainda não disponível no beta"; c.AddView(acct, Wide());
                c.AddView(Action(A, "Usar meu próprio servidor", () => Go("server"), primary: true), Wide());
                c.AddView(Text(A, "Conecta direto ao seu servidor, sem conta central.", 13, muted: true));
                break;
            case "server":
                if (server == null) Back("start");
                c.AddView(Q("Qual é o endereço do seu servidor?"));
                c.AddView(Text(A, "Aparece ao instalar o servidor. Por exemplo: https://meu-pc.tail1234.ts.net", 14, muted: true));
                c.AddView(err);
                var url = Field(A, "https://…", _url, type: global::Android.Text.InputTypes.ClassText | global::Android.Text.InputTypes.TextVariationUri | global::Android.Text.InputTypes.TextFlagNoSuggestions);
                url.ContentDescription = "Endereço do servidor"; url.ImeOptions = global::Android.Views.InputMethods.ImeAction.Done; c.AddView(url, Wide());
                c.AddView(Action(A, "Continuar", async () =>
                {
                    if (string.IsNullOrWhiteSpace(url.Text)) { Fail("Informe o endereço do servidor."); return; }
                    string u; try { u = Norm(url.Text); } catch (UriFormatException) { Fail("Esse endereço não é válido. Confira e tente de novo."); return; }
                    try
                    {
                        var r = await new Api(u, null).Ready();
                        _url = u; _version = r["version"]?.ToString();
                        Go(r["installed"]?.GetValue<bool>() == true ? "token" : "install");
                    }
                    catch (ApiException) { Fail("Não consegui falar com esse servidor. Confira o endereço, se a VPN (Tailscale) está ligada e se o serviço está ativo."); }
                }, primary: true), Wide());
                break;
            case "install":
                Back("server");
                c.AddView(Q("Primeiro acesso a este servidor"));
                c.AddView(Text(A, $"O servidor {_version} ainda não tem dono. Use o código de uso único que ele mostrou ao ser instalado (também fica em install-code.txt, na pasta de dados).", 14, muted: true));
                c.AddView(err);
                c.AddView(Text(A, "Código de primeiro acesso", 15, bold: true));
                var code = Field(A, "xxxx-xxxx-…", type: global::Android.Text.InputTypes.ClassText | global::Android.Text.InputTypes.TextFlagNoSuggestions | global::Android.Text.InputTypes.TextVariationVisiblePassword);
                code.ContentDescription = "Código de primeiro acesso"; c.AddView(code, Wide());
                c.AddView(Text(A, "Seu nome", 15, bold: true));
                var name = Field(A, "", type: global::Android.Text.InputTypes.ClassText | global::Android.Text.InputTypes.TextVariationPersonName | global::Android.Text.InputTypes.TextFlagCapWords);
                name.ContentDescription = "Seu nome"; c.AddView(name, Wide());
                c.AddView(Action(A, "Entrar como dono", async () =>
                {
                    if (string.IsNullOrWhiteSpace(code.Text)) { Fail("Informe o código de primeiro acesso."); return; }
                    try { var r = await new Api(_url, null).Bootstrap(code.Text!.Trim(), string.IsNullOrWhiteSpace(name.Text) ? "Proprietário" : name.Text!.Trim()); A.SignedIn(_url, r!["token"]!.ToString()); }
                    catch (ApiException ex) { Fail(ex.Code == "invalid_install_code" ? "Esse código não confere. Ele é de uso único: confira no servidor." : ex.Human); }
                }, primary: true), Wide());
                break;
            case "token":
                Back("server");
                c.AddView(Q("Entrar com um acesso"));
                c.AddView(Text(A, "Este servidor já tem dono. Peça a ele um acesso (Gestão → Acessos) ou, se você é o dono e trocou de aparelho, gere um no servidor com “institution owner-token”.", 14, muted: true));
                c.AddView(err);
                c.AddView(Text(A, "Código de acesso", 15, bold: true));
                var tok = Field(A, "", secret: true); tok.ContentDescription = "Código de acesso"; c.AddView(tok, Wide());
                c.AddView(Action(A, "Entrar", async () =>
                {
                    var api = new Api(_url, tok.Text?.Trim());
                    try { await api.Cmd("instance.status"); A.SignedIn(api.BaseUrl, api.Token!); }
                    catch (ApiException ex) { Fail(ex.Code == "unauthenticated" ? "Esse acesso não vale mais ou foi digitado errado." : ex.Human); }
                }, primary: true), Wide());
                break;
        }
        var s = new ScrollView(A); s.AddView(c); return s;
    }
    private static string Norm(string? u) { u = (u ?? "").Trim().TrimEnd('/'); if (!u.StartsWith("http")) u = "https://" + u; _ = new Uri(u); return u; }
}

public sealed class SedeScreen(MainActivity a, string? orgId) : ListScreen(a)
{
    private string _title = "Sede";
    public override string Title => _title;
    protected override string[] Watch => ["organization.", "agent.", "membership.", "relation.", "mission."];
    protected override (string label, System.Action act)? Fab => ("Criar", () => A.Menu("Criar", ("Organização" + (orgId != null ? " aqui dentro" : ""), NewOrg), ("Agente" + (orgId != null ? " nesta organização" : ""), NewAgent), ("Relação", NewRelation)));

    protected override async Task Fill()
    {
        JsonObject? org = null;
        JsonArray children, agents;
        if (orgId != null)
        {
            org = await A.Load("organizations.get", new() { ["id"] = orgId }) as JsonObject;
            if (org == null) { Body.RemoveAllViews(); Add(Empty("Organização indisponível offline.")); return; }
            children = (JsonArray)org["children"]!.DeepClone();
            agents = (await A.Load("agents.list", new() { ["organization_id"] = orgId }) as JsonArray) ?? new();
        }
        else
        {
            children = (await A.Load("organizations.list", new() { ["parent_id"] = "root" }) as JsonArray) ?? new();
            agents = new JsonArray(((await A.Load("agents.list") as JsonArray) ?? new()).Where(x => x?["home_org_id"] == null).Select(x => x!.DeepClone()).ToArray());
        }
        Body.RemoveAllViews();
        if (org != null)
        {
            _title = S(org, "name"); A.SetTitle(_title);
            var path = string.Join(" › ", ((JsonArray)org["path"]!).Select(x => x!.ToString()));
            var head = Col(A); head.SetPadding(Dp(A, 16), Dp(A, 4), Dp(A, 16), Dp(A, 8));
            head.AddView(Text(A, path, 12, muted: true));
            if (S(org, "description").Length > 0) { var d = Text(A, ""); SetMarkdown(d, S(org, "description")); head.AddView(d); }
            var st = Row(A); st.AddView(Badge(A, S(org, "state"))); head.AddView(st);
            Add(head);
            Add(Buttons(("Editar", () => EditOrg(org)), ("Mover", () => MoveOrg(org)), ("Estado", () => OrgState(org)), ("Missão aqui", () => A.Push(new MissionEditScreen(A, orgId, null)))));
        }
        else if (children.Count == 0 && agents.Count == 0)
        {
            Add(Empty("Nada foi criado ainda: você decide a estrutura. Comece pelo seu assistente pessoal; ele recebe suas ordens e organiza o trabalho."));
            Add(Buttons(("Configurar meu assistente", () => AssistantSetup.Start(A))));
        }
        if (children.Count > 0) Add(Section(A, orgId == null ? "Organizações" : "Unidades"));
        foreach (var o in children)
        {
            var id = S(o, "id");
            var sub = $"{o?["child_count"] ?? 0} unidades · {o?["agent_count"] ?? 0} agentes";
            Add(ListRow(A, S(o, "name"), o?["child_count"] is null ? null : sub, S(o, "state") == "active" ? null : S(o, "state"), () => A.Push(new SedeScreen(A, id))));
        }
        if (agents.Count > 0) Add(Section(A, orgId == null ? "Agentes sem organização" : "Agentes"));
        foreach (var ag in agents)
        {
            var id = S(ag, "id");
            Add(ListRow(A, S(ag, "name"), (S(ag, "model") is { Length: > 0 } m ? m : "sem modelo") + (S(ag, "description").Length > 0 ? " · " + S(ag, "description") : ""), S(ag, "state") == "active" ? null : S(ag, "state"), () => A.Push(new AgentScreen(A, id))));
        }
        if (org != null && ((JsonArray)org["relations"]!).Count > 0)
        {
            Add(Section(A, "Relações"));
            foreach (var r in (JsonArray)org["relations"]!)
                Add(ListRow(A, S(r, "type"), $"{S(r, "from_id")} → {S(r, "to_id")}", null, null, () => A.Confirm("Excluir relação", "Remover esta relação?", async () => { await A.Do("relations.delete", new() { ["id"] = S(r, "id") }); _ = Refresh(); })));
        }
        if (org != null && ((JsonArray)org["members"]!).Count > 0)
        {
            Add(Section(A, "Associados"));
            foreach (var m in (JsonArray)org["members"]!)
                Add(ListRow(A, S(m, "name"), $"{(S(m, "kind") == "agent" ? "agente" : "pessoa")} · papel: {S(m, "role")}", null, null,
                    () => A.Confirm("Remover associação", $"Remover {S(m, "name")} desta organização?", async () => { await A.Do("memberships.remove", new() { ["id"] = S(m, "id") }); _ = Refresh(); })));
        }
    }

    private void NewOrg() => A.Form(orgId == null ? "Nova organização" : "Nova unidade", [("name", "Nome", null, false), ("description", "Descrição (opcional)", null, true)], async v =>
    {
        if (await A.Do("organizations.create", new() { ["name"] = v["name"], ["description"] = v["description"], ["parent_id"] = orgId }, "Criada") != null) _ = Refresh();
    }, "Criar");

    private async void NewAgent()
    {
        var providers = (await A.Load("providers.list") as JsonArray) ?? new();
        if (providers.Count == 0) { A.Confirm("Primeiro, a IA", "Para criar um agente, configure quem processa a IA (um provedor ou um modelo na sua máquina).", () => AssistantSetup.Start(A), "Configurar"); return; }
        var provs = providers.Select(p => new Choice(S(p, "id"), S(p, "name"), S(p, "base_url"))).ToList();
        if (provs.Count == 1) Continue(provs[0].Id);
        else Forms.Pick(A, "Qual provedor este agente usa?", provs, [], false, sel => Continue(sel[0]));

        async void Continue(string providerId)
        {
            var (models, err) = await Choices.Models(A, providerId);
            var tools = await Choices.Tools(A);
            var def = providers.First(p => S(p, "id") == providerId);
            Forms.Ask(A, "Novo agente",
            [
                new QText("name", "Nome"),
                new QText("description", "O que ele faz", Help: "Uma frase. Aparece para quem trabalha com ele.", Optional: true),
                new QText("instructions", "Instruções", Multi: true, Help: "Identidade, competências e forma de trabalhar.", Optional: true),
                new QMany("tools", "O que ele pode usar", tools, ["messages.*", "missions.*", "knowledge.*", "files.*"], Help: "Ferramentas são o que o agente sabe fazer. Autoridade para agir vem das permissões (Gestão → Permissões)."),
                new QOne("model", "Modelo", models, S(def, "default_model") is { Length: > 0 } dm ? dm : null, Optional: true, Advanced: true,
                    Help: err != null ? "Não foi possível listar os modelos: " + err : "Vazio usa o modelo padrão do provedor.", EmptyHelp: "O provedor não listou modelos. O padrão do provedor será usado."),
            ], async v =>
            {
                var args = new JsonObject
                {
                    ["name"] = v["name"], ["description"] = v["description"], ["instructions"] = v["instructions"], ["home_org_id"] = orgId,
                    ["provider_id"] = providerId, ["model"] = v["model"].Length > 0 ? v["model"] : null,
                    ["tools"] = new JsonArray(v["tools"].Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => (JsonNode)x).ToArray()),
                };
                var r = await A.Do("agents.create", args, "Agente criado.");
                if (r == null) return false;
                _ = Refresh(); A.Push(new AgentScreen(A, S(r, "id"))); return true;
            }, "Criar");
        }
    }

    private async void NewRelation()
    {
        var who = await Choices.AgentsAndOrgs(A);
        const string empty = "Ainda não há organizações nem agentes para ligar. Crie-os primeiro com o botão “Criar”.";
        Forms.Ask(A, "Nova relação",
        [
            new QOne("from", "De", who, orgId, EmptyHelp: empty),
            new QOne("to", "Para", who, EmptyHelp: empty),
            new QText("type", "Que relação é", Help: "Em palavras suas, por exemplo: coopera com, financia, revisa. Não dá permissão por si só.", Example: "revisa"),
        ], async v => await A.Do("relations.create", new() { ["from_id"] = v["from"], ["to_id"] = v["to"], ["type"] = v["type"] }, "Relação criada") is { } && Ok());
    }

    private bool Ok() { _ = Refresh(); return true; }

    private void EditOrg(JsonObject o) => A.Form("Editar organização", [("name", "Nome", S(o, "name"), false), ("description", "Descrição", S(o, "description"), true)], async v =>
    {
        if (await A.Do("organizations.update", new() { ["id"] = S(o, "id"), ["name"] = v["name"], ["description"] = v["description"], ["expected_version"] = o["version"]!.GetValue<long>() }, "Salvo") != null) _ = Refresh();
    });

    private async void MoveOrg(JsonObject o)
    {
        var all = (await A.Load("organizations.list") as JsonArray) ?? new();
        var opts = new List<(string, string)> { ("", "(nível superior)") };
        opts.AddRange(all.Where(x => S(x, "id") != S(o, "id")).Select(x => (S(x, "id"), S(x, "name"))));
        A.PickOne("Mover para", opts.ToArray(), async target =>
        {
            if (await A.Do("organizations.move", new() { ["id"] = S(o, "id"), ["parent_id"] = target.Length == 0 ? null : target }, "Movida") != null) _ = Refresh();
        });
    }

    private void OrgState(JsonObject o) => A.Menu("Estado de " + S(o, "name"),
        ("Ativa", () => SetState(o, "active")), ("Suspender (interrompe trabalho)", () => SetState(o, "suspended")), ("Arquivar (preserva histórico)", () => SetState(o, "archived")));
    private async void SetState(JsonObject o, string st) { if (await A.Do("organizations.set_state", new() { ["id"] = S(o, "id"), ["state"] = st }, "Estado: " + Label(st)) != null) _ = Refresh(); }
}

public sealed class AgentScreen(MainActivity a, string id) : ListScreen(a)
{
    private string _t = "Agente";
    public override string Title => _t;
    protected override string[] Watch => ["agent.", "grant.", "execution."];
    protected override async Task Fill()
    {
        var g = await A.Load("agents.get", new() { ["id"] = id }) as JsonObject;
        var runs = await A.Load("executions.list", new() { ["agent_id"] = id, ["limit"] = 10 }) as JsonArray;
        Body.RemoveAllViews();
        if (g == null) { Add(Empty("Indisponível.")); return; }
        _t = S(g, "name"); A.SetTitle(_t);
        var st = Row(A); st.SetPadding(Dp(A, 16), 0, 0, 0); st.AddView(Badge(A, S(g, "state"))); Add(st);
        Line("Descrição", S(g, "description"));
        Line("Modelo", S(g, "model") is { Length: > 0 } mdl ? mdl : "padrão do provedor");
        Line("Pode usar", string.Join(", ", ((JsonArray?)g["tools"] ?? []).Select(x => Choices.Family(x!.ToString().Split('.')[0]).name)));
        Line("Instruções (versão " + S(g, "instructions_version") + ")", S(g, "instructions"));
        foreach (var v in CostLines.Build(A, g["cost"] as JsonObject)) Add(v);
        Add(Buttons(("Conversar", Chat), ("Executar agora", Run), ("Editar", () => Edit(g)), ("Permissões", () => A.Push(new GrantsScreen(A, id))), ("Associar", Associate),
            (S(g, "state") == "active" ? "Suspender" : "Reativar", async () => { await A.Do("agents.set_state", new() { ["id"] = id, ["state"] = S(g, "state") == "active" ? "suspended" : "active" }); _ = Refresh(); })));
        Add(Section(A, "Associações"));
        foreach (var m in (JsonArray?)g["memberships"] ?? []) Add(ListRow(A, S(m, "name"), "papel: " + S(m, "role"), null));
        Add(Section(A, "Autoridade concedida"));
        var grants = (JsonArray?)g["grants"] ?? [];
        if (grants.Count == 0) Add(Empty("Nenhuma. Ele conversa e usa o próprio espaço de trabalho, mas não age na instituição."));
        foreach (var gr in grants) Add(ListRow(A, GrantsScreen.ActionName(S(gr, "action")), (S(gr, "scope") == "instance" ? "toda a instituição" : "uma organização") + (S(gr, "requires_approval") == "1" ? " · exige aprovação" : "") + (S(gr, "delegable") == "1" ? " · pode repassar" : ""), null));
        Add(Section(A, "Execuções recentes"));
        foreach (var r in runs ?? []) Add(RunRow(A, r!));
    }

    public static View RunRow(MainActivity a, JsonNode r)
    {
        var sub = $"{MissionScreen.TriggerLabel(S(r, "trigger"))} · {When(S(r, "updated_at"))}" + (S(r, "wait_reason").Length > 0 ? " · " + WaitLabel(S(r, "wait_reason")) : "") + (S(r, "error").Length > 0 ? " · " + S(r, "error") : "");
        return ListRow(a, S(r, "agent_name") is { Length: > 0 } n ? n : "Execução", sub, S(r, "state"), () => a.Push(new RunLogScreen(a, S(r, "id"))));
    }

    private async void Chat()
    {
        var r = await A.Do("messages.send", new() { ["to_principal_id"] = id, ["body"] = "Olá." });
        if (r != null) { A.SwitchTab(1); A.Push(new ChatScreen(A, S(r, "conversation_id"), _t)); }
    }
    private void Run() => A.Form("Executar agora", [("prompt", "O que o agente deve fazer", null, true)], async v =>
    {
        var r = await A.Do("executions.start", new() { ["agent_id"] = id, ["prompt"] = v["prompt"] }, "Na fila");
        if (r != null) A.Push(new RunLogScreen(A, S(r, "execution_id")));
    }, "Executar");
    private void Edit(JsonObject g) => A.Form("Editar agente", [("name", "Nome", S(g, "name"), false), ("description", "Descrição", S(g, "description"), false), ("instructions", "Instruções", S(g, "instructions"), true),
        ("model", "Modelo", S(g, "model"), false), ("tools", "Ferramentas (vírgula)", string.Join(", ", ((JsonArray?)g["tools"] ?? []).Select(x => x!.ToString())), false), ("max_steps", "Máximo de passos por execução", S(g, "max_steps"), false)], async v =>
    {
        var args = new JsonObject
        {
            ["id"] = id, ["name"] = v["name"], ["description"] = v["description"], ["instructions"] = v["instructions"], ["model"] = v["model"].Length > 0 ? v["model"] : null,
            ["tools"] = new JsonArray(v["tools"].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => (JsonNode)x).ToArray()),
            ["max_steps"] = int.TryParse(v["max_steps"], out var ms) ? ms : 12, ["expected_version"] = g["version"]!.GetValue<long>(),
        };
        if (await A.Do("agents.update", args, "Salvo") != null) _ = Refresh();
    });
    private async void Associate()
    {
        var orgs = (await A.Load("organizations.list") as JsonArray) ?? new();
        A.PickOne("Associar a", orgs.Select(o => (S(o, "id"), S(o, "name"))).ToArray(), org =>
            A.Form("Papel", [("role", "Papel (texto livre; não concede privilégio)", "membro", false)], async v => { await A.Do("memberships.add", new() { ["principal_id"] = id, ["organization_id"] = org, ["role"] = v["role"] }, "Associado"); _ = Refresh(); }));
    }
}

// ================= Mensagens =================
public sealed class ConversationsScreen(MainActivity a) : ListScreen(a)
{
    public override string Title => "Mensagens";
    protected override string[] Watch => ["message.", "conversation.", "approval."];
    protected override (string label, System.Action act)? Fab => ("Conversa", New);
    protected override async Task Fill()
    {
        var list = await A.Load("conversations.list") as JsonArray;
        var approvals = A.IsOwner ? await A.Load("approvals.list") as JsonArray : null;
        Body.RemoveAllViews();
        if (approvals is { Count: > 0 })
        {
            Add(Section(A, "Decisões pendentes"));
            foreach (var ap in approvals) Add(ListRow(A, $"{S(ap, "requester_name")} pede: {S(ap, "action")}", S(ap, "reason"), "pending", () => ManagementScreen.Decide(A, ap!, () => _ = Refresh())));
        }
        Add(Section(A, "Conversas"));
        if (list == null || list.Count == 0) { Add(Empty("Nenhuma conversa. Toque em “Conversa” para falar com um ou mais agentes.")); return; }
        foreach (var c in list)
            Add(ListRow(A, S(c, "title"), (S(c, "last_body") is { Length: > 0 } b ? b : "sem mensagens") , null, () => A.Push(new ChatScreen(A, S(c, "id"), S(c, "title")))));
    }
    private async void New()
    {
        var agents = (await A.Load("agents.list") as JsonArray) ?? new();
        if (agents.Count == 0) { A.Toast("Crie um agente primeiro (Sede → Criar)."); return; }
        A.PickMany("Participantes", agents.Select(x => (S(x, "id"), S(x, "name"))).ToArray(), ids =>
        {
            if (ids.Count == 0) return;
            A.Form("Nova conversa", [("title", "Título", ids.Count == 1 ? agents.First(x => S(x, "id") == ids[0])!["name"]!.ToString() : "Grupo", false)], async v =>
            {
                var r = await A.Do("conversations.create", new() { ["title"] = v["title"], ["participants"] = new JsonArray(ids.Select(i => (JsonNode)i).ToArray()), ["kind"] = ids.Count == 1 ? "direct" : "group" });
                if (r != null) A.Push(new ChatScreen(A, S(r, "id"), v["title"]));
            }, "Criar");
        });
    }
}

public sealed class ChatScreen(MainActivity a, string conv, string title) : Screen(a)
{
    public override string Title => title;
    private LinearLayout _list = null!; private ScrollView _scroll = null!; private TextView _working = null!;
    private long _first = long.MaxValue, _last;
    private TextView _agentLink = null!; private string? _agent;
    public override View Build()
    {
        var root = Col(A);
        _agentLink = Text(A, "", 14, bold: true); _agentLink.SetTextColor(P.Accent); _agentLink.SetPadding(Dp(A, 16), Dp(A, 8), Dp(A, 16), Dp(A, 8)); _agentLink.SetMinHeight(Dp(A, 44));
        _agentLink.Visibility = ViewStates.Gone; _agentLink.Click += (_, _) => { if (_agent != null) A.Push(new AgentScreen(A, _agent)); };
        root.AddView(_agentLink, Wide());
        _scroll = new ScrollView(A); _list = Col(A); _list.SetPadding(Dp(A, 10), Dp(A, 6), Dp(A, 10), Dp(A, 6)); _scroll.AddView(_list);
        root.AddView(_scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
        _working = Text(A, "", 12, muted: true); _working.SetPadding(Dp(A, 16), Dp(A, 2), Dp(A, 16), Dp(A, 2)); root.AddView(_working);
        var bar = Row(A); bar.SetPadding(Dp(A, 8), Dp(A, 4), Dp(A, 8), Dp(A, 8)); bar.SetGravity(GravityFlags.CenterVertical);
        var input = Field(A, "Mensagem (Markdown)", multi: true);
        bar.AddView(input, Weight());
        bar.AddView(Action(A, "Enviar", async () =>
        {
            var body = input.Text?.Trim(); if (string.IsNullOrEmpty(body)) return;
            input.Enabled = false;
            var r = await A.Do("messages.send", new() { ["conversation_id"] = conv, ["body"] = body });
            input.Enabled = true;
            if (r != null) { input.Text = ""; await LoadNewer(); } // only cleared after the server confirmed
        }, primary: true));
        root.AddView(bar, Wide());
        _ = Initial();
        return root;
    }
    private async Task Initial()
    {
        var page = await A.Load("messages.list", new() { ["conversation_id"] = conv, ["before_seq"] = int.MaxValue, ["limit"] = 40 }) as JsonObject;
        _list.RemoveAllViews();
        if (page == null) return;
        if (page["has_more"]?.GetValue<bool>() == true) _list.AddView(Action(A, "Carregar anteriores", async () => await LoadOlder()));
        foreach (var m in (JsonArray)page["items"]!) Append(m!);
        await Working();
        _scroll.Post(() => _scroll.FullScroll(FocusSearchDirection.Down));
    }
    private async Task LoadOlder()
    {
        var page = await A.Load("messages.list", new() { ["conversation_id"] = conv, ["before_seq"] = _first, ["limit"] = 40 }) as JsonObject;
        if (page == null) return;
        _list.RemoveViewAt(0);
        var items = (JsonArray)page["items"]!;
        for (var i = items.Count - 1; i >= 0; i--) _list.AddView(Bubble(items[i]!), 0);
        _first = items.Count > 0 ? items[0]!["seq"]!.GetValue<long>() : _first;
        if (page["has_more"]?.GetValue<bool>() == true) _list.AddView(Action(A, "Carregar anteriores", async () => await LoadOlder()), 0);
    }
    private async Task LoadNewer()
    {
        var page = await A.Load("messages.list", new() { ["conversation_id"] = conv, ["after_seq"] = _last, ["limit"] = 100 }) as JsonObject;
        if (page == null) return;
        foreach (var m in (JsonArray)page["items"]!) Append(m!);
        _scroll.Post(() => _scroll.FullScroll(FocusSearchDirection.Down));
    }
    private void Append(JsonNode m)
    {
        var seq = m["seq"]!.GetValue<long>(); if (seq <= _last) return;
        _first = Math.Min(_first, seq); _last = seq;
        if (_agent == null && S(m, "sender_kind") == "agent") { _agent = S(m, "sender_id"); _agentLink.Text = $"Trabalho e consumo de {S(m, "sender_name")} ›"; _agentLink.Visibility = ViewStates.Visible; }
        _list.AddView(Bubble(m));
    }
    private View Bubble(JsonNode m)
    {
        var mine = S(m, "sender_id") == A.Me; var agent = S(m, "sender_kind") == "agent";
        var box = Col(A); box.SetPadding(Dp(A, 12), Dp(A, 8), Dp(A, 12), Dp(A, 8));
        var bg = new global::Android.Graphics.Drawables.GradientDrawable(); bg.SetCornerRadius(Dp(A, 14)); bg.SetColor(agent ? P.AgentTint : P.HumanTint); box.Background = bg;
        var who = Text(A, (agent ? "◆ " : "") + S(m, "sender_name") + "  ·  " + When(S(m, "created_at")), 12, bold: true, muted: !agent);
        if (agent) who.SetTextColor(P.Accent);
        box.AddView(who);
        var body = Text(A, ""); SetMarkdown(body, S(m, "body")); body.SetTextIsSelectable(true); box.AddView(body);
        var refs = (JsonArray?)m["refs"];
        if (refs is { Count: > 0 }) box.AddView(Text(A, "↳ " + string.Join(", ", refs.Select(r => r!.ToString())), 12, muted: true));
        var lp = new LinearLayout.LayoutParams(ViewGroup.LayoutParams.WrapContent, ViewGroup.LayoutParams.WrapContent) { TopMargin = Dp(A, 4), BottomMargin = Dp(A, 4), Gravity = mine ? GravityFlags.End : GravityFlags.Start };
        box.LayoutParameters = lp;
        return box;
    }
    /// <summary>Shows real run states of agents in this conversation (no fabricated progress).</summary>
    private async Task Working()
    {
        var runs = await A.Load("executions.list", new() { ["limit"] = 30 }) as JsonArray;
        var active = (runs ?? []).Where(r => S(r, "state") is "queued" or "acquired" or "running" or "waiting").ToList();
        _working.Text = active.Count == 0 ? "" : string.Join(" · ", active.Take(3).Select(r => $"{S(r, "agent_name")}: {Label(S(r, "state"))}{(S(r, "wait_reason").Length > 0 ? " (" + WaitLabel(S(r, "wait_reason")) + ")" : "")}"));
    }
    public override void OnEvent(JsonObject e)
    {
        var t = S(e, "type");
        if (t == "message.created" && e["payload"]?["conversation_id"]?.ToString() == conv) _ = LoadNewer();
        if (t.StartsWith("execution.")) _ = Working();
    }
}
