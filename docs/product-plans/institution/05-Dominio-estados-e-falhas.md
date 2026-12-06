# 05 — Domínio, invariantes, estados e modos de falha

> Parte do [dossiê Mai](README.md), como especificação candidata, não normativa. Legenda do README: **[main]**, **[teste-declarado]**, **[candidata]**, **[não testado]**, **[lacuna]**. Separação: FATO (lido), INFERÊNCIA, PROPOSTA. Nenhum teste foi executado (sem .NET SDK). Caminhos `arquivo:linha` são relativos a `apps/institution/` na main `69838fc`, lidos em 05/12/2026; `apps/institution` pode mudar quando #1092 e #1093 integrarem.
> Autoridade do domínio: [docs/eco/15-Mai.md](../../eco/15-Mai.md) e [17-Contratos](../../eco/17-Contratos.md). Este documento **não cria contrato paralelo**: onde o doc 15 lista estados (missão: "criada, atribuída, executando, aguardando dependência, bloqueada, submetida, concluída/falha/cancelada"; execução: "fila, lease, running, checkpoint, retry, terminal"), mapeia-os ao código e propõe o que falta. Evidência do código: [01](01-Auditoria-interna.md). Requisitos: [02](02-Perguntas-lacunas-e-requisitos.md) (MAI-R01..R15) e §8 deste documento (MAI-R16+). Jornadas: [04](04-Identidade-produto-e-jornadas.md).
> **Princípio de prova (02 §1).** A Mai realiza as missões por si, dentro das permissões. Fixture, CI ou roteiro do agente de desenvolvimento provam a plataforma (nível A), nunca a capacidade (nível C). Falha observada é dado: registra-se causa, custo e estado preservado, sem repetir até passar nem corrigir por fora.

## 1. Escopo e convenção

- **Estado [main] de um valor** = produzido por código lido (o caminho é citado). "Declarado mas nunca atribuído" = presente em lista ou esquema, sem código que o defina.
- **Estado [candidata]** = proposta deste dossiê. Não está na main e **não pressupõe solução técnica**: a escolha de mecanismo é posterior (E5/E6) e respeita ADR-0052, NN-011 e NN-022.
- Estados de falha são tratados como **dado do domínio**, não como exceção de log: devem aparecer ao dono com causa e próxima ação (MAI-E04, NN-021).

## 2. Entidades do doc 15 e seu mapeamento

| Entidade (doc 15) | Representação [main] | Identidade e ownership | Lacunas relevantes |
|---|---|---|---|
| **Organization** (id, owner, memberships, relations, policies) | `organizations` (árvore de pai único, `state active|suspended|archived`, `metadata` livre) `Db.cs:122`; `relations`, `memberships` | ID estável; criador em `created_by`; **sem owner por organização** e **sem policies** (01 §S1) | policies **[lacuna]**; relação sem validação de alvo |
| **Participant** (conta humana ou id de agente) | `principals(kind human|agent|service, is_owner, state)` `Db.cs:118` | ID estável; um único dono por instância | conta Eco, convite, múltiplos donos **[lacuna]** (MAI-R11) |
| **Agent** (revisões de instrução, provedor/modelo, ferramentas, orçamento, status) | `agents` (instruções, `instructions_version`, `provider_id`, `model`, `tools`, `activation`, `max_steps`, `state active|suspended|disabled`) `Db.cs:128-131` | principal `kind=agent` | revisões ficam em `knowledge` (`instructions:<id>`), sem diff, rollback ou aprovação; orçamento só como conta de escopo `agent:<id>` |
| **Grant** (sujeito, recurso, ações, limites, validade, pai) | `grants` com `scope` instance/`org:<id>`, `delegable`, `requires_approval`, `limits`, `expires_at`, `parent_grant_id`, `revoked_at` `Db.cs:133` | ID `grt_*` | `limits` gravado e **nunca lido** (`Commands.Institution.cs:260,290,310`); recurso só organização/instância (MAI-R15) |
| **Mission** (objetivo, dependências, responsável, status, evidência, aceite) | `missions`, `mission_deps`, `goals` | ID `mis_*`; `goal_id` e `parent_id` sem semântica de agregação | `failed`/`blocked`/`waiting_approval` nunca atribuídos (§3.1) |
| **Execution** (lease, fencing, checkpoint, tentativa, resultado, custo) | `executions` (estado, `wait_reason`, `step`, `checkpoint`, `usage`) + `jobs` (lease, `fence`, `attempts`) + `exec_log` `Db.cs:148-154` | ID de execução separado do job | efeito de ferramenta fora do fencing (MAI-R03) |
| **Tool** (descritor, provedor/versão, efeitos, permissões, saúde) | `tools`, `tool_versions` (`kind script|http`, schemas, `effects none|external` autodeclarado, `state`, `content_hash`), `tool_invocations` | nome único **global** (não por organização) | permissões declaradas e saúde **[lacuna]**; `effects` não verificado (MAI-R06) |
| **Approval** (hash da ação, ator autorizado, validade, uso) | `approvals` (`params_hash`, `state`, `decided_by`, `expires_at`, `used_at`) | ID `apr_*` | só o dono decide; uso não é atômico (hipótese, MAI-R20) |
| **Artifact** (hash, mídia, revisão, origem, direitos) | `artifacts` (`sha256`, `media_type`, `version`, `source`, `classification`) blob em disco | hash verificado na leitura | `rights` **[lacuna]**; `classification` sem uso (01 §S5) |
| **Message** (conversa, autor, visibilidade) | `conversations`, `participants`, `messages(seq)` | autor = autenticado | visibilidade = participação |
| **Trigger** (evento/agenda, política) | `triggers(kind interval|daily|event, spec, enabled, next_at)` | dispara com a autoridade corrente do criador | política própria **[lacuna]**; só UTC; sem catch-up |
| **ResourceRequest** (proposta, necessário a MAI-R07) | **[lacuna]** | — | **[candidata]** §3.6 |
| **Memory** (proposta; hoje `knowledge`) | `knowledge(key, version, scope, kind, source)` + FTS | versões imutáveis | revisão, retenção, esquecimento **[lacuna]** (MAI-R09) |
| **Reservation/Account** (orçamento) | `resource_accounts`, `reservations(state held)`, `usage_entries` | contas por `instance`, `org:<id>`, `agent:<id>` | reservas órfãs sem vigia; só mede inferência (MAI-R12) |

