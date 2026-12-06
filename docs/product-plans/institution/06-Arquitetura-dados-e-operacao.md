# 06 — Arquitetura, dados, offline/online e operação

> Parte do [dossiê Mai](README.md), como especificação candidata, não normativa. Marcas da legenda: **[main]**, **[teste-declarado]**, **[candidata]**, **[não testado]**, **[lacuna]**. A evidência de cada fato está em [01-Auditoria-interna.md](01-Auditoria-interna.md) (§S1–S14), citada aqui como "01 §Sx". Os requisitos MAI-R01..R15 estão em [02](02-Perguntas-lacunas-e-requisitos.md); os novos, **MAI-R40 em diante**, nascem neste e nos documentos 07–09 e valem como **[candidata]**.
> Nenhum teste, build ou servidor foi executado nesta missão (sem .NET SDK). Os PRs #1092 e #1093 foram só lidos e **não estão na main**.
> Separação usada: **FATO** (lido), **INFERÊNCIA** (dedução), **PROPOSTA** (candidata a decisão).

## 1. Subsistemas, ownership e dependências

### 1.1 Mapa

| Subsistema | Onde (`apps/institution/`) | Responsabilidade (dono conceitual) | Estado |
|---|---|---|---|
| Núcleo de domínio e comandos | `src/Institution.Core/Application/*` (`Platform`, `Authz`, `Commands.*`) | Registro único de comandos: autoridade, aprovação por hash, idempotência, auditoria, eventos. Único caminho de mutação (`apps/institution/AGENTS.md:3`) | **[main]**, **[teste-declarado]** (01 §S1–S3, S7) |
| Armazenamento | `Storage/Db.cs`, `Kernel.cs` | SQLite WAL, um escritor, transações IMMEDIATE, outbox e auditoria na mesma transação | **[main]**, **[teste-declarado]** |
| Worker e fila | `Runtime/Worker.cs` | Lease, fencing, agendador único por pasta de dados, gatilhos | **[main]**; reinício só simulado no mesmo processo |
| Runner de agente | `Runtime/AgentRunner.cs` | Um passo por lease: modelo, checkpoint, ferramentas, reserva/liquidação de orçamento | **[main]** |
| Adaptador de modelo | `Runtime/ChatCompletionsAdapter.cs` | Um único adaptador OpenAI-compatível `/chat/completions`, sem streaming | **[main]** |
| Ferramentas e sandbox | `Execution/{Sandbox,Web,Support}.cs`, `Commands.Tools.cs` | `bwrap` + `prlimit`, egress só IP público, ferramentas custom registradas e testadas | **[main]**, **[teste-declarado]** (com *skip* se faltar `bwrap`) |
| Servidor/API | `src/Institution.Server/Program.cs` | Borda HTTP: autenticação, `/api/v1/commands/{nome}`, `/events`, artefatos, saúde | **[main]** |
| Cliente Android | `src/Institution.Android/*` | Views nativas; token no Keystore; cache de leitura; long-poll | **[main]**, **[não testado]** em aparelho |
| Deploy e CI | `deploy/linux/*`, `.github/workflows/institution-*.yml` | `systemd`, rollback por `previous/`, pacotes x64/arm64, APK | **[main]**; `install.sh` nunca executado em systemd real (01 §S13) |

**FATO.** A dependência é unidirecional: Android → API HTTP → Núcleo → SQLite/disco/sandbox/provedor de IA. Nenhum outro Product depende da Mai nem ela deles. Ela não depende do Hub (NN-003, NN-023). `ecosystem.json` e o ADR-0052 confirmam.
**INFERÊNCIA.** O único acoplamento externo obrigatório para trabalhar é um provedor de IA OpenAI-compatível configurado pelo dono; sem ele a plataforma funciona, os agentes não.

### 1.2 Ownership de dados (NN-001)

