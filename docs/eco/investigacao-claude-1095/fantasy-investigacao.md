Modelo: Sonnet 5.5 (ID claude-sonnet-5-5, informado no prompt de sistema). Esforço: não verificável pelo agente.

# Fantasy (apps/tabletop-rpg) — investigação read-only, Issue #1100 / missão #1095

Base: main 69838fca778c9f46d09de7b7577e37d4a96384b8. Nada foi editado, commitado ou comentado. Testes NÃO foram executados (rodar dotnet criaria bin/obj no repo). "72 testes" é contagem estática de [Fact]/[Theory] em tests/TabletopRpg.Core.Tests/*.cs (CoreDomain 10, Combat 10, PlayerAgent 9, Director 8, GameMaster 8, WorldState 8, ModelGateway 7, PersistenceFormat 6, Recovery 3, RoundTrip 3).

Legenda: OBSERVADO = visto no código/doc desta main; PROVADO-POR-TESTE = existe teste cujo nome/corpo cobre, não executado por mim; DOCUMENTADO = só texto; INFERÊNCIA = minha dedução.

## 0. Leituras e precedência
Lidos: AGENTS.md (raiz e do Product), docs/eco/README, 16, 17, 18, ADD-0038, protocolo §10, índice do dossiê Numa, AGENTS §1.3, decisions.json (DEC de criação, ADR-0022), SPEC/ROADMAP/README/docs do Product. docs/eco/16-Fantasy.md declara que o SPEC anterior "fornece precedentes, não prova de multiplayer nem especificação definitiva". AGENTS §1.3 / PR #523: RPG pay-as-you-go sem teto financeiro obrigatório (preservar).

## 1. Estado real do Product na main
Projetos em src: Core, Persistence, ModelGateway, PlayerAgent, GameMaster, Director (6). CI tabletop-rpg-ci.yml roda só `dotnet test --project tests/TabletopRpg.Core.Tests` (ubuntu, sem Android, sem mutação/arquitetura específica do Product). VERSION 0.0.1. ecosystem.json:138 registra "tabletop-rpg".
Deriva de estado (OBSERVADO): ROADMAP.md marca RPG-010..013 como [~] com texto "em implementação/PR pendente", mas os PRs #511, #517, #519 foram mergeados (2026-10-11) e o código está na main; Issues #504, #510, #516, #518 seguem abertas; handoffs HO-20261011-* existem. (ADR-0010/state-drift exige reconciliação; não é minha tarefa corrigir.)

## 2. PRs draft (registro read-only; sem interferir)
Todos draft, empilhados, de 2026-10-11; só #521 tem base `main` (base_sha 3b9acc5a, antiga; main atual 69838fca). #521 updated 2026-10-24; os demais 2026-10-16.
| PR | Head → base | Arquivos | Conteúdo (OBSERVADO via API) | Observações |
|---|---|---|---|---|
| #521 RPG-014 NPC runtime (Issue #520) | feat/tabletop-rpg-rpg014-npc-runtime → main; head 6aa5da74 | 9 (+793/-1): src/TabletopRpg.Npc (NpcModels.cs, NpcRuntime.cs), NpcRuntimeTests.cs (265 l.), docs/npc-runtime-r1.md, handoff | NPC = CharacterId existente + cena + GM controlador; reações determinísticas privadas; fala só via ApplyApproved→SpeakIntent no SessionEngine; estado transitório (sem schema) | mergeable_state "unknown". Exige replay por sequência; janela de 24 eventos do GameMasterView → gap gera erro (doc). Não persiste perfil/estado do NPC. |
| #523 RPG-015 Orquestração (Issue #522) | …rpg015-orchestration → …rpg014; head 4d604d0a | 10 (+1005/-2): TabletopRpg.Orchestration (RpgEventOrchestrator 227 l., ModelUsageJournal 74 l.), ModelGateway.cs +26 (ModelTurnUsage), RpgEventOrchestratorTests 388 l., docs/orchestration-r1.md | Dedup por evento/assento, exclusão de wake concorrente, retry de no máx. 1 só se NoChargeTransientModelException; custo/tokens desconhecidos nunca presumidos grátis; receipts sem prompt/segredo; sem quota financeira | Alinha com "pay-as-you-go sem teto". Não integra com ledger do Ecosystem AI (declarado). Cursor de eventos não persistido. |
| #526 RPG-016 QuickStart (Issue #525) | …rpg016-quickstart → …rpg015; head f817707e | 9 (+697/-1): TabletopRpg.QuickStart (Factory 168 l., Models 47 l.), QuickStartTests 213 l., docs/quick-start-r1.md | 3 temas (Fantasy/Mystery/Frontier), campanha v2 jogável: humano + companheiro IA + Mestre IA + NPC, 1 fato secreto só do GM, pista como crença do jogador | Perfis IA/NPC/Director transitórios: "requerem bootstrap do Host após importação, ainda não resolvido" (PR). Nome do tema "Fantasy" é gênero, não o produto. |
| #528 RPG-020/021 Android preview (Issue #527) | …rpg020-android-preview → …rpg016; head d9e6fe38 | 7 (+720/-2): .github/workflows/tabletop-rpg-android-preview.yml (117 l.), src/TabletopRpg.Android (MainActivity 326 l., csproj), docs/android-preview-r2.md, README/ROADMAP, handoff | net10.0-android nativo, sem WebView, appId app.tabletoprpg.preview, home+3 criações, fala + 2 rolagens d20, save/reopen em FileCampaignStore, sidecar .ui.json; sem IA/rede | Toca .github/workflows (zona sensível) e publica prerelease com APK Debug de assinatura efêmera (reinstalação apaga dados — dito no PR). INFERÊNCIA: tensão com AGENTS §7 ("publicação com chave de teste continua proibida") merece checagem do coordenador; não afirmo violação. Nenhum DEVICE feito. Sem testes de UI. |
Efeito de cadeia (INFERÊNCIA): #528→#526→#523→#521→main; reescrever o dossiê Fantasy sobre a main NÃO pode assumir NPC/orquestração/quickstart/Android como existentes. Nenhum desses PRs tem CI verde registrado por mim (não consultei checks).

## 3. Auditoria por subsistema (main)

### 3.1 Identidade e participantes — Core/Identity.cs, Participants.cs
OBSERVADO: IDs Guid tipados (CampaignId, ParticipantId, CharacterId, FactId, SessionId; SceneId/QuestId/InventoryId em WorldState.cs:5-16). Participant = (Id, Name, Controller{Human,Agent}, Role{Player,GameMaster}, personagens controlados) em Participants.cs:8-86; Character = nome + atributos int (case-insensitive) Participants.cs:17-55.
Testes: Participant_cannot_act_for_a_character_it_does_not_control; Human_and_agent_intents_use_the_same_session_engine.
Só especificado/ausente vs 16-Fantasy: sem conta Eco, owner, members, papéis por campanha além de Player/GM, convite/membership, visibilidade; Participant.Name é texto, não identidade. Atributos só inteiros (sem tipos, derivados, texto, listas).

### 3.2 Campanha, sessão, eventos — Core/Campaign.cs, CampaignState.cs
OBSERVADO: Campaign (200 l.) é agregado mutável único; Clock lógico incrementa a cada evento/aprendizado (Campaign.cs:188). Sessões com no máx. 1 ativa (Campaign.cs:108-120), sem pausa/retomada explícita (só encerrar). GameEvent(Sequence, Kind, ParticipantId?, CharacterId?, Text) — Kind e Text strings livres (Campaign.cs:5-10). Todos os eventos são globais: não há campo de visibilidade/destinatário.
Testes: CoreDomainTests, PersistenceRoundTrip.
Contradições/lacunas vs 16: sem `ruleset revision`, `world revision`, `visibility`, `sequence` por sessão; sem ActionIntent com `expected revision` (o intent não carrega revisão; só a proposta do GM carrega GameMasterRevision); Resolution não é entidade (só ActionResolution devolvido e texto de evento); eventos em texto livre não são projetáveis por participante sem reparsing (INFERÊNCIA de risco para FAN-E04).

### 3.3 Verdade × conhecimento × memória — Core/Perspective.cs, Campaign.cs:63-106
OBSERVADO: WorldFact(Id, Statement) global; KnowledgeClaim(FactId?, Statement, Source, Confidence 0–1, LearnedAt) e MemoryEntry por personagem; RevealFactTo exige ação explícita (Campaign.cs:73-85); crença sem fato (AddBelief) permitida. Nenhuma propagação implícita.
Testes: World_fact_does_not_become_character_knowledge_until_revealed, Knowledge_does_not_leak_between_characters, Player_view_has_no_world_state_surface, Subjective_memory_is_not_promoted…. Esta é a parte mais bem provada e coincide com 16-Fantasy ("verdade, conhecimento e memória separados").
Lacunas: WorldFact não tem "secret scope" (todo fato é implicitamente do GM); sem fatos "públicos"; sem fonte/proveniência estruturada (Source é string); sem revogação/esquecimento; Knowledge/Memory limitados a "últimas 16" só na projeção do prompt (PlayerAgentDecisionSource.cs:81-91).

### 3.4 Projeção para jogador — Core/Perspective.cs:36-46, Campaign.cs:143-167
OBSERVADO: PlayerView = personagens controlados com atributos, Knowledge, Memories. NÃO contém: cena atual, eventos/log público, inventário, recursos (HP), condições, missões, outros personagens. INFERÊNCIA/lacuna crítica: o jogador (e o Player Agent) não tem projeção autorizada do mundo visível; o app Android (#528) hoje precisa ler Campaign.Events/estado diretamente (a verificar no PR; não li MainActivity integralmente), o que contorna a barreira de projeção. Contradiz 16 ("projeção autorizada por participante") — só existe para conhecimento/memória.
Também: narração do GM é gravada como evento global "gm-narration" (GameMasterView.cs:69) sem destinatário; não há canal privado (sussurro) nem fog.

### 3.5 Motor de ação — Core/Intents.cs, SessionEngine.cs
OBSERVADO: GameIntent{Speak, SkillCheck, Attack, EndCombatTurn}; Execute valida participante, personagem, controle (SessionEngine.cs:~25-40) e despacha. SkillCheck: dado via IRuleSystem+IDiceRoller, evento com texto fixo "d20 …" (SessionEngine.cs:~66-72) — acoplamento de texto ao d20 apesar de RPG-I06; DifficultY é fornecida pelo chamador do intent (humano/host; o Player Agent não pode emitir skill check).
Testes: Skill_check_is_resolved_by_rules_and_dice_not_by_the_caller, Human_and_agent_… . 
Lacunas: sem idempotency key / ACK / revisão esperada nos intents (exigidos por 16 e 17 para sessão remota); sem rolagem auditável como entidade (semente, fórmula, resultado) — IDiceRoller devolve só int; sem reprodutibilidade/semente; sem testes de dado viciado/estatística (RNG = Random.Shared em SystemRandomSource, Rules.cs:11-13, não criptográfico — aceitável solo, a avaliar em multiplayer).

### 3.6 Regras — Core/Rules.cs, CombatEncounter.cs:176-202
OBSERVADO: IRuleSystem (1 método: skill check) e ICombatRules (1 método: attack) com implementações BasicD20 de referência. Regra é código C# confiável; chave de ataque slug; "strength"/"defense"/"hp" são chaves hard-coded no BasicD20 e no CombatEncounter (CombatEncounter.cs:164-169 usa recurso "hp" fixo — acoplamento de domínio a uma convenção).
Teste: Ruleset_is_interchangeable_and_cannot_inject_damage_as_user_input.
vs 16/FAN-E01: NÃO existe Ruleset como dado (id/schema/versão/atributos/ações/efeitos/restrições), nem ruleset revision, nem homebrew sem programar, nem regras programáveis isoladas. ROADMAP RPG-035/040 são [ ] futuros. A extensibilidade hoje exige compilar C#.

### 3.7 Combate — Core/CombatEncounter.cs
OBSERVADO: 2..32 combatentes, ordem dada pelo host (sem iniciativa), turno, ação gasta, rodada, lock + _version contra reentrância (linhas 52,84), dano clampado, fim por último vivo. Cursor/ordem/round NÃO persistidos (docs/combat-r0.md; teste Combat_persists_hp_and_event_history_but_not_transient_turn_cursor). Provado: Concurrent_attacks_cannot_spend_the_same_turn_twice; Reentrant_rule_callback…; Lethal_damage_is_clamped….
Lacunas: sem iniciativa, ações/reações, condições mecânicas, alvo múltiplo, área, posição/grid/distância, cura, morte/desmaio; retomada de campanha em combate perde o encontro.

### 3.8 Mundo (cena, quest, inventário, condições, recursos, relógio ficcional) — Core/WorldState.cs
OBSERVADO: 4096 entradas máx. por coleção; chaves slug [a-z0-9_-]; cena com título/descrição (sem mapa); quest Open/Completed/Failed; inventário (owner, itemKey, quantidade ≤1e6); condições com expiração por minuto ficcional; recursos current/max; AdvanceTime 1..525600. Testes: WorldStateTests (8).
vs 16: Item "template/instance, ruleset version, provenance" ausente (itemKey é string solta); Scene sem mapa/grid/tokens/fog/áudio; sem Handout/grant; sem Actor tipado separado de Character (inventário/conhecimento ok, "typed attributes" não); sem visibilidade por entrada; Quest/Scene/Inventory não possuem flag secreto — vazariam se qualquer projeção futura os copiasse (INFERÊNCIA).

### 3.9 Persistência — Persistence/CampaignCodec.cs (388 l.), CampaignDocument.cs, FileCampaignStore.cs; docs/persistence-v1/v2.md
OBSERVADO: envelope {Format "tabletop-rpg-campaign", SchemaVersion 2, SavedAtUtc, PayloadSha256, Payload}; v1 lido e convertido em memória; save atômico tmp+WriteThrough+Move (FileCampaignStore.cs:192-232), backup do último primário válido, recuperação do backup com reparo, erro explícito se ambos inválidos; semáforo por diretório. Recusa schema futuro, checksum divergente, duplicatas/dangling. Provado: PersistenceFormatTests, RecoveryTests (corrompido→backup; ambos inválidos→erro; instâncias concorrentes).
Lacunas/riscos: (a) o MESMO arquivo e o export contêm WorldFacts secretos e conhecimento de todos — não há export "por participante" nem criptografia (doc admite: checksum não é autenticação) → FAN-E04/E06 não atendidos; (b) um só arquivo por campanha, sem log append-only/delta; (c) sem sync/ACK/versão por operação (17); (d) estado de IA (perfis, NPC, Director, cursor de eventos) não persistido (confirmado por README/docs e PR #526/#521); (e) sem migração v2→v3 testada porque não há v3; (f) sem blobs/mídia.

### 3.10 Model Gateway — ModelGateway/*.cs
OBSERVADO: IModelGateway.GenerateAsync(ModelTurnRequest) sem rede/SDK; limites 64 mensagens/16k/mensagem/64k total (ModelGateway.cs:26-38); Settings com HTTPS ou loopback HTTP, credencial por NOME de variável de ambiente (ModelGatewaySettings.cs:93-148). Provado (ModelGatewayTests 7).
Lacunas: nenhuma implementação de provedor; credencial por variável de ambiente é inadequada para Android (INFERÊNCIA; AGENTS §1.3 cita "segredos nativos"); sem streaming, sem uso/custo (só em #523), sem escolha/registro de modelo (agnosticismo declarado), sem relação ainda com o ledger/registry do Ecosystem AI (por ADR-0033: só por contrato, sem dependência direta). Texto enviado ao provedor inclui, no caso do GM, fatos secretos (por desenho) — implicação de privacidade/consentimento a registrar (ver 4).

### 3.11 Player Agent — PlayerAgent/*.cs
OBSERVADO: wake kinds permitidos turn-started/addressed/scene-changed/consequence (PlayerAgentDecisionSource.cs:24-30); contexto = gatilho + personagem + persona/goals/relationships (perfil transitório) + últimos 16 knowledge/memories (linhas 64-93); JSON estrito {speak|end_turn|pass} (PlayerIntentDecoder.cs). Identidade vem do runtime. Provado (PlayerAgentTests 9: wake explícito, perspectiva só do personagem alvo, saída inválida não muta, cancelamento).
Lacunas: o agente NÃO vê cena, eventos recentes, HP, inventário, aliados presentes — só o que está em Knowledge/Memories + detail do gatilho (≤2000 chars); não pode atacar/testar atributo/usar item (só falar e encerrar turno); não escreve memória nem aprende (nada atualiza Memory após eventos). Resultado: um companheiro com "visão" muito pobre — INFERÊNCIA: jogar uma sessão solo completa (Gate G-R1) não é viável só com isto.

### 3.12 Mestre IA — GameMaster/*.cs; Core/GameMasterView.cs
OBSERVADO: GameMasterView (fatos, cenas, missões, personagens, 24 eventos recentes, revisão composta Clock+contagens) GameMasterView.cs:20-55; propostas narrate (≤1800) e reveal_fact; aprovação separada por ApprovedGameMasterTools.ApplyApproved com revisão atual (GameMasterProposals.cs:~80-109). Provado (GameMasterAgentTests 8: segredo não vaza para PlayerView, narração só como rascunho, revelação com 1 alvo, proposta obsoleta falha).
Lacunas: GM só narra/revela — não pode pedir rolagem, aplicar dano, mover cena, criar fato/NPC/quest, avançar tempo, conduzir combate; exige humano/host aprovar cada proposta → não é "Mestre IA que conduz" sem fricção (decisão de produto pendente: política de auto-aprovação por classe de ação). GM vê só 16 fatos/16 cenas/12 eventos no prompt (GameMasterAgent.cs:63-74) → sem memória longa/resumo/RAG. "pass" e inválidos → null (indistinguíveis).

### 3.13 Director — Director/*.cs (175+47 l.)
OBSERVADO: DirectorThread{Threat,Clue,Promise}, pressão, cues privadas determinísticas disparadas por eventos; não muta campanha; máx 32 threads. Provado (DirectorRuntimeTests 8). Lacunas: estado transitório, sem persistência; sem consumidor integrado ao prompt do GM (INFERÊNCIA — não vi ligação em GameMasterAgent); cobre "tensão" por heurística de Kind de evento (strings) → frágil a mudança de eventos.

### 3.14 Documentos locais
SPEC.md define RPG-REQ-001..052, MVP solo e não-objetivos; ROADMAP R0–R5 (RPG-001..054); AGENTS local RPG-I01..I10. Contradições com 16-Fantasy: (i) AGENTS local RPG-I07 "MVP não cria rede, conta ou servidor" × 16 exige conta Eco e sessão remota (FAN-E02) → precisa de reconciliação por decisão, não por agente; (ii) SPEC §1 diz "mestre futuramente" IA; 16 trata Mestre humano/IA simétricos; (iii) SPEC/ROADMAP têm nome "Tabletop RPG", ADD-0038 nomeia Fantasy (mapeamento de identidade pública; IDs/paths preservados); (iv) README diz "Mestre IA… aprovação explícita", 16 diz IA "não é autoridade de regras" (compatível); (v) ROADMAP R3-R5 cobre mapas/fog/handouts/multiplayer como futuro — alinhado a 16, mas sem requisitos/aceites.

### 3.15 Matriz de cobertura FAN-E01..E08 hoje
E01 regras próprias sem programar: ausente (3.6). E02 mestre+2 jogadores, conta Eco, convite, reconexão: ausente (sem identidade, sem rede, sem idempotência). E03 solo persistente com agentes/humanos e regras reais: parcial (núcleo + persistência existem; IA sem provedor; estado IA transitório). E04 segredo não vaza em nenhuma superfície: parcial — barreira por tipo em PlayerView/GameMasterView; NÃO coberto: export/arquivo, log de eventos, cache/busca, UI Android, prompt do GM ao provedor. E05 derivar regras de projeto Lunet: ausente (e por NN-002 exigiria contrato). E06 export/import/restore versionados: parcial (codec versionado, backup; sem export por papel, sem restore de mídia). E07 registro/distribuição Eco/capabilities: ausente (nenhuma capability; ecosystem.json registra o Product). E08 UX mobile acessível/performática: só preview em PR #528, sem DEVICE.

## 4. Pesquisa externa (limitada e honesta)
LIMITAÇÃO FATO: WebFetch não resolveu foundryvtt.com, paizo.com, arxiv.org, pcgamer.com, dndbeyond.com (rede da sessão bloqueia esses hosts). Só obtive resultados do WebSearch (títulos/trechos). NENHUMA fonte primária foi lida integralmente por mim; tudo abaixo é trecho de busca e deve ser reconferido antes de virar requisito. Para reler: permitir foundryvtt.com, paizo.com, dndbeyond.com, docs.sillytavern.app, docs.novelai.net, arxiv.org.
- Foundry VTT (https://foundryvtt.com/article/system-data-models, https://foundryvtt.com/article/system-development/): sistema = system.json obrigatório na raiz; DataModel/TypeDataModel com defineSchema (campos tipados), prepareBaseData/prepareDerivedData, ex.: derivar nível de XP e limitar HP ao máximo. Lição: schema declarativo versionado por tipo de documento; derivação separada. Papéis/permissões (https://foundryvtt.com/article/users/): NÃO consegui ler; conhecimento prévio (Player/Trusted Player/Assistant GM/Gamemaster, níveis de propriedade) é INFERÊNCIA de memória, não verificado.
- Owlbear Rodeo/Roll20/Foundry, comunidade (EN World): https://www.enworld.org/goto/post?id=9728249, https://www.enworld.org/goto/post?id=9544796, https://www.czepeku.com/blog/choosing-your-ideal-virtual-tabletop, https://alternativeto.net/software/owlbear-rodeo/. Aprovam: Owlbear pela facilidade de iniciar, bom suporte mobile e hardware antigo, fog útil; Roll20 pela estabilidade/padrão para novatos; Foundry pela profundidade. Rejeitam/queixas: curva de aprendizado íngreme do Foundry, "buyer's remorse" ao esperar edição de mapa em tempo real, relato anedótico de perda de dados no Foundry, ferramenta de desenho fraca no Roll20, falta de efeitos como iluminação dinâmica no Owlbear. Desejam: revelação seletiva de mapas como necessidade central. Confiança: baixa (fóruns, anedótico).
- IA como mestre (busca; primários não lidos): pesquisa acadêmica "Static vs Agentic Game Master AI for Facilitating Solo Role-Playing Experiences" https://arxiv.org/html/2502.19519v1; "Narrative Adherence in LLM driven Games" https://projekter.aau.dk/projekter/files/784680954/Narrative_Adherence_in_LLM_driven_Games.pdf; PC Gamer https://pcgamer.com/software/ai/generative-ai-is-dividing-rpg-fans-can-ai-really-play-dungeons-and-dragons-and-should-it ("dividing RPG fans"); EN World https://www.enworld.org/goto/post?id=9621156. Síntese dos trechos: aprovam IA como parceiro de jogo solo (dungeon/hex crawl, diário) e como ferramenta de apoio ao mestre (CALYPSO); rejeitam/criticam memória inconsistente, perda de eventos antigos com o contexto cheio, dificuldade de manter recursos e decisões, gestão de combate; há sistemas com agente separado de consistência do mundo (ChatRPG v3). Comunidade dividida; parte hostil. Desejam: consistência de estado e memória confiável. Relevância direta: valida a separação "motor valida, modelo propõe" e expõe a lacuna 3.11/3.12.
- AI Dungeon: moderação humana de conteúdo e falsos positivos de filtro causaram revolta em 2021 (https://www.vice.com/en/article/text-adventure-game-community-in-chaos-over-moderators-reading-their-erotica, https://help.aidungeon.com/faq/how-does-content-moderation-work); empresa afirma hoje que histórias são cifradas e sem leitura humana de conteúdo não publicado (https://help.aidungeon.com/privacy/does-the-team-behind-ai-dungeon-read-my-unpublished-scenarios) — alegação da própria empresa. Lição para Fantasy: privacidade das campanhas, política de moderação/filtro e transparência de envio a provedor são expectativas fortes. Não achei dados de 2025 sobre memória do AI Dungeon.
- NovelAI/SillyTavern: lorebook ativado por palavra-chave insere texto no contexto (https://docs.novelai.net/en/text/lorebook); Author's Note fica mais perto do fim do contexto que Memory (https://docs.novelai.net/en/text/editor/storysettings); World Info do SillyTavern pode ser ligado a personagem, persona ou chat (https://docs.sillytavern.app/usage/core-concepts/worldinfo/). Lição: recuperação por gatilho de fatos/lore é o padrão de mercado para memória; não é sistema de regras nem de segredo por participante.
- Licenças (secundário, reconferir): D&D SRD 5.2 sob CC-BY-4.0 com declaração de atribuição, irrevogável segundo Wizards (https://dndbeyond.com/srd; https://dndbeyond.com/creator-faq); CC-BY não é share-alike (opinião de fórum: https://www.enworld.org/goto/post?id=8920397); fan content/streaming sob outra política. ORC: licença de mecânicas "sistema-neutra", irrevogável/perpétua segundo Paizo (https://paizo.com/orclicense, https://paizo.com/blog/orc-license-the-final-version-is-here), redigida por Azora Law. Não li os textos legais. Implicação: Fantasy pode empacotar SRD com atribuição, mas nome/marcas e conteúdo comercial fora do SRD não; direitos/proveniência para FAN-E05 (derivar de Lunet) precisam de modelo próprio.
- Eco já cita (docs/eco/18): Ink & Switch local-first, Automerge, RFC8252/9700, PostgreSQL RLS — reaproveitar, não repesquisei.
Não pesquisados por falta de acesso/tempo: Roll20 ToS/API, Owlbear extensões, Tabletop Simulator, Discord-bots de RPG, Reddit r/rpg, r/DMAcademy, r/FoundryVTT, r/SillyTavernAI (WebSearch devolveu zero Reddit).

## 5. FATO vs INFERÊNCIA (resumo)
FATOS (verificáveis na main/API): 6 projetos src; 72 testes estáticos; só Core.Tests no CI; Player Agent só speak/end_turn; GM só narrate/reveal com aprovação; PlayerView sem eventos/cena/HP; WorldFact sem escopo; eventos globais de texto livre; persistência v2 única com segredos no mesmo arquivo; estado de IA/NPC/Director transitório; combate não persiste cursor; nenhuma identidade/conta/rede/ruleset-como-dado/mapa/fog/handout/sync; PRs #521/#523/#526/#528 draft e stackados; #511/#517/#519 mergeados com Issues e ROADMAP [~] desatualizados.
INFERÊNCIAS: viabilidade do G-R1 com a visão atual do Player Agent; o app #528 provavelmente lê estado direto (não verifiquei MainActivity inteira); tensão #528 × AGENTS §7; Director não conectado ao GM; RNG não-criptográfico relevante só em remoto; credencial por env var inadequada em Android; papéis Foundry de memória.

## 6. Lacunas e hipóteses para o dossiê
L1 Modelo de identidade/autoridade (conta Eco, membership, papéis além de Player/GM, convite) — depende de Eco/Hub (17).
L2 Ruleset-como-dado: formato, versão, validação, sandbox de regras programáveis; hipótese H1: núcleo declarativo (atributos, dados, ações, efeitos) + extensão programável isolada opcional.
L3 Projeção/visibilidade: modelo de evento tipado com audiência; hipótese H2: eventos com `scope` (público/grupo/privado/GM), projeções por participante, testes de vazamento em todas as superfícies (API, cache, export, prompt).
L4 Log de eventos autoritativo (Resolution), idempotency key, expected revision; hipótese H3: event sourcing por campanha com snapshot+delta, sem CRDT para combate.
L5 Política de autonomia do GM IA: quais ações exigem aprovação, auto-aprovação por classe, ferramentas de rolagem/dano/cena; custo pay-as-you-go sem teto (preservar #523).
L6 Memória longa de IA (resumos, recuperação por gatilho, consistência) — comunidades apontam como dor principal.
L7 Privacidade de envio a provedor (GM recebe segredos): consentimento, local vs nuvem, segredos nativos no Android, ligação com Ecosystem AI só por contrato.
L8 Mapas/grid/fog/tokens/handouts/áudio: formato, mídia/blobs, performance mobile.
L9 Direitos/licenças/proveniência (SRD CC-BY, ORC, conteúdo comercial, derivação de Lunet FAN-E05) — leitura jurídica primária pendente.
L10 Reconciliar AGENTS local RPG-I07, SPEC e ROADMAP com 16-Fantasy (decisão do proprietário/ADR via NN-011, não por mim); deriva de estado ROADMAP/Issues.
L11 UX/acessibilidade/performance: nenhuma evidência DEVICE; pesquisa de comunidades Reddit/Discord ausente; teste com mestres reais.
L12 Destino dos 4 PRs draft (reaproveitar/rebasear) — decisão do coordenador.
L13 Estudo de concorrência não feito: Tabletop Simulator, Fantasy Grounds, Let's Role, Talespire, Astral, Demiplane, Lunet-like; Foundry papéis/permissões lidos só por busca.

## 7. Índice proposto do dossiê Fantasy (padrão Numa 00–10; sugestão de caminho docs/product-plans/fantasy/dossie/)
00 Índice, precedência, legenda (OBSERVADO/DOCUMENTADO/PROPOSTA/RISCO/VALIDAÇÃO), commit base, histórico, relação com docs/eco/16–18, ADD-0038, protocolo §10.
01 Identidade, propósito e visão do produto acabado (solo, compartilhado, mestre/IA, não-objetivos; Fantasy × tabletop-rpg).
02 Jornadas e UX: mestre, jogador, solo, convidado, recuperação, acessibilidade, mobile/desktop (FAN-E08).
03 Auditoria interna por subsistema (este documento consolidado, com baseline de testes executados) + PRs #521/#523/#526/#528.
04 Pesquisa externa: VTTs, IA-GM, solo/diário, jogos sem tela, licenças (primárias lidas, com datas).
05 Comunidades: aprovam/rejeitam/desejam, com URL, grau de confiança.
06 Domínio e estados: Campaign/Ruleset/Actor/Item/Scene/Session/Intent/Resolution/Handout/Fact/Knowledge/Memory; máquinas de estado; verdade×conhecimento×memória.
07 Regras extensíveis e homebrew: formato declarativo, versionamento, programabilidade isolada, sistemas de referência (SRD/ORC) e direitos.
08 Visibilidade e segredo: audiências, projeções, matriz de superfícies (API, cache, busca, IA, export) e testes (FAN-E04).
09 Sessão, autoridade e sincronização: local, remoto, reconexão, idempotência, conflitos (FAN-E02), contratos de 17.
10 IA em Fantasy: Mestre/Jogador/NPC/Director, autonomia, memória, custo pay-as-you-go, privacidade, gateway; relação com Ecosystem AI (§1.3).
11 Dados e portabilidade: persistência, migração v2→vN, export por papel, backup/restore, mídia (FAN-E06).
12 Mapas, mídia e VTT: grid, tokens, fog, handouts, áudio, desempenho.
13 Integrações Eco: conta, convite, capabilities, Lunet→regras (FAN-E05), Numa/Mai, registro/distribuição (FAN-E07), sem dependência direta (NN-002).
14 Segurança, privacidade, moderação, direitos.
15 Confronto crítico e decisões (aceitas/rejeitadas, hipóteses abertas, contraprovas).
16 Requisitos rastreados (FAN-REQ-*, fonte, normal/falha, aceite, prova, estado) e plano de testes/provas isoladas.
17 Roadmap, mandato, gates G0–G4 e teste de reconstruibilidade (§10.5).
Anexos: A matriz FAN-E01–E08; B inventário de PRs/Issues; C fontes e acessos bloqueados.

## 8. Não feito
Testes não executados; MainActivity/QuickStartFactory/NpcRuntime lidos só por docs e metadados da API (exceto RpgEventOrchestrator linhas ~1-120); checks de CI dos PRs não consultados; sem leitura integral de fontes primárias externas; sem Reddit/Discord.
