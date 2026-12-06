# 02 — Auditoria interna (main `69838fc`)

Método: leitura direta do código, testes (estática, **nada executado**), SPEC/ROADMAP/AGENTS, workflows e API GET de PRs. Reaproveita [`fantasy-investigacao.md`](../../eco/investigacao-claude-1095/fantasy-investigacao.md) §3; pontos críticos reverificados estão marcados **reverificado**. Caminhos relativos a `apps/tabletop-rpg/`.

## 1. Inventário

- **[main]** 6 projetos `src/`: `TabletopRpg.Core`, `.Persistence`, `.ModelGateway`, `.PlayerAgent`, `.GameMaster`, `.Director`; testes em `tests/TabletopRpg.Core.Tests/*.cs` (10 arquivos). Contagem estática de `[Fact]/[Theory]` do insumo: 72 **[teste-declarado]**, não reexecutada por mim.
- **[main]** CI `.github/workflows/tabletop-rpg-ci.yml` roda só `dotnet test --project tests/TabletopRpg.Core.Tests` (ubuntu, .NET 10). Sem teste de arquitetura, mutação, Android ou consumidor externo **[lacuna]**.
- **[main]** `VERSION` 0.0.1; `ecosystem.json:138` registra o Product sem dependências (`"dependencies": []`) e sem capabilities.
- **[main]** Sem UI, sem rede, sem provedor de modelo real, sem conta.

## 2. Deriva de estado (FATO, reverificado)

`ROADMAP.md:20-23` marca RPG-010..013 como `[~]` ("em implementação… pendente integração e CI"), mas o código correspondente (`src/TabletopRpg.ModelGateway`, `.PlayerAgent`, `.GameMaster`, `.Director`) **está na main** e há testes e docs (`docs/model-gateway-r1.md`, `player-agent-r1.md`, `game-master-r1.md`, `director-r1.md`). Pelo insumo, os PRs #511/#517/#519 foram mergeados em 2026-10-11 e as Issues #504/#510/#516/#518 permanecem abertas. Contradiz ADR-0010/`state-drift.md` (tarefa `[~]` exige Issue aberta com `state:*`; concluída exige `[x]`, Issue fechada, handoff `done`). **Decisão pendente proposta DP-FAN-03** (não corrigida aqui).

## 3. Subsistemas

### 3.1 Identidade e participantes — `src/TabletopRpg.Core/Identity.cs`, `Participants.cs`
IDs tipados Guid (CampaignId, ParticipantId, CharacterId, FactId, SessionId; SceneId/QuestId/InventoryId em `WorldState.cs`). `Participant` = nome, controlador {Human, Agent}, papel {Player, GameMaster}, personagens controlados. **[main]** Testes: `Participant_cannot_act_for_a_character_it_does_not_control`, `Human_and_agent_intents_use_the_same_session_engine` **[teste-declarado]**. **[lacuna]** conta Eco, owner, members, papéis por campanha além de dois, convite, visibilidade; `Participant.Name` é texto, não identidade (NN-019 exige IDs estáveis; os Guids existem, a identidade de conta não).

### 3.2 Campanha, sessão, eventos — `Campaign.cs`, `CampaignState.cs`
`Campaign` é agregado mutável; relógio lógico a cada evento. No máximo uma sessão ativa. `GameEvent(Sequence, Kind, ParticipantId?, CharacterId?, Text)` (`Campaign.cs:5-10`) com `Kind` e `Text` strings livres. **Reverificado:** `Campaign.Events` é **público e global** (`Campaign.cs:35`), `RecordEvent` grava em lista única (`Campaign.cs:169-176`) sem campo de audiência. Consequência (INFERÊNCIA firme): qualquer consumidor do objeto `Campaign` (UI, log, busca, export) vê todos os eventos; um eventual evento de texto que contenha segredo é imediatamente global. Hoje os eventos gravados são: fala, `gm-narration`, cena/quest/inventário/condição/recurso/combate (IDs e chaves, não segredos) — por desenho o texto ainda é livre.

### 3.3 Verdade × conhecimento × memória — `Perspective.cs`, `Campaign.cs:63-106`
`WorldFact(FactId, Statement)` global (`Perspective.cs:3`); `KnowledgeClaim` e `MemoryEntry` por personagem. `RevealFactTo` exige ação explícita e **não gera evento** (verificado em `Campaign.cs:73-85`); crença sem fato é permitida. Testes: `World_fact_does_not_become_character_knowledge_until_revealed`, `Knowledge_does_not_leak_between_characters`, `Player_view_has_no_world_state_surface` **[teste-declarado]**. **[lacuna]** `WorldFact` não tem escopo/audiência (todo fato é implicitamente do GM), sem fatos públicos, sem proveniência estruturada (`Source` string), sem revogação.

