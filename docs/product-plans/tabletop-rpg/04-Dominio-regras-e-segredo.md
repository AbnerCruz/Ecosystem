# 04 — Domínio, ruleset como dado, segredo e audiência, agentes

Tudo aqui é **PROPOSTA [candidata]** sobre o que está na main ([02](02-Auditoria-interna.md)), alinhada a [`16-Fantasy`](../../eco/16-Fantasy.md). Nomes ilustrativos; formato de wire não é fixado (17-Contratos: reconciliar antes de congelar).

## 1. Entidades e estado

| Entidade (16) | Na main | Proposta |
|---|---|---|
| Campaign (id, owner, members, ruleset revision, world revision, visibility) | `Campaign` sem owner/members/revisões de ruleset/mundo | adicionar owner/members (conta Eco, só no modo compartilhado), `RulesetRef(id, revision)`, `WorldRevision` |
| Ruleset | `IRuleSystem`/`ICombatRules` em C# | documento declarativo versionado (§3) |
| Actor/Character | `Character` com atributos `int` | atributos tipados (número, texto, lista, derivado), recursos, condições, controlador |
| Item (template/instance, ruleset version, provenance) | `itemKey` string | template e instância referenciando compêndio com proveniência |
| Scene (map, grid, tokens, visibility, fog, audio) | título/descrição | adicionar mapa/grid/tokens/fog em fatia R3 (ROADMAP RPG-030..033) |
| Session (campaign, participants, status, sequence) | no máx. 1 ativa, sem pausa | estados `planned/active/paused/ended`, sequência por sessão |
| ActionIntent (actor, command, targets, params, expected revision) | `GameIntent` sem revisão/idempotência | adicionar `intentId` (idempotency key) e `expectedRevision` |
| Resolution (event sequence, actual rolls, effects, next state, origin) | texto de evento + `ActionResolution` efêmero | entidade persistida com rolagens reais (fórmula, resultado, semente/fonte), efeitos aplicados, origem (humano/agente) |
| Handout (ref, grant, revision) | ausente | R3 |
| WorldFact (canonical, secret scope) | `WorldFact(Id, Statement)` global | adicionar `scope`/audiência (§4) |
| Knowledge (character, fact/belief, source, confidence) | `KnowledgeClaim` | manter; `Source` estruturado |
| Memory (subject, subjective content, provenance) | `MemoryEntry(Summary, RememberedAt)` | manter; acrescentar proveniência e persistência de memórias de agente |

**Verdade × conhecimento × memória** (RPG-I03/REQ-020..023): manter separação; nenhuma propagação implícita (já provado por teste **[teste-declarado]**).

## 2. Máquinas de estado e falhas

- **Sessão:** `planned → active → paused ⇄ active → ended`; no máximo uma `active` por campanha (main já impõe 1 ativa, `Campaign.cs:108-120`). Falha: iniciar sessão com outra ativa → erro; retomar após crash → estado do último save válido, combate transitório perdido hoje (§[02] 3.7; requisito FAN-R17 para persistir).
- **Intent:** `proposed → validated → resolved(persisted) → acked | rejected(reason)`; reenvio com mesmo `intentId` devolve a mesma `Resolution` (idempotência). Falhas: sem permissão, personagem não controlado, revisão obsoleta, regra rejeita, rolagem indisponível.
- **Proposta do Mestre IA:** `drafted → pending-approval → applied | rejected | stale` (a main já tem `stale` por revisão, `GameMasterProposals.cs`).
- **Ruleset:** `draft → validated → published(revision n) → deprecated`; campanha fixa `(id, revision)`; troca exige migração explícita com diagnóstico.
- **Convite:** `created → accepted | expired | revoked` (17-Contratos, Invitation); membership transacional.
- **Operação de sync:** `pending → sent → accepted | conflict | rejected` (17).
- **Falhas gerais:** nunca criar campanha vazia inventada (RPG-REQ-045, **[main]**); saída de modelo inválida não muta (**[teste-declarado]**); provedor sem crédito/rede: turno de agente pausa, estado preservado.

## 3. Ruleset como dado, com licença e proveniência (FAN-E01, FAN-E05)

**Problema (FATO):** hoje regras = código C# (`Rules.cs`); `"hp"/"strength"/"defense"` são convenções fixas ([02] 3.6). FAN-E01 exige criar regras próprias **sem programar obrigatoriamente**.

