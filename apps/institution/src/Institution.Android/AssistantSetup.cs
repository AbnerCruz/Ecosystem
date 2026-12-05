using System.Text.Json.Nodes;
using static Institution.Android.Ui;

namespace Institution.Android;

/// <summary>
/// First useful step (docs/ux/PROTOTIPO-E-TESTE.md): who processes the AI → which model (price labelled) → the personal assistant,
/// created only by the person's explicit action. Nothing else is created: no organization, team, mission or extra agent.
/// </summary>
public static class AssistantSetup
{
    static readonly Choice[] Kinds =
    [
        new("openrouter", "OpenRouter", "Muitos modelos de vários fornecedores, com preço informado por modelo. Precisa de uma chave da API."),
        new("groq", "Groq", "Modelos abertos rápidos. Precisa de uma chave da API; o preço não vem no catálogo."),
        new("local", "Modelo na minha máquina", "Ollama ou LM Studio rodando no mesmo computador do servidor. Sem chave; requisitos de RAM e disco dependem do modelo."),
        new("other", "Outro compatível com OpenAI", "Informe o endereço da API e a chave."),
    ];

    static (string name, string url) Preset(string kind) => kind switch
    {
        "openrouter" => ("OpenRouter", "https://openrouter.ai/api/v1"),
        "groq" => ("Groq", "https://api.groq.com/openai/v1"),
        "local" => ("Modelo local", "http://127.0.0.1:11434/v1"),
        _ => ("", ""),
    };

    public static async void Start(MainActivity a)
    {
        var existing = (await a.Load("providers.list") as JsonArray ?? []).Where(p => S(p, "state") != "disabled").ToList();
        if (existing.Count > 0)
        {
            var opts = existing.Select(p => new Choice(S(p, "id"), "Usar " + S(p, "name"), S(p, "base_url"))).ToList();
            opts.Add(new Choice("new", "Configurar outro", "Escolher outro provedor ou um modelo na sua máquina."));
            Forms.Pick(a, "Quem vai processar a IA?", opts, [], false, s => { if (s[0] == "new") NewProvider(a, id => ChooseModel(a, id)); else ChooseModel(a, s[0]); });
        }
        else NewProvider(a, id => ChooseModel(a, id));
    }

    /// <summary>Creates a provider from a known kind. The key goes only to the server (write-only secret); the price comes from the catalog when it is reported, otherwise the person chooses.</summary>
    public static void NewProvider(MainActivity a, Action<string> created)
        => Forms.Pick(a, "Quem vai processar a IA?", Kinds, [], false, s =>
        {
            var kind = s[0]; var (name, url) = Preset(kind);
            var qs = new List<Q>
            {
                new QText("name", "Nome", name, Help: "Como você quer chamar esta conexão."),
                new QText("url", "Endereço da API", url, Help: kind == "local" ? "Endereço visto pelo servidor, não pelo celular." : null, Advanced: kind != "other"),
            };
            if (kind != "local") qs.Add(new QText("secret", "Chave da API", Secret: true, Help: "Fica só no servidor; nunca volta para o aparelho."));
            Forms.Ask(a, Kinds.First(k => k.Id == kind).Name, qs, async v =>
            {
                var secretName = "provider-" + Guid.NewGuid().ToString("N")[..6];
                if (v.TryGetValue("secret", out var key) && key.Length > 0 && await a.Do("secrets.set", new() { ["name"] = secretName, ["value"] = key }) == null) return false;
                var r = await a.Do("providers.create", new()
                {
                    ["name"] = v["name"], ["base_url"] = v["url"], ["secret_ref"] = v.TryGetValue("secret", out var k2) && k2.Length > 0 ? secretName : null, ["cost_policy"] = "unknown",
                });
                if (r == null) return false;
                created(S(r, "id")); return true;
            }, "Continuar");
        });

    public static async void ChooseModel(MainActivity a, string providerId, Action? done = null)
    {
        a.Toast("Buscando os modelos do provedor…");
        var (models, err) = await Choices.Models(a, providerId);
        if (err != null) { a.Confirm("Não consegui falar com o provedor", err + "\n\nConfira a chave e o endereço em Recursos → Provedores.", () => { }, "Entendi"); return; }
        Forms.Pick(a, "Qual modelo?", models, [], false, s => SetPriceThenName(a, providerId, models.First(m => m.Id == s[0]), done),
            "O provedor não listou nenhum modelo. Confira a conta no site do provedor.");
    }