INFERÊNCIA: `ResourceRequest` e `Memory` (como entidade com ciclo de vida) são necessários porque MAI-R07 e MAI-R09 exigem decisão rastreável sobre algo que ainda não é efetivo; sem eles, o pedido e a proposta ficam fora do modelo.

## 3. Máquinas de estado

Notação de cada tabela: **Estado**, **como é produzido hoje**, **[main] ou [candidata]**. Transições seguem a mesma convenção. "Falha" é sempre um **estado com causa**, nunca ausência de transição.

### 3.1 Missão

**FATO.** Estados produzidos pelo código: `open`, `ready`, `in_progress`, `waiting_dependency`, `review`, `done`, `cancelled`. `waiting_approval` e `blocked` constam de `OpenMissionStates` (`Commands.Work.cs:13`) mas **nenhum código os atribui**: `SetMissionState` só é chamado em L75 (cancelar), L91 (submeter), L102/L105 (revisar) e L245 (`Refresh`), e `Refresh` ignora justamente `review`, `waiting_approval` e `blocked` (L240). **`failed` não existe como estado de missão.** Falha de execução não altera a missão; o bloqueio aparece só em `executions.wait_reason`.

| Estado | Significado | [main] / [candidata] |
|---|---|---|
| `open` | sem responsável | **[main]** (`Refresh`: `assignee == null`) |
| `ready` | tem responsável e dependências cumpridas | **[main]** (`Commands.Work.cs:245`) |
| `in_progress` | execução do responsável em curso | **[main]** |
| `waiting_dependency` | dependência não `done` | **[main]**; ciclos recusados **[teste-declarado]** (`InstitutionTests.cs:192`) |
| `review` | submetida, aguardando revisão humana (`requires_human_acceptance`) | **[main]** |
| `done` | aceita, ou submetida sem exigir aceite humano | **[main]**; sem `requires_human_acceptance`, o responsável agente se autoconclui (`Commands.Work.cs:91`) |
| `cancelled` | cancelada; cascateia às execuções | **[main]** |
| `waiting_approval` | esperando decisão de aprovação ou de pedido | declarado, **nunca atribuído** **[lacuna]** |
| `blocked` | impedida por causa externa explícita | declarado, **nunca atribuído** **[lacuna]** |
| `failed` | impossível cumprir, com causa | **[lacuna]** (doc 15 exige "falha") |
| `submitted` vs `verified` | resultado entregue × verificado por quem não executou | **[candidata]** (MAI-R13) |

**Transições [main]** (resumo): `open` para `ready` ao ter responsável (`missions.assign`); `ready` para `in_progress` ao iniciar execução; `in_progress` para `review` ou `done` por `missions.submit`; `review` para `done` ou de volta a `in_progress` por `missions.review`; qualquer estado aberto para `cancelled`; `waiting_dependency` e `ready` alternam por `Refresh`.

**Transições [candidata].**

```
 in_progress --execução em espera/falha com causa--> blocked(causa, quem decide, desde quando)
 blocked --causa resolvida (recurso, aprovação, credencial)--> ready
 blocked --prazo/negativa/impossibilidade declarada--> failed(causa)
 in_progress --submissão--> submitted(declarada pelo executor)
 submitted --verificação independente aprova--> done(verificada por X, método Y)
 submitted --verificação devolve--> in_progress(motivo) ; N devoluções --> blocked
 failed é terminal; reabrir = nova missão ligada por parent/causa (histórico preservado)
```

**Invariantes de missão:** (M1) o executor não é o único verificador (MAI-R13); (M2) falha de execução, ferramenta, provedor ou orçamento nunca deixa a missão num estado que parece saudável (`in_progress` parado há horas sem causa visível); (M3) `failed` e `cancelled` preservam artefatos e custo.

### 3.2 Execução (e job)

**FATO.** `executions.state`: `queued`, `acquired`, `running`, `waiting`, `completed`, `failed`, `cancelled`, `interrupted` (só via `restore`, `Commands.Operations.cs:128`). `jobs.state`: `queued`, `leased`, `waiting`, `failed`, `cancelled` (e o término normal). O worker pega o job por `UPDATE … RETURNING` atômico que incrementa `fence` e `attempts` (`Worker.cs:62-80`). Cada escrita do runner passa por `Fenced` (`AgentRunner.cs:332-338`); fence, dono ou estado divergentes lançam `FenceLostException` **[teste-declarado]** (`ExecutionTests.cs:258`).