**Proposta H1 (hipótese, a provar):** núcleo **declarativo** + extensão **programável isolada e opcional**:
- **Manifesto** (por analogia ao `system.json` do Foundry dnd5e, [03](03-Pesquisa-externa-e-comunidades.md) §1): `id`, `title`, `version`, `schemaVersion`, `compatibility` (versão mínima do motor), referências aos recursos e direitos no contrato comum 17, lista de pacotes.
- **Tipos:** atributos (nome, tipo, limites, rótulo), recursos (current/max), condições (duração, efeitos), dados (fórmulas `NdM±k`, vantagem/desvantagem conforme o ruleset), **ações** (comando, alvos, custo, teste, efeitos), **efeitos** (alterar recurso/condição/inventário/tempo), **restrições** (pré-condições). Derivados declarados separados do dado base (lição Foundry).
- **Avaliação por interpretador do motor**, determinístico, sem E/S, limites de passos/profundidade/tempo; erros viram diagnóstico no editor, nunca exceção silenciosa.
- **Regras programáveis (extensão):** só se decididas (DP-FAN-05); isolamento, validação, versionamento e limites exigidos por 16; não podem ler segredos fora da visão que o motor passa.
- **Compatibilidade com o código atual:** `BasicD20` vira ruleset de referência *declarativo* (o código segue como oráculo de teste de equivalência). As chaves `hp/strength/defense` passam a ser parâmetros do ruleset (FAN-R12).
- **Editor visual** (ROADMAP RPG-035) é projeção do documento; fonte é o documento.

**Direitos/proveniência (REV-012):** identidade, concessão e metadados comuns de origem/direitos seguem o contrato Resource/Grant em `docs/eco/17-Contratos.md`, cuja consolidação está em andamento. Fantasy não congela uma lista de campos, vocabulário de licença ou formato `grantRef` próprio; a extensão de domínio mantém somente semântica específica de ruleset que não pertença ao contrato comum. Até o contrato identificar campos sem perda, preservar os metadados de origem tal como declarados e não reduzir sua classificação/restrição. Regras de produto:
- SRD/CC-BY: atribuição obrigatória e preservada em export; **não** assume share-alike.
- ORC/CC-BY/outros: guardar identificador e texto; **validar manualmente** na primeira inclusão (revisão humana ou parecer, DP-FAN-06); o app não "certifica" licença.
- Conteúdo comercial fora do SRD: **não distribuir**; o usuário pode importar o seu (local) com marca de origem "importado pelo usuário", nunca redistribuído por Fantasy.
- Derivado de Lunet (FAN-E05): só via grant do projeto autorizado; manter a referência ao `ResourceRef` e à revisão de origem e preservar os direitos/restrições declarados pelo contrato comum; derivação sem conversor fixo (LUN-E07); resultado é **adaptação por autoria**, validada pelo motor antes de uso.
- Item/ruleset sem licença conhecida: marcado "desconhecida", bloqueado de export público/compartilhamento (falha segura).

## 4. Segredo e audiência de eventos (FAN-E04, o ponto crítico)

**FATO reverificado:** (a) `GameEvent` é global e público (`Campaign.cs:5-10,35`); (b) o arquivo/export contém fatos secretos, conhecimento de todos e todos os eventos ([02] 3.9); (c) o prompt do GM contém fatos secretos ([02] 3.12); (d) `PlayerView` não expõe mundo (por isso o jogador também não vê cena/inventário). Nenhuma superfície além da projeção de conhecimento/memória tem barreira estrutural.