    /// <summary>Uses the price the catalog reported; when it did not report one, the person declares it — never guessed as free.</summary>
    static async void SetPriceThenName(MainActivity a, string providerId, Choice model, Action? done)
    {
        var r = await a.Api.Cmd("providers.test", new JsonObject { ["id"] = providerId });
        var price = (r?["models"] as JsonArray ?? []).FirstOrDefault(m => S(m, "id") == model.Id)?["price"];
        if (S(price, "status") == "reported")
        {
            var free = price?["free"]?.GetValue<bool>() == true;
            if (await a.Do("providers.update", new()
                {
                    ["id"] = providerId, ["default_model"] = model.Id, ["cost_policy"] = free ? "declared_free" : "priced",
                    ["currency"] = free ? null : "USD", ["price_in_per_mtok"] = free ? null : S(price, "in_per_mtok"), ["price_out_per_mtok"] = free ? null : S(price, "out_per_mtok"),
                }) != null) Next();
            return;
        }
        Forms.Ask(a, "Quanto custa este modelo?",
        [
            new QOne("policy", "Preço", Choices.CostPolicies, Help: "O provedor não informou o preço de " + model.Name + ". Diga o que você sabe; o app não adivinha."),
            new QOne("currency", "Moeda", Choices.Currencies, "USD", Optional: true, Help: "Só se tiver preço."),
            new QText("pin", "Preço de entrada por 1M de tokens", Optional: true, Example: "0,15"),
            new QText("pout", "Preço de saída por 1M de tokens", Optional: true, Example: "0,60"),
        ], async v =>
        {
            var priced = v["policy"] == "priced";
            string? Num(string s) => s.Length == 0 ? null : s.Replace(',', '.');
            if (priced && (Num(v["pin"]) == null || Num(v["pout"]) == null)) { a.Toast("Com preço, informe os valores de entrada e de saída."); return false; }
            if (await a.Do("providers.update", new()
                {
                    ["id"] = providerId, ["default_model"] = model.Id, ["cost_policy"] = v["policy"], ["currency"] = priced ? v["currency"] : null,
                    ["price_in_per_mtok"] = priced ? Num(v["pin"]) : null, ["price_out_per_mtok"] = priced ? Num(v["pout"]) : null,
                }) == null) return false;
            Next(); return true;
        }, "Continuar");
        void Next() { if (done != null) done(); else NameAssistant(a, providerId, model); }
    }

    static void NameAssistant(MainActivity a, string providerId, Choice model)
        => Forms.Ask(a, "Seu assistente",
        [
            new QText("name", "Nome", Example: "Mai"),
            new QToggle("organize", "Pode criar e organizar missões na instituição", true, Help: "Sem isso, ele só conversa. Você muda depois em Gestão → Permissões."),
            new QToggle("schedule", "Pode agendar o próprio trabalho", false, Help: "Ele trabalha num horário ou quando algo acontece, mesmo com o app fechado."),
            new QToggle("exec", "Pode executar programas no servidor", false, Help: "Sempre na área isolada: sem internet, sem seus arquivos e sem segredos."),
            new QToggle("helpers", "Pode criar agentes auxiliares", false, Help: "Por exemplo, um revisor. Eles nunca recebem mais permissão do que o assistente tem."),
        ], async v =>
        {
            var ag = await a.Do("agents.create", new()
            {
                ["name"] = v["name"], ["description"] = "Assistente pessoal", ["provider_id"] = providerId, ["model"] = model.Id,
                ["instructions"] = "Você é o assistente pessoal do dono desta instituição. Receba ordens, organize o trabalho em missões quando fizer sentido, peça aprovação quando necessário e responda com clareza em português.",
                ["tools"] = new JsonArray(new[] { "messages.*", "missions.*", "knowledge.*", "files.*", "artifacts.*" }
                    .Concat(v["schedule"] == "true" ? ["triggers.*"] : []).Concat(v["exec"] == "true" ? ["exec.run"] : []).Concat(v["helpers"] == "true" ? ["agents.create", "grants.create"] : [])
                    .Select(x => (JsonNode)x).ToArray()),
            });
            if (ag == null) return false;
            var id = S(ag, "id");
            var helpers = v["helpers"] == "true";
            // Each switch becomes explicit grants, visible and revocable in Gestão → Permissões. Delegable only what helpers may receive.
            var grants = new List<(string act, bool deleg)>();
            if (v["organize"] == "true") grants.Add(("missions.*", helpers));
            if (helpers) grants.Add(("artifacts.*", true));
            if (v["schedule"] == "true") { grants.Add(("triggers.create", false)); grants.Add(("triggers.fire", false)); }
            if (v["exec"] == "true") grants.Add(("exec.run", helpers)); // a helper (e.g. a modeler) may receive it, never more than the assistant has
            if (helpers) { grants.Add(("agents.create", false)); grants.Add(("grants.create", false)); }
            foreach (var (act, deleg) in grants)
                if (await a.Do("grants.create", new() { ["subject_id"] = id, ["action"] = act, ["scope"] = "instance", ["delegable"] = deleg, ["requires_approval"] = false }) == null) return false;
            var conv = await a.Do("conversations.create", new() { ["title"] = v["name"], ["participants"] = new JsonArray(id), ["kind"] = "direct" });
            a.Toast($"{v["name"]} está pronto. Modelo: {model.Name}.");
            if (conv != null) { a.SwitchTab(1); a.Push(new ChatScreen(a, S(conv, "id"), v["name"])); }
            return true;
        }, "Criar assistente", intro: $"Modelo: {model.Name}" + (model.Badge != null ? $" · {model.Badge}" : "") + ". Só o assistente é criado agora; nenhuma empresa nem equipe.");
}
