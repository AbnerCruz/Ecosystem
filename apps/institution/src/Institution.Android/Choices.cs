using System.Text.Json.Nodes;
using static Institution.Android.Ui;

namespace Institution.Android;

/// <summary>Loads the options the server already knows (tools, people/agents, organizations, models) as named choices.</summary>
public static class Choices
{
    /// <summary>Plain-language names for tool families. Unknown families still appear, by their own name.</summary>
    static readonly Dictionary<string, (string name, string desc)> Families = new()
    {
        ["messages"] = ("Conversar", "Enviar e ler mensagens nas conversas em que participa."),
        ["missions"] = ("Missões", "Criar, dividir, entregar e revisar missões."),
        ["knowledge"] = ("Conhecimento", "Guardar e buscar notas da instituição."),
        ["files"] = ("Arquivos do espaço de trabalho", "Ler e escrever arquivos no próprio espaço de trabalho."),
        ["artifacts"] = ("Entregas", "Registrar arquivos entregues, com assinatura (SHA-256)."),
        ["exec"] = ("Executar programas", "Rodar comandos no executor isolado do servidor."),
        ["web"] = ("Internet", "Buscar e ler páginas públicas."),
        ["tools"] = ("Ferramentas personalizadas", "Criar, testar e usar ferramentas próprias (ativação exige aprovação)."),
        ["agents"] = ("Agentes", "Criar e ajustar agentes."),
        ["organizations"] = ("Organizações", "Criar e organizar unidades."),
        ["goals"] = ("Objetivos", "Criar e acompanhar objetivos."),
        ["conversations"] = ("Conversas", "Abrir conversas e convidar participantes."),
        ["executions"] = ("Execuções", "Iniciar, acompanhar e cancelar trabalhos de agentes."),
        ["triggers"] = ("Agendamentos e eventos", "Acordar agentes num horário ou quando algo acontece."),
        ["events"] = ("Eventos", "Emitir e consultar eventos."),
        ["approvals"] = ("Aprovações", "Pedir e decidir aprovações."),
        ["grants"] = ("Permissões", "Conceder e revogar permissões."),
        ["relations"] = ("Relações", "Ligar organizações e agentes."),
        ["memberships"] = ("Participações", "Incluir e retirar membros."),
        ["resources"] = ("Orçamento e uso", "Consultar e ajustar orçamentos."),
        ["audit"] = ("Auditoria", "Consultar o registro de ações."),
        ["settings"] = ("Configurações", "Ler e mudar configurações."),
    };

    public static (string name, string desc) Family(string f) => Families.TryGetValue(f, out var v) ? v : (f, "");

    /// <summary>Tool families an agent can be given (agent_tool commands only), as wildcard choices.</summary>
    public static async Task<List<Choice>> Tools(MainActivity a)
    {
        var cat = await a.Api.Send(new HttpRequestMessage(HttpMethod.Get, a.Api.BaseUrl + "/api/v1/catalog") { Headers = { Authorization = new("Bearer", a.Api.Token) } }) as JsonArray ?? [];
        return cat.Where(c => c?["agent_tool"]?.GetValue<bool>() ?? false).GroupBy(c => S(c, "name").Split('.')[0])
            .Select(g => { var (n, d) = Family(g.Key); return new Choice(g.Key + ".*", n, d, g.Count() == 1 ? "1 ação" : $"{g.Count()} ações"); })
            .OrderBy(c => c.Name).ToList();
    }

    /// <summary>Individual actions (for permissions): name is the family, the action is shown as description.</summary>
    public static async Task<List<Choice>> Actions(MainActivity a)
    {
        var cat = await a.Api.Send(new HttpRequestMessage(HttpMethod.Get, a.Api.BaseUrl + "/api/v1/catalog") { Headers = { Authorization = new("Bearer", a.Api.Token) } }) as JsonArray ?? [];
        var fams = cat.Select(c => S(c, "name").Split('.')[0]).Distinct().Select(f => { var (n, d) = Family(f); return new Choice(f + ".*", n + ": tudo", d); });
        var single = cat.Select(c => { var nm = S(c, "name"); var (fn, _) = Family(nm.Split('.')[0]); return new Choice(nm, fn + ": " + nm.Split('.')[1].Replace('_', ' '), S(c, "description")); });
        return fams.Concat(single).OrderBy(c => c.Name).ToList();
    }