| Estado | Como é produzido | [main] / [candidata] |
|---|---|---|
| `queued` | criada, reenfileirada por backoff (`Requeue`, `AgentRunner.cs:356`) ou retomada de `waiting` | **[main]** |
| `acquired` | job com lease | **[main]** |
| `running` | passo em curso (`AgentRunner.cs:77`) | **[main]** |
| `waiting` | causa registrada em `wait_reason` (texto livre com prefixo): `no_provider`, `no_model`, `provider_disabled`, `credentials_missing`, `provider_auth`, `provider_no_credits`, `approval: waiting for decision on <id>`, `budget_insufficient` (L47-52, L82, L226, L264, L313-314) | **[main]** (texto, não enumeração) |
| `completed` | resposta final (`AgentRunner.cs:140`) | **[main]** |
| `failed` | `step_limit`, `provider_rejected_request`, `provider_unavailable after 5 attempts` (L64, L315, L325), ou esgotou tentativas (`Worker.cs:103-106`) | **[main]** |
| `cancelled` | missão cancelada, agente suspenso, pausa global | **[main]** |
| `interrupted` | restauração de backup | **[main]** |
| `indeterminate` (por chamada de ferramenta) | `tools.invoke` com efeito externo iniciado e não concluído; não repetida (`AgentRunner.cs:232-239`) | **[main]** só para `tools.invoke` |
| causa estruturada (`wait_kind` enumerado com `blocked_on`) | — | **[candidata]** para a UI e a regra de bloqueio da missão |

**Mapeamento ao doc 15 ("fila, lease, running, checkpoint, retry, terminal"):** `queued`/`acquired` = fila/lease; `running` = running; `checkpoint` não é estado e sim dado por passo (`checkpoint` JSON); retry = `Requeue`/`attempts` (máx. 5); terminal = `completed|failed|cancelled|interrupted`.

**Transições de falha [main]:** erro transitório ou 429 ou resposta perdida (`UnknownOutcome`): `Requeue` com backoff exponencial até 10 minutos; após 5 tentativas, `failed`. Credencial rejeitada (401/403) ou sem créditos (402): `waiting`, **sem fallback para outro modelo** **[teste-declarado]** (`InstitutionTests.cs:253`). Pedido rejeitado (400): `failed` imediato (inclui estouro de contexto, 01 §S4.4). Perda de lease: `FenceLostException`, o outro dono prossegue.

**Lacunas e propostas [candidata].**
1. `waiting` precisa de **causa estruturada e prazo** (aprovação expira em 7 dias, mas a execução `waiting` não tem temporizador; INFERÊNCIA a partir de 01 §S4.3).
2. A transição para `failed` e para `waiting` deve **propagar `blocked`/`failed` à missão** (§3.1).
3. Efeito de ferramenta fora do fencing e `indeterminate` fora de `tools.invoke` (MAI-R03).
4. Reservas de orçamento devem ser reconciliadas em qualquer saída do estado `running` (MAI-R12).

**Invariantes de execução:** (E1) dois workers nunca confirmam o mesmo passo (fence) **[teste-declarado]**; (E2) a autorização é recomputada a cada passo e a cada comando (`AgentRunner.cs:41`, `Platform.cs:113-125`) **[teste-declarado]**; (E3) efeito externo ocorre no máximo uma vez por chamada lógica ou é `indeterminate` (MAI-R03) **[lacuna]** fora de `tools.invoke`.

### 3.3 Aprovação

**FATO.** `approvals.state`: `pending`, `approved`, `rejected`. "Uso" é `used_at` (uso único) e expiração é calculada (`expires_at`, 7 dias) em `CheckApproval`, **não é um estado armazenado** (`Platform.cs:169-185`). O hash é SHA-256 de `ação\n` + JSON canônico dos parâmetros e liga solicitante, ação e parâmetros **[teste-declarado]** (`InstitutionTests.cs:98`). Decidir exige dono e proíbe o próprio solicitante (`Commands.Institution.cs:321-331`).

| Estado | Produzido por | [main] / [candidata] |
|---|---|---|
| `pending` | `approvals.request` ou comando com `requires_approval` | **[main]**; reaproveita pedido pendente de mesmo hash (`RequestApproval`) |
| `approved` | `approvals.decide` (dono) | **[main]** |
| `rejected` | `approvals.decide` | **[main]** |
| `used` | `used_at` preenchido ao executar | **[main]** como coluna; risco de corrida **[hipótese]** (leitura da verificação separada da escrita de uso, `Platform.cs:113-140` vs `:135`) |
| `expired` | `expires_at` vencido | **derivado**, só detectado se alguém retomar; sem varredor (01 §S4.3) |
| `expired` armazenado e `withdrawn` | — | **[candidata]** (MAI-R19) |
| aprovador delegável, quórum | — | **[candidata]** (MAI-R11) |

**Transições [candidata].** `pending` para `expired` por varredor com notificação e missão `blocked(approval_expired)`; `pending` para `withdrawn` pelo solicitante; `approved` para `used` com atualização atômica condicionada (`WHERE used_at IS NULL` verificando linhas afetadas, MAI-R20); revogação do grant do solicitante invalida `approved` ainda não usado (MAI-R16).

### 3.4 Grant

**FATO.** Não há coluna de estado: o estado é **derivado** de `revoked_at`, `expires_at` e da validade do pai e do concedente (`Authz.GrantValid`, `Authz.cs:67-76`; `Require` L79-86; `Find` L88-99). Revogar um grant invalida os derivados por cascata e vale para trabalho já enfileirado **[teste-declarado]** (`InstitutionTests.cs:75,116`). Autoelevação é recusada (`Commands.Institution.cs:277`).

| Estado derivado | Condição | [main] / [candidata] |
|---|---|---|
| `active` | sem revogação, não expirado, pai válido, concedente ativo | **[main]** |
| `expired` | `expires_at` no passado | **[main]** derivado |
| `revoked` | `revoked_at` preenchido | **[main]** |
| `invalidated` | pai revogado/expirado ou concedente suspenso | **[main]** derivado (cascata) |
| `requested` / `denied` (pedido de autoridade) | — | **[candidata]** (ligado a ResourceRequest) |
| `suspended` (pausa sem revogar) | — | **[candidata]** (sem requisito próprio hoje; não proposto como MAI-R) |
| `limits` aplicados | campo gravado, **nunca lido** | **[lacuna]** (MAI-R15) |
| grant por recurso específico | só `instance`/`org:<id>` | **[lacuna]** (MAI-R15) |

