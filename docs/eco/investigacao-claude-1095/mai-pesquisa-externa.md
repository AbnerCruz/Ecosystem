Modelo: Sonnet 5.5 (ID informado pelo ambiente: claude-sonnet-5-5); nível de esforço: não verificável pelo agente.

# Mai — pesquisa externa crítica (Issue #1099, missão documental #1095)

Data: 2026-12-05. Escopo: somente leitura. Nada no repositório foi alterado.

## 0. Método, limites e graus de confiança (ler primeiro)

- **Acesso real.** O WebFetch ficou bloqueado para quase todos os hosts (docs.temporal.io, langchain, modelcontextprotocol.io, a2a-protocol.org, docs.anthropic.com, developers.openai.com, openai.com, docs.x.ai: "getaddrinfo ENOTFOUND", fora da lista de domínios permitidos da sessão). Hacker News e Reddit também não resolveram via curl. **Nenhuma thread de HN ou Reddit foi aberta diretamente.**
- **Fontes que de fato li (texto integral):** `raw.githubusercontent.com` funcionou. Li os arquivos primários da especificação MCP de autorização (versão 2026-07-28), da especificação A2A (`docs/specification.md`), das licenças (Temporal, LangGraph, CrewAI, A2A, Codex, n8n, Odoo, ERPNext, Claude Code) e dos READMEs (AutoGen, Codex, Claude Code). Esses itens têm confiança **alta**.
- **Fontes por WebSearch:** o resultado devolve só resumos e títulos/URLs. Eu **não abri** essas páginas. Tudo que vem daí é **média** (documentação oficial, só o trecho resumido) ou **baixa** (blog, vendor, terceiros). Cada URL citada apareceu em resultado de busca; nenhuma foi inventada. Os URLs devem ser reabertos antes de entrarem como evidência normativa no dossiê.
- **Escala:** A = li o texto primário; M = resumo de busca de fonte oficial/primária; B = terceiros, vendor com interesse comercial, relato anedótico.
- **Lacunas declaradas:** fencing/leases como recurso de usuário no Temporal (a busca não confirmou; ver 1.1); especificação de segurança do MCP (`security_best_practices`, URL de rascunho retornou 404, só o link citado dentro do texto de autorização foi lido); ERPNext (permissões) sem fonte aberta; Linear/GitHub só parcialmente; nenhuma leitura direta de HN/Reddit/Discourse.

## 1. Referências, uma a uma

Formato: mecanismo relevante para Mai, licença/limitação, o que NÃO copiar.

