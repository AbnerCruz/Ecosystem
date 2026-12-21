using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using EcosystemAi.Cli;
using EcosystemAi.ProjectStore;
using EcosystemAi.RunJournal;
using AgentRuntime;
using AgentRuntime.Providers.ChatCompletions;
using AgentRuntime.Tools.Files;
using AgentWorkspace;

return await EcosystemAiCli.RunAsync(args);

public static class EcosystemAiCli
{
    private const string Usage = """
Ecosystem AI — R4 CLI inicial (Product; nao e a UI Android definitiva)

  dotnet run --project src/EcosystemAi.Cli -- \\
    --project /pasta/existente --goal "Inspecione README.md" \\
    --endpoint https://SEU-PROVEDOR/api/v1/chat/completions \\
    --model ID_DO_MODELO --budget-cents 30 --max-call-cents 5 \\
    --input-usd-per-million 1 --output-usd-per-million 3

Chave: ECOAI_API_KEY via ambiente (nunca argumento; sem gravação).
A pasta precisa existir. Somente files.read por padrão.
--allow-create permite APENAS arquivos novos (nunca sobrescrever).
--accept-exists arquivo.txt ativa verificador no disco (para tarefas de escrita).
--catalog /pasta/historico ativa persistência local opt-in em texto claro.
--project-id ID e --session-id ID reabrem sessões previamente criadas.
--project-name NOME e --session-title TITULO personalizam novos registros.
Sem --catalog nenhum projeto ou mensagem é salvo no disco.
--list --catalog /pasta/historico lista projetos/sessões, sem modelo nem rede.
--create-project --catalog /pasta/historico --project /pasta/existente --project-name "Meu projeto"
  vincula pasta existente sem executar agente ou modelo.
--create-session --catalog /pasta/historico --project-id ID --session-title "Nova sessão"
  cria sessão no projeto registrado sem executar agente ou modelo.
--manage --catalog /pasta/historico abre menu local de projetos e sessões.
--web-ui --catalog /pasta/historico [--port 8765] [--journal /pasta/runs]
  abre painel gráfico local em 127.0.0.1; --journal mostra agentes, tarefas
  e artefatos auditados do Runtime sem executar IA.
--web-ui ... --journal /pasta/runs --embed-text-artifacts habilita prévias
  dos arquivos textuais ATUAIS (opt-in; potencialmente privados) no navegador local.
--web-ui --web-tasks com endpoint, modelo, preço, budget e cap global
  HABILITA envios reais pelo painel. Requer --web-process-budget-cents N.
  Somente files.read; nunca fs.write. --web-with-history reenvia contexto (opt-in).
  --web-max-runs N (1..100, padrão 8) limita o total por sessão do processo.
  --web-review-teams faz segundo run independente em tarefas atribuídas a equipes.
  Requer dois budgets completos; nunca faz integração/aprovação automática.
--chat --catalog DIR --project DIR --project-id ID --session-id ID com as opções
  de provedor/modelo/orçamento de execução abre um chat interativo no terminal.
  Cada mensagem gera um run real; histórico é reutilizado explicitamente nesse modo.
  --session-budget-cents N limita conservadoramente a soma de runs desta instância
  de chat; reserva o orçamento INTEIRO por mensagem (não devolve sobra).
--show --catalog /pasta/historico --project-id ID --session-id ID mostra o histórico.
--export-html --catalog /pasta/historico --output /outra/pasta/historico.html
  gera um snapshot offline e responsivo, sem servidor, rede nem código executável.
--export-html ... --journal /pasta/privada/runs inclui auditoria e índice dos artefatos
  dos runs salvos, sem copiar arquivos nem payloads.
--embed-text-artifacts com --export-html e --journal inclui previews de texto dos
  arquivos atuais (opt-in, potencialmente privados; até 16 arquivos de 16 KiB).
--journal /pasta/privada salva eventos do Runtime (opt-in, em texto claro, fora do projeto).
--show-run --journal /pasta/privada --run-id ID audita um run sem modelo ou rede.
--show-budget --journal /pasta/privada --budget-cents N reaplica no ledger
  em memória só o custo já conciliado. Não chama modelo, não grava e não refaz ferramenta.
--use-history exige --catalog, --project-id e --session-id: reenvia até 10 mensagens
  anteriores da sessão ao provedor desta execução (opt-in, não é memória automática).
Preços são fornecidos pelo operador; quando o provider nao devolve usage.cost,
o custo é ESTIMADO, não garantido. Sem background job ou memória automática;
histórico local existe somente mediante --catalog explícito.
""";