**Modelo proposto (H2):** todo dado de campanha tem **audiência**:
`Audience = Public | Group(set<ParticipantId>) | Character(CharacterId) | Private(ParticipantId) | GmOnly`.
- `WorldFact.audience` default `GmOnly`; só `RevealFactTo`/revelação cria `KnowledgeClaim` (audiência da personagem). Fato público é explícito.
- `GameEvent` ganha `audience` e `kind` tipado (enumeração) + `payload` estruturado; `Text` livre apenas como rótulo da própria audiência. Eventos de sistema (combate, inventário, recurso) têm audiência derivada da entidade (ex.: HP de aliado visível ao grupo conforme regra do ruleset).
- **Projeção única** `Project(campaign, viewer) → View` é o *único* caminho para qualquer saída por participante: UI do jogador, API remota, snapshot/delta, cache, busca, export de jogador e **contexto de agente de jogador**. O GM/Mestre tem a projeção `GmOnly ∪ ...`. O tipo `Campaign` completo deixa de ser exposto a camadas de apresentação (limite arquitetural testável por teste de arquitetura, NN-002/ARCH).
- Essa projeção também limita destinos fora de Fantasy: um grant à campanha ou ao agente não equivale a consentimento para enviar o conteúdo a outro produto, provedor de modelo, export, trace, log, busca ou notificação. Cada consumidor preserva a classificação/audiência e restrições até o destino; classe/destino/uso desconhecidos falham de modo fechado. Campos e vocabulário comuns são responsabilidade de 17-Contratos (em revisão), sem esquema alternativo Fantasy.
- A autorização de conversa/histórico, o grant de domínio sobre a referência/ação Fantasy e o consentimento/política de divulgação ao provedor são verificações distintas (17, bloco candidato de Mensagens Eco). Projeção `GmOnly` estritamente local/manual usa papel/sessão local e grant aplicável; autorização de conversa/histórico só é exigida se a projeção vier de Mensagens. Não requer conta/rede nem consentimento de provedor. Para despacho externo, consentimento explícito do destino/provedor é gate prévio; aviso aos participantes afetados e capacidade de registrar evidência obrigatória também são pré-condições quando exigidos. O recibo de envio é registrado depois se confirmado; falha/timeout não prova envio.
- **Matriz de superfícies** (cada linha exige teste de vazamento negativo, nível A, e prova B para as remotas):

| Superfície | Barreira proposta | Hoje |
|---|---|---|
| UI jogador | só `PlayerView` projetada (cena/inventário/eventos autorizados) | só conhecimento/memória |
| Log de eventos | filtro por audiência na projeção | global |
| Arquivo local da campanha | integral; arquivo local é do dono (mestre); cifrar em repouso opcional (DP-FAN-07) | integral |
| Export de mestre | integral, marcado "contém segredos" | integral sem marca |
| Export/snapshot de jogador | **projeção** do jogador, sem fatos `GmOnly` | **inexistente** |
| API remota/sync | servidor emite só projeção do destinatário (16: "projeção autorizada por participante") | inexistente |
| Cache local do cliente jogador | só projeção | n/a |
| Busca/índice | índice por audiência; nunca indexar `GmOnly` para jogadores | n/a |
| Prompt Player Agent | só visão da personagem (já) + cena/eventos **projetados** | só conhecimento/memória |
| Prompt Mestre IA | inclui `GmOnly` por necessidade; exigir consentimento e política de provedor (§5) | inclui, sem política |
| Telemetria/logs/recibos | sem conteúdo de prompt/segredo | #523 declara sem prompt |
| Backup | integral, local do mestre | integral |

- **Falha segura:** projeção não decide ⇒ nega. Dado sem audiência explícita ⇒ `GmOnly`.
- **Prova:** teste de propriedade/negativo: criar campanha com segredo marcado; percorrer cada superfície com visão de jogador; falhar se o sentinel aparecer (nível A); repetir contra processo servidor real (B). **Fuzz** de eventos com segredo em texto livre mostra por que `Text` livre é risco.

## 5. Player Agent (RPG-I02, I04, I05)