### 3.4 Projeção para jogador — `Perspective.cs:34-46`, `Campaign.cs:143-167` (reverificado)
`PlayerView` = (CampaignId, ParticipantId, nome, Role, `Characters`); `CharacterView` = (id, nome, atributos, Knowledge, Memories). **Não contém** cena atual, eventos, inventário, recursos/HP, condições, quests nem outros personagens. FATO: o jogador (e o Player Agent) não tem projeção autorizada do mundo visível. INFERÊNCIA: um cliente de UI hoje precisaria ler `Campaign.Events`/estado diretamente, contornando a barreira — a barreira de segredo existe só para conhecimento/memória e para os dois adaptadores de agente. `docs/eco/16` exige "projeção autorizada por participante".

### 3.5 Motor de ação — `Intents.cs`, `SessionEngine.cs`
`GameIntent {Speak, SkillCheck, Attack, EndCombatTurn}`; valida participante, personagem e controle antes de despachar. `SkillCheck` usa `IRuleSystem` + `IDiceRoller`; evento com texto fixo de d20. **[lacuna]** intent sem idempotency key nem revisão esperada (a proposta do GM carrega `GameMasterRevision`, o intent humano não); rolagem não é entidade (só `int`, sem fórmula/semente); dificuldade vem do chamador (o Player Agent só fala/encerra).

### 3.6 Regras — `Rules.cs`, `CombatEncounter.cs`
`IRuleSystem` e `ICombatRules` com implementação de referência BasicD20. **Reverificado:** o combate acopla chaves fixas `"hp"` (`CombatEncounter.cs:92,167`) e `"strength"`/`"defense"` (`:197-199`); RNG é `Random.Shared` (`Rules.cs:11`), não criptográfico (aceitável solo; avaliar em multiplayer). Teste: `Ruleset_is_interchangeable_and_cannot_inject_damage_as_user_input` **[teste-declarado]**. **[lacuna]** não existe Ruleset como dado (id/schema/versão/atributos/ações/efeitos/restrições), nem revisão de ruleset, nem homebrew sem compilar C# (FAN-E01).

### 3.7 Combate — `CombatEncounter.cs`
2..32 combatentes, ordem dada pelo host, turno, rodada, lock + `_version` contra reentrância, dano limitado, fim por último vivo. Cursor/ordem/rodada não persistidos (`docs/combat-r0.md`; teste `Combat_persists_hp_and_event_history_but_not_transient_turn_cursor`). **[lacuna]** iniciativa, ações/reações, condições mecânicas, alvos múltiplos, área, posição/grid, cura; retomar campanha em combate perde o encontro.

### 3.8 Mundo — `WorldState.cs`
Cenas (título/descrição), quests (Open/Completed/Failed), inventário (owner, itemKey, quantidade), condições com expiração, recursos current/max, avanço de tempo ficcional; chaves slug; limite 4096/coleção; 8 testes **[teste-declarado]**. **[lacuna]** Item sem template/instância/proveniência; cena sem mapa/grid/tokens/fog; sem handout; nenhuma entrada tem flag de visibilidade (INFERÊNCIA: vazariam se uma projeção futura as copiasse).

### 3.9 Persistência — `src/TabletopRpg.Persistence/CampaignCodec.cs`, `CampaignDocument.cs`, `FileCampaignStore.cs`; `docs/persistence-v1.md`, `persistence-v2.md`
Envelope `{Format, SchemaVersion 2, SavedAtUtc, PayloadSha256, Payload}`; v1 lido; save atômico tmp + Move; backup do último primário válido; recuperação com reparo; erro explícito se ambos inválidos; recusa de schema futuro, checksum divergente, duplicata/ref pendente. Testes: PersistenceFormat (6), Recovery (3), RoundTrip (3) **[teste-declarado]**. **Reverificado (crítico para FAN-E04/E06):** o `CampaignCodec` serializa `state.WorldFacts` (`CampaignCodec.cs:158`), o conhecimento de **todas** as personagens (`:163-165`) e **todos** os eventos (`:172`) no mesmo payload; `ExportAsync`/`ImportAsync` (`CampaignCodec.cs:115,128`; `FileCampaignStore.cs:86-97`) usam o mesmo formato. Não há export "por papel/participante", nem cifragem; checksum não é autenticação (admitido na doc). Logo, exportar uma campanha entrega ao jogador os segredos do mestre: **FAN-E04 e FAN-E06 não são atendidos** por arquivo/export. `RPG-REQ-048` (sem credenciais no arquivo) é satisfeito: o arquivo não contém segredos de provedor (settings são separados, ver 3.10).