**Invariantes de grant:** (G1) ninguém concede mais do que tem nem a si mesmo **[teste-declarado]**; (G2) revogar derruba a cascata e o efeito pega trabalho em fila **[teste-declarado]**; (G3) papel organizacional e relação nunca concedem acesso **[teste-declarado]** (`InstitutionTests.cs:75`); (G4) o dono ignora grants (`Authz.cs:82-83`), ou seja, é root por desenho; (G5, **[candidata]**) execução em curso revalida antes de **cada efeito**, não só a cada passo (MAI-R16).

### 3.5 Memória (conhecimento e aprendizado)

**FATO.** `knowledge` é versionado, imutável por versão e **efetivo ao ser escrito**; ACL por escopo (agente, organização, instância) é aplicada antes do ranking FTS **[teste-declarado]** (`ExecutionTests.cs:186`). Não há estado de revisão, retenção, esquecimento, TTL ou injeção automática no contexto (`AgentRunner.BuildInitialContext`, L143-182; 01 §S9). As instruções de agente também viram entradas `knowledge` (`instructions:<id>`).

| Estado | Significado | [main] / [candidata] |
|---|---|---|
| `written` (versão efetiva) | gravada e legível conforme ACL | **[main]** (único "estado") |
| `proposed` / `quarantined` | candidata, não influencia ainda o contexto de nenhum agente | **[candidata]** (MAI-R09) |
| `under_review` | com revisor designado | **[candidata]** |
| `authorized` | revisada e permitida para uso no contexto, com escopo e validade | **[candidata]** |
| `rejected` | revisada e negada, com motivo | **[candidata]** |
| `marked_misleading` | aprendizado marcado como enganoso após uso (padrão do Devin; **M**, ver [03 §1.11](03-Referencias-e-comunidades.md)) | **[candidata]** |
| `superseded` | substituída por versão nova | **[main]** implícito (versões) |
| `retracted` / `forgotten` | retirada ou esquecida por política ou pedido, preservando auditoria do fato | **[candidata]** |
| `expired` | passou da retenção | **[candidata]** |

**Transições [candidata].** `proposed` para `under_review` para `authorized` ou `rejected`; `authorized` para `marked_misleading` ou `retracted` (reversível, com efeito imediato nos próximos contextos); toda mudança com autor, motivo e proveniência. Instruções de agente seguem o mesmo ciclo (MAI-R09). **Hipótese a provar** (da pesquisa externa): memória envenenada persiste e vaza entre missões; a recuperação precisa ser reversível.

**Invariantes de memória [candidata]:** (K1) nada não autorizado entra no contexto de outra missão; (K2) proveniência (origem, execução, fonte) acompanha cada item; (K3) esquecimento não apaga auditoria de que houve o item.

### 3.6 Pedido de recurso (ResourceRequest)

**[candidata]** inteiro (MAI-R07); **[lacuna]** na main (só `approvals.request` genérico, `Commands.Institution.cs:314`).

| Estado | Descrição |
|---|---|
| `open` | pedido emitido por agente: tipo (orçamento, ferramenta, acesso, humano), quantidade, motivo, missão |
| `granted` | decidido por quem tem autoridade delegada, com o que foi concedido (pode ser menos) |
| `denied` | negado com motivo; a missão decide entre `blocked` e `failed` |
| `expired` | sem decisão no prazo; missão fica `blocked(causa)` visível |
| `withdrawn` | o próprio agente desiste |

Efeito colateral: enquanto `open`, a missão fica `blocked` com "aguardando decisão de X". Concessão **nunca excede** a autoridade de quem decide (G1).

### 3.7 Ferramenta e chamada

**FATO.** Versão de ferramenta: `draft` para `tested` (`tools.test`) para ativa (`tools.activate` só aceita `tested`) (`Commands.Tools.cs:174-250`). Chamada (`tool_invocations`): `started`, resultado `ok`/erro, e `indeterminate` no caminho de `tools.invoke` com efeito externo. `effects` é **autodeclarado** `none|external`. **[candidata]:** estado `quarantined`/`disabled` por mudança de `content_hash` ou por efeito observado divergente do declarado; hash fixado na aprovação (MAI-R06).

### 3.8 Orçamento (conta e reserva)

**FATO.** Conta com `hard`/soft por escopo. Reserva antes de cada chamada de modelo em todas as contas aplicáveis; liquidação depois; `held` nunca é lido por recuperação (01 §S4.2); `cost_policy=unknown` bloqueia; uso desconhecido queima a reserva inteira. **[candidata]:** `held` com prazo e reconciliação em qualquer saída de `running`; estado visível "reserva órfã recuperada" (MAI-R12).

### 3.9 Estado do agente e da instância

**FATO.** Agente `active|suspended|disabled`; suspender cancela execuções e o agente **não se reativa sozinho** (`Commands.Institution.cs:238-247`) **[teste-declarado]** (`InstitutionTests.cs:317`). Instância: pausa global (`instance.set_dispatch`) cancela `acquired|running`. Restauração inicia **pausada**. **[candidata]:** estado explícito "diretor substituído" (§4, MAI-R10).

## 4. Invariantes do domínio