| Conceito | Autoridade única | Cópias/projeções declaradas |
|---|---|---|
| Estado institucional (organizações, agentes, missões, grants, orçamento) | SQLite `institution.db` | Cache de leitura do Android (projeção, em claro) |
| Instruções de agente | linha de `agents` | cópia versionada em `knowledge` chave `instructions:<id>` (01 §S2): é **segunda cópia sem autoridade declarada** (risco NN-001, **INFERÊNCIA**) |
| Artefatos | blob endereçado por sha256 em disco | metadados em `artifacts` |
| Segredos | `secrets.json` 0600 ou `INSTITUTION_SECRET_*` | nenhuma (excluído de backup) |
| Versão do produto | `VERSION` | `Directory.Build.props`, tag `institution-v*` |
| Estado de missão | `missions.state` | `executions.wait_reason` carrega o bloqueio, mas a missão **não** muda de estado (01 §S3) |

### 1.3 Decisão ADR-0052 / DEC-0070: loop próprio e convergência

- **Decisão vigente [main].** DEC-0070 está `decided` em `docs/governance/decisions.json` (opção A, loop próprio, sem extração, 03/12/2026). O ADR-0052 está **Aceito**. Razões registradas: unidade de trabalho distinta (um passo por lease com fencing, checkpoint por chamada, efeito indeterminado, reserva/liquidação na mesma transação do estado), autoridade central única, e acoplar o `AgentRuntime.Core` mudaria o contrato dele para todos os consumidores sem dois consumidores reais (NN-022).
- **Alternativas rejeitadas [main].** Montar sobre `AgentRuntime.Core`; orquestrador externo (LangGraph, CrewAI, Temporal) por exigir Postgres/Python/infra e não resolver a autoridade central; WebView/PWA; Docker obrigatório para sandbox.
- **Convergência.** Só por **Extraction Review NN-022** com contrato e consumidores reais, nunca por reescrita silenciosa ([ADR-0033](../../adr/0033-unificacao-incremental-da-ia.md), [15-Mai](../../eco/15-Mai.md)). **PROPOSTA:** o que a Mai tem de potencialmente reutilizável (lease/fencing/checkpoint, reserva de orçamento) fica registrado como `reuse_assessment: possible-candidate`. Nenhuma extração é proposta agora.
- **Tensões a não resolver aqui (ver [09](09-Confronto-roadmap-e-mandato.md) §2):** ADR-0052 diz "Opção 2, como proposta" no corpo e "Aceito" no status; README/ROADMAP de `apps/institution` ainda tratam DEC-0070 como pendente; a decisão foi tomada pelo agente sob delegação do proprietário, e esse registro merece ratificação explícita.

## 2. Dados e persistência

### 2.1 Fatos

- **Esquema único versão 1.** `Migrations.Current = 1` (`src/Institution.Core/Storage/Db.cs:99`); ao encontrar esquema mais novo, aborta (`Db.cs:105`). **Não existe caminho de migração** **[lacuna]**. Qualquer mudança de coluna depois da primeira instalação real precisará de migração antes de existir (01 §S5).
- **Auditoria append-only** por gatilhos `BEFORE UPDATE/DELETE` (`Db.cs:182-183`). **INFERÊNCIA:** é proteção lógica; quem possui o arquivo SQLite pode removê-los. Sem encadeamento por hash.
- **Redação de parâmetros por nome de campo fixo** (`Kernel.cs:92-100`). **HIPÓTESE:** segredo em campo de outro nome entra em claro na auditoria.
- **Artefatos:** sha256, versão por (nome, organização, missão), limite de 50 MB, verificação de hash na leitura (`Commands.Tools.cs:289-304`, `:124-133`). `classification` existe e nada a usa; `rights` não existe (01 §S5).
- **Segredos:** arquivo em claro, 0600, sem cifra em repouso (`Execution/Support.cs:11-46`); fora de backup.
- **Retenção:** nenhuma política para `events`, `exec_log`, `audit`, mensagens **[lacuna]**.

### 2.2 Portabilidade

- **Formato aberto de fato:** SQLite + diretórios de blobs/workspaces + manifesto de backup com SHA-256. **INFERÊNCIA:** o dado do proprietário é legível sem a Mai, o que atende o espírito de portabilidade. Falta um **formato de exportação documentado** (esquema versionado) para uso por outros produtos ou ferramentas **[lacuna]**.
- **Handoff para agentes externos:** pacote zip (`missions.export_package`, `/missions/import_result`, M18). É portabilidade de missão, não de instância.

### 2.3 Backup e restauração