### 3.10 Model Gateway — `src/TabletopRpg.ModelGateway/*.cs`
`IModelGateway.GenerateAsync(ModelTurnRequest)` sem rede/SDK; limites de mensagens; `ModelGatewaySettings` (`ModelGatewaySettings.cs:7-46`): HTTPS ou loopback HTTP, credencial **por nome de variável de ambiente**, nunca o valor; 7 testes **[teste-declarado]**. **[lacuna]** nenhum provedor concreto; variável de ambiente é inadequada em Android (INFERÊNCIA; AGENTS §1.3 pede segredos nativos); sem streaming, uso/custo (só em #523 [candidata]) nem registro de modelo; sem ligação com a IA unificada do Ecosystem (ADR-0033: só por contrato).

### 3.11 Player Agent — `src/TabletopRpg.PlayerAgent/PlayerAgentDecisionSource.cs`, `PlayerIntentDecoder.cs`
Gatilhos permitidos: turn-started/addressed/scene-changed/consequence (`:24-30`). **Reverificado (contexto ao provedor, `:64-93`):** `trigger` (≤2000 chars), nome/atributos da personagem, persona/goals/relationships (perfil transitório), últimos 16 `knowledge` e 16 `memories` **da própria personagem**. Sem WorldState, sem PlayerView inteiro, sem outros personagens. Isto **respeita RPG-I02**. Saída JSON estrita {speak|end_turn|pass}. 9 testes **[teste-declarado]**. **[lacuna]:** não vê cena, eventos recentes, HP, inventário, aliados; não pode atacar/testar atributo/usar item; não escreve memória. INFERÊNCIA: o Gate G-R1 (sessão solo completa) não é viável só com isto.

### 3.12 Mestre IA — `src/TabletopRpg.GameMaster/*.cs`, `Core/GameMasterView.cs`
`GameMasterView` (fatos, cenas, missões, personagens, 24 eventos, revisão composta; `GameMasterView.cs:54`) e propostas tipadas `narrate` (≤1800) e `reveal_fact`, com aprovação separada (`GameMasterProposals.cs:91 ApplyApproved`) sobre revisão atual. **Reverificado (prompt ao provedor, `GameMasterAgent.cs:63-74`):** o payload serializado inclui `worldFacts` (até 16, `statement` ≤512), `scenes`, `quests`, `characters` (id+nome), `recentEvents` (12). **O Mestre IA envia fatos secretos do mundo ao provedor por desenho** (o teste `Gm_receives_private_world_truth_without_leaking_it_into_player_view` afirma que o prompt **contém** o segredo e que a `PlayerView` e os eventos **não** o contêm) **[teste-declarado]**. Isso é coerente com RPG-I02 (a regra é sobre o Player Agent), mas tem implicação de privacidade e de política (consentimento, provedor local vs nuvem), a tratar como requisito (FAN-R25). **Reverificado:** `PublishGameMasterNarration` grava `gm-narration` como evento **global** (`GameMasterView.cs:69`); proteção contra a narração vazar segredo é a aprovação humana/host da proposta, não estrutural. **[lacuna]** GM só narra/revela (sem rolagem, dano, cena, NPC, quest, tempo, combate); memória curta (16/16/12).

### 3.13 Director — `src/TabletopRpg.Director/*.cs`
Threads {Threat, Clue, Promise}, pressão, cues privadas determinísticas por eventos; não muta campanha; máx 32 threads; 8 testes **[teste-declarado]**. `DirectorModels.cs:22` documenta que a premissa "pode conter segredos e nunca deve ir à PlayerView". **[lacuna]** estado transitório; sem consumidor integrado ao prompt do GM (INFERÊNCIA); heurística por `Kind` em string (frágil).

### 3.14 Documentos locais e contradições
- `AGENTS.md:25` **RPG-I07** "O MVP não cria rede, conta ou servidor" × `16-Fantasy` FAN-E02 (mestre + 2 jogadores, conta Eco, convite, reconexão) → **DP-FAN-01**.
- RPG-I10 "sem conta obrigatória" × FAN-E02: compatível se solo permanece sem conta e conta só para compartilhado (PROPOSTA em DP-FAN-01).
- SPEC §1 trata Mestre IA como "futuramente" e SPEC §3 coloca Mestre IA no MVP: tensão interna; ROADMAP R1 já implementa adaptadores (ver §2).
- SPEC/ROADMAP usam "Tabletop RPG"; ADD-0038 define Fantasy: mapeamento de identidade pública, IDs preservados (sem decisão pendente além da atualização de rótulos de documentos).

## 4. PRs draft (somente registro; não interferir) — todos [candidata]

API GET em 05/12/2026: #521, #523, #526, #528 `open`, `draft`, `mergeable_state: clean`; #521 base `main`, os demais empilhados (#528→#526→#523→#521→main). Conteúdo conforme o insumo (arquivos/linhas citados lá):

| PR | Conteúdo | Observação deste dossiê |
|---|---|---|
| #521 RPG-014 NPC runtime | `src/TabletopRpg.Npc`; NPC = CharacterId + cena + GM controlador; reações determinísticas privadas; fala só via SpeakIntent | estado NPC transitório; janela de 24 eventos do GM gera erro em lacuna |
| #523 RPG-015 Orquestração | `RpgEventOrchestrator`, `ModelUsageJournal`, dedup por evento/assento, retry ≤1 só em falha transitória sem custo; custo/tokens desconhecidos nunca presumidos grátis; **sem quota financeira** | consistente com "pay-as-you-go sem teto obrigatório" (AGENTS §1.3); não integra com ledger do Ecosystem AI (declarado) |
| #526 RPG-016 QuickStart | 3 temas, campanha v2 jogável, 1 fato secreto só do GM, pista como crença | perfis IA/NPC/Director transitórios: "requer bootstrap do Host após importação, não resolvido" |
| #528 RPG-020/021 Android preview | Android nativo net10.0-android, **workflow `.github/workflows/tabletop-rpg-android-preview.yml`** (zona sensível de governança) e **prerelease com APK Debug** de assinatura efêmera; sem IA/rede | **Risco registrado:** (a) alteração de workflow exige o tratamento de governança (ADD-0034: governança/workflows são classe reservada; ADD-0035-automacao-plena-sem-validacao-no-aparelho.md: workflows integram só pelo portão oficial); (b) AGENTS §7 diz "publicação com chave de teste continua proibida" — um APK Debug com assinatura efêmera merece checagem do coordenador. **Não afirmo violação**; não li o workflow nesta missão além do insumo. Reinstalação apaga dados (diz o PR). Sem DEVICE; sem teste de UI. |

Efeito de cadeia (INFERÊNCIA): este dossiê parte da `main` e **não** assume NPC/orquestração/quickstart/Android como existentes. O desenho de [04](04-Dominio-regras-e-segredo.md)/[05](05-Arquitetura-dados-integracoes-e-seguranca.md) é compatível com adotá-los depois, desde que passem pelos requisitos FAN-R (principalmente audiência de eventos e persistência de estado de IA).

## 5. Matriz FAN-E01..E08 hoje (main)

| Aceite | Estado hoje | Evidência |
|---|---|---|
| FAN-E01 regras próprias sem programar | ausente | §3.6 |
| FAN-E02 mestre + 2 jogadores, conta Eco, reconexão | ausente | §3.1, §3.5 (sem identidade, rede, idempotência) |
| FAN-E03 solo persistente, agentes/humanos, regras reais | parcial | núcleo + persistência existem; IA sem provedor; estado de IA transitório; Player Agent pobre |
| FAN-E04 segredo não vaza em nenhuma superfície | parcial | barreira por tipo em PlayerView/GameMasterView; **não coberto:** arquivo/export (§3.9), eventos globais (§3.2), UI, cache/busca, prompt do GM (§3.12) |
| FAN-E05 derivar regras de projeto Lunet | ausente | sem capability/contrato; NN-002 |
| FAN-E06 export/import/restore versionados | parcial | codec versionado + backup; sem export por papel nem mídia |
| FAN-E07 registro/distribuição Eco/capabilities | ausente | `ecosystem.json` registra Product, sem capabilities |
| FAN-E08 UX mobile acessível/performática | ausente na main | só preview em #528 [candidata], sem DEVICE |
