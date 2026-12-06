# 01 — Auditoria interna por subsistema (Mai / `apps/institution`)

> Parte do [dossiê Mai](README.md), como especificação candidata, não normativa. Origem: investigação read-only feita por um subagente `claude-sonnet-5-5` com esforço `medium` (commit `2009f58`, antes em `docs/eco/investigacao-claude-1095/`), movida para cá como fonte única da auditoria.
>
> **Correspondência com a legenda do dossiê:** FATO = **[main]**; TESTADO = **[teste-declarado]** (existe teste, mas nenhum foi executado nesta missão); PR aberto = **[candidata]**; NÃO IDENTIFICADO / ausência = **[lacuna]**; tudo que não está em "TESTADO" = **[não testado]**. INFERÊNCIA e HIPÓTESE exigem prova antes de virar defeito ou requisito fechado.
>
> **Revisão pendente:** a verificação independente desta auditoria (#1101) ainda não foi feita. O coordenador conferiu por amostragem três fatos: os 2.526 arquivos `bin/obj` rastreados, `cleartextTrafficPermitted="true"` no `base-config` e `limits` gravado sem leitura de autorização em `Commands.Institution.cs:260,290,310`.



Base auditada: main `69838fca778c9f46d09de7b7577e37d4a96384b8` (PR #1094 integrado). Verificado: `git diff --stat a677deb 69838fc -- apps/institution` é vazio; o código de `apps/institution` é idêntico ao da release `institution-v0.1.0`/base dos PRs #1092 e #1093 (a677deb). Modo: somente leitura. Nada foi editado no repositório, nada foi comentado no GitHub, nenhum teste foi executado (ver §0.2).

Legenda: **FATO** = lido no código/doc/API citados. **INFERÊNCIA** = dedução minha a partir de fatos. **HIPÓTESE** = risco plausível que exige teste antes de ser tratado como falha. **NÃO IDENTIFICADO** = não encontrei no recorte; não prova inexistência. "TESTADO" = existe teste automatizado que exercita o ponto; não significa que eu o executei.

---

## 0. Escopo, método e impedimentos

### 0.1 Recorte lido (integral, salvo indicação)
- Docs: `apps/institution/{AGENTS,README,ROADMAP,SPEC}.md`, `VERSION` (0.1.0), `docs/{DEPENDENCIAS,FONTES,GUIA-DO-PROPRIETARIO,MODELO-DE-AMEACAS,OPERACAO,RELATORIO-DE-TESTES}.md`, `docs/bench-2026-12-03.json` (só existência/descrição em OPERACAO), `deploy/linux/{install,rollback}.sh`, `Directory.Build.props`, `global.json`.
- Código Core (todos os 16 arquivos .cs): `Kernel.cs`, `Storage/Db.cs`, `Application/{Platform,Authz,Bootstrap,Commands.Institution,Commands.Work,Commands.Resources,Commands.Tools,Commands.Operations}.cs`, `Runtime/{AgentRunner,Worker,ChatCompletionsAdapter}.cs`, `Execution/{Sandbox,Support,Web}.cs`. Servidor: `Program.cs`, `Bench.cs` (só cabeçalho). Android: `Client.cs` integral, `AndroidManifest.xml`, `network_security_config.xml`, `.csproj`; `MainActivity.cs`/`Screens*.cs`/`Ui.cs` lidos por amostragem e por grep de comandos chamados (NÃO li cada tela linha a linha).
- Testes: `tests/Institution.Tests/{Harness,InstitutionTests,ExecutionTests}.cs` (lidos em grande parte; a leitura dos corpos de alguns testes de ExecutionTests, p.ex. L135, L169, L186, L365, L396, L416, foi só pelo nome/comentário).
- Governança: ADR-0052, DEC-0070/0071/0072 em `docs/governance/decisions.json`, handoffs `HO-20261203-institution-mvp.json` e `HO-20261204-institution-portao.json`, `ecosystem.json` (componente `institution`), `.github/workflows/institution-{ci,release}.yml` (CI lido integral; release por grep de passos), `docs/distribution/direct-releases.md` (linha da Instituição).
- Eco: AGENTS.md raiz, `docs/eco/{README,15-Mai,17-Contratos,18-Transicao}.md`, ADD-0038, protocolo §10, `docs/proposals/eco-foundation/{03,07,08}`, índice e 08 do dossiê Numa (como padrão).
- GitHub (somente leitura): Issue #1099 e seus 2 comentários; PRs #1084, #1090, #1091, #1092, #1093 (corpo e lista de arquivos); conteúdo de `apps/institution/docs/ux/*` do head de #1093 (`73db0cb`).

### 0.2 Impedimentos
- **Testes não executados.** `dotnet` não existe neste ambiente (`which dotnet` vazio; sem `/usr/share/dotnet`, `~/.dotnet`). Tentei obter o SDK por `dot.net/v1/dotnet-install.sh` para o scratchpad (fora do repositório): o proxy de saída recusou `builds.dotnet.microsoft.com:443` com HTTP 403 (`connect_rejected`). Também não há `bwrap`. Logo: nenhum `dotnet test`, nenhum build, nenhuma prova de que os 46 casos passam neste commit. O que se sabe de resultado vem de docs/handoffs/PRs (46/46 local no handoff INST-1; "56/56" e "49/49" em PRs ainda não integrados), ou seja, **declaração de terceiros, não reproduzida por mim**.
- Não li o contrato original do MVP (`02-MVP-Plataforma-Institucional.md`) nem o relatório (`01-Relatorio-Plataforma-Institucional.md`): SPEC/ADR-0052/FONTES os citam como "fornecido pelo proprietário", mas **não existem no repositório** (`find` e `git log --all` por `*MVP-Plataforma*` não retornam nada). Os IDs A01–A26 dos testes só são verificáveis contra um documento ausente.

### 0.3 Inventário (FATO)
- 62 arquivos de código/doc/teste "de verdade" em `apps/institution` mais **2.526 arquivos de build (`bin/`, `obj/`) rastreados no git** (de 2.588 arquivos rastreados; ~97 MB; inclui APK assinado, binários `institution` linux-x64/arm64): `git ls-files apps/institution | grep -c '/bin/\|/obj/'` = 2526, apesar de `apps/institution/.gitignore` listar `bin/` e `obj/`. O PR #1091 (fechado sem merge) removia esses arquivos; o #1092 (aberto, 13 arquivos) **não** os remove.
- Código-fonte: Core ≈ 3.330 linhas C# (16 arquivos), Servidor 345, Android ≈ 1.440, testes ≈ 880. 87 comandos registrados (`Add(new(` : 32 Institution, 21 Work, 17 Tools, 11 Resources, 6 Operations); 66 deles são "ferramentas de agente" (`AgentTool: true`, número citado em `docs/ux/AUDITORIA-0.1.0.md` do PR #1093).
- Testes: 35 `[Fact]` + 1 `[Theory]` com 11 `[InlineData]` = **46 casos** (concorda com `docs/RELATORIO-DE-TESTES.md` e handoff "46/46"; **README.md:6 e ROADMAP.md:4 dizem 44 — contradição interna, FATO**; o commit `3711beb` também dizia 44).
- Governança: ADR-0052 *Aceito*, DEC-0070 (loop próprio, decidida por delegação do proprietário em 03/12/2026), DEC-0071 (chave beta pública de assinatura do APK). ID técnico `institution`, nome registrado "Plataforma Institucional" (`ecosystem.json`), nome público novo Mai (DEC-0072/ADD-0038; "não alteram IDs/paths/tags/pacotes").

---

## 1. Auditoria por subsistema

Convenção de citação: `arquivo:linha` relativo a `apps/institution/` na main 69838fc. Onde só tenho a função, cito a função.

### S1. Domínio e organização (organizações, relações, vínculos, humanos)

**O que existe (FATO)**
- Organização = árvore de pai único ("container primário"), estados `active|suspended|archived`, `metadata` JSON livre: `src/Institution.Core/Storage/Db.cs:122-124`; comandos `organizations.{create,update,move,set_state,list,get}` em `Commands.Institution.cs:99,111,120,135,144,153`. Ciclos recusados em `move` (`composition_cycle`, L120-134) — TESTADO (`InstitutionTests.cs:11`).
- Relações tipadas arbitrárias entre "entidades": `relations.create/delete` (`Commands.Institution.cs:165,176`), tabela `relations(from_id,to_id,type,scope,metadata,valid_until)` (`Db.cs:124`). A descrição declara "Relations never grant access by themselves". **Os ids `from_id/to_id` não são validados contra nenhuma tabela** (L165-175: INSERT direto) — FATO; consequência: relação com alvo inexistente é aceita (INFERÊNCIA de impacto). Só `from_id` define o escopo de autorização (`OrgFromAny`, L429-444).
- Vínculos (`memberships`) com papel texto livre sem privilégio (`Commands.Institution.cs:183`; `Db.cs:126-127`). TESTADO: "Changing a role label grants nothing" (`InstitutionTests.cs:75`).
- Principais: `principals(kind in human|agent|service)` (`Db.cs:118`). Há **um único dono** (`is_owner=1`) criado no bootstrap (`Bootstrap.cs:32-47`); outros humanos são criados só por ele (`principals.create_human`, `Commands.Institution.cs:80`, `Auth.Owner`, devolve token) — não há convite, aceite, e-mail, identidade externa, transferência de posse nem múltiplos donos.
- Sem receitas: `AGENTS.md:5` proíbe organizações/cargos/papéis predefinidos; instalação limpa vazia: TESTADO (`InstitutionTests.cs:42` "Empty_instance…"); o PR #1092 acrescenta `First_login_sees_an_empty_institution` (não integrado).
- Metas (`goals`) existem como tabela e comando (`Commands.Work.cs:17,26`) mas não são consumidas por nada (missões guardam `goal_id` apenas) — INFERÊNCIA a partir de grep (nenhuma lógica usa `goal_id`).

**O que os testes provam**: composição holding/subsidiária/subunidade/independente/multi-membership sem classes fixas (`InstitutionTests.cs:11`), concorrência otimista com `expected_version` (L33, opcional por chamada), assistente sem organização e equipe plana (L42).

**Só no SPEC / lacunas**
- Doc Mai (15) define `Organization(id, owner, memberships, relations, policies)`: **não há `owner` por organização** (só dono da instância) **nem `policies`** (nenhuma tabela/coluna de política; `metadata` é livre e não interpretada) — FATO.
- Doc Mai define `Participant(human account ou agent id)`: o humano é principal local com token; não há "account" Eco (ver S9).
- `goals`: sem semântica de execução.

**Riscos**: relação sem integridade referencial (FATO→risco de lixo/inferência errada); single-owner torna "colaboração humana" e "revogar autoridade de outro humano" dependentes de um ponto único (ver S7).

### S2. Agentes

**O que existe (FATO)**
- Agente = principal `kind=agent` + linha em `agents`: instruções, `instructions_version`, `provider_id`, `model`, `tools` (allow-list de padrões), `activation {on_message,on_mission}`, `max_steps` (1–100, padrão 12), `state` (`Db.cs:128-131`; `Commands.Institution.cs:198-247`).
- Instruções versionadas: o contador `instructions_version` sobe quando o texto muda e **uma cópia é gravada em `knowledge` com chave `instructions:<id>` (kind `instructions`)** (`Commands.Institution.cs:217-236`, linha do INSERT em knowledge). Não existe tabela própria de revisões; a "revisão" é uma entrada de conhecimento (FATO). Não há diff, rollback, nem aprovação de mudança de instruções.
- Estados `active|suspended|disabled`; suspender cancela execuções (`agents.set_state`, L238-247); agente não pode se reativar sozinho (L241). TESTADO (`InstitutionTests.cs:317`).
- Agente cria organização/agente filho/missão por ferramentas, dentro de grants: TESTADO com modelo **roteirizado** (`InstitutionTests.cs:227`).
- Tokens podem ser emitidos para qualquer principal (inclusive agente) pelo dono: `tokens.create` (`Commands.Institution.cs:87-92`: só exige `Must principals`). INFERÊNCIA: isso permitiria a um agente externo agir pela API **com a identidade de um agente** (sem teste dedicado — não vi).

**Lacunas vs doc 15**: `Agent(instruction revisions, provider/model, tools, budget, status)` — "budget" existe só como conta de recurso por escopo `agent:<id>` (S6), não como atributo do agente. Sem perfil de capacidade/adequação de modelo (a doc pede "modelos adequados ao trabalho, especialmente engenharia; avaliar qualidade/custo"): **NÃO IDENTIFICADO** qualquer política de adequação; o modelo é um string livre por agente.

**Riscos**: agente com `agents.update` no próprio escopo poderia reescrever suas instruções (HIPÓTESE, depende de grants; sem barreira específica no código além da concessão).

### S3. Missões, metas e execução

**O que existe (FATO)**
- Missão: estados efetivamente produzidos pelo código = `open, ready, in_progress, waiting_dependency, review, done, cancelled` (`Commands.Work.cs:13` lista também `waiting_approval`, `blocked`, mas **nenhum código define esses dois nem `failed`** — verificado por grep de `SetMissionState`: só chamadas L75/91/102/105/245). Portanto **falha de execução não leva a missão a `failed` nem a `blocked`**; a missão fica no estado em que estava e o bloqueio aparece só em `executions.wait_reason` — FATO. Doc 15 exige "bloqueada ... falha" na missão.
- Dependências com detecção de ciclo (`AddDependency`/`Reachable`, `Commands.Work.cs` ~L225-235) — TESTADO (`InstitutionTests.cs:192`). Retomada por dependência: `Refresh` acorda o responsável quando fica `ready` (L237-251).
- Critérios de aceite são **texto livre** (`acceptance`); `requires_evidence` só exige lista não vazia e que ids `art_*` existam (`missions.submit`, L80-93); **não verifica hash/conteúdo contra o critério**. Sem `requires_human_acceptance`, o assignee agente move a missão para `done` sozinho (L91) — **auto-atestado** (FATO).
- Revisão: o assignee não revisa a própria entrega; `requires_human_acceptance` exige principal humano (`missions.review`, L94-110). TESTADO (`InstitutionTests.cs:192`).
- Cancelamento cascateia às execuções (L71-79). Pausa global `instance.set_dispatch` cancela as que estão `acquired|running` (`Commands.Institution.cs:72`; `CancelRunning` ~L295) — TESTADO (L317).
- Delegação entre organizações exige `missions.assign` na organização do agente destino (`Assign`, L200-212) — TESTADO (L192).
- Subtarefas: coluna `parent_id` existe (L31-41) mas **não há agregação nem fechamento da mãe** (audit do PR #1093 também registra isso: `docs/ux/AUDITORIA-0.1.0.md`, linha "missão-mãe ficou ready").

**Execução** (também S4): ver abaixo. Estados de `executions`: `queued, acquired, running, waiting, completed, failed, cancelled` e `interrupted` (só via restore, `Commands.Operations.cs:128`).

**Lacunas**: sem decomposição/planejamento como primitivo (o agente só dispõe de `missions.create` com `parent_id`/`depends_on`); sem estimativa/replanejamento; sem noção de "resultado comprovado por verificação automática" (ver Q11).

### S4. Execução durável, fila, worker e recuperação

**O que existe (FATO)**
- Tabelas `jobs` (lease, `fence`, `attempts`, `dedupe_key`), `executions` (checkpoint JSON, step), `exec_log` (`Db.cs:148-154`).
- `Worker.TryClaim` (`Worker.cs:62-80`): um `UPDATE … RETURNING` atômico pega job `queued` vencido **ou** `leased` com lease expirado, incrementa `fence` e `attempts`; renovação de lease a cada ⅓ da duração (L82-92; padrão 60 s, L15). Escritas do runner passam por `Fenced` (`AgentRunner.cs:332-338`), que recusa se `fence/owner/state` não conferem → `FenceLostException`. TESTADO (`ExecutionTests.cs:258`).
- Um passo por lease: modelo → persiste resposta+checkpoint+uso → ferramentas → reenfileira (`AgentRunner.cs:30-141, 201-292`). Reserva de orçamento antes de cada chamada e liquidação depois (S6).
- Retomada de chamadas pendentes após crash (`cp["pending"]`, L58-62). Ferramenta com estado `started` e efeito externo (`tools.invoke` http/`effects=external`) é marcada `indeterminate` e **não repetida** (L232-239, `IsExternalEffect` L294-299); mutações usam chave de idempotência `exec:step:i` (L251, `Platform.Execute`). TESTADO por **rebobinamento artificial do checkpoint** (`ExecutionTests.cs:278`), não por kill real de processo.
- Agendador único por diretório de dados via lock de arquivo (`Worker.cs:23-33`); falhas: após 5 tentativas o job vira `failed` e a execução `failed` (L103-106). Backoff para 429/transientes (`AgentRunner.cs:301-329`).
- Gatilhos `interval|daily|event` (`Worker.Tick`, L116-142; `Scheduling.Next`, `Commands.Work.cs` fim). Disparam com a **autoridade corrente do criador** (`Fire`, L144-165). Evento ignora autor = agente do gatilho e respeita profundidade causal (L131-133). TESTADO (`InstitutionTests.cs:296`). Só UTC; sem cron nem fuso.
- Limites anti-laço: profundidade causal 6 (`PlatformOptions.MaxChainDepth`), fan-out 8 por execução (contado via `exec_log kind='spawn'`), `MaxConcurrentRuns` 2. TESTADO (`InstitutionTests.cs:335`).
- Reinício do processo: dados preservados, trabalho enfileirado retomado — TESTADO **criando um segundo `Platform` no mesmo processo** (`ExecutionTests.cs:307`), não reinício real de processo/OS.
- Benchmark sintético (100 orgs/500 agentes/1000 missões/10 mil mensagens; leituras p95 < 9 ms; ~85 MiB RSS) — `docs/OPERACAO.md` e `docs/bench-2026-12-03.json`. Mede leituras, **não** throughput de execução nem custo de fila com milhares de execuções.

**Riscos / lacunas (todos FATO de código, impacto = INFERÊNCIA/HIPÓTESE)**
1. **Fencing não cobre o efeito da ferramenta.** O `Fenced` ocorre antes (L241-245) e depois (L277-281) de `p.Execute(actor, command, args, key)` (L251), mas a própria chamada **não é fenced**. Um worker que perde o lease durante a ferramenta ainda executa o efeito; só a idempotência por chave evita duplicação em comandos `Mutate`. Para `Mode.External` (files.write, exec.run, web.fetch, artifacts.create, secrets.set…), a chave de idempotência é gravada **depois** do efeito (`Platform.RunExternal`, L154-167, `INSERT OR IGNORE`); `IsExternalEffect` só protege `tools.invoke`. Logo, `exec.run`/`web.fetch`/`files.write` retomados após crash **são repetidos** (HIPÓTESE de duplicidade; o teste L278 só cobre `organizations.create`). Como há um único worker/lock por diretório, o cenário exige reinício + lease vencido, não concorrência real.
2. **Sem vigia de reservas**: `reservations.state='held'` nunca é lido por código de recuperação (só `Db.cs:178` define o padrão). Crash entre `Reserve` e `Settle` deixa `reserved` preso (HIPÓTESE: bloqueio indevido `budget_insufficient`). Restaurar de backup reinicia as execuções, mas não liberta reservas (`Restore`, `Commands.Operations.cs:128-129`).
3. **Aprovação pendente sem prazo de espera**: a aprovação expira em 7 dias (`Platform.cs:197`), mas a execução `waiting` não tem temporizador; ao expirar, a chamada falha com `approval_expired` somente se alguém retomar a execução — NÃO IDENTIFICADO varredor (INFERÊNCIA: fica `waiting` indefinidamente).
4. **Sem gestão de contexto**: `messages` cresce no checkpoint; não há compactação/sumarização (`grep compact|summar` só acha comentários); `AdapterCapabilities.ContextTokens` é sempre `null` (`ChatCompletionsAdapter.cs:~45`). `max_steps` termina em `failed` com `step_limit` (`AgentRunner.cs:64`). Para missões longas, estouro de contexto vira `provider_rejected_request` e falha definitiva (L315). FATO + INFERÊNCIA.
5. **Single-node/single-worker**: um agendador por pasta de dados (L23-33); a tabela `nodes` tem apenas `node_local` (`Commands.Operations.cs:19-28`). SPEC declara fora de escopo multi-instância/federação (`SPEC.md:28-30`). Falha de **worker** = reiniciar o mesmo processo; não há failover para outra máquina.
6. A recuperação após falha do "diretor" é a de qualquer agente: o job `queued/leased` é retomado; não há conceito de substituir um agente-diretor (reatribuição manual por `missions.assign`).
7. Tick do gatilho `interval` não faz "catch-up": após indisponibilidade dispara uma vez e reagenda a partir de agora (`Worker.cs:123-124`).

### S5. Persistência e dados

- SQLite WAL, um escritor (`SemaphoreSlim`), transações `IMMEDIATE`, eventos/outbox e auditoria na mesma transação (`Db.cs:10-47`; `Platform.Execute`, `Platform.cs:127-150`). Esquema único versão 1 (`Migrations.Current=1`, `Db.cs:99`) — **sem caminho de migração real** (só detecta schema mais novo e aborta).
- Auditoria "append-only" por gatilhos `BEFORE UPDATE/DELETE` (`Db.cs:182-183`); sem encadeamento por hash/assinatura (INFERÊNCIA: o dono do arquivo SQLite pode remover os gatilhos; a proteção é lógica, não criptográfica). Parâmetros redigidos por chaves fixas `value|secret|token|password|api_key|key_value` (`Kernel.cs:92-100`) — segredos em outros nomes de campo não são redigidos (HIPÓTESE).
- Artefatos: blob endereçado por sha256 em disco (`StoreArtifact`, `Commands.Tools.cs:289-304`), versão por (nome, org, missão), limite 50 MB; `artifacts.read` verifica o hash (L124-133). Coluna `classification` existe (`Db.cs:171`) mas **nada a usa**; `rights`/licença (doc 15: `Artifact(... rights)`) **NÃO IDENTIFICADO**.
- Segredos: `secrets.json` 0600 ou `INSTITUTION_SECRET_*`; arquivo em claro, sem cifra em repouso (`Support.cs:11-46`); `Scrub` remove valores ≥6 caracteres de logs/saídas.
- Sem política de retenção/expurgo de `events`, `exec_log`, `audit`, mensagens (NÃO IDENTIFICADO); a auditoria é imutável por desenho.
- Backup/restore (S11).

### S6. Provedores de IA e orçamento

**Provedores (FATO)**: um único adaptador OpenAI-compatível `/chat/completions`, sem streaming, sem saída estruturada (`ChatCompletionsAdapter.cs:30-127`); HTTPS obrigatório exceto loopback (`ValidateProvider`, `Commands.Resources.cs:~110-125`; TESTADO `ExecutionTests.cs:104`). Falhas classificadas `Auth|NoCredits|RateLimited|Transient|BadRequest|UnknownOutcome` com estados de espera claros e **sem fallback silencioso para outro modelo** — TESTADO (`InstitutionTests.cs:253`). Raciocínio oculto (`reasoning`, `reasoning_details`, `refusal`) é descartado (L100). Resposta perdida após envio → `UnknownOutcome` → liquida a reserva inteira (S6 abaixo).
- Sem adaptador para Anthropic nativo, Gemini nativo, MCP, A2A, nem **assinatura de chat** (SPEC proíbe intermediação sem autorização comprovada: `SPEC.md:29`). Provedor é configuração (`providers.*`, só dono); o modelo é string por agente. Não há catálogo de modelos nem política de adequação (a #1093 propõe `providers.models` e catálogo com preço — não integrado).

**Orçamento (FATO)**: contas `resource_accounts(scope = instance|org:<id>|agent:<id>, unit, balance, reserved, hard)`, criadas/ajustadas **somente pelo dono** (`Commands.Resources.cs:71-97`, `Auth.Owner`). `Reserve` (L139-165) reserva o máximo plausível (`estIn+maxOut` tokens; e custo na moeda se `priced`) em **todas** as contas aplicáveis (agente, ancestrais da organização, instância) com controle de versão; sem conta aplicável, **não há limite** (L150 `continue`). `cost_policy=unknown` bloqueia (L144). `Settle` baixa o uso real; uso não informado queima a reserva inteira (L167-190, `consumption_unknown`). TESTADO (`ExecutionTests.cs:217` reservas concorrentes via `Parallel.For` sobre a mesma conexão-escritor serializada; `InstitutionTests.cs:284`).
- Orçamento só mede **inferência**; ferramentas (`web.search`, `exec.run`, tempo de sandbox, tokens de ferramentas http) **não** debitam conta (FATO: nenhum `Reserve` fora do runner).
- Sem pedido de recurso por agente: **NÃO IDENTIFICADO** comando para um agente solicitar mais orçamento/recurso (o agente só consegue `approvals.request` genérico — `Commands.Institution.cs:314` — ou mensagem ao dono); `resources.adjust` é `Auth.Owner` e não é ferramenta de agente.

### S7. Autoridade: grants, aprovações, tokens e humanos

**Grants (FATO)** — `Authz.cs` (linhas do arquivo): `ActionMatches` (L15-16), `Find` (L88-99), `Require` (L79-86), `GrantValid` (L67-76, revalida pai e o ativo do concedente), `ScopeCovers` (L35-40). Escopos apenas `instance` ou `org:<id>` (subárvore). Delegação só dentro de concessão `delegable` que cubra ação, escopo e validade (`grants.create`, `Commands.Institution.cs:265-295`); autoelevação recusada (L277); revogação em cascata e vale para trabalho já enfileirado (autorização recomputada a cada `Execute`, `Platform.cs:113-125`, e a cada passo, `AgentRunner.cs:41`). TESTADO (`InstitutionTests.cs:61,75,116`).
- `limits` existe em `grants` (`Db.cs:133`) e é gravado (`Commands.Institution.cs:290`), **mas nunca é lido nem aplicado** — FATO (grep). Doc 15 define `Grant(subject, resource, actions, limits, expiry, parent)`: "limits" é, hoje, campo morto.
- "resource" do grant = apenas organização/instância; não há grant sobre **recurso específico** (artefato, projeto Numa, asset Lunet) — FATO. Autoridade de "workspace/artefatos" usa regras ad hoc por missão/dono (`Commands.Tools.cs:13-41, 276-287`).
- `Auth.Self` em vários comandos significa "qualquer principal autenticado e ativo", com regras internas por entidade (p.ex. `messages.send`, `conversations.create`, `knowledge.write`, `artifacts.create`). Consequência (INFERÊNCIA): um agente com `messages.*` na allow-list pode acordar qualquer outro agente via `messages.send to_principal_id` sem grant específico — custo é limitado só por profundidade/fan-out e orçamento.
- O dono é identidade de controle que **ignora grants** (`Authz.Require` retorna `null` para `IsOwner`, L82-83) — é um "root" por desenho; grant `*` em `instance` é equivalente funcional a root para tudo que não seja `Auth.Owner` (usado no teste `InstitutionTests.cs:227`). Doc 15 MAI-E08 pede "sem root ou autoelevação": **parcialmente atendido** (sem autoelevação; root existe como dono único).

**Aprovações (FATO)**: hash = SHA-256(`ação\n` + JSON canônico dos parâmetros) vinculado a requerente, ação, expira em 7 dias, uso único (`Platform.cs:169-203`, `Kernel.cs:52-58`); `approvals.decide` é `Auth.Owner` e proíbe decidir o próprio pedido (`Commands.Institution.cs:321-331`). TESTADO (`InstitutionTests.cs:98`).
- Risco de corrida (HIPÓTESE): a marcação `used` é `UPDATE … WHERE used_at IS NULL` sem checar linhas afetadas (`Platform.cs:135`), enquanto a verificação ocorre antes, em leitura separada da escrita (L113-125 vs L132-140). Duas chamadas concorrentes com o mesmo `approval_id` poderiam ambas passar a verificação antes de qualquer marcar uso; a serialização do escritor não fecha a janela entre leitura e escrita. Sem teste.
- Só o **dono** pode aprovar. Aprovador delegável (outro humano, comitê, regra) **NÃO IDENTIFICADO**.

**Tokens/humanos**: tokens guardados como SHA-256 (`Bootstrap.cs`; `Commands.Institution.cs:402-408`), revogáveis (`tokens.revoke`), expiração opcional; limite de falhas por IP (10 em 10 min) em memória (`Program.cs:76-86`); `access_token` aceito também por query string (L82) — risco de vazamento em logs (HIPÓTESE). Recuperação de acesso: CLI local `owner-token` (`Program.cs:22-28`, `Recovery`). Instalação por código de uso único comparado em tempo constante (`Bootstrap.cs:32-47`) — TESTADO (`ExecutionTests.cs:396`).
- Humanos "entram" apenas se o dono os cria e entrega o token por canal externo; **não há convite, aceite, expiração de convite, papel humano granular, revogação própria nem "sair da organização"**. NÃO IDENTIFICADO identidade federada/OIDC. Isso é a lacuna central de MAI-E01.

### S8. Ferramentas (built-in, custom, sandbox, web)

- Catálogo único `Commands` serve humanos e agentes (a allow-list do agente filtra o que o modelo vê; a autorização é por chamada): `AgentRunner.ToolSchemas` (L185-199), `ExecuteToolCalls` (L230).
- Ferramentas custom: `tools.register` (script python3/bash/node no sandbox, ou http público) → `tools.test` (valida entrada e saída por JSON Schema subset, grava resultado) → `tools.activate` (só versão `tested`) → `tools.invoke` (`Commands.Tools.cs:174-250`, `RunCustomTool` L312-). `effects` (`none|external`) é **autodeclarado** pelo autor. Nome único global (não por organização). Política de aprovação via `requires_approval` no grant. TESTADO (`ExecutionTests.cs:135,169`).
- Descoberta: `tools.list` (catálogo interno + custom) (L230). **NÃO IDENTIFICADO** descoberta externa (MCP/registro), nem descritor de capability com versão/permissões/custo/saúde como em docs 07/17 (`CapabilityDescriptor`); `Tool(descriptor, provider/version, effects, permissions, health)` do doc 15: há versão/efeitos, **não há permissões declaradas nem saúde**.
- Sandbox: `bwrap --unshare-all --cap-drop ALL --uid 1000`, `/usr` somente leitura, workspace em `/work`, ambiente limpo, `prlimit` (AS/NPROC/FSIZE/CPU/NOFILE), timeout, kill da árvore (`Sandbox.cs:57-97`); indisponível fora do Linux/Android/sem bwrap em vez de degradar (`Sandbox.Detect`, L32-50). Sem seccomp nem cgroups (apenas rlimits) — FATO; `--as` limita memória virtual (HIPÓTESE: runtimes que reservam muita memória virtual, como node/V8, podem falhar; não testado aqui). TESTADO (sujeito a skip se bwrap ausente: `Assert.SkipUnless`, `ExecutionTests.cs:14-19`).
- Egress: só IP público, resolução fixada ao IP verificado, redirects revalidados, portas 80/443/8080/8443 (`Web.cs:13-80`). **Com `HTTPS_PROXY` o fixar-IP é desligado** (L48-57) — o nome é checado, mas a conexão passa pelo proxy (HIPÓTESE de rebinding). Efeito para composição (INFERÊNCIA): como endereços privados são sempre negados, nem `web.fetch` nem ferramentas http conseguem chamar um serviço Numa/Lunet em rede privada/Tailscale; a integração teria de ser um comando novo ou um caminho de ingresso, não um HTTP genérico.
- Busca web depende de conector configurado (SearXNG/Brave), caso contrário `search_unavailable` (`Commands.Tools.cs:~345-380`; TESTADO `ExecutionTests.cs:112`).

### S9. Mensagens, conhecimento, memória e artefatos

- Conversas/mensagens: participantes explícitos, `seq` por conversa, paginação por cursor (`Commands.Institution.cs:337-398`); mensagem acorda agentes participantes não remetentes se `on_message` (`SendMessage`, L~410-430), com deduplicação; autoria é sempre o autenticado. TESTADO (`InstitutionTests.cs:149`). Doc 15 `Message(conversation, author, visibility)`: visibilidade = participação; sem níveis.
- Conhecimento/memória: `knowledge(key, version, scope agent:|org:|instance, kind fact|procedure|skill|note|decision, source)` + FTS5 (`Db.cs:172-175`), ACL aplicada antes do ranking (`ReadableScopes`, `Commands.Tools.cs:262-274`; TESTADO `ExecutionTests.cs:186`). Escrita imediata e sem revisão: **NÃO IDENTIFICADO** estado "proposto/aprovado", expurgo, consolidação, esquecimento, TTL, decaimento, nem injeção automática no contexto (o contexto inicial não inclui memória; o agente precisa chamar `knowledge.search`: `AgentRunner.BuildInitialContext`, L143-182). `kind=skill/procedure` é só rótulo — nada o executa. FTS indexa só INSERT (trigger `knowledge_ai`); como as versões são imutáveis, é consistente.
- Memória privada de agente: só o próprio escreve (e o dono) (`knowledge.write`, L136-153). Escopo `org:` exige grant `knowledge.write`.

### S10. Servidor/API

- ASP.NET minimal API: `GET /health`, `/ready`, `POST /api/v1/bootstrap`, `GET /api/v1/whoami`, `POST /api/v1/commands/{name}` (único ponto de mutação), `GET /catalog`, `/openapi.json`, `/events` (SSE e long-poll), `/artifacts/{id}/content`, `/files/{kind}/{file}`, `POST /missions/import_result` (`Program.cs:95-197`). Erros normalizados em `{error:{code,message}}`, nunca 500 vazio (L62-71; TESTADO por varredura `ExecutionTests.cs:416`). `Idempotency-Key` suportada.
- Padrão loopback; escutar fora exige `--allow-remote` (L44-53). **Sem TLS próprio**: depende de loopback/Tailscale/SSH.
- `GET /files/handoff/{file}` exige só autenticação (qualquer principal) — apenas `backups` é restrito ao dono (`Program.cs:182-185`); o nome do pacote é `hof_<20 hex>` (não adivinhável), mas **não há checagem de missão/organização** (FATO; risco baixo, INFERÊNCIA).
- `/events` filtra por ator/assunto/`events.read` e avança o cursor mesmo quando filtrado (`EventFeed.Read`, L215-234). Sem `ack`; retomada por `after`/`Last-Event-ID`. Versionamento do contrato: `/api/v1` e `["v"]=1` nos eventos; OpenAPI gerado do registro de comandos (`OpenApi.Build`, L239-259).
- Comparação com doc 17 (contratos lógicos): Job (enqueue/lease/checkpoint/complete/cancel) existe **apenas internamente**; Event (subscribe/resume/ack) parcial; Invitation, Identity, Catalog, Resource, Capability, Sync, Blob **não existem** como contratos de Mai — são direção do Eco (INFERÊNCIA).

### S11. Backup, restauração e operação

- `backups.export`: snapshot consistente (`VACUUM INTO`), artefatos, workspaces, manifesto com SHA-256, sem segredos, cifra opcional AES-256-GCM com PBKDF2 300 mil iterações (`Commands.Operations.cs:64-93,139-156`). Restore só em pasta vazia, verifica hashes e caminhos, inicia pausado, marca execuções em andamento como `interrupted` e devolve jobs `leased` a `queued` (L96-137). TESTADO (`ExecutionTests.cs:334`). Lê o arquivo inteiro em memória (`File.ReadAllBytes`, L88/102) — HIPÓTESE de limite de escala.
- `restore` preserva `instance.id` (não há "migração de identidade", MAI-E07 só cobre parte); não há backup incremental, agendado ou fora da máquina; "Litestream" é só citação em FONTES.
- `owner-token`, `backup`, `restore`, `bench`, `version` (CLI, `Program.cs:11-39`).

### S12. Cliente Android

- .NET for Android com views nativas (sem WebView), 5 abas **Sede, Mensagens, Trabalho, Recursos, Gestão** (`MainActivity.cs:39`); `Client.cs` integral: `Api` com chave de idempotência em mutações, long-poll de eventos, cache de leitura (`ReadCache` em `CacheDir`, em claro), token cifrado com AES-GCM no Android Keystore (`SecureStore`). `minSdk 29`; APK assinado com keystore **público** versionado e senha no `.csproj` (`Institution.Android.csproj:~26-30`, DEC-0071; hash do keystore verificado no workflow de release).
- **Contradição interna (FATO)**: `Resources/xml/network_security_config.xml:6-8` declara `cleartextTrafficPermitted="true"` no `base-config` (global) enquanto o comentário do arquivo afirma "HTTPS everywhere by default. Cleartext only for private networks"; o guia manda digitar `http://100.x.y.z:8740`. O Bearer token trafega em claro se o usuário apontar para HTTP fora de uma rede cifrada (HIPÓTESE de risco de uso).
- Cobertura de comandos pela UI (grep de nomes): organizações, relações, vínculos, agentes (criar/editar/estado, via Screens.cs), grants, aprovações, missões (criar/atribuir/dependência/cancelar/revisar/exportar/importar), execuções (listar/log/cancelar/iniciar), recursos (contas/ajuste/uso), provedores/segredos, tokens, backup, auditoria, nós, configurações. **Sem tela** para: `triggers.*`, `knowledge.*` (só uma referência), `artifacts.list`, `tools.register/test/activate`, `goals.*`, `files.*`, `tokens.create` — NÃO IDENTIFICADO no grep (INFERÊNCIA: gatilhos, memória e criação de ferramentas só por API/agente).
- Fora de escopo declarado: iOS, desktop, web; PR #1093 (rascunho) propõe seletores, tela larga e uma comparação de stacks (Avalonia etc.) **sem decisão**.
- Telas de Mensagens, Missão, Agente, Permissões e Backup **não foram percorridas no emulador** (`docs/RELATORIO-DE-TESTES.md`); emulador ≠ aparelho; Moto G32 nunca testado (ROADMAP: "G32: não realizado").

### S13. Deploy, release e CI

- `deploy/linux/install.sh`: cria usuário `institution`, instala `bubblewrap`, backup pré-atualização, unidade systemd com `ProtectSystem=strict`, `UMask=0077`, `NoNewPrivileges=false` (necessário ao bwrap), `ReadWritePaths`, rollback por `previous/` (`rollback.sh`). **Nunca executado em systemd real** (RELATORIO). `install.sh` baixa/instala o `.tar.gz` fornecido; não verifica assinatura (o hash é manual: GUIA §2).
- CI (`institution-ci.yml`): testes com bwrap instalado (e `kernel.apparmor_restrict_unprivileged_userns=0`), pacotes self-contained x64/arm64, APK assinado; release (`institution-release.yml`) confere o hash do keystore e o certificado do APK e publica pré-release imutável `institution-v<VERSION>` (DEC-0071; correção do `apksigner` em #1090, integrado). O portão `integrate.yml` passou a incluir `institution-ci` (#1086).
- CI não prova DEVICE (NN-017/[ADD-0035 — automação plena](../../governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md)); `institution-ci` não corre o check de consistência do Ecosystem por si só (esse é outro workflow).
- **Binários/obj versionados** (2.526 arquivos, ~97 MB) na main apesar do `.gitignore` — dívida de repositório (FATO).

### S14. Testes (resumo de cobertura real)

TESTADO (automático, headless, modelo roteirizado `ScriptedModel` — `Harness.cs:12-48` marca explicitamente "SIMULATED… never evidence of real AI"):
composição/ciclos (L11), concorrência otimista (L33), instância vazia (L42), grants/escopo (L61), autoelevação/delegação/cascata (L75), aprovação por hash/replay (L98), revogação em trabalho enfileirado (L116), prompt injection sem autoridade (L132), mensagens/autoria/paginação/negação (L149), idempotência (L179), dependências/ciclo/cross-org/evidência/aceite humano/cancelamento (L192), agente cria org/agente/missão (L227), falhas de provedor sem fallback e troca de modelo (L253), custo desconhecido bloqueia (L284), gatilhos por mensagem/agenda/evento (L296), suspensão (L317), laços limitados (L335) — `InstitutionTests.cs`; sandbox real/exit code/timeout (L17), cancelamento mata processo (L38), escapes/segredos/rede/fork bomb/memória/saída (L52), SSRF e portas (L87-101), HTTPS de provedor (L104), busca sem conector (L112), ferramentas criadas por agente e usadas por outro (L135), contrato de ferramenta (L169), memória/ACL/artefatos (L186), reservas concorrentes e reconciliação (L217), lease expirado + fencing (L258), crash no meio de ferramenta (simulado, L278), reinício (simulado, L307), dir 0700 (L326), backup/restore sem segredos (L334), handoff ida e volta (L365), código de instalação (L396), varredura de todas as consultas (L416) — `ExecutionTests.cs`.
NÃO provado por nenhum teste do repositório (FATO por ausência): IA real; aparelho; systemd; arm64 em execução; reinício de **processo** real e kill de worker; concorrência multi-processo; carga de execuções; fencing do efeito de ferramenta; reservas órfãs; aprovação concorrente; limites de grants; relação com alvo inválido; UI de gatilhos/memória/ferramentas; falha de disco cheio; migração de esquema.
O benchmark registrado (leituras p95 < 9 ms) é sintético e não é carga real de execução.

---

## 2. Confronto com `docs/eco/15-Mai.md` (domínio e MAI-E01..E08)

### 2.1 Domínio (doc 15 → código)

| Doc 15 | Estado observado | Veredicto |
|---|---|---|
| Organization(id, owner, memberships, relations, policies) | árvore, vínculos, relações; sem owner por org; sem policies | parcial |
| Participant (human account / agent id) | `principals` local; humano = principal+token | parcial; sem conta Eco |
| Agent(instruction revisions, provider/model, tools, budget, status) | tudo exceto "budget" como atributo; revisões em `knowledge` | quase completo |
| Grant(subject, resource, actions, limits, expiry, parent) | subject/ação/escopo-org/expiry/parent ok; `limits` morto; resource = só organização/instância | parcial |
| Mission(objective, dependencies, assignee, status, evidence, acceptance) | presente; `failed/blocked/waiting_approval` nunca atribuídos; aceite não verificável | parcial |
| Execution(lease, fencing, checkpoint, attempt, result, cost) | presente (job + execução + `usage`) | completo no modelo; lacunas S4 |
| Tool(descriptor, provider/version, effects, permissions, health) | versão/efeitos/schemas; sem permissões declaradas nem saúde | parcial |
| Approval(action hash, authorized actor, expiry, use) | presente; decisor só o dono | parcial |
| Artifact(hash, media, revision, origin, rights) | hash/media/versão/origem (`source`); sem `rights` | parcial |
| Message(conversation, author, visibility) | presente; visibilidade = participação | parcial |
| Trigger(event/schedule, policy) | interval/daily/event; "policy" = autoridade do criador, sem política própria | parcial |
| Máquina de estados de missão (criada…concluída/falha/cancelada) | ver S3 | parcial |
| Execução (fila, lease, running, checkpoint, retry, terminal) | presente | ok |
| "Dependência cíclica diagnosticada; fencing impede dois workers; revogação revalidada; orçamento respeitado" | cada item tem código e teste, com ressalvas de S4 | ok com ressalvas |
| "Papel organizacional não implica acesso a credenciais" | segredos só pelo dono, papéis sem privilégio | ok (TESTADO L75) |

### 2.2 MAI-E01..E08

| ID | Exigência (doc 15) | O que o código dá hoje | Status |
|---|---|---|---|
| MAI-E01 | composição livre e convites/revogação via Eco | composição livre: sim (TESTADO). Convites/identidade Eco: **ausentes**; revogação de **token** e de **grant**: sim | parcial (composição) / lacuna (convite, Eco) |
| MAI-E02 | missão real com dependências, reinício e cliente desligado | servidor independente do cliente; dependências e reinício (simulado no mesmo processo) testados com modelo roteirizado; **nunca com IA real nem reinício real** | especificado + parcialmente testado (simulado) |
| MAI-E03 | consumir projeto Numa e operar Lunet por capabilities; ausência vira dado | nenhuma integração; egress bloqueia rede privada; sem `ResourceRef`/capability; "ausência vira dado" existe só como padrão (`executor_unavailable`, `search_unavailable`) | lacuna |
| MAI-E04 | falha de ferramenta/provider/orçamento preserva progresso e expõe bloqueio | provedor e orçamento: TESTADO; ferramenta: erro vai ao modelo, não bloqueia; missão não vira `blocked` | parcial |
| MAI-E05 | comunicação bidirecional com agentes externos | só pacote zip manual (M18) + possível uso de token de agente; sem MCP/A2A | parcial / lacuna |
| MAI-E06 | grants, aprovação por hash, revogação, isolamento, auditoria | TESTADO (L61/75/98/116/132, sandbox); `limits` morto; decisor único | majoritariamente atendido |
| MAI-E07 | backup/restauração e migração de identidade | backup/restore TESTADO; migração de identidade ausente (sem identidade Eco) | parcial |
| MAI-E08 | composição não predefinida sem root ou autoelevação | sem autoelevação; dono = root; `*` em `instance` ≈ root | parcial |

Contradições/tensões adicionais (FATO):
1. **Idioma de produto**: o código/UI/AGENTS chamam "Instituição"; o Eco chama Mai. Preservar paths/pacotes/IDs (ADD-0038/18-Transicao): `ApplicationId io.ecosystem.institution`, componente `institution`, tags `institution-v*`, nome exibido "Instituição"/"Plataforma Institucional" ainda no `ecosystem.json`.
2. **ADR-0052** diz "Opção 2, como proposta" no texto da decisão mas Status "Aceito (DEC-0070)"; ROADMAP e README mantêm "A decisão pendente é a DEC-0070" (`README.md:11`) apesar de decidida em 03/12 — inconsistência de estado (NN-001).
3. **README/ROADMAP "44 testes" vs RELATORIO/handoff "46"**; PRs abertos falam em 49/56 (não integrados).
4. ADR-0052 e doc 15 preservam o loop próprio; ADR-0033 permanece como condição de Extraction Review (NN-022). Doc 15: "estudar convergência apenas mediante NN-022".
5. "Doc 17" prevê Job/Invitation/Grant/Resource/Capability como contratos de plataforma; hoje o único contrato é a API de comandos de Mai (formato próprio).

---

## 3. PRs relacionados (somente leitura; NÃO interferir)

| PR | Estado | Propõe | Paths principais (fora de `apps/institution/src/...` quando indicado) |
|---|---|---|---|
| #1084 | **mergeado** 04/12 | Novo Product Instituição: servidor, agentes, Android, deploy, CI/release, ADR-0052, DEC-0070/71, portão de integração (classe `extreme`, revisão do proprietário no head). 72 arquivos, +7.345/−3 (os 2.526 arquivos de build entraram em algum commit depois, ver §0.3). | `apps/institution/**`, `.github/workflows/institution-*.yml`, `docs/adr/0052`, `ecosystem.json`, `docs/governance/**` |
| #1090 | **mergeado** 05/12 | Correção do `apksigner` na release (+2/−1). | `.github/workflows/institution-release.yml` |
| #1091 | **fechado sem merge** (draft) 05/12 | "Equipe de teste": `deploy/equipe-de-teste/equipe.json` (Coordenação, Pesquisa A/B, Revisão; Groq free; `declared_free`), deploy Oracle+Tailscale, `TeamProofTests`, telas de submissões/fontes, adaptador com retry de 400 `tool_use_failed`, remoção de ~2.500 arquivos `bin/obj`. Era uma **receita de equipe** (conflita com a regra "sem receitas" de `AGENTS.md:5` e com o escopo da #1099). 2.554 arquivos, −223k linhas. | `apps/institution/deploy/{equipe-de-teste,oracle,vps}/**`, `docs/{DEPLOY-ORACLE,DEPLOY-VPS}.md`, `src/**`, `tests/TeamProofTests.cs`, `docs/governance/handoffs/HO-20261204-institution-equipe-de-teste.json` |
| #1092 | **aberto** (pronto) | Instalação limpa na VPS (`deploy/vps/bootstrap.sh`, `docs/DEPLOY-VPS.md`: release v0.1.0, SHA-256 fixados, só instância, API só no IP 100.x do Tailscale), melhorias de tela de missão e `FLAG_SECURE` no diálogo de chave, retry de `tool_use_failed`, `install.sh` espera `tailscaled`, VERSION 0.1.1, teste `First_login_sees_an_empty_institution` (49/49 local). Base `a677deb`. | `apps/institution/{README.md,VERSION,deploy/linux/install.sh,deploy/vps/bootstrap.sh,docs/{DEPLOY-VPS,RELATORIO-DE-TESTES}.md,src/Institution.Android/{MainActivity,Screens2,Ui}.cs,src/Institution.Core/{Application/Commands.Work.cs,Runtime/ChatCompletionsAdapter.cs},tests/Institution.Tests/CleanInstallAndViewTests.cs}`, `docs/governance/handoffs/HO-20261205-institution-instalacao-limpa.json` |
| #1093 | **aberto** (rascunho; comentário do proprietário/Mai com status de 05/12) | Redesign de UX, marco 1: `docs/ux/{PESQUISA,AUDITORIA-0.1.0,CRITERIOS-E-ALTERNATIVAS,PLANO,PROPOSTA-DIRETRIZ-SELETORES,PROTOTIPO-E-TESTE,RESULTADO-FATIA-1}.md` + protótipo HTML + 14 capturas "antes"/depois; fatia 1 implementada: assistente pessoal, escolha de provedor/modelo com preço informado/estimado/desconhecido, seletores no lugar de IDs digitados, "Consumo" com fonte e divergência, subtarefas na missão, trilho lateral ≥840 dp; novos `CostView.cs`, `MissionView.cs`; altera `Commands.{Institution,Operations,Work}.cs`, `AgentRunner.cs`, `ChatCompletionsAdapter.cs`; `UxSliceTests.cs` (56/56 local). Não toca `docs/product-plans/**` nem `docs/eco/**`. Base `a677deb`. | `apps/institution/docs/ux/**`, `src/Institution.Android/{AssistantSetup,Choices,CostLines,Forms}.cs`+`MainActivity,Screens,Screens2,Ui`, `src/Institution.Core/Application/{CostView,MissionView}.cs`+`Commands.*`, `Runtime/{AgentRunner,ChatCompletionsAdapter}.cs`, `tests/UxSliceTests.cs`, `docs/governance/handoffs/HO-20261205-institution-ux-marco1.json` |

Observações (INFERÊNCIA, para coordenação sem interferir): #1092 e #1093 compartilham base e **ambos** tocam `MainActivity.cs`, `Screens2.cs`, `Ui.cs`, `Commands.Work.cs` e `ChatCompletionsAdapter.cs`; há risco de conflito entre eles, e meus números de linha dos arquivos do app podem mudar quando integrarem. A frente documental desta missão escreve só em `docs/product-plans/institution/` + handoff; **não há sobreposição de paths** com #1092/#1093. A #1093 já formula achados que o dossiê deve reconhecer e não duplicar: custo informado × declarado (`reported_cost` mostrado em provedor `declared_free`), missão-mãe que não fecha, `MISSION.md` sem resultado, IDs digitados. Nenhum dos dois PR altera autoridade/grants/execução.

---

## 4. Matriz de cobertura das perguntas do proprietário (comentário #1099, 2º)

Critério: **Respondida pelo código** = há mecanismo implementado e ao menos um teste automático (com as ressalvas indicadas; "respondida" não implica prova com IA real nem em aparelho). **Só especificada** = há texto em doc/SPEC/ADR ou PR aberto, mas não código integrado nem teste. **Lacuna** = nem mecanismo nem especificação suficiente nas fontes que li.

| # | Pergunta do proprietário | Estado | Evidência e ressalva |
|---|---|---|---|
| Q0 | Mai = cozinha organizacional de propósito geral; holding por composição | **Respondida (estrutura)**; não provada com IA real | Composição livre TESTADA (`InstitutionTests.cs:11,42,227` — este último com modelo roteirizado); "sem receitas" em `AGENTS.md:5`; ressalva: o produto só é provado com `ScriptedModel`, nunca com agente real. |
| Q1 | Execução persistente remota sobrevive ao fechamento do cliente, dentro de limites reais; sem presumir Qnax | **Parcial / respondida no servidor**, não provada com IA nem em VPS | Worker no servidor, fila durável, lease/fencing, checkpoint (S4); testes simulam reinício no mesmo processo. Não testado: processo real morto, systemd, ARM, Qnax. Limites reais: um nó, um agendador; celular não é host (ADR-0052). |
| Q2 | Como o agente **investiga missão desconhecida** | **Lacuna parcial** | Contexto inicial dá missão, critérios, vínculos e grants (`AgentRunner.cs:143-182`) e ferramentas de arquivo/web/conhecimento se permitidas; **sem** primitivo de investigação/planejamento, sem memória injetada, sem gestão de contexto (S4.4). Comportamento real depende do modelo e nunca foi observado. |
| Q3 | **Cria/descobre ferramentas** | **Criar: respondida**; **descobrir: parcial** | Registrar→testar→ativar→invocar com contrato e sandbox (TESTADO `ExecutionTests.cs:135,169`); `tools.list` interno. Sem descoberta externa/MCP, `effects` autodeclarado, nome global, sem saúde/permissões. |
| Q4 | **Pede recursos** | **Lacuna** | Orçamento só pelo dono; sem comando de pedido de recurso; agente pode `approvals.request` genérico ou mensagem (S6). |
| Q5 | **Delega** | **Respondida** | `missions.assign` com autoridade nas duas organizações, `grants.create` delegável com cascata, TESTADO (`InstitutionTests.cs:75,192,227`). Delegação entre agentes por mensagem acorda o destino sem grant específico (S7). |
| Q6 | Memória e aprendizado **persistem** | **Respondida (persistência)** | `knowledge.*` versionado, ACL, FTS (TESTADO `ExecutionTests.cs:186`). |
| Q6b | …**são revisados e autorizados** | **Lacuna** | Escrita imediata sem estado de revisão/aprovação, sem consolidação/expurgo; instruções mudam por `agents.update` sem revisão (S2, S9). |
| Q7 | **Retomada após falha** de agente/diretor/worker | **Parcial** | Worker: lease vencido + fencing + retomada TESTADOS (L258, L278 simulado, L307 simulado). Agente/diretor: suspensão cancela e bloqueia (L317); sem substituição automática de diretor; missão não vira `blocked/failed`; ferramentas `External` podem repetir (S4.1). |
| Q8 | **Humanos entram e colaboram** | **Parcial / lacuna de convite** | Humano = principal com token criado pelo dono; conversa humano↔agente TESTADA (L149); sem convite, identidade Eco, papéis humanos granulares, múltiplos donos (S7). |
| Q8b | …**revogam autoridade** | **Respondida** (grant e token) | `grants.revoke` em cascata e efeito em trabalho enfileirado (TESTADO L75, L116); `tokens.revoke`. Revogar só pelo concedente/dono (`Commands.Institution.cs:296-304`). |
| Q9 | **Orçamento limita execução sem eliminar liberdade** | **Respondida (inferência)**; lacunas | Reserva/liquidação, custo desconhecido bloqueia, contas hard/soft por escopo (TESTADO `ExecutionTests.cs:217`, `InstitutionTests.cs:284`); sem conta = sem limite; só mede inferência; reservas órfãs (HIPÓTESE); quem decide a "liberdade" (soft/hard, pedidos) é só o dono. |
| Q10 | **Resultados comprovados** sem intervenção externa que mascare incapacidade | **Parcial / lacuna de verificação** | Evidência = ids de artefato verificados por existência; hash verificável na leitura; revisão humana opcional; agente pode se auto-concluir (S3). Sem verificador independente nem execução de testes como critério. Importante: **toda prova automatizada usa modelo roteirizado** (`Harness.cs:12`), logo não mede capacidade real; a limitação está declarada (`AGENTS.md:8`, RELATORIO, ROADMAP A07/A12 pendentes). |
| Q11 | **Recursos Numa e Lunet por composição genérica**, com direitos, grants e proveniência | **Só especificada** (docs 07/17, ECO-CAP/ECO-GRANT) | No código: nada de `ResourceRef`/capability; grants só por organização; proveniência existe só para artefatos (`source`) e web.fetch; egress bloqueia rede privada; handoff manual por zip. |
| Q12 | Distinguir mecanismos, hipóteses e provas; não prometer execução ilimitada | **Respondida neste documento** | Seções de risco e limites; limites reais: max_steps, profundidade, fan-out, concorrência 2, um nó, sem compactação de contexto. |
| Q13 | Referências a investigar (Dots, Grok Bot, Claude Code, Codex, Devin, AutoGen, CrewAI, LangGraph, Temporal, n8n, Odoo/ERPNext, GitHub/Linear, MCP/A2A) | **Fora desta auditoria interna** | `docs/FONTES.md` cita Temporal, Inngest, DBOS, LangGraph, CrewAI, AutoGen, OpenAI Agents SDK, Zanzibar/OpenFGA, bwrap/gVisor/Firecracker/nsjail, OWASP SSRF, Litestream; **não** cita Dots, Grok Bot, Devin, n8n, Odoo/ERPNext, GitHub/Linear, MCP, A2A, Claude Code/Codex como referência de projeto (só como alvo de handoff). Pesquisa externa fica para a etapa E2. |

---

## 5. Lacunas e hipóteses (priorizadas para o dossiê; nada implementado)

**L = lacuna de especificação/produto; B = defeito/risco de código; H = hipótese a provar; D = dívida documental/repositório.**

1. L: identidade e convites humanos (Eco) — hoje, token entregue pelo dono; sem papéis humanos nem múltiplos donos (MAI-E01, E07).
2. L: composição com Numa/Lunet (MAI-E03): sem `ResourceRef`, capability, grant por recurso nem rota de ingresso para rede privada; `limits` de grant inertes.
3. L: pedido de recursos/orçamento por agentes; orçamento só de inferência; sem conta por padrão = ilimitado (Q4, Q9).
4. L: memória: revisão/autorização/consolidação/retenção; memória não é injetada no contexto (Q6b).
5. L: verificação de resultado: aceite não verificável; auto-conclusão; falha de execução não propaga para `failed/blocked` na missão (Q10, MAI-E04).
6. L: gestão de contexto e continuidade de missões longas; sem planejamento/decomposição como primitivo (Q2).
7. L: interoperabilidade externa (MCP/A2A) além do zip manual (MAI-E05).
8. L: política de adequação de modelo/qualidade/custo (doc 15); sem catálogo (a #1093 propõe).
9. B/H: fencing não cobre efeito de ferramenta; ferramentas `External` repetíveis após crash; reservas `held` sem vigia; corrida na marcação de uso de aprovação; redação de segredos por nome de campo; `access_token` por query; `/files/handoff/*` sem checagem de missão; relação sem validação de alvo (§S4, S5, S7, S10).
10. B: `network_security_config.xml` permite texto claro global, contra o comentário; `ReadCache` em claro.
11. B/D: 2.526 arquivos de build rastreados (~97 MB) apesar de `.gitignore`.
12. D: README/ROADMAP "44 testes" × 46; README "DEC-0070 pendente" × decidida; MVP/relatório originais ausentes do repositório (IDs A01–A26 não rastreáveis); SPEC por M01–M18 sem IDs de requisito de aceite próprios; referência "ADR-0001 of this Product" em comentário de `Db.cs:6` sem documento correspondente em `apps/institution/docs`.
13. H: escala — backup lê arquivo todo em memória; SQLite com um escritor sob milhares de execuções; FTS/mensagens sem retenção; benchmark mede só leituras.
14. H: sandbox `prlimit --as` e ausência de seccomp/cgroup; `HTTPS_PROXY` desliga a fixação de IP; Android/Termux como host é negado.
15. H: interoperabilidade de tokens de agente para agentes externos (sem teste).
16. L (processo): nenhuma prova com IA real (A07/A12), nenhum teste em aparelho (G32), nenhum `install.sh` sob systemd, nenhum teste com pessoas (a #1093 só tem percurso cognitivo de agente), nenhuma prova em Qnax/VPS (a #1092 não testou).

## 6. FATO OBSERVADO vs INFERÊNCIA (resumo para o dossiê)

**FATO OBSERVADO (citado acima com caminho:linha)**: estrutura e comportamento de cada subsistema na main 69838fc; 87 comandos; 46 casos de teste e que o modelo de IA dos testes é roteirizado; `limits` de grant não aplicados; estados de missão `failed/blocked/waiting_approval` nunca definidos; `reservations.held` sem vigia; efeito da ferramenta fora do `Fenced`; `RunExternal` grava idempotência depois do efeito; aprovações só decididas pelo dono; um único dono; sem convite/identidade; `network_security_config` com cleartext global; 2.526 arquivos de build rastreados; README/ROADMAP com 44 testes e DEC-0070 como pendente; MVP original ausente do repositório; código de `apps/institution` idêntico entre a677deb e 69838fc; PRs #1084/#1090 mergeados, #1091 fechado, #1092/#1093 abertos com os paths listados; `dotnet` inexistente e proxy bloqueando o download do SDK.

**INFERÊNCIA (dedução minha)**: que runtimes repetidos de `exec.run`/`web.fetch` podem duplicar efeito; que execução com aprovação pendente fica indefinidamente em espera; que mensagens permitem acordar qualquer agente sem grant específico; que agente com token poderia ser usado por agente externo; que o egress impede chamar Numa/Lunet em rede privada; que gatilhos/memória/ferramentas não têm tela no Android; que #1092 e #1093 conflitarão em arquivos comuns; que a decomposição e a verificação de missões dependem integralmente do modelo.

**HIPÓTESE (a provar antes de tratar como defeito)**: corrida de aprovação; reservas órfãs bloqueando orçamento; `prlimit --as` com V8; rebinding via proxy; escala do backup em memória; vazamento de token em logs por query string; escrita de segredo em campos não redigidos.

**NÃO EXECUTADO**: qualquer teste, build, execução do servidor ou do app por mim. Todo resultado de teste citado é declaração de handoff/PR/RELATORIO.