    public static async Task<int> RunAsync(string[] args)
    {
        if (args.Length == 0 || args.Contains("--help", StringComparer.Ordinal))
        {
            Console.WriteLine(Usage);
            return 0;
        }
        Dictionary<string, string> fields = new(StringComparer.Ordinal);
        bool allowCreate = false;
        bool createProject = false;
        bool createSession = false;
        bool manageCatalog = false;
        bool webUi = false;
        bool webTasks = false;
        bool webWithHistory = false;
        bool webReviewTeams = false;
        bool chatMode = false;
        bool listHistory = false;
        bool showHistory = false;
        bool exportHtml = false;
        bool embedTextArtifacts = false;
        bool showRun = false;
        bool showBudget = false;
        bool useHistory = false;
        for (var i = 0; i < args.Length; i++)
        {
            if (args[i] == "--allow-create") { allowCreate = true; continue; }
            if (args[i] == "--create-project") { createProject = true; continue; }
            if (args[i] == "--create-session") { createSession = true; continue; }
            if (args[i] == "--manage") { manageCatalog = true; continue; }
            if (args[i] == "--web-ui") { webUi = true; continue; }
            if (args[i] == "--web-tasks") { webTasks = true; continue; }
            if (args[i] == "--web-with-history") { webWithHistory = true; continue; }
            if (args[i] == "--web-review-teams") { webReviewTeams = true; continue; }
            if (args[i] == "--chat") { chatMode = true; continue; }
            if (args[i] == "--list") { listHistory = true; continue; }
            if (args[i] == "--show") { showHistory = true; continue; }
            if (args[i] == "--export-html") { exportHtml = true; continue; }
            if (args[i] == "--embed-text-artifacts") { embedTextArtifacts = true; continue; }
            if (args[i] == "--show-run") { showRun = true; continue; }
            if (args[i] == "--show-budget") { showBudget = true; continue; }
            if (args[i] == "--use-history") { useHistory = true; continue; }
            if (!args[i].StartsWith("--", StringComparison.Ordinal) || i + 1 >= args.Length
                || args[i + 1].StartsWith("--", StringComparison.Ordinal) || !fields.TryAdd(args[i], args[++i]))
            {
                Console.Error.WriteLine("Parâmetros inválidos. Use --help.");
                return 2;
            }
        }
        try
        {
            string Need(string name) => fields.TryGetValue(name, out var value) && !string.IsNullOrWhiteSpace(value)
                ? value : throw new ArgumentException($"Falta {name}.");
            var allowed = new[] { "--project", "--goal", "--endpoint", "--model", "--budget-cents",
                "--max-call-cents", "--input-usd-per-million", "--output-usd-per-million", "--accept-exists",
                "--catalog", "--project-id", "--session-id", "--project-name", "--session-title",
                "--journal", "--run-id", "--output", "--port", "--session-budget-cents",
                "--web-process-budget-cents", "--web-max-runs", "--agent-profile-id" };
            if (fields.Keys.Except(allowed, StringComparer.Ordinal).Any())
                throw new ArgumentException("Parâmetro desconhecido.");
            if (showBudget)
            {
                if (createProject || createSession || manageCatalog || webUi || webTasks || chatMode
                    || listHistory || showHistory || exportHtml || embedTextArtifacts || showRun
                    || useHistory || allowCreate || webWithHistory || webReviewTeams)
                    throw new ArgumentException("--show-budget não combina com execução, gestão ou outra consulta.");
                if (fields.Keys.Any(k => k is not ("--journal" or "--budget-cents")))
                    throw new ArgumentException("--show-budget aceita apenas --journal e --budget-cents.");
                var cents = long.Parse(Need("--budget-cents"), CultureInfo.InvariantCulture);
                if (cents < 1) throw new ArgumentException("Orçamento total deve ser positivo.");
                var budgetLedger = new InMemoryLedger(new WallClock(), "USD");
                var budgetScope = new BudgetScope(BudgetScopeKind.Task, "journal-restore");
                budgetLedger.SetLimits(budgetScope, new BudgetLimits(Total: new Money(cents, "USD")));
                var restored = await JournalBudgetRestore.Apply(budgetLedger, budgetScope, "USD", Need("--journal"));
                foreach (var line in JournalBudgetRestore.Describe(restored))
                    Console.WriteLine(line);
                return restored.Applied ? 0 : 1;
            }
            if ((createProject ? 1 : 0) + (createSession ? 1 : 0) + (manageCatalog ? 1 : 0) + (chatMode ? 1 : 0) + (webUi ? 1 : 0) > 1)
                throw new ArgumentException("Escolha apenas um modo de gestão do catálogo.");
            if (webUi)
            {
                if (listHistory || showHistory || showRun || exportHtml || allowCreate
                    || useHistory || createProject || createSession || manageCatalog || chatMode)
                    throw new ArgumentException("--web-ui não aceita outro modo nem grant de escrita.");
                var uiKeys = webTasks
                    ? new[] { "--catalog", "--port", "--journal", "--endpoint", "--model",
                        "--budget-cents", "--max-call-cents", "--input-usd-per-million",
                        "--output-usd-per-million", "--web-process-budget-cents", "--web-max-runs" }
                    : new[] { "--catalog", "--port", "--journal" };
                if (fields.Keys.Except(uiKeys, StringComparer.Ordinal).Any())
                    throw new ArgumentException("Opções de modelo/custo da UI exigem --web-tasks.");
                if (embedTextArtifacts && !fields.ContainsKey("--journal"))
                    throw new ArgumentException("--embed-text-artifacts exige --journal.");
                var port = fields.TryGetValue("--port", out var rawPort)
                    ? int.Parse(rawPort, NumberStyles.None, CultureInfo.InvariantCulture)
                    : CliWebUi.DefaultPort;
                CliWebTaskRunner? taskRunner = null;
                if (webTasks)
                {
                    var settings = new WebTaskSettings(
                        Need("--endpoint"), Need("--model"),
                        long.Parse(Need("--budget-cents"), CultureInfo.InvariantCulture),
                        long.Parse(Need("--max-call-cents"), CultureInfo.InvariantCulture),
                        decimal.Parse(Need("--input-usd-per-million"), CultureInfo.InvariantCulture),
                        decimal.Parse(Need("--output-usd-per-million"), CultureInfo.InvariantCulture),
                        long.Parse(Need("--web-process-budget-cents"), CultureInfo.InvariantCulture),
                        fields.TryGetValue("--web-max-runs", out var maxRuns)
                            ? int.Parse(maxRuns, CultureInfo.InvariantCulture) : 8,
                        webWithHistory, webReviewTeams);
                    taskRunner = new CliWebTaskRunner(Need("--catalog"),
                        fields.GetValueOrDefault("--journal"), settings);
                }
                else if (webWithHistory || webReviewTeams)
                    throw new ArgumentException("--web-with-history e --web-review-teams exigem --web-tasks.");
                await CliWebUi.ServeAsync(Need("--catalog"), port,
                    journalDirectory: fields.GetValueOrDefault("--journal"),
                    embedTextPreviews: embedTextArtifacts, taskRunner: taskRunner);
                return 0;
            }
            if (webTasks || webWithHistory || webReviewTeams || fields.ContainsKey("--web-process-budget-cents")
                || fields.ContainsKey("--web-max-runs"))
                throw new ArgumentException("Opções de tarefas web exigem --web-ui.");
            if (fields.ContainsKey("--port"))
                throw new ArgumentException("--port exige --web-ui.");
            if (fields.ContainsKey("--session-budget-cents") && !chatMode)
                throw new ArgumentException("--session-budget-cents exige --chat.");
            if (chatMode)
            {
                if (listHistory || showHistory || showRun || exportHtml || embedTextArtifacts || useHistory || createProject || createSession || manageCatalog)
                    throw new ArgumentException("--chat não combina com modos de consulta, exportação ou gestão.");
                var hasSessionCeiling = fields.TryGetValue("--session-budget-cents", out var rawSessionCeiling);
                var sessionCeiling = hasSessionCeiling
                    ? long.Parse(rawSessionCeiling!, CultureInfo.InvariantCulture) : (long?)null;
                var chatFields = fields.Where(kv => kv.Key != "--session-budget-cents")
                    .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);
                return await CliInteractiveChat.RunAsync(chatFields, allowCreate,
                    Console.In, Console.Out, RunAsync, sessionCeiling);
            }
            if (createProject || createSession || manageCatalog)
            {
                if (listHistory || showHistory || showRun || exportHtml || allowCreate
                    || embedTextArtifacts || useHistory)
                    throw new ArgumentException("Modos de gestão não executam agente nem aceitam modos de consulta/execução.");
                if (manageCatalog)
                {
                    if (fields.Keys.Any(k => k != "--catalog"))
                        throw new ArgumentException("--manage aceita somente --catalog.");
                    return CliCatalogManagement.Manage(Need("--catalog"), Console.In, Console.Out);
                }
                if (createProject)
                {
                    if (fields.Keys.Any(k => k is not ("--catalog" or "--project" or "--project-name")))
                        throw new ArgumentException("--create-project aceita somente --catalog, --project e --project-name.");
                    var project = CliCatalogManagement.CreateProject(Need("--catalog"),
                        Need("--project"), Need("--project-name"));
                    Console.WriteLine($"Projeto criado: {project.Id} — {project.Name}");
                    return 0;
                }
                if (fields.Keys.Any(k => k is not ("--catalog" or "--project-id" or "--session-title")))
                    throw new ArgumentException("--create-session aceita somente --catalog, --project-id e --session-title.");
                var session = CliCatalogManagement.CreateSession(Need("--catalog"),
                    Need("--project-id"), Need("--session-title"));
                Console.WriteLine($"Sessão criada: {session.Id} — {session.Title}");
                return 0;
            }
            if (exportHtml)
            {
                if (listHistory || showHistory || showRun || allowCreate || useHistory
                    || fields.Keys.Any(k => k is not ("--catalog" or "--output" or "--journal")))
                    throw new ArgumentException("Exportação visual aceita apenas --catalog, --output e --journal.");
                if (embedTextArtifacts && !fields.ContainsKey("--journal"))
                    throw new ArgumentException("--embed-text-artifacts exige --journal.");
                Console.WriteLine("Snapshot offline: " + await CliHtmlSnapshot.ExportAsync(
                    Need("--catalog"), Need("--output"), fields.GetValueOrDefault("--journal"), embedTextArtifacts));
                return 0;
            }
            if (embedTextArtifacts)
                throw new ArgumentException("--embed-text-artifacts exige --export-html.");
            if (fields.ContainsKey("--output"))
                throw new ArgumentException("--output exige --export-html.");
            if (showRun)
            {
                if (listHistory || showHistory || allowCreate || useHistory || fields.Keys.Any(k => k is not ("--journal" or "--run-id")))
                    throw new ArgumentException("Consulta de run aceita apenas --journal e --run-id.");
                foreach (var line in await CliRunJournalCommands.ShowAsync(Need("--journal"), Need("--run-id")))
                    Console.WriteLine(line);
                return 0;
            }
            if (listHistory || showHistory)
            {
                if (listHistory && showHistory || allowCreate || useHistory || fields.Keys.Any(k => k is not (
                    "--catalog" or "--project-id" or "--session-id")))
                    throw new ArgumentException("Modo de consulta aceita apenas --catalog, --project-id e --session-id.");
                var catalog = Need("--catalog");
                var lines = listHistory ? CliHistoryCommands.List(catalog)
                    : CliHistoryCommands.Show(catalog, Need("--project-id"), Need("--session-id"));
                foreach (var line in lines) Console.WriteLine(line);
                return 0;
            }

            if (fields.ContainsKey("--run-id"))
                throw new ArgumentException("--run-id exige --show-run.");
            if (fields.ContainsKey("--agent-profile-id") && (!fields.ContainsKey("--catalog")
                || !fields.ContainsKey("--project-id") || !fields.ContainsKey("--session-id")))
                throw new ArgumentException("--agent-profile-id exige projeto e sessão existentes.");
            var root = Path.GetFullPath(Need("--project"));
            if (fields.TryGetValue("--journal", out var journalDirectory))
                CliRunJournalCommands.RequireOutsideWorkspace(journalDirectory, root);
            if (!Directory.Exists(root)) throw new ArgumentException("O diretório de projeto precisa existir.");
            var goal = Need("--goal");
            var endpoint = new Uri(Need("--endpoint"), UriKind.Absolute);
            var model = Need("--model");
            var budgetCents = long.Parse(Need("--budget-cents"), CultureInfo.InvariantCulture);
            var callCents = long.Parse(Need("--max-call-cents"), CultureInfo.InvariantCulture);
            var priceIn = decimal.Parse(Need("--input-usd-per-million"), CultureInfo.InvariantCulture);
            var priceOut = decimal.Parse(Need("--output-usd-per-million"), CultureInfo.InvariantCulture);
            if (budgetCents < 1 || callCents < 1 || callCents > budgetCents)
                throw new ArgumentException("Orçamento por operação e total devem ser positivos; por operação <= total.");

            if (!fields.ContainsKey("--catalog")
                && fields.Keys.Any(k => k is "--project-id" or "--session-id" or "--project-name" or "--session-title"))
                throw new ArgumentException("Opções de histórico exigem --catalog.");
            if (fields.ContainsKey("--session-id") && !fields.ContainsKey("--project-id"))
                throw new ArgumentException("--session-id exige --project-id.");
            if (useHistory && (!fields.ContainsKey("--catalog")
                || !fields.ContainsKey("--project-id") || !fields.ContainsKey("--session-id")
                || fields.ContainsKey("--project-name") || fields.ContainsKey("--session-title")))
                throw new ArgumentException("--use-history exige sessão existente: --catalog, --project-id e --session-id, sem nomes de nova sessão.");

            var secret = Environment.GetEnvironmentVariable("ECOAI_API_KEY");
            if (string.IsNullOrWhiteSpace(secret) && !endpoint.IsLoopback)
                throw new ArgumentException("Configure ECOAI_API_KEY para endpoint não-local.");

            // O endpoint não pode redirecionar a chave para outro host.
            using var http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
                { Timeout = TimeSpan.FromSeconds(90) };
            var provider = new ChatCompletionsProvider(http, endpoint, secret, priceIn, priceOut);
            var providers = new ProviderRegistry().Register(provider);
            var contextId = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(root))).ToLowerInvariant()[..16];
            var context = ContextPath.Create(
                new(ContextLevel.Ecosystem, "ecosystem"),
                new(ContextLevel.Product, "ecosystem-ai"),
                new(ContextLevel.Project, contextId));
            var sandbox = new FileSandbox(root);
            var host = new ToolHost().Register(new FilesReadTool(sandbox, context));
            var capabilities = new List<string> { FileToolIds.Read };
            var permissions = new List<string> { Permissions.AgentAct, Permissions.FsRead };
            if (allowCreate)
            {
                host.Register(new FilesWriteTool(sandbox, context));
                capabilities.Add(FileToolIds.Write);
                permissions.Add(Permissions.FsWrite);
            }
            var grant = ToolGrant.Of(capabilities, permissions);
            var clock = new WallClock();
            var ledger = new InMemoryLedger(clock, "USD");
            var scope = new BudgetScope(BudgetScopeKind.Project, contextId);
            ledger.SetLimits(scope, new BudgetLimits(Total: new Money(budgetCents, "USD"),
                PerOperation: new Money(callCents, "USD")));
            IEventLog log = journalDirectory is null ? new LocalRunEvents() : new LocalRunEventLog(journalDirectory);
            IVerifier verifier = fields.TryGetValue("--accept-exists", out var file)
                ? new FileExistsVerifier(sandbox)
                : new ResponsePresentVerifier();
            var redactor = new SecretRedactor();
            if (!string.IsNullOrWhiteSpace(secret) && secret.Length >= SecretRedactor.MinimumLength)
                redactor.Register(secret);
            var history = fields.TryGetValue("--catalog", out var catalogDirectory)
                ? CliSessionPersistence.Open(catalogDirectory, root,
                    fields.GetValueOrDefault("--project-id"), fields.GetValueOrDefault("--session-id"),
                    fields.GetValueOrDefault("--project-name"), fields.GetValueOrDefault("--session-title"))
                : null;
            var runner = new AgentRunner(providers, host, ledger, log, clock, verifier, redactor: redactor);
            var workspace = new WorkspaceSession("cli:" + contextId, runner, context, grant, grant, [scope]);
            var profile = new ModelProfile(provider.ProviderId, model,
                new ModelCapabilities(true, false, true, false, false, 32_000), new Money(callCents, "USD"));
            var localAgent = fields.TryGetValue("--agent-profile-id", out var agentProfileId)
                ? new LocalAgentRosterStore(catalogDirectory!).Read().Agents.SingleOrDefault(a =>
                    a.Id == agentProfileId && a.ProjectId == fields["--project-id"])
                    ?? throw new ArgumentException("Agente inexistente ou de outro projeto.")
                : null;
            var baseInstructions = "Você opera no projeto autorizado. Use apenas as ferramentas anunciadas; sem autorização para sobrescrever ou excluir. Relate resultados e limites. Não invente testes ou verificações.";
            var agent = new AgentDefinition(
                localAgent is null ? new AgentIdentity("cli-assistant", "Assistente", "executor")
                    : new AgentIdentity(localAgent.Id, localAgent.Name, "executor"),
                profile, localAgent is null ? baseInstructions
                    : baseInstructions + "\nFunção do agente: " + localAgent.Instructions,
                8, grant);
            // Captura um snapshot ANTES de adicionar a solicitação atual ao catálogo.
            // O histórico só vira contexto do modelo quando o usuário pede explicitamente.
            var taskGoal = useHistory
                ? redactor.Redact(CliSessionContext.Compose(history!.Read(), history.ProjectId, history.SessionId, goal))
                : goal;
            var task = new TaskSpec("cli-task", taskGoal, file is null ? ["response-present"] : ["exists:" + file]);
            using var cancel = new CancellationTokenSource();
            ConsoleCancelEventHandler handler = (_, e) => { e.Cancel = true; cancel.Cancel(); };
            Console.CancelKeyPress += handler;
            try
            {
                history?.Begin(redactor.Redact(goal));
                if (history is not null)
                    Console.WriteLine($"Histórico local — projeto: {history.ProjectId} / sessão: {history.SessionId}");
                var runId = "cli-run-" + Guid.NewGuid().ToString("N");
                Console.WriteLine($"Execução: {runId}");
                var result = await workspace.ExecuteAsync(runId, task, agent,
                    cancellationToken: cancel.Token);
                var events = await log.ReadRunAsync(runId, CancellationToken.None);
                foreach (var entry in events.Where(e => e.Kind is EventKind.ToolCalled or EventKind.ToolDenied
                    or EventKind.ToolResult or EventKind.ProviderFailed))
                    Console.WriteLine($"{entry.Kind}: {entry.Tool ?? entry.Result ?? "resposta"}");
                var final = events.Where(e => e.Kind == EventKind.ModelResponded && e.Payload is not null)
                    .Select(e => ContentSerializer.FromJson(e.Payload!))
                    .SelectMany(x => x.OfType<TextBlock>()).LastOrDefault()?.Text;
                if (!string.IsNullOrWhiteSpace(final)) Console.WriteLine("\n" + redactor.Redact(final));
                var spent = events.Where(e => e.Kind == EventKind.ModelResponded).Sum(e => e.Cost?.Minor ?? 0);
                Console.WriteLine($"Status: {result.State.Status}");
                Console.WriteLine($"Verificação: {result.Verification?.Evidence ?? "ausente"}");
                Console.WriteLine($"Custo: {(provider.LastCostEstimated ? "estimado " : "")}{spent} centavos USD; limite local {budgetCents}");
                foreach (var artifact in result.Artifacts) Console.WriteLine($"Artefato: {artifact.Location}");
                if (history is not null)
                {
                    var persistedStatus = result.State.Status switch
                    {
                        RunStatus.Succeeded => "succeeded",
                        RunStatus.Failed => "failed",
                        RunStatus.Cancelled => "cancelled",
                        RunStatus.Blocked => "blocked",
                        _ => throw new InvalidOperationException("Status ainda não persistível.")
                    };
                    history.Complete(new RunReceipt(runId, persistedStatus, spent, "USD",
                        result.State.Verified,
                        result.Verification is null ? null : redactor.Redact(result.Verification.Evidence),
                        DateTimeOffset.UtcNow,
                        CostEstimated: provider.LastCostEstimated),
                        string.IsNullOrWhiteSpace(final) ? null : redactor.Redact(final));
                }
                return result.State.Status == RunStatus.Succeeded ? 0 : 1;
            }
            finally { Console.CancelKeyPress -= handler; }
        }
        catch (Exception e) when (e is ArgumentException or FormatException or OverflowException
            or UriFormatException or IOException or InvalidDataException or InvalidOperationException
            or KeyNotFoundException)
        {
            Console.Error.WriteLine("Configuração inválida: " + e.Message);
            return 2;
        }
        catch (OperationCanceledException) { Console.Error.WriteLine("Execução cancelada."); return 130; }
    }

    private sealed class WallClock : IClock
    {
        public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken token) => new(Task.Delay(delay, token));
    }

    // Adapter local para a porta IEventLog; estado e replay continuam no Core.
    private sealed class LocalRunEvents : IEventLog
    {
        private readonly Dictionary<string, List<RuntimeEvent>> _events = new(StringComparer.Ordinal);
        public ValueTask AppendAsync(RuntimeEvent entry, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            if (!_events.TryGetValue(entry.RunId, out var list)) _events[entry.RunId] = list = [];
            if (entry.Sequence != list.Count + 1) throw new InvalidOperationException("Sequência inconsistente.");
            list.Add(entry);
            return ValueTask.CompletedTask;
        }
        public ValueTask<IReadOnlyList<RuntimeEvent>> ReadRunAsync(string id, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            return ValueTask.FromResult<IReadOnlyList<RuntimeEvent>>(_events.TryGetValue(id, out var list)
                ? list.ToArray() : []);
        }
    }

    // Verifica apenas PRESENÇA de resposta; não é verificação da verdade das afirmações.
    private sealed class ResponsePresentVerifier : IVerifier
    {
        public ValueTask<VerificationResult> VerifyAsync(TaskSpec task, RunOutput output, CancellationToken token) =>
            ValueTask.FromResult(!string.IsNullOrWhiteSpace(output.FinalText)
                ? VerificationResult.Pass(task.Id, "Resposta não vazia; conteúdo/qualidade ainda exigem avaliação humana",
                    "response-present")
                : VerificationResult.Fail(task.Id, "Nenhuma resposta textual", "response-present"));
    }
}
