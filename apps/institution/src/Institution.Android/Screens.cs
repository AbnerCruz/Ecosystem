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
    public override string Title => "Conectar instância";
    public override View Build()
    {
        var c = Col(A, 20);
        c.AddView(Text(A, "Conecte este aplicativo ao seu servidor. O servidor guarda a instituição; o aplicativo é só o cliente.", 14, muted: true));
        var url = Field(A, "Endereço do servidor (ex.: https://meu-servidor.tail1234.ts.net)", server ?? "", type: global::Android.Text.InputTypes.ClassText | global::Android.Text.InputTypes.TextVariationUri | global::Android.Text.InputTypes.TextFlagNoSuggestions);
        url.ImeOptions = global::Android.Views.InputMethods.ImeAction.Done;
        c.AddView(url, Wide());
        var status = Text(A, "", 13, muted: true); c.AddView(status);
        c.AddView(Action(A, "Testar conexão", async () =>
        {
            status.Text = "Testando…";
            try
            {
                var r = await new Api(Norm(url.Text), null).Ready();
                status.SetTextColor(P.Good);
                status.Text = r["installed"]?.GetValue<bool>() == true ? $"Servidor {r["version"]} pronto. Instância já instalada: entre com um token." : $"Servidor {r["version"]} pronto e ainda não instalado: use o código de instalação.";
            }
            catch (ApiException ex) { status.SetTextColor(P.Bad); status.Text = "Não foi possível conectar: " + ex.Message + ". Verifique o endereço, a VPN (Tailscale) e se o serviço está ativo."; }
            catch (UriFormatException) { status.SetTextColor(P.Bad); status.Text = "Endereço inválido."; }
        }));
        c.AddView(Section(A, "Primeira instalação"));
        c.AddView(Text(A, "O código de uso único está no servidor, em install-code.txt dentro da pasta de dados (veja o guia).", 13, muted: true));
        var code = Field(A, "Código de instalação", type: global::Android.Text.InputTypes.ClassText | global::Android.Text.InputTypes.TextFlagNoSuggestions | global::Android.Text.InputTypes.TextVariationVisiblePassword);
        var name = Field(A, "Seu nome (proprietário)", type: global::Android.Text.InputTypes.ClassText | global::Android.Text.InputTypes.TextVariationPersonName | global::Android.Text.InputTypes.TextFlagCapWords);
        code.ImeOptions = global::Android.Views.InputMethods.ImeAction.Next; name.ImeOptions = global::Android.Views.InputMethods.ImeAction.Done;
        c.AddView(code, Wide()); c.AddView(name, Wide());
        c.AddView(Action(A, "Instalar e entrar", async () =>
        {
            try
            {
                var r = await new Api(Norm(url.Text), null).Bootstrap(code.Text ?? "", string.IsNullOrWhiteSpace(name.Text) ? "Proprietário" : name.Text!);
                A.SignedIn(Norm(url.Text), r!["token"]!.ToString());
            }
            catch (ApiException ex) { status.SetTextColor(P.Bad); status.Text = ex.Human; }
        }, primary: true));
        c.AddView(Section(A, "Já instalada"));
        c.AddView(Text(A, "Use um token emitido pelo proprietário (Gestão → Acessos) ou gerado no servidor com `institution owner-token`.", 13, muted: true));
        var tok = Field(A, "Token de acesso", secret: true); c.AddView(tok, Wide());
        c.AddView(Action(A, "Entrar", async () =>
        {
            var api = new Api(Norm(url.Text), tok.Text?.Trim());
            try { await api.Cmd("instance.status"); A.SignedIn(api.BaseUrl, api.Token!); }
            catch (ApiException ex) { status.SetTextColor(P.Bad); status.Text = ex.Human; }
        }));
        var s = new ScrollView(A); s.AddView(c); return s;
    }
    private static string Norm(string? u) { u = (u ?? "").Trim().TrimEnd('/'); if (!u.StartsWith("http")) u = "https://" + u; _ = new Uri(u); return u; }
}