**FATO.** `backups.export` faz `VACUUM INTO`, copia artefatos e workspaces, grava manifesto com SHA-256, exclui segredos, cifra opcional AES-256-GCM com PBKDF2 300 mil iterações (`Commands.Operations.cs:64-93,139-156`). Restore só em pasta vazia, verifica hashes e caminhos, inicia **pausado**, marca execuções em andamento como `interrupted` e devolve `leased` a `queued` (`:96-137`). **[teste-declarado]** (`ExecutionTests.cs:334`). Lê o arquivo inteiro em memória (`File.ReadAllBytes`, `:88/102`).

**Lacunas e riscos.**
- Restaurar não liberta reservas `held` (01 §S4.2, **HIPÓTESE**).
- Backup só manual; sem agendamento, cópia fora da máquina nem incremental. "Litestream" é só citação em `docs/FONTES.md`.
- Segredos fora do backup: após restore em máquina nova a instância volta **sem provedores utilizáveis**, e o dono precisa recadastrar. Isso é correto para segurança, mas precisa constar no fluxo de restauração (**PROPOSTA:** o assistente de restore lista os segredos ausentes).
- Restauração nunca provada em máquina limpa, nem com dados grandes **[não testado]**.

### 2.4 Migração de identidade (MAI-E07)

**FATO.** `restore` preserva `instance.id`. Não existe identidade Eco; o humano é um principal local com token (01 §S7). Logo "migração de identidade" hoje significa apenas "mesma instância em outro host".
**PROPOSTA (candidata, depende do contrato Identity de [17-Contratos](../../eco/17-Contratos.md)):**
- Distinguir três coisas: (a) **identidade da instância** (`instance.id`), (b) **identidade do operador/humano** (conta Eco, quando existir), (c) **identidade do agente** (principal local, nunca conta Eco).
- A migração entre hosts mantém (a) e (c); a ligação com (b) é um vínculo revogável, e não um novo `instance.id`.
- Tokens de agente e de humano não sobrevivem à migração por padrão; novos são emitidos.

### 2.5 Requisitos novos deste documento

- **MAI-R40 — Migração de esquema versionada [candidata].** Antes de qualquer mudança de esquema na Mai: migração progressiva com backup automático prévio, falha explícita sem estado parcial e rollback para o backup. *Origem:* 01 §S5; `docs/OPERACAO.md` ("Se o banco já tiver sido migrado, restaure o backup"). **Aceite:** A (migração 1→2 sintética preserva dados e rejeita meia-migração); B (atualizar uma instância real com dados). Estado: **[lacuna]**.
- **MAI-R41 — Retenção explícita [candidata].** Política declarada (configurável) para `events`, `exec_log`, mensagens, execuções terminais e conhecimento. A auditoria permanece imutável, com regra clara sobre o que a "retenção" pode ou não reduzir. Sem apagamento silencioso. *Origem:* 01 §S5, [17-Contratos](../../eco/17-Contratos.md) ("Retenção/exclusão precisa de regra explícita"). **Aceite:** A + B (crescimento do banco sob carga com e sem política). Estado: **[lacuna]**.
- **MAI-R42 — Backup operável [candidata].** Backup agendado, em fluxo (sem carregar tudo em memória), com opção de destino fora da máquina e **verificação de restauração em máquina limpa** como parte do aceite. *Origem:* 01 §S11. **Aceite:** B (restore em host limpo com sequência: instalar, restaurar, recadastrar segredos, retomar). Estado: backup/restore **[teste-declarado]** (A); B **[não testado]**.
- **MAI-R43 — Migração de instância e de identidade [candidata].** Mover a instância para outro host e vincular/desvincular conta Eco, sem perder histórico e sem reutilizar tokens. *Origem:* MAI-E07, 01 §S11. **Aceite:** B + C. Estado: **[lacuna]**; depende do contrato Identity do Eco.

## 3. Offline e online

### 3.1 Modos reais