| ID | Invariante | Estado hoje |
|---|---|---|
| I1 | Nenhum principal age com mais autoridade do que lhe foi concedida; autoelevação recusada | **[teste-declarado]** (`InstitutionTests.cs:75`) |
| I2 | Revogação vale para trabalho enfileirado e é revalidada por passo | **[teste-declarado]** (`:116`); por efeito **[lacuna]** (MAI-R16) |
| I3 | Papel e relação não concedem acesso; só concessão | **[main]**, **[teste-declarado]** |
| I4 | Estado importante tem uma autoridade (NN-001): ID, datas, grants e missões vivem na instância; `.urbe/*` não se aplica aqui | **[main]** (SQLite único) |
| I5 | Toda mutação passa por `Platform.Execute` com autorização, aprovação, idempotência e auditoria (`AGENTS.md` do Product) | **[main]**; auditoria append-only por gatilho SQL, sem hash encadeado |
| I6 | Dois workers não confirmam o mesmo passo | **[teste-declarado]** (L258) |
| I7 | Efeito externo no máximo uma vez por chamada lógica, ou `indeterminate` exposto à decisão | **[lacuna]** exceto `tools.invoke` (MAI-R03) |
| I8 | Dependência cíclica diagnosticada | **[teste-declarado]** (`:192`) |
| I9 | Orçamento respeitado antes da chamada; sem conta aplicável não há limite | **[main]** com a ressalva; ausência de conta como escolha explícita **[candidata]** (MAI-R12) |
| I10 | Falha nunca se confunde com sucesso, e missão nunca fica "saudável" parada sem causa | **[lacuna]** (M2, MAI-R10) |
| I11 | Quem executa não é o único a aceitar | **[lacuna]** (MAI-R13) |
| I12 | Memória não autorizada não entra em contexto | **[lacuna]** (MAI-R09) |
| I13 | Artefato carrega hash, origem e direitos; ausência de direitos é explícita | hash e origem **[main]**; direitos **[lacuna]** (MAI-R14) |
| I14 | Sem dependência direta de Products (NN-002) nem do Hub (NN-003); recurso externo só por capability e grant | **[lacuna]** de mecanismo; nenhuma dependência existe hoje |
| I15 | Segredos só em `secrets.json` 0600 ou `INSTITUTION_SECRET_*`; nunca em banco, log, backup, APK ou prompt | **[main]** por regra (`AGENTS.md` do Product) e `Scrub`; redação por nome fixo **[hipótese]** de vazamento |
| I16 | Limites reais explicados: nó único, concorrência 2, profundidade 6, fan-out 8, `max_steps` | **[main]**; explicação ao usuário **[lacuna]** (MAI-R21) |
| I17 | Nada do usuário se perde e gravação é verificada; nunca prometer salvamento só em memória | **[hipótese]**: disco cheio/erro de escrita não testados (MAI-R17) |

## 5. Pontos em que o código e o doc 15 divergem

Registrados sem resolver (a autoridade é o doc 15; o código é fato):

1. Missão: doc 15 lista "bloqueada" e "falha"; o código declara `blocked`, mas não atribui, e não tem `failed` (§3.1).
2. Grant: doc 15 define `limits`; o código grava e ignora (§3.4).
3. Organization: doc 15 prevê `owner` e `policies`; o código tem dono só da instância (§2).
4. Tool: doc 15 prevê `permissions` e `health`; o código tem versão, efeitos e schemas (§3.7).
5. Artifact: doc 15 prevê `rights`; o código não tem (§2).
6. Execução e missão: o doc 15 coloca "retry" como estado de execução; o código usa `queued` com `attempts` e `wait_reason`. Mapeado, não alterado.
7. Contratos do doc 17 (Job, Event, Invitation, Identity, Capability, Grant): `Job` e `Event` existem internamente com formato próprio; os demais não existem como contrato da Mai.

Nenhuma dessas divergências é decidida aqui. Qualquer unificação de estados com contratos Eco exige NN-022 (mapear, não unificar, até haver segundo consumidor real).

## 6. Modos de falha: comportamento exigido e requisito

> Colunas: **Hoje** = comportamento lido na main ([main]) e se há teste ([teste-declarado]); **Exigido** = comportamento que o produto acabado precisa ter (**[candidata]**, deriva de MAI-E04, P2, P4); **MAI-R** = requisito; **Prova** = nível mínimo (A/B/C/D, 02 §1). Falha real é dado: o registro guarda causa, custo e estado preservado.