Estado: [02] 3.11. Proposta:
- **Visão do agente = projeção** (§4) da personagem: cena visível, eventos que a personagem percebeu, seus recursos/inventário, aliados presentes, conhecimento e memórias. Nunca `GmOnly`.
- **Ações iguais às do humano** (RPG-I04): falar, atacar, testar atributo, usar item, encerrar turno, passar — todas as intents do motor, validadas.
- **Memória:** o agente propõe memória; o motor grava como `MemoryEntry` com proveniência `agent:<id>`; sem promoção a fato.
- **Persistência do perfil** (persona/goals/relationships) na campanha com audiência `Private(participante)`; hoje transitório (RPG-011 "definição durável pendente").
- **Disparo:** apenas por eventos (RPG-I05); idempotência de turno por `(sessão, sequência, assento)` (compatível com #523 [candidata]).
- **Falhas:** saída inválida → `pass`/sem mutação e razão registrada (hoje "pass" e inválido são indistinguíveis); timeout/cancelamento sem estado parcial.

## 6. Mestre IA (RPG-REQ-011) e política de autonomia

- **Autoridade:** o Mestre IA **propõe**; o motor aplica. Rolagens/dano/cálculos nunca saem do texto do modelo.
- **Ferramentas propostas** (por classe de ação): `narrate`, `reveal_fact`, `request_roll`, `apply_effect` (via ação do ruleset), `change_scene`, `create_fact/npc/quest`, `advance_time`, `run_combat_step`. Cada ferramenta tem tipo, validação e permissão.
- **Política de aprovação (decisão pendente DP-FAN-04):** por padrão, narração e revelação exigem aprovação do host/mestre humano (comportamento atual); classes de baixo risco podem ser auto-aprovadas **por configuração do usuário**, nunca por padrão.
- **Memória longa e consistência:** resumo de sessão, recuperação por gatilho (lorebook-like) de fatos/NPCs/quests, e **verificador de consistência** antes de aplicar (lição das comunidades, [03] §3). A janela atual (16/16/12) é limite técnico, não de produto; limitadores devem ser o máximo possível e explicados (ADD-0033 para Urbe é análogo; aqui AGENTS §1.3).
- **Custo:** pay-as-you-go **sem teto financeiro obrigatório**; uso/custo visíveis; desconhecido ≠ grátis; aviso opcional escolhido pelo usuário, não bloqueio forçado (#523 [candidata] alinhada).
- **Privacidade:** ver §4 (prompt contém segredos por necessidade) e [05] §6.
- **Director/NPC:** auxiliares não autoritativos; estado persistido com audiência `GmOnly`.

## 7. Conversas, Mensagens Eco e agentes de domínio

**Direção aprovada pelo proprietário:** Fantasy deve interoperar com a superfície transversal de Mensagens Eco, mas conversa não se torna o log autoritativo do jogo. A conversa pertence à autoridade comum de Mensagens (17-Contratos e direção aprovada em #1095); campanha, ruleset, intents, rolagens, efeitos, fatos e resolução continuam sob autoridade do domínio Fantasy. Este dossiê não cria outro serviço, runtime, armazenamento de conversa ou identidade.

- Mensagens Eco podem reunir humanos, agentes e grupos, transportar contexto explícito e referenciar campanha/sessão por `ResourceRef`; o acesso exige identidade Eco e autorização específica do recurso/capability. SSO autentica; não concede membership, leitura de segredo, ferramenta, orçamento nem execução.
- A conversação pode iniciar/persistir uma missão de agente, mas status da missão, execução, custo e artefatos são provenientes de suas autoridades respectivas; a mensagem informa e referencia, não replica estado mutável. Histórico não cria uma segunda cópia divergente de conversa.
- **Fantasy continua jogável sem Mensagens, Hub ou Mai:** criação e jogo local/solo, regras, rolagens e saves essenciais sobrevivem sem rede e sem inteligência compartilhada. Sem conexão a Mensagens ou ao provedor, a sessão local não perde autoridade nem bloqueia o fluxo manual.
- **Papéis separados:** Mestre IA/NPC é agente de domínio com contexto e audiência definidos pelo motor Fantasy; um agente Eco/Mai é participante/operador de missão, com capability e grant próprios. Nenhum agente de Mensagens adquire autoridade de Mestre/NPC por ser membro da conversa. O motor Fantasy valida intents e alterações de jogo.
- Para um jogador, mensagem de sessão, notificação, prévia, busca, ferramenta, continuidade entre clientes e eventual saída para provedor usam projeção/autorização da mesma audiência definida em §4. A conversa não pode carregar texto ou anexo que revele segredo além da projeção do destinatário. Continuidade entre produtos preserva referências e controles concedidos; não amplia grants.
- Uso de inteligência em Fantasy segue política própria pay-as-you-go: modelo, consumo e custo (ou custo desconhecido) ficam transparentes quando disponíveis. Não há teto financeiro obrigatório inventado nesta missão; qualquer bloqueio operacional precisa decorrer de provedor indisponível ou autorização explícita, não de orçamento implícito ilimitado ou quota fixa presumida.

**Validação documental de composição:** (a) jogador continua uma conversa autorizada ao abrir Fantasy, recebe referência à campanha e solicita um encontro; Fantasy valida regra, visibilidade e custo, cria artefato de encontro real no domínio e o mostra na conversa; (b) mestre solicita em Mensagens uma verificação de proveniência de regra adaptada de projeto Lunet; o agente acessa somente capability e grant concedidos, devolve relatório com origem/direitos e Fantasy não publica/exporta até validar a política da campanha. Falha de grant, conexão, capability, provedor ou sincronização aparece como estado explícito; nenhuma resposta textual simula artefato ou resolução.

**Questões técnicas abertas:** transporte de Mensagens em sessão remota, armazenamento e política de retenção, protocolo de continuidade e identidade interoperável de agente precisam da consolidação de 17-Contratos e de ADR/gates aplicáveis. Não escolher runtime, banco, serviço, mecanismo de transporte ou migração aqui.