| Situação | Comportamento observado ou esperado | Estado |
|---|---|---|
| Cliente Android fechado, servidor ligado | Trabalho continua no servidor; o cliente ao voltar retoma por `/events?after=` (long-poll/SSE) | **[main]**; não provado com IA nem em VPS |
| Cliente sem rede | Mostra o último cache de leitura (`ReadCache`, em claro); as mutações levam chave de idempotência (`Client.cs`), mas **não foi confirmado** que existam fila local nem reenvio | **[main]**, **[não testado]** em aparelho; comportamento de fila local de mutações não confirmado na leitura **[lacuna]** |
| Servidor reiniciado (processo) | Dados preservados; jobs `queued`/lease vencido são retomados | **[teste-declarado]** simulado com segundo `Platform` no mesmo processo; reinício real **[não testado]** |
| Máquina reiniciada | Retomada depende de `systemd` religar o serviço | `install.sh` nunca executado em systemd real **[não testado]** |
| Provedor de IA fora do ar | Missão fica esperando com motivo (`Auth|NoCredits|RateLimited|Transient`), sem fallback silencioso | **[teste-declarado]** |
| Servidor remoto inalcançável pelo cliente | O cliente não opera mais que o cache; não há modo de edição offline de domínio | **[main]** por desenho |

### 3.2 Limites reais de nó único (P4)

**FATO.** Um agendador por pasta de dados (lock de arquivo, `Worker.cs:23-33`), um escritor SQLite, `MaxConcurrentRuns = 2`, profundidade causal 6, fan-out 8, `max_steps` 12 por padrão, tabela `nodes` só com `node_local`. SPEC declara fora de escopo multi-instância e federação (`SPEC.md:28-30`).
**INFERÊNCIA.** Uma falha de **host** (disco, máquina) é indisponibilidade total até haver restauração; o produto não oferece failover. Para a promessa de "trabalho com o cliente fechado", o que existe é **persistência no servidor**, não alta disponibilidade.
**PROPOSTA.** A documentação ao usuário deve dizer "continua enquanto o servidor e o provedor estiverem disponíveis", sem sugerir disponibilidade além disso. O celular não é host (ADR-0052).

### 3.3 Requisito novo

- **MAI-R44 — Mutações offline do cliente definidas [candidata].** O cliente declara o que pode e o que não pode fazer sem rede; mutações pendentes têm estado visível, idempotência e descarte seguro; o usuário nunca vê "enviado" quando só há memória (princípio do Ecosystem sobre gravação verificada). *Origem:* 01 §S12; direção de gravação verificada em AGENTS.md. **Aceite:** A (API com falha de rede preserva a chave de idempotência). Comportamento em modo avião em aparelho real é observação opcional; ausência de evidência fica em `known_issues`. Estado: **[não testado]**.

## 4. Operação

### 4.1 Instalação, atualização e rollback