| # | Modo de falha | Hoje | Exigido | MAI-R | Prova |
|---|---|---|---|---|---|
| F1 | **Worker morre no meio de um passo** (processo, OOM, `kill -9`) | Lease vence, outro `TryClaim` incrementa `fence` e retoma do checkpoint; chamadas de modelo pendentes retomadas (`AgentRunner.cs:58-62`) **[main]**. Reinício **simulado no mesmo processo** **[teste-declarado]** (`ExecutionTests.cs:278,307`); processo real **[não testado]** | Retomada do último checkpoint sem duplicar efeito e sem perder custo; falha do próprio worker visível (heartbeat) antes do fim do lease | R02, R03 | A + B (kill -9 e reboot reais) |
| F2 | **Máquina reinicia** (VPS) | Dados em SQLite WAL preservados; `systemd` nunca testado; sem failover para outra máquina (01 §S4.5) | Reinicia sozinha e retoma; limite de nó único dito ao dono; pausa global não é perdida | R02 | B |
| F3 | **Efeito externo duplicado após crash** (`exec.run`, `web.fetch`, `files.write`) | `RunExternal` grava a chave **depois** do efeito (`Platform.cs:154-167`); só `tools.invoke` é protegido; teste só para `organizations.create` (**HIPÓTESE**, 01 §S4.1) | No máximo uma vez por chamada lógica, ou `indeterminate` exposto, nunca repetição silenciosa | R03 | A (interromper entre efeito e registro) e B |
| F4 | **Diretor (agente coordenador) falha ou é suspenso** | Suspender cancela e bloqueia (**[teste-declarado]** L317); sem substituição automática; reatribuição manual por `missions.assign`; missão não vira `blocked` (01 §S4.6) | Missão do diretor ausente fica `blocked(diretor_indisponivel)`; reatribuição ou substituição preserva submissões, dependências e custo; quem decide a substituição é autoridade delegada | R10 | A + B; C com IA real |
| F5 | **Provedor: credencial rejeitada ou sem créditos** | `waiting` com causa; sem fallback para outro modelo **[teste-declarado]** (`InstitutionTests.cs:253`) | Idem, mais a missão `blocked` com ação "atualizar credencial"; nenhum custo pago extra | R10, R18 | A |
| F6 | **Provedor: 429 ou transitório, resposta perdida** | `Requeue` com backoff até 10 min; 5 tentativas então `failed`; `UnknownOutcome` queima a reserva inteira (`AgentRunner.cs:301-329`) **[main]** | Pausa visível com próxima tentativa; reserva reconciliada com o uso informado depois, sem queimar silenciosamente; ao esgotar, missão `blocked` (não "saudável") | R10, R12, R18 | A |
| F7 | **Provedor rejeita pedido por contexto grande** | `failed` definitivo `provider_rejected_request` (`AgentRunner.cs:315`); `ContextTokens` sempre nulo | Continuidade preservada por mecanismo explícito e auditável, ou parada em estado retomável com causa "contexto" | R05 | A (acima do limite) e C |
| F8 | **Provedor muda de modelo/preço sem aviso** | custo `unknown` bloqueia; preço informado só no PR #1093 **[candidata]** | Custo divergente visível (informado × declarado) e decisão do dono | R12 | A |
| F9 | **Ferramenta: erro, timeout, saída hostil** | Sandbox com `prlimit`, timeout, kill de árvore **[teste-declarado]** (`ExecutionTests.cs:17-52`); erro vai ao modelo, não bloqueia; saída de ferramenta é tratada como dado (injeção sem autoridade **[teste-declarado]** `InstitutionTests.cs:132`) | Falha repetida de ferramenta vira dado na missão (`blocked` ou pedido de recurso), não laço; saída nunca ganha autoridade | R06, R10 | A + C |
| F10 | **Ferramenta ausente ou executor indisponível** (sem `bwrap`; capability de outro Product ausente) | `executor_unavailable` 503; busca sem conector `search_unavailable` **[teste-declarado]** | Ausência registrada como **dado**, sem gambiarra; a Mai pede ou segue sem ela | R06, R14 | A + C |
| F11 | **Ferramenta declara `effects=none` e produz efeito externo** | Autodeclarado; sem verificação (01 §S8) | Bloqueio ou reclassificação; hash da definição fixado na aprovação | R06 | A |
| F12 | **Orçamento esgotado** | `budget_insufficient`, execução `waiting` **[main]**; sem canal de pedido | Pausa (não aborto) com pedido de recurso, decisão rastreável e retomada | R07, R12 | A + C |
| F13 | **Orçamento: reserva órfã** (crash entre `Reserve` e `Settle`; restore) | `held` nunca recuperada (**HIPÓTESE**: bloqueio indevido) | Reconciliação por prazo; reserva órfã visível e recuperada | R12 | A |
| F14 | **Gasto sem conta aplicável** | Sem conta = sem limite (`Commands.Resources.cs:150`) | Ausência de conta é escolha explícita e dita; custo medido mesmo sem limite | R12, R23 | A |
| F15 | **Custo fora da inferência** (busca, sandbox, ferramentas http) | Não debita conta | Todo recurso com custo é medido | R12 | A |
| F16 | **Rede: servidor inalcançável para o cliente** | Cache de leitura, "indisponível offline" **[main]** | O trabalho continua no servidor; cliente mostra "sem conexão" com hora do último estado; nada se perde nem se duplica ao reconectar (Idempotency-Key) | R21 | D |
| F17 | **Rede: provedor ou destino fora do ar** | Backoff; egress só IP público, sem rede privada (`Web.cs:13-80`) | Espera visível; destino interno só por capability (Numa/Lunet) | R14, R18 | A + B |
| F18 | **Rede: `HTTPS_PROXY` desliga fixação de IP** | Hipótese de rebinding (01 §S8) | Egress mantém garantia equivalente ou declara a exceção | R18 (a segurança de egress pertence ao doc de segurança) | A |
| F19 | **Disco cheio ou erro de escrita** (SQLite, blob, backup) | **[não testado]**; NÃO IDENTIFICADO tratamento explícito | Servidor deixa de aceitar escrita com erro claro, execuções param em estado retomável, nada é declarado salvo sem verificação; cliente mostra "servidor sem espaço" | R17 | A + B |
| F20 | **Banco corrompido / restauração necessária** | Backup/restore com hashes **[teste-declarado]** (`ExecutionTests.cs:334`); sem backup agendado nem fora da máquina | Detecção de corrupção, restauração guiada, perdas declaradas (reservas, execuções `interrupted`) | R22 | B; D complementar |
| F21 | **Revogação durante execução** (grant, token, agente suspenso) | Revalidação a cada comando e passo (`Platform.cs:113-125`, `AgentRunner.cs:41`) **[teste-declarado]** (`InstitutionTests.cs:116`); ferramenta de longa duração já em voo **não** é interrompida (INFERÊNCIA) | Revalida antes de **cada efeito**; efeito longo é cancelado ou marcado; registro do que ficou em voo | R16 | A + B |
| F22 | **Aprovação nunca decidida / aprovador ausente** | Expira em 7 dias só se alguém retomar; execução `waiting` indefinida (INFERÊNCIA) | Prazo com varredor, expiração visível, `blocked(approval_expired)`; aprovador delegável | R11, R19 | A |
| F23 | **Aprovação usada em duplicidade** (concorrência) | `used_at` marcado sem checar linhas afetadas (**HIPÓTESE**, `Platform.cs:135`) | Uso único atômico | R20 | A |
| F24 | **Laço de agentes** (mensagem acorda mensagem) | Profundidade causal 6, fan-out 8, concorrência 2 **[teste-declarado]** (`InstitutionTests.cs:335`); `messages.send` acorda sem grant específico (01 §S7) | Limites dados e explicados; acordar outro agente respeita grant e orçamento | R08, R12 | A |
| F25 | **Modelo não consegue a missão** (incapacidade real) | Não observado com IA real; `max_steps` leva a `failed` | A Mai declara bloqueio ou falha com causa, sem insistir; nenhum roteiro externo substitui a Mai | R04, R10, R13 | C |
| F26 | **Resultado falso ou autoatestado** | Agente sem aceite humano se autoconclui (`Commands.Work.cs:91`) | Verificação independente do executor; distinção declarada × verificada | R13 | A + C |
| F27 | **Memória enganosa ou envenenada** | Escrita imediata, sem revisão (01 §S9) | Quarentena, revisão, reversão com efeito imediato | R09 | A + C |
| F28 | **Restauração em nova máquina** | Inicia pausado, `interrupted`, `leased` volta a `queued`; segredos reinformados; reservas não libertadas | Passos guiados; reservas e aprovações reconciliadas; identidade mantida ou sucessora declarada | R22 | B; D complementar |
| F29 | **Identidade Eco ou Hub indisponível** | Não há dependência hoje | A Mai continua para quem já está dentro; só novos convites esperam (NN-003, NN-023) | R11 | A + B |