// ================= Sede =================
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
            Add(Empty("A instância está vazia. Crie uma organização ou um agente com o botão “Criar”. Nada é predefinido: você decide a estrutura."));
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
        A.Form("Novo agente", [("name", "Nome", null, false), ("description", "Descrição", null, false), ("instructions", "Instruções (identidade, competências, forma de trabalhar)", null, true),
            ("model", "Modelo (ex.: openai/gpt-4o-mini) — vazio usa o padrão do provedor", null, false), ("tools", "Ferramentas permitidas, separadas por vírgula (ex.: organizations.*, missions.*, messages.*)", "messages.*, missions.*, knowledge.*, files.*", false)], async v =>
        {
            var args = new JsonObject
            {
                ["name"] = v["name"], ["description"] = v["description"], ["instructions"] = v["instructions"], ["home_org_id"] = orgId,
                ["provider_id"] = providers.Count > 0 ? S(providers[0], "id") : null, ["model"] = v["model"].Length > 0 ? v["model"] : null,
                ["tools"] = new JsonArray(v["tools"].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(x => (JsonNode)x).ToArray()),
            };
            var r = await A.Do("agents.create", args, "Agente criado. Conceda autoridade em Gestão → Permissões.");
            if (r != null) { _ = Refresh(); A.Push(new AgentScreen(A, S(r, "id"))); }
        }, "Criar");
    }

    private void NewRelation() => A.Form("Nova relação", [("from", "De (id de organização/agente)", orgId, false), ("to", "Para (id)", null, false), ("type", "Tipo (ex.: coopera_com, financia, revisa)", null, false)], async v =>
    {
        if (await A.Do("relations.create", new() { ["from_id"] = v["from"], ["to_id"] = v["to"], ["type"] = v["type"] }, "Relação criada") != null) _ = Refresh();
    });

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
        Line("Ferramentas", string.Join(", ", ((JsonArray?)g["tools"] ?? []).Select(x => x!.ToString())));
        Line("Ativação", g["activation"]?.ToJsonString());
        Line("Instruções (versão " + S(g, "instructions_version") + ")", S(g, "instructions"));
        Line("Identificador", id);
        Add(Buttons(("Conversar", Chat), ("Executar agora", Run), ("Editar", () => Edit(g)), ("Permissões", () => A.Push(new GrantsScreen(A, id))), ("Associar", Associate),
            (S(g, "state") == "active" ? "Suspender" : "Reativar", async () => { await A.Do("agents.set_state", new() { ["id"] = id, ["state"] = S(g, "state") == "active" ? "suspended" : "active" }); _ = Refresh(); })));
        Add(Section(A, "Associações"));
        foreach (var m in (JsonArray?)g["memberships"] ?? []) Add(ListRow(A, S(m, "name"), "papel: " + S(m, "role"), null));
        Add(Section(A, "Autoridade concedida"));
        var grants = (JsonArray?)g["grants"] ?? [];
        if (grants.Count == 0) Add(Empty("Nenhuma. O agente só usa ferramentas próprias (mensagens, arquivos, memória)."));
        foreach (var gr in grants) Add(ListRow(A, S(gr, "action"), S(gr, "scope") + (S(gr, "requires_approval") == "1" ? " · exige aprovação" : "") + (S(gr, "delegable") == "1" ? " · delegável" : ""), null));
        Add(Section(A, "Execuções recentes"));
        foreach (var r in runs ?? []) Add(RunRow(A, r!));
    }

    public static View RunRow(MainActivity a, JsonNode r)
    {
        var sub = $"{S(r, "trigger")} · {When(S(r, "updated_at"))}" + (S(r, "wait_reason").Length > 0 ? " · " + WaitLabel(S(r, "wait_reason")) : "") + (S(r, "error").Length > 0 ? " · " + S(r, "error") : "");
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
    private View? _conversationView;
    private Task<bool>? _initialLoad;
    private bool _refreshing;
    public override View Build()
    {
        // MainActivity detaches and reattaches this same screen when changing tabs.
        // Keep its draft, pending request key and send guard with the view until it is popped.
        if (_conversationView is { } existing)
        {
            _ = RefreshOnReturn();
            return existing;
        }

        var root = Col(A);
        _conversationView = root;
        _scroll = new ScrollView(A); _list = Col(A); _list.SetPadding(Dp(A, 10), Dp(A, 6), Dp(A, 10), Dp(A, 6)); _scroll.AddView(_list);
        root.AddView(_scroll, new LinearLayout.LayoutParams(ViewGroup.LayoutParams.MatchParent, 0, 1));
        _working = Text(A, "", 12, muted: true); _working.SetPadding(Dp(A, 16), Dp(A, 2), Dp(A, 16), Dp(A, 2)); root.AddView(_working);
        var bar = Row(A); bar.SetPadding(Dp(A, 8), Dp(A, 4), Dp(A, 8), Dp(A, 8)); bar.SetGravity(GravityFlags.CenterVertical);
        var api = A.Api;
        var drafts = new ConversationComposer(conv);
        var sending = false;
        var input = Field(A, "Mensagem (Markdown)", multi: true);
        bar.AddView(input, Weight());
        var receipt = Text(A, "", 12, muted: true);
        receipt.SetPadding(Dp(A, 16), Dp(A, 2), Dp(A, 16), Dp(A, 2));
        receipt.Visibility = ViewStates.Gone;
        root.AddView(receipt, Wide());
        void Status(string label)
        {
            receipt.Text = label;
            receipt.Visibility = ViewStates.Visible;
        }
        const string unconfirmed = "O servidor não confirmou. Para tentar de novo, envie o mesmo texto.";
        bar.AddView(Action(A, "Enviar", async () =>
        {
            var body = input.Text?.Trim();
            if (sending || string.IsNullOrEmpty(body)) return;
            if (!A.HasScreen(this) || !ReferenceEquals(api, A.Api)) return;

            sending = true;
            input.Enabled = false;
            try
            {
                var attempt = drafts.Prepare(body);
                Status("Enviando…");
                var response = await api.SendConversationMessage(attempt);
                if (!A.HasScreen(this) || !ReferenceEquals(api, A.Api)) return;
                if (!drafts.TryConfirm(attempt, response)) { Status(unconfirmed); return; }

                input.Text = "";
                Status("Salva no servidor.");
                await LoadNewer();
            }
            catch (ApiException ex)
            {
                if (A.HasScreen(this) && ReferenceEquals(api, A.Api) && !string.IsNullOrEmpty(input.Text))
                    Status(ex.Offline || ex.Status >= 500 ? unconfirmed : ex.Human);
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException or OperationCanceledException)
            {
                if (A.HasScreen(this) && ReferenceEquals(api, A.Api) && !string.IsNullOrEmpty(input.Text)) Status(unconfirmed);
            }
            finally
            {
                sending = false;
                if (A.HasScreen(this) && ReferenceEquals(api, A.Api)) input.Enabled = true;
            }
        }, primary: true));
        root.AddView(bar, Wide());
        _initialLoad = Initial();
        return root;
    }
    private async Task RefreshOnReturn()
    {
        if (_refreshing || !A.HasScreen(this)) return;
        _refreshing = true;
        try
        {
            var loaded = _initialLoad is { } initial && await initial;
            if (!A.HasScreen(this)) return;
            if (!loaded)
            {
                _initialLoad = Initial();
                await _initialLoad;
                return;
            }
            await LoadNewer();
            if (A.HasScreen(this)) await Working();
        }
        catch (Exception ex) when (IsConversationReadFailure(ex))
        {
            if (A.HasScreen(this)) A.Toast("Não foi possível atualizar a conversa. Tente voltar à aba.");
        }
        finally { _refreshing = false; }
    }
    private static bool IsConversationReadFailure(Exception ex) =>
        ex is ApiException or HttpRequestException or IOException or OperationCanceledException
            or InvalidOperationException or System.Text.Json.JsonException;

    private async Task<bool> Initial()
    {
        try
        {
            var page = await A.Load("messages.list", new() { ["conversation_id"] = conv, ["before_seq"] = int.MaxValue, ["limit"] = 40 }) as JsonObject;
            if (!A.HasScreen(this) || page?["items"] is not JsonArray items) return false;
            _list.RemoveAllViews();
            _first = long.MaxValue; _last = 0;
            if (page["has_more"]?.GetValue<bool>() == true) _list.AddView(Action(A, "Carregar anteriores", async () => await LoadOlder()));
            foreach (var m in items) Append(m!);
            _scroll.Post(() => _scroll.FullScroll(FocusSearchDirection.Down));
        }
        catch (Exception ex) when (IsConversationReadFailure(ex))
        {
            if (A.HasScreen(this)) A.Toast("Não foi possível carregar a conversa. Tente voltar à aba.");
            return false;
        }
        try { if (A.HasScreen(this)) await Working(); }
        catch (Exception ex) when (IsConversationReadFailure(ex)) { /* History loaded; agent status can retry later. */ }
        return true;
    }
    private bool _loadingOlder;
    private async Task LoadOlder()
    {
        if (_loadingOlder || !A.HasScreen(this) || _list.ChildCount == 0) return;
        _loadingOlder = true;
        var api = A.Api;
        var before = _first;
        var previousButton = _list.GetChildAt(0);
        bool Current() => A.HasScreen(this) && ReferenceEquals(api, A.Api);
        try
        {
            var response = await A.Load("messages.list", new() { ["conversation_id"] = conv, ["before_seq"] = before, ["limit"] = 40 });
            if (!Current() || _first != before || !ReferenceEquals(previousButton, _list.GetChildAt(0))) return;
            if (ConversationHistoryCatchUp.ParseOlder(response, before) is not { } page)
            {
                A.Toast("Não foi possível carregar mensagens anteriores. Tente novamente.");
                return;
            }

            // Construct every row before consuming the retry button or changing the cursor.
            var bubbles = page.Items.Select(m => Bubble(m!)).ToArray();
            _list.RemoveViewAt(0);
            for (var i = bubbles.Length - 1; i >= 0; i--) _list.AddView(bubbles[i], 0);
            if (page.Items.Count > 0) _first = page.Items[0]!["seq"]!.GetValue<long>();
            if (page.HasMore) _list.AddView(Action(A, "Carregar anteriores", async () => await LoadOlder()), 0);
        }
        catch (Exception ex) when (IsConversationReadFailure(ex))
        {
            if (Current()) A.Toast("Não foi possível carregar mensagens anteriores. Tente novamente.");
        }
        finally { _loadingOlder = false; }
    }
    private bool _loadingNewer, _loadNewerAgain;
    private async Task LoadNewer()
    {
        if (_loadingNewer) { _loadNewerAgain = true; return; }
        _loadingNewer = true;
        var api = A.Api;
        bool Current() => A.HasScreen(this) && ReferenceEquals(api, A.Api);
        try
        {
            // Establish the latest visible page first. An event can arrive during that fetch.
            if (_initialLoad is not { } initial || !await initial || !Current()) return;
            do
            {
                _loadNewerAgain = false;
                var before = _last;
                await ConversationHistoryCatchUp.Drain(
                    before,
                    after => A.Load("messages.list", new() { ["conversation_id"] = conv, ["after_seq"] = after, ["limit"] = 100 }),
                    Append, Current);
                if (Current() && _last > before)
                    _scroll.Post(() => { if (Current()) _scroll.FullScroll(FocusSearchDirection.Down); });
            } while (_loadNewerAgain && Current());
        }
        catch (Exception ex) when (IsConversationReadFailure(ex))
        {
            if (Current()) A.Toast("Não foi possível atualizar a conversa. Tente voltar à aba.");
        }
        finally { _loadingNewer = _loadNewerAgain = false; }
    }
    private void Append(JsonNode m)
    {
        var seq = m["seq"]!.GetValue<long>(); if (seq <= _last) return;
        _first = Math.Min(_first, seq); _last = seq;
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
        if (m["refs"] is JsonArray refs && refs.Any(r => r is not null))
            box.AddView(Text(A, "↳ " + string.Join(", ", refs.Where(r => r is not null).Select(r => r!.ToString())), 12, muted: true));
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