**FATO [main].** `deploy/linux/install.sh`: cria usuário `institution`, instala `bubblewrap`, backup pré-atualização, unidade systemd com `ProtectSystem=strict`, `UMask=0077`, `NoNewPrivileges=false` (necessário ao `bwrap`), `ReadWritePaths`; `rollback.sh` volta a `previous/`. O instalador **não verifica assinatura** do pacote; o hash é conferência manual (GUIA §2). CI gera pacotes self-contained x64/arm64 e APK; a release verifica o hash do keystore e o certificado (DEC-0071).
**[candidata]** (#1092, não integrado): `deploy/vps/bootstrap.sh` com SHA-256 fixados e API só no IP Tailscale, `install.sh` esperando `tailscaled`, VERSION 0.1.1. Deve ser reconciliado quando integrar; não é tratado como existente.
**Lacunas.**
- Nunca executado em `systemd` real, nem em arm64 em execução, nem em VPS **[não testado]**.
- Rollback com migração de esquema é "restaurar backup" (`OPERACAO.md`), o que depende de MAI-R40/R42.
- Sem TLS próprio: depende de loopback, Tailscale ou SSH (01 §S10). O cliente Android aceita texto claro globalmente (`network_security_config.xml:6`); ver [07](07-Seguranca-permissoes-e-integracoes.md) §3.

### 4.2 Observabilidade e custo

**FATO [main].** `/health`, `/ready`, log de execução (`exec_log`), auditoria, eventos, uso por execução, contas de recurso. O benchmark (`docs/bench-2026-12-03.json`) mede leituras (p95 < 9 ms, ~85 MiB RSS) em conjunto sintético, **não** execução.
**Lacunas.**
- Sem métricas agregadas de execução (latência por passo, taxa de falha por causa, fila), sem alerta, sem painel de custo por missão além do que a UI mostra de contas **[lacuna]**.
- Custo mede só inferência; ferramentas, sandbox e busca não debitam conta (01 §S6).
- A #1093 (**[candidata]**) propõe "Consumo" com fonte e divergência de custo informado × estimado; não está na main.

### 4.3 Desempenho e limites

- **Medido:** leitura sintética. **Não medido:** throughput de execução, crescimento de `exec_log`/`messages`, contenção do único escritor sob milhares de execuções, backup grande **[não testado]**.
- **HIPÓTESES a provar antes de virar requisito:** `prlimit --as` com V8/node; escala do backup em memória; tamanho de contexto (`ContextTokens` sempre `null`).
- **Limites devem ser explicados, não escondidos (P4):** `max_steps`, profundidade, fan-out, concorrência e a falha por estouro de contexto (`provider_rejected_request`) precisam aparecer ao usuário como causa legível. Hoje o estouro termina em `failed` (01 §S4.4).

### 4.4 Requisitos novos de operação

- **MAI-R45 — Instalação verificável [candidata].** O instalador verifica integridade/assinatura do pacote, e a instalação em host limpo (systemd, x64 e arm64) é provada com registro. *Origem:* 01 §S13. **Aceite:** B. Estado: **[não testado]**.
- **MAI-R46 — Observabilidade de execução e custo total [candidata].** Métricas por execução, fila, causa de falha e custo agregado por missão/organização/agente, incluindo ferramentas quando tiverem custo (ver MAI-R12). Falha real fica consultável como dado (P2). *Origem:* 01 §S6, S4. **Aceite:** A (métrica exposta) + B (carga). Estado: **[lacuna]**.
- **MAI-R47 — Repositório limpo e build reprodutível [candidata].** Sem `bin/`/`obj/`/binários rastreados no git; build e pacotes reprodutíveis pelo CI. *Origem:* 2.526 arquivos de build rastreados (~97 MB) apesar do `.gitignore` (conferido pelo coordenador; o PR #1091 fechado os removia, o #1092 aberto não). **Aceite:** A (check de consistência/CI recusa artefatos de build rastreados). Estado: **[main]** com a dívida. É decisão de repositório; remover é mudança própria (NN-013).

## 5. O que é [main] e o que é [candidata]

| Item | Estado |
|---|---|
| Núcleo, API, fila, sandbox, Android, deploy, CI/release (PR #1084 integrado), correção do `apksigner` (#1090) | **[main]** |
| Instalação limpa na VPS, `FLAG_SECURE` no diálogo de chave, retry de `tool_use_failed`, teste `First_login_sees_an_empty_institution` (PR #1092) | **[candidata]** (aberto, só lido) |
| Redesign de UX marco 1: assistente pessoal, catálogo de modelos com preço, "Consumo", subtarefas, trilho lateral; 56/56 local declarado (PR #1093) | **[candidata]** (rascunho, só lido) |
| "Equipe de teste" com receita de equipe (PR #1091) | fechado sem merge; contradiz "sem receitas" (`AGENTS.md:5`) |
| MAI-R40..R47 deste documento | **[candidata]** |

Os PRs #1092 e #1093 tocam `MainActivity.cs`, `Screens2.cs`, `Ui.cs`, `Commands.Work.cs` e `ChatCompletionsAdapter.cs`. **INFERÊNCIA:** haverá conflito entre eles e os números de linha citados neste dossiê mudarão ao integrar. Este dossiê não escreve nesses paths.

## 6. Fontes consultadas

Normativas: [MANIFEST §0.1](../../../MANIFEST.md) (NN-001, 002, 003, 005, 011, 013, 017, 018, 020, 021, 022, 023), [AGENTS.md](../../../AGENTS.md), [ADR-0052](../../adr/0052-instituicao-produto-e-runtime-proprio.md), [ADR-0033](../../adr/0033-unificacao-incremental-da-ia.md), DEC-0070/0071/0072 em `docs/governance/decisions.json`, [15-Mai](../../eco/15-Mai.md), [17-Contratos](../../eco/17-Contratos.md), [ADD-0038](../../governance/addenda/ADD-0038-fundacao-eco.md). Operacionais: `apps/institution/{SPEC,ROADMAP,AGENTS}.md`, `docs/{OPERACAO,MODELO-DE-AMEACAS}.md`, [01](01-Auditoria-interna.md).