## 7. Contradições e decisões pendentes propostas

1. **Estados de missão:** doc 15 diz "bloqueada, falha"; o código não as produz. Resolver exige decisão entre acrescentar `failed` como terminal da missão ou deixar a falha no nível da execução e expor bloqueio na missão apenas. **Decisão pendente proposta D-05-01** (proprietário): modelo de falha da missão (PROPOSTA deste dossiê: `blocked` recuperável + `failed` terminal, como em §3.1).
2. **Quem pode aprovar:** hoje só o dono. Delegar a outros humanos ou a um agente "revisor" altera a fronteira de autoridade (NN-011). **D-05-02** (proprietário, ADR se mudar): aprovadores delegáveis e quórum.
3. **Efeito `indeterminate`:** o dono decide por caso ou existe política por ferramenta? **D-05-03** (proprietário): padrão de política para efeito indeterminado.
4. **Memória autorizada:** quem autoriza (dono, papel delegado, agente revisor distinto do autor) e com que retenção. **D-05-04** (proprietário).
5. **Liberdade do orçamento:** ausência de conta como ilimitado implícito contra exigir conta no primeiro uso. **D-05-05** (proprietário; MAI-R12, R23).
6. **Mapear versus unificar** estados com A2A e com Job do doc 17: manter estados próprios e mapear (decisão já registrada em 03 §1.9 como princípio candidato, **não decidido**).

Registro formal em `decisions.json` e no portal é tarefa de integração (AGENTS.md §3), **não feito aqui**.

## 8. Requisitos candidatos novos (MAI-R16 em diante)

Mesmo formato de [02 §3](02-Perguntas-lacunas-e-requisitos.md): ID, requisito, origem, aceite (nível), estado atual. Todos **[candidata]**; nenhum aceito, implementado ou testado. Não pressupõem solução técnica.