    public static async Task<List<Choice>> Agents(MainActivity a)
        => (await a.Load("agents.list") as JsonArray ?? []).Select(x => new Choice(S(x, "id"), S(x, "name"), S(x, "description") is { Length: > 0 } d ? d : "Agente", Label(S(x, "state")))).ToList();

    public static async Task<List<Choice>> Organizations(MainActivity a)
        => (await a.Load("organizations.list") as JsonArray ?? []).Select(x => new Choice(S(x, "id"), S(x, "name"), S(x, "purpose") is { Length: > 0 } d ? d : "Organização")).ToList();

    /// <summary>Who can receive permissions or be linked: agents and organizations. People join through access tokens (Gestão → Acessos).</summary>
    public static async Task<List<Choice>> AgentsAndOrgs(MainActivity a)
    {
        var l = (await Organizations(a)).Select(c => c with { Badge = "organização" }).ToList();
        l.AddRange((await Agents(a)).Select(c => c with { Badge = "agente" }));
        return l;
    }

    /// <summary>Where a budget or permission applies: the whole instance, an organization or an agent, by name.</summary>
    public static async Task<List<Choice>> Scopes(MainActivity a, bool agents)
    {
        var l = new List<Choice> { new("instance", "Toda a instituição", "Vale para tudo.") };
        l.AddRange((await Organizations(a)).Select(o => new Choice("org:" + o.Id, o.Name, "Esta organização e as unidades dentro dela.", "organização")));
        if (agents) l.AddRange((await Agents(a)).Select(o => new Choice("agent:" + o.Id, o.Name, "Só este agente.", "agente")));
        return l;
    }

    /// <summary>Models listed by the provider itself, with the price the catalog reports (or "preço desconhecido", never "grátis" by guess).</summary>
    public static async Task<(List<Choice> models, string? error)> Models(MainActivity a, string providerId)
    {
        try
        {
            var r = await a.Api.Cmd("providers.test", new JsonObject { ["id"] = providerId });
            var list = (r?["models"] as JsonArray ?? []).Select(m =>
            {
                var p = m?["price"];
                var badge = S(p, "status") == "reported"
                    ? (p?["free"]?.GetValue<bool>() == true ? "grátis (informado)" : $"US$ {S(p, "in_per_mtok")} / {S(p, "out_per_mtok")} por 1M (informado)")
                    : "preço desconhecido";
                var tools = m?["tools"] is JsonValue tv && tv.GetValue<bool>() ? "usa ferramentas" : m?["tools"] is JsonValue ? "sem ferramentas" : null;
                var ctx = m?["context"] is JsonValue cv ? $"contexto {cv}" : null;
                var desc = string.Join(" · ", new[] { tools, ctx, S(m, "description") is { Length: > 0 } d ? d : null }.Where(x => x != null));
                return new Choice(S(m, "id"), S(m, "name") is { Length: > 0 } n ? n : S(m, "id"), desc.Length > 0 ? desc : null, badge);
            }).ToList();
            return (list, null);
        }
        catch (ApiException ex) { return ([], ex.Offline ? "Sem conexão com o servidor." : ex.Human); }
    }

    public static readonly Choice[] Currencies = [new("USD", "Dólar (USD)"), new("BRL", "Real (BRL)"), new("EUR", "Euro (EUR)")];

    public static readonly Choice[] CostPolicies =
    [
        new("priced", "Tem preço", "Informe o preço por 1M de tokens; o custo é estimado a partir dele."),
        new("declared_free", "Grátis, eu confirmo", "Você declara que não há cobrança. Se o provedor informar custo, o app avisa."),
        new("unknown", "Não sei ainda", "Agentes não usam este provedor até o preço ser definido."),
    ];
}