### 1.1 Temporal (execução durável)
- **Mecanismo.** O histórico de eventos recria o estado após falha; o worker reexecuta o código do workflow e os comandos gerados no replay são casados com o histórico, sem reexecutar atividades. O código do workflow precisa ser determinístico; chamadas externas (API, LLM, banco) vão em Activities. Fonte: https://docs.temporal.io/encyclopedia/event-history/event-history-go (M). Heartbeat timeout detecta worker perdido mais cedo que start-to-close, e a tentativa vira elegível para retry conforme a política; há política de retry padrão: https://docs.temporal.io/develop/python/activities/timeouts (M).
- **Mapeia para Mai:** retomada após falha (MAI-E02, E04), checkpoint/tentativa em `Execution`, timeouts por tentativa, sinais para colaboração humana.
- **Fencing/leases:** a busca não confirmou fencing token como recurso de usuário do Temporal. Não afirmo que exista. A teoria de referência para a regra "dois workers não confirmam a mesma operação" é Kleppmann, "How to do distributed locking": lease sozinha é insegura se o cliente pausa; é preciso token monotônico validado pelo recurso protegido, atomicamente: https://martin.kleppmann.com/2016/02/08/how-to-do-distributed-locking.html (M; texto não aberto). Isso é a base conceitual do campo `fencing` em `Execution` no doc 15.
- **Licença:** MIT (Temporal Technologies, 2025) (A): https://raw.githubusercontent.com/temporalio/temporal/main/LICENSE.
- **Limitações (B/M):** curva de aprendizado alta; mudar código com execuções em voo causa erro de não determinismo, versionamento por `patched()` deixa ramos permanentes no código ou exige Worker Versioning (https://raw.githubusercontent.com/stevekinney/weft/HEAD/documentation/architecture/temporal-comparison.md, https://temporal.io/blog/safe-deployments-with-temporal-worker-versioning-on-kubernetes , B/vendor). Limites de histórico/payload: a busca não os cobriu; **não verificado**.
- **NÃO copiar:** a exigência de código determinístico escrito por humano como único modelo. Em Mai o "workflow" é decidido por um agente LLM, que é não determinístico por natureza; o que se aproveita é o princípio (efeitos registrados em log antes de seguir, replay sem repetir efeito), não o SDK. Tampouco assumir que adotar Temporal resolve o ADR-0052 (runtime próprio) sem NN-022.

### 1.2 LangGraph (checkpointing, HITL)
- **Mecanismo.** Checkpointer salva snapshot do estado a cada passo, indexado por `thread_id`; `interrupt()` persiste o estado e espera indefinidamente até retomada com `Command`; store separado guarda memória de longo prazo entre threads; modos de durabilidade trocam desempenho por consistência (modo "exit" só grava ao sair). Fontes: https://docs.langchain.com/oss/python/langgraph/durable-execution , https://docs.langchain.com/oss/python/langgraph/interrupts , https://docs.langchain.com/oss/python/langgraph/checkpointers (M).
- **Mapeia para Mai:** checkpoint de missão, pausa para aprovação humana, distinção memória de curto prazo (thread) versus longo prazo (store), "retomar a partir do último checkpoint".
- **Limitação:** para ser seguro o fluxo precisa ser determinístico e idempotente, com efeitos colaterais dentro de tarefas (mesma doc, M). `interrupt()` dentro de loops não determinísticos é desaconselhado (docs JS, M). Checkpoint no modo mais barato não permite recuperar falhas no meio (M).
- **Licença:** MIT (LangChain, 2024) (A): https://raw.githubusercontent.com/langchain-ai/langgraph/main/LICENSE.
- **NÃO copiar:** thread como única unidade de identidade (Mai tem organização, missão, execução e grant como entidades próprias); persistência acoplada ao grafo do framework; memória sem revisão/autorização (o complemento do doc 15 exige memória revisada e autorizada).

### 1.3 AutoGen (e sucessor)
- **Fato (A):** o repositório está **arquivado e sem manutenção**, sem correções de segurança; o sucessor é o Microsoft Agent Framework: https://raw.githubusercontent.com/microsoft/autogen/main/README.md.
- **Mecanismo no sucessor (M):** workflows tipados em grafo, checkpoint ao fim de cada superstep, armazenamento em memória ou Cosmos DB, padrão request/response para humano; o guia diz que hoje foca em processo único, com execução distribuída planejada: https://learn.microsoft.com/agent-framework/workflows/checkpoints , https://learn.microsoft.com/agent-framework/migration-guide/from-autogen (M).
- **Lição para Mai:** projeto multiagente de prestígio foi arquivado; dependência de framework de terceiros tem risco de ciclo de vida (consistente com NN-020/ADR-0052). Conversa multiagente livre como modelo central não sobreviveu como produto.
- **NÃO copiar:** conversa de grupo de agentes como mecanismo de coordenação sem contrato de missão/aceite.
- **Licença:** não verifiquei o texto de licença do AutoGen/MAF nesta rodada (o README não a declara no trecho lido). Lacuna.

### 1.4 CrewAI
- **Mecanismo (M):** papéis/tarefas, processo hierárquico com gerente, `allow_delegation` ligado por padrão, `human_input` por tarefa, quatro tipos de memória (curto prazo, longo prazo, entidade, contextual), Flows com estado e execução retomável: https://docs.crewai.com/en/index , https://docs.crewai.com/v1.14.5/en/concepts/processes . A própria busca registrou divergência entre FAQ e página de processos sobre criação automática do gerente (confiança baixa nesse detalhe).
- **Licença:** MIT (crewAI, Inc., 2025) (A): https://raw.githubusercontent.com/crewAIInc/crewAI/main/LICENSE.
- **Crítica (B):** comentários de churn de API entre versões e depuração por logs: https://tianpan.co/blog/2026/04/19/orchestration-framework-trap-langchain-production (B, autor pode ter interesse).
- **NÃO copiar:** delegação irrestrita por padrão (contraria NN-016 e o modelo de `Grant` com pai e limites); metáfora de "equipe de papéis" fixos (MAI-E08 pede composição não predefinida).

### 1.5 n8n
- **Mecanismo (M):** modo fila com workers e Redis (`EXECUTIONS_MODE=queue`), concorrência por worker padrão 10; SQLite não recomendado em modo fila: https://docs.n8n.io/deploy/host-n8n/configure-n8n/scaling/enable-queue-mode (M). Bom exemplo de "execução persistente remota fora do cliente" e de gatilhos (webhook/agenda) como entidade (`Trigger`).
- **Licença (A):** Sustainable Use License, não é open source: uso só para fins internos de negócio ou não comerciais, redistribuição só gratuita e não comercial; arquivos `.ee.` exigem licença Enterprise: https://raw.githubusercontent.com/n8n-io/n8n/master/LICENSE.md. **Não reutilizar código** em produto distribuível.
- **Limitação (B):** a documentação de produção de modo fila é considerada rasa por usuários; falhas por configuração de Redis são frequentes: https://community.n8n.io/t/how-to-properly-scale-n8n-with-heavy-compute-workflows-queue-mode-issues/177267 (B).
- **NÃO copiar:** workflow visual fixo como linguagem de composição; o fluxo de Mai é decidido por missão e agentes.

### 1.6 Odoo / ERPNext (modelo organizacional e permissões)
- **Odoo (M):** grupos + regras de registro (`record rules`) baseadas em `company_ids`; `check_company` garante consistência entre registros de empresas diferentes: https://www.odoo.com/documentation/master/developer/howtos/company.html . Limite reportado: atribuição de grupo vale para todas as empresas, e papéis diferentes por empresa exigem regras complicadas: https://www.odoo.com/hi_IN/forum/help-1/multicompany-access-rights-and-record-rules-245538 (B).
- **Lição para Mai:** uma "holding" real tem várias entidades com autoridade diferente por entidade; modelar papel global e acesso por escopo causa o problema reportado. Isso reforça que Mai separe papel organizacional de `Grant` com recurso, limite e pai (como o doc 15 já afirma: "papel organizacional não implica acesso").
- **Licenças (A):** Odoo Community LGPL-3.0 (https://raw.githubusercontent.com/odoo/odoo/master/LICENSE; a edição Enterprise é separada, não verificada); ERPNext GPL-3.0 (https://raw.githubusercontent.com/frappe/erpnext/develop/license.txt), copyleft forte, **não incorporar código**; só estudo conceitual.
- **ERPNext:** sem fonte de permissões aberta nesta rodada. Lacuna.
- **NÃO copiar:** esquema ERP de módulos/documentos contábeis; "papel = lista de permissões de modelo" sem prazo, limite nem revogação por delegação.

### 1.7 GitHub (Copilot coding agent) e Linear (atribuição e revisão)
- **GitHub (M):** atribuir issue ao agente abre PR em rascunho; o agente **não** marca "pronto para revisão", não aprova nem faz merge; quem pediu o PR não pode aprová-lo; workflows do Actions não rodam automaticamente nos pushes do agente até um usuário com escrita clicar em aprovar; internet restrita por firewall, com aviso no PR quando algo é bloqueado; comentários posteriores na issue não são vistos pelo agente, só na PR: https://docs.github.com/copilot/concepts/coding-agent/about-copilot-coding-agent , https://docs.github.com/en/copilot/concepts/agents/cloud-agent/risks-and-mitigations .
- **Linear (M):** delegação a agente mantém o humano responsável pela conclusão; agente só aparece se tiver acesso ao time; orientações de agente por workspace; visões filtradas por "delegate": https://linear.app/docs/assigning-issues , https://linear.app/docs/agents-in-linear .
- **Mapeia para Mai:** separação entre quem executa e quem aceita (aceite independente), responsabilidade humana preservada na delegação, evidência na forma de PR/rascunho, firewall como bloqueio observável (MAI-E04: ausência vira dado).
- **Licença:** serviços proprietários; só como referência de desenho.
- **NÃO copiar:** acoplamento ao GitHub como autoridade do ciclo de missão (NN-015: GitHub não é IPC); modelo "issue = tarefa de código" para uma Mai de propósito geral.

### 1.8 MCP (incluindo autorização)
- **Fatos lidos no texto primário da versão 2026-07-28 (A):** autorização é **opcional**; servidor MCP é resource server OAuth 2.1; clientes **MUST** usar Resource Indicators (RFC 8707), parâmetro `resource` com URI canônica do servidor nas requisições de autorização e de token; servidor **MUST** validar que o token foi emitido para ele (audiência) e responder 401 se inválido; cliente **MUST NOT** enviar a um servidor MCP tokens que não foram emitidos pelo servidor de autorização dele; escopos vêm do desafio `WWW-Authenticate` e a elevação de escopo é incremental (step-up); descoberta por metadados; Client ID Metadata Documents preferidos, Dynamic Client Registration marcado como depreciado; cliente deve registrar o `issuer` esperado e validar `iss` (RFC 9207) contra ataques de mix-up. Fonte: https://raw.githubusercontent.com/modelcontextprotocol/modelcontextprotocol/main/docs/specification/2026-07-28/basic/authorization/index.mdx .
- **Mapeia para Mai:** `Grant` com audiência/recurso explícito, proibição de repasse de token (token passthrough), escopo mínimo com elevação incremental, descoberta de ferramenta (`Tool.descriptor`).
- **O que a spec NÃO resolve (inferência minha, confiança média):** autorização do MCP trata cliente-para-servidor de ferramenta. Não define delegação entre agentes com grant derivado e limitado, orçamento, revogação em cascata, aprovação por hash de ação, nem proveniência. O doc 15 já diz "referências, não solução de domínio"; esta leitura confirma.
- **Riscos de ecossistema (M/B):** envenenamento de descrição de ferramenta e "rug pull" (a definição muda após aprovação); mitigações citadas: fixar hash da definição, lista de servidores permitidos, tratar saída de ferramenta como entrada hostil, reprompt quando `tools/list_changed`: https://labs.cloudsecurityalliance.org/research-rb/csa-whitepaper-mcp-security-tool-poisoning-20260506-csa-styled/ , https://www.elastic.co/security-labs/mcp-tools-attack-defense-recommendations , OWASP MCP03:2025 (via CSA). Estudo acadêmico de registros e servidores: https://arxiv.org/html/2510.16558v1 (M).
- **Licença:** repositório e spec: não li o arquivo de licença nesta rodada. Lacuna.
- **NÃO copiar:** confiar na descrição da ferramenta como dado seguro; descoberta automática de servidores sem lista autorizada.

### 1.9 A2A (Agent2Agent)
- **Fatos lidos (A):** estados de tarefa incluem SUBMITTED, WORKING, INPUT_REQUIRED, **AUTH_REQUIRED**, COMPLETED, FAILED, CANCELED, REJECTED; `contextId` agrupa tarefas e mensagens; agent card para descoberta, **assinatura opcional** por JWS com canonicalização JCS; autorização "dentro da tarefa" é delegada ao cliente via AUTH_REQUIRED (token OAuth ou aprovação humana antes de ação destrutiva); três vínculos (JSON-RPC, gRPC, HTTP+JSON); a versão 1.0 trouxe mudanças incompatíveis em `Part` e eventos. Fonte: https://raw.githubusercontent.com/a2aproject/A2A/main/docs/specification.md (seções 3.4, 7.6, 8.4, estados em 3.x/4.x).
- **Licença (A):** Apache-2.0: https://raw.githubusercontent.com/a2aproject/A2A/main/LICENSE.
- **Mapeia para Mai:** MAI-E05 (comunicação bidirecional com agentes externos); ciclo de vida de tarefa; "pedir autorização" como estado explícito da execução em vez de falha.
- **Limitação:** a spec define transporte e ciclo de vida de tarefa, não confiança entre organizações, orçamento nem prova de resultado. Agent card assinado é opcional, ou seja, descoberta confiável é decisão do integrador.
- **NÃO copiar:** adotar os estados A2A como estados internos de missão (o doc 15 tem estados próprios; mapear, não unificar, até haver segundo consumidor real, NN-022).

### 1.10 Claude Code e Codex (agentes de engenharia, sandbox, permissões)
- **Claude Code (M):** dois eixos: permissões (o agente pede) e sandbox (o SO impede), com isolamento de sistema de arquivos **e** de rede; se o sandbox não sobe, por padrão avisa e roda sem sandbox, a menos que `sandbox.failIfUnavailable`; modo "auto" usa um classificador separado para bloquear ações inseguras, mantendo regras ask/deny; a própria Anthropic descreve "approval fatigue" como motivação: https://code.claude.com/docs/en/sandboxing , https://anthropic.com/engineering/claude-code-sandboxing , https://anthropic.com/engineering/claude-code-auto-mode . Licença do cliente: proprietária, "Commercial Terms" (A): https://raw.githubusercontent.com/anthropics/claude-code/main/LICENSE.md .
- **Codex (M/A):** rede desligada por padrão no sandbox; política de aprovação separada do sandbox (o sandbox é a fronteira técnica, a aprovação decide quando parar e perguntar); regras por prefixo de comando (permitir/perguntar/proibir); proxy de rede com política de domínio; fase de setup com rede e fase de agente offline na nuvem: https://developers.openai.com/codex/agent-approvals-security (M). Licença Apache-2.0 (A): https://raw.githubusercontent.com/openai/codex/main/LICENSE .
- **Mapeia para Mai:** `Approval` com hash e uso; `Tool.effects`; "ferramenta ausente vira dado" (MAI-E03); sandbox como camada independente da decisão do modelo.
- **Lição (B, não verificada):** relatos de exclusão de arquivos com permissões desligadas, citados em segundo plano (Medium/blog); a issue citada (#10077) **não foi verificada**. Ver 2.3.
- **NÃO copiar:** confiar só na confirmação humana por comando (fadiga); modo "pular permissões" como atalho; assumir que sandbox local equivale a isolamento de organização multiusuário.

### 1.11 Devin
- **Mecanismo (M):** playbooks gerados a partir de sessões bem-sucedidas e refinados comparando sucessos e falhas; lista de conhecimento "útil" e "enganoso" por sessão (Session Insights); unidade de custo ACU; limite de ações repetidas para evitar laço caro: https://docs.devin.ai/work-with-devin/advanced-capabilities , https://docs.devin.ai/product-guides/session-insights , https://knowledge.cognition.ai/articles/1715208244-for-people-confused-about-session-credit-limits .
- **Mapeia para Mai:** aprendizado revisável (conhecimento marcado como útil/enganoso é um padrão concreto de revisão de memória), orçamento por unidade de trabalho, detecção de repetição.
- **Crítica independente (B, dados antigos de 2025):** em avaliação da Answer.AI, 3 de 20 tarefas concluídas, e o agente persistia em soluções impossíveis em vez de reconhecer bloqueios: https://theregister.com/2025/01/23/ai_developer_devin_poor_reviews (nome do artigo: The Register) e https://pages.hamel.dev/posts/devin . Pode estar defasada em relação a 2026.
- **Licença:** serviço proprietário. **NÃO copiar:** autonomia sem sinal de bloqueio; o ponto exato é MAI-E04 ("falha preserva progresso e expõe bloqueio").

### 1.12 "Dots" e "Grok Bot" (o que é verificável)
- **Dots (OpenAI), lançado em 29/09/2026 (M/B):** agente pessoal sempre ativo; cada Dot pode ter identidade, credenciais e ferramentas próprias; permissões configuráveis, regras personalizadas, revisão de ações, pausa/redirecionamento; monitor que pode pausar; especialistas corporativos em piloto, integração com gestão de agentes da Microsoft; a própria OpenAI afirma que injeção de prompt é reduzida, não eliminada. Fontes: https://techcrunch.com/2026/09/29/openai-launches-dots-its-bubbly-agentic-avatar/ , https://thenewstack.io/openai-dots-gpt6-agents/ , https://openai.com/index/introducing-dots/ (listado em busca; **não consegui abrir**; confiança M/B). Observação importante: a busca também retornou projetos homônimos sem relação (DotBot, Netdots); não confundir.
- **Dots, avaliação independente (B):** em tarefas de cinco passos, violações de escopo em 8,6% dos casos segundo relato de review que cita o system card (https://cryptobriefing.com/openai-dots-ai-agent-hands-on-review/ , B, não verificado no system card); falha em demonstração ao vivo (https://americanbazaaronline.com/2026/10/01/openais-new-ai-agent-has-a-slow-morning-489182 , B); atrito de confirmações (https://www.eesel.ai/blog/openai-dots-review , B, vendor). Preço: fontes divergem (US$ 20 a US$ 100/mês); **não confirmado**.
- **Grok Bot (xAI), beta desde agosto de 2026 (M/B):** "colegas" persistentes com nome, papel e histórico; computador em nuvem que continua trabalhando com o cliente desligado; transformar demonstração em habilidade reutilizável; conectores, plugins e MCP; roda sobre o Grok 4.6. Fontes: https://x.ai/news/introducing-grok-bot , https://docs.x.ai/grok-bot/overview.md , https://www.infoq.com/news/2026/08/grok-bot-agent (listados por busca; **não consegui abrir**). A maioria dos guias é de terceiros. Fórum do Cursor traz relatos de "Bot failed to respond" de agosto a outubro de 2026: https://forum.cursor.com/t/all-grok-bots-fail-to-respond/170912 , https://forum.cursor.com/t/bot-failed-to-respond/173917 (B, são reports de usuários, sem estudo sistemático).
- **Mapeia para Mai:** é a referência de produto mais próxima de "execução remota persistente sobreviver ao cliente fechado" (MAI-E02). **Hipótese minha:** os dois são produtos de agente pessoal/por assinatura, não "cozinha organizacional" com autoridade composável; isso diferencia a Mai, mas é inferência baseada em material de marketing.
- **NÃO copiar:** nome/persona do agente como fundamento da identidade (Mai usa ID estável, NN-019); "aprender fazendo uma vez" sem revisão e grant; ambos são fechados (sem licença reutilizável).

## 2. Escuta das comunidades

Aviso: nenhum HN/Reddit lido diretamente. Os achados vêm de agregadores, blogs e fóruns de produto. Valem como **indícios**, não como pesquisa de opinião. Contagens e valores em dólar são autorrelatados.

### 2.1 O que usuários aprovam
- **Fronteira dura de sandbox mais permissão** em vez de só perguntar: a própria Anthropic e a Codex apresentam essa combinação como resposta à fadiga de aprovação (https://anthropic.com/engineering/claude-code-auto-mode , M). Confiança média.
- **Humano continua responsável e revisa antes de integrar** (rascunho de PR, aprovação independente, workflows só após clique): modelo do GitHub (https://docs.github.com/en/copilot/concepts/agents/cloud-agent/risks-and-mitigations , M) e delegação do Linear (M). Confiança média.
- **Checkpoint e retomada** como característica valorizada em frameworks de produção (LangGraph, MAF): é argumento de venda documentado pelos próprios fornecedores (M); aprovação do usuário final não medida. Confiança baixa para "aprovam".
- **Playbooks e habilidades extraídos de sessões bem-sucedidas** (Devin, Grok Bot): recurso de produto destacado (M/B); aceitação real não medida.
- **Voltar ao código simples** quando o framework atrapalha: relato recorrente de times que trocam abstrações por SDK direto (https://dev.to/leo_han_02060526/why-we-dropped-langchain-5532 , https://dev.to/nicolaric/why-we-removed-langgraph-from-our-ai-platform-i9o , B). Isso é aprovação do simples, rejeição da abstração opaca.

### 2.2 O que rejeitam
- **Custo descontrolado e laços infinitos.** Caso citado de US$ 47.000 por laço analyze-verify sem teto (autorrelatado): https://github.com/vkorost/state-of-ai-observability-2026/blob/main/reports/Claude%20-%20Runaway%20agent%20cost%20loop%20incidents.md , https://runcycles.io/blog/ai-agent-production-gap-what-developers-are-saying (B, vendor de controle de custo). Estudo acadêmico sobre laços agênticos infinitos em 6.549 projetos: https://arxiv.org/pdf/2607.01641 (M, preprint; não li). Relato de que `max_turns` e orçamento são opcionais em SDKs (B). Confiança baixa a média.
- **Falta de observabilidade.** Rastrear uma decisão por 8 agentes e 47 chamadas "praticamente impossível" (https://hackernoon.com/multi-agent-systems-introduce-new-challenges-in-orchestration-and-observability , B).
- **Depuração através de abstrações** e quebras de API entre versões (LangChain, CrewAI): https://tianpan.co/blog/2026/04/19/orchestration-framework-trap-langchain-production (B).
- **Agente que persiste em tarefa impossível** (Devin; também Dots com 8,6% de violações de escopo segundo uma review): fontes acima (B).
- **Falhas de resposta/perda de bot** (Grok Bot): fórum Cursor (B).
- **Atrito de confirmação** e **fadiga de aprovação**, que empurra para `--dangerously-skip-permissions`: https://spin.atomicobject.com/permission-fatigue-claude-code/ , https://anthropic.com/engineering/claude-code-auto-mode (M/B). Relatos de remoção destrutiva de arquivos com permissões desligadas existem (https://cmaven.github.io/en/claude/claude-code-permission-mode/ , B); o número de issue citado em outro post não foi confirmado.
- **Segurança de ferramentas e injeção de prompt.** "Lethal trifecta" (dados privados, conteúdo não confiável, canal externo): https://simonwillison.net/2025/Jun/16/the-lethal-trifecta/ (M, fonte respeitada, texto não aberto); Willison propõe cortar uma perna, geralmente a de saída, e a "Agents Rule of Two" para ações que mudam estado. Demonstração de sequestro do MCP oficial do GitHub via issue pública (Invariant Labs, via resumo de busca, B). Envenenamento e rug pull de ferramentas MCP (CSA, Elastic; M/B).
- **Operação de Temporal e versionamento**: troca de código com execuções em voo quebra por não determinismo (B).

### 2.3 O que desejam (deduzido do que pedem/contornam; confiança baixa)
- Teto de custo e de passos por padrão, com alerta, mas sem eliminar liberdade (aparece como lacuna: padrões opcionais nos SDKs).
- Rastro único e legível de decisão e ação entre agentes e ferramentas.
- Retomada sem perda de estado e sem repetir efeito colateral.
- Permissão granular, revisável e revogável, com menos cliques (fadiga) mas com sandbox real.
- Aprovação feita por humano diferente de quem pediu; resultado verificável por teste, não por afirmação do agente.
- Autonomia que assuma e sinalize bloqueio em vez de insistir.

## 3. Cobertura das perguntas do complemento do doc 15 (mecanismos × lacunas)

| Pergunta do complemento | Onde há referência | Lacuna |
|---|---|---|
| Investigar missão desconhecida; criar/descobrir ferramentas | MCP (descoberta, metadados), A2A (agent card), Grok Bot (conectores/skills) | Nenhuma referência demonstra criação segura de ferramenta nova por agente com revisão; só consumo de ferramentas existentes (inferência minha) |
| Memória e aprendizado revisados/autorizados | LangGraph (store), CrewAI (4 memórias), Devin (conhecimento útil/enganoso, playbooks) | Revisão e autorização de memória por humano/papel é pouco documentada |
| Retomada após falha de agente/diretor/worker | Temporal (histórico, heartbeat), LangGraph/MAF (checkpoint), n8n (fila/worker), Kleppmann (fencing) | Falha do "diretor" (agente coordenador) não é caso coberto nas fontes lidas |
| Humanos entram, colaboram e revogam autoridade | Linear/GitHub (delegação, aprovação independente), A2A (INPUT/AUTH_REQUIRED), Odoo (grupos/regras) | Revogação em cascata de grants derivados não vista em nenhuma fonte |
| Orçamento sem eliminar liberdade | Devin (ACU, limite de repetição), SDKs com teto opcional | Orçamento composto por organização/missão/agente não coberto |
| Resultado comprovado sem intervenção externa que mascare incapacidade | GitHub (PR rascunho + CI), Codex/Claude Code (testes locais) | Prova independente de que o agente não foi ajudado por fora não aparece nas fontes |
| Recursos Numa e Lunet por composição genérica com direitos | MCP/A2A (contratos), Odoo (escopo por empresa) | Proveniência e direitos de artefato: sem referência direta |

## 4. Tabela final: pergunta do proprietário → mecanismos de referência → riscos → hipótese a provar

(Sem prescrever solução técnica final. "Hipótese" é algo a demonstrar com experimento ou prova, não decisão.)

| Pergunta do proprietário | Mecanismos de referência | Riscos observados | Hipótese a provar |
|---|---|---|---|
| A missão continua se o cliente for fechado? | Temporal (histórico/heartbeat), n8n (fila+worker), Grok Bot/Dots (execução em nuvem) | Dependência de worker e provedor realmente disponíveis; falha de resposta em beta (fórum Cursor); não declarar capacidade da Qnax | Uma missão com dependências reinicia após matar o cliente e o worker, sem repetir efeito e sem perda de progresso, medido em teste de falha |
| Dois workers podem confirmar a mesma operação? | Kleppmann (fencing token), Temporal (retry/heartbeat) | Lease sem token validado pelo recurso é insegura | O recurso protegido rejeita token menor que o último aceito, comprovado em teste de pausa de worker |
| Um agente pode criar/descobrir ferramenta sem autoelevação? | MCP (descoberta, escopo incremental), A2A (agent card), Codex (regras por prefixo) | Envenenamento/rug pull de descrição; ferramenta nova com mais poder que o criador | Ferramenta nova nasce com grant menor ou igual ao do criador, hash da definição fixado, mudança exige nova aprovação |
| O que o agente aprende e quem autoriza? | LangGraph store, Devin (conhecimento útil/enganoso), CrewAI memória | Memória enganosa/envenenada que persiste; vazamento entre missões | Memória candidata fica em quarentena até revisão e tem proveniência; recuperar memória enganosa é reversível |
| Como humano entra e revoga autoridade? | Odoo (grupos e regras), GitHub/Linear (aprovador independente), MCP (audiência) | Papel global dá acesso demais (limite do Odoo); revogação parcial deixa grants derivados vivos | Revogar um grant invalida em cascata os derivados e a execução em curso revalida antes do próximo efeito |
| Como limitar gasto sem tirar liberdade? | Devin (ACU, anti-repetição), SDKs com teto opcional | Custo descontrolado em laço; teto rígido que mata trabalho útil | Orçamento por missão com alerta e pausa (não aborto) preserva progresso e impede laço; medir custo evitado e trabalho perdido |
| Como sei que o resultado é real? | GitHub (rascunho, aprovação independente, CI), Codex/Claude Code (testes) | Agente alega sucesso; revisor é o próprio solicitante; teste mascarado | Aceite exige evidência verificável por quem não executou; tentativa de burlar é detectada em caso adversarial |
| E se uma ferramenta, provedor ou orçamento falha? | Temporal (retry/timeout), LangGraph (checkpoint), A2A (estados) | Retry repete efeito colateral; "tentar de novo" mascara incapacidade | Falha preserva checkpoint, expõe bloqueio com causa e não repete efeito já confirmado |
| Posso conversar com agentes externos com segurança? | A2A (AUTH_REQUIRED, agent card assinado opcional), MCP (OAuth 2.1, audiência) | Descoberta sem verificação; repasse de token; mudança de versão incompatível | Mensagem externa nunca carrega mais autoridade que o grant do contato; token não é repassado entre serviços |
| Injeção de prompt e exfiltração | Willison (trifecta, Regra de Dois), Claude Code/Codex (sandbox de rede e arquivos), MCP/CSA | Combinação de dados privados, conteúdo não confiável e saída externa na mesma execução | Para cada execução se declara quais das três condições estão presentes; as de maior risco exigem corte de uma delas ou aprovação por hash |
| Posso compor uma organização (inclusive holding) sem modelo fixo? | Odoo (multiempresa), CrewAI (papéis, contraexemplo), A2A | Modelo fixo de papéis/templates; escopo por empresa difícil de expressar | Duas organizações de formas diferentes compostas só com entidades genéricas, sem código específico (MAI-E08) |
| Depender de framework de terceiros? | AutoGen arquivado, LangChain/CrewAI churn, ADR-0052 | Descontinuação, quebra de API, depuração opaca | O núcleo sobrevive à troca de qualquer dependência por contrato; nenhuma extração sem NN-022 |
| Mai consome Numa e opera Lunet por capacidade (E03)? | MCP/A2A (contratos), GitHub (artefato + CI) | Gambiarra quando ferramenta falta; direitos e proveniência de artefato | Ferramenta ausente produz registro de lacuna (dado), não improviso; artefato final tem hash, origem e direitos |

## 5. Observações finais e pendências para o próximo checkpoint

1. **Reabrir** com acesso liberado (docs.temporal.io, docs.langchain.com, modelcontextprotocol.io, a2a-protocol.org, code.claude.com, developers.openai.com, openai.com, docs.x.ai, news.ycombinator.com, reddit.com) para elevar M para A e ler HN/Reddit diretamente. Registre essa necessidade como lacuna no checkpoint.
2. **Lacunas de licença:** AutoGen/MAF, MCP (repositório), Temporal Cloud; Odoo Enterprise. Verificar antes de qualquer reuso.
3. **Não verificado:** issue #10077 do Claude Code; preços de Dots e Grok Bot; 8,6% de violações de escopo do Dots; limites de histórico/payload do Temporal; existência de fencing como recurso do Temporal.
4. A frente confirma a leitura do doc 15: nenhuma referência cobre sozinha grant derivado com revogação em cascata, orçamento composto e prova independente; esses são os pontos onde a Mai precisa de hipótese própria testável (NN-017/NN-018: nada disso é validado só por CI).
5. **Dados de produto 2026 (Dots, Grok Bot) vêm em grande parte de imprensa e blogs**; tratar como contexto de mercado, não como evidência técnica.