- **MAI-R16** — A revogação de grant, token ou agente impede o **próximo efeito** e não só o próximo passo. Execução em curso revalida antes de cada efeito externo; efeito de longa duração já em voo é cancelado quando possível ou marcado com o que ficou incerto. *Origem: F21, Q8b, MAI-E06.* **Aceite:** A: revogar durante `exec.run` longo impede qualquer efeito posterior e registra o que ficou em voo; B: idem com processo real. Estado: revalidação por comando e passo **[teste-declarado]**; por efeito e interrupção **[lacuna]**.
- **MAI-R17** — Erro de escrita, disco cheio ou banco indisponível nunca é declarado como salvo; o servidor deixa de aceitar escrita com erro claro, as execuções param em estado retomável e o cliente mostra a causa. *Origem: F19; P4 (limites reais); NN-018.* **Aceite:** A: simular falha de escrita e provar que nenhuma resposta de sucesso é emitida e que a retomada ocorre; B: disco cheio real. Estado: **[não testado]**.
- **MAI-R18** — Indisponibilidade de rede, provedor ou destino aparece como estado de espera visível com causa e próxima tentativa, sem fallback silencioso para outro provedor, sem queimar orçamento por resposta perdida e sem esconder a falha atrás de novas tentativas. *Origem: F5, F6, F17, F18.* **Aceite:** A: cenários de 401/402/429/5xx/timeout/resposta perdida com reconciliação de custo; B: corte de rede real. Estado: classificação de falhas **[teste-declarado]** (`InstitutionTests.cs:253`); reconciliação de custo e `blocked` na missão **[lacuna]**.
- **MAI-R19** — Toda espera por decisão (aprovação, pedido de recurso, revisão) tem prazo, expira com estado visível e notifica quem decide; a missão correspondente fica `blocked` com a causa, não parada sem explicação. *Origem: F22, 01 §S4.3.* **Aceite:** A: aprovação pendente passa do prazo e a missão ganha `blocked(approval_expired)` visível sem alguém retomar manualmente. Estado: **[lacuna]**.
- **MAI-R20** — O uso de uma aprovação é atômico e de uso único mesmo sob concorrência. *Origem: F23, 01 §S7 (risco de corrida).* **Aceite:** A: duas execuções concorrentes com o mesmo `approval_id` produzem exatamente um efeito. Estado: **[hipótese]** **[não testado]**.
- **MAI-R21** — Estado, causa de bloqueio e limites reais são sempre legíveis ao dono e ao colaborador em linguagem natural, não só por cor, e com acessibilidade mínima verificável (alvo de toque, leitura por leitor de tela, escala de fonte, contraste). *Origem: 04 §5 e §6; P4; linguagem visual do Eco.* **Aceite:** A: toda causa de espera e falha tem texto mapeável (varredura de `wait_reason` e estados). Estado: texto de estados vazios **[main]**; descrições de acessibilidade quase ausentes (grep) **[lacuna]**; aparelho **[não testado]**, registrar limitação em `known_issues`.
- **MAI-R22** — Backup, restauração e migração são completos e honestos: backup agendado e fora da máquina, restauração guiada que reconcilia reservas, aprovações e execuções `interrupted`, e migração de identidade que mantém ou declara a sucessão da instância. *Origem: F20, F28, MAI-E07.* **Aceite:** B: restaurar em máquina nova e retomar uma missão. Estado: backup/restore **[teste-declarado]** (`ExecutionTests.cs:334`); o resto **[lacuna]**. Observação de uso pode ser registrada, mas não é bloqueante.
- **MAI-R23** — O primeiro uso parte de instância vazia, sem receita, explica os limites e a ausência de limite (sem conta de orçamento), e leva a pessoa ao primeiro resultado ou ao primeiro erro explicado sem ajuda externa. *Origem: 04 J1; Q9.* **Aceite:** A: instância vazia e aviso de orçamento; B/C conforme dependência de instalação ou assistência por IA. Estado: vazio **[teste-declarado]** (`InstitutionTests.cs:42`); guiado **[candidata]** (#1093); uso humano **[não testado]** e não bloqueante.
- **MAI-R24** — Cada execução declara quais das três condições de risco estão presentes (dados privados, conteúdo não confiável, canal de saída externo); a combinação das três exige corte de uma ou aprovação por hash. *Origem: pesquisa externa ([03 §3.2](03-Referencias-e-comunidades.md), Willison, **M**) e Q11.* **Aceite:** A: execução que combina as três é bloqueada ou exige aprovação; C: tentativa de exfiltração por conteúdo hostil numa missão real. Estado: injeção sem autoridade **[teste-declarado]** (`InstitutionTests.cs:132`); declaração e bloqueio da combinação **[lacuna]**. Hipótese de pesquisa, não decisão.
- **MAI-R57** — Mensagens Eco em Numa/Lunet podem convocar inteligência compartilhada sem Mai, organização ou agente pré-configurado; conversa, identidade de agente, missão Mai e autorização de recurso permanecem conceitos distintos. Mai pode receber contexto e missões apenas por referência/grant explícito e não é autoridade obrigatória das conversas nem execução de outros Products. *Origem:* direção aprovada em [#1095](https://github.com/AbnerCruz/Ecosystem/issues/1095#issuecomment-7445443416), MAI-E03/E05 e [17](../../eco/17-Contratos.md) ECO-X06..08 / ECO-DP-01..08. **Aceite:** A: uma conversa compartilha apenas IDs/referências e não amplia grants; B/C: fluxo de produto compartilhado só após contratos e prova dos consumidores; ausência de Mai preserva acesso standalone. Estado: **[lacuna]**, apenas documentado.
- **MAI-R58** — Uma missão autorizada pode combinar capabilities de autoria (projeto, código, assets, build, execução/teste e artefatos) com sessão gráfica real quando observar ou operar a interface for necessário, produzindo screenshots verificáveis vinculados ao estado/revisão da missão. *Origem:* MAI-E03, LUN-E06/E08 e complemento do proprietário [#1099](https://github.com/AbnerCruz/Ecosystem/issues/1099#issuecomment-7445218081); [17](../../eco/17-Contratos.md) ECO-X04/07 e ECO-DP-04/05. **Aceite:** B: sessão e worker declarados, captura real identificada por revisão/execução/tempo/hash; C: a própria Mai/inteligência autorizada constrói, inspeciona visualmente, corrige e entrega artefato Lunet com imagens em checkpoints sem intervenção de agente desenvolvedor. Sem sessão/modelo visual/capability, registrar bloqueio; nunca aceitar mockup como evidência. Estado: **[lacuna]**.

### 8.1 Requisitos novos e impacto nos anteriores

| Novo | Relaciona-se a | Observação |
|---|---|---|
| R16 | R11, R15 | revogação por humano depende de convite (R11); grant por recurso (R15) |
| R17 | R22 | disco e restauração |
| R18 | R03, R10, R12 | custo e retry |
| R19 | R07, R11 | pedidos e aprovadores delegáveis |
| R20 | R03 | duplicidade de efeito |
| R21 | R23, R10 | visibilidade do bloqueio |
| R22 | R02 | continuidade após migração |
| R23 | R01, R12 | primeiro uso e orçamento |
| R24 | R06, R14 | ferramentas e recursos externos |
| R57 | R14, R56 | mensagens, identidade, execução e autoridade Eco sem Mai obrigatório |
| R58 | R14, R54, R55 | capacidade Lunet mais sessão gráfica como composição autorizada verificável (PV-14) |

## 9. Cobertura de provas e pendências desta frente

- **Provado hoje apenas no nível A, com modelo roteirizado:** composição (R01), lease e fencing (R02, parcial), aprovação por hash, cascata de grants, orçamento de inferência, ferramentas criadas, memória com ACL, backup/restore.
- **Nunca observado:** IA real em qualquer ponto (C); kill real, systemd, ARM, VPS, Qnax (B); aparelho e pessoa (D).
- Segurança e privacidade, arquitetura/dados, matriz, roadmap e mandato estão nos documentos 06–09. Esta auditoria inicial se apoiou nos demais redatores; a revisão independente e a reconciliação transversal seguem sendo etapas documentais.
- **Pendente de G1:** baseline `dotnet test` com SHA; revisão independente (#1101) de 01 a 05; reconciliação com #1092 e #1093; handoff validado pelo check de consistência. Este documento não declara G1.
