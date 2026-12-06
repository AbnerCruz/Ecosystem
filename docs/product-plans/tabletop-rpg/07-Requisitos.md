# 07 — Requisitos FAN-R (mapeando FAN-E01..E08)

Todos **[candidata]** (proposta deste dossiê). **Estado** descreve a main: *atende [main]/[teste-declarado]*, *parcial*, *ausente*. Métodos: **A** headless/roteirizado; **B** servidor/processo real; **C** IA real ou uso real; **D** humano/aparelho (nunca alegado aqui). Fonte `E0x` = aceite de [`16-Fantasy`](../../eco/16-Fantasy.md); `I0x`/`REQ` = AGENTS/SPEC locais; `§` = este dossiê. Dependências citam outros FAN-R ou decisões (`DP-FAN-nn`, [06](06-Confronto-e-decisoes.md)). Cada requisito tem comportamento normal (N) e de falha (F).

## Núcleo, identidade e sessão

| ID | Fonte | Comportamento N / F | Dep. | Aceite | Prova | Estado |
|---|---|---|---|---|---|---|
| FAN-R01 | E03, I07, I10 | N: solo completo local sem conta/rede/Hub. F: sem rede ou Hub, nada essencial falha | — | campanha criada, jogada e salva sem rede | A | parcial (núcleo sim; sem UI/provedor) |
| FAN-R02 | E02 | N: conta Eco, membership e papéis por campanha. F: papel inválido/revogado nega | DP-FAN-01, 17 Identity | convidado só age com papel concedido | B | ausente |
| FAN-R03 | E02 | N: convite com token limitado → login → membership transacional. F: expirado/revogado/duplicado recusado | R02 | quatro estados testados | B | ausente |
| FAN-R04 | REQ-041 | N: sessão `planned/active/paused/ended`, uma ativa. F: segunda ativa recusa; retomada após crash volta ao último save válido | — | transições e recuperação | A | parcial (sem pausa) |
| FAN-R05 | E02, 17 | N: `ActionIntent` com `intentId` e `expectedRevision`; retransmissão devolve a mesma Resolution. F: revisão obsoleta recusa; ID duplicado não duplica efeito | R06 | repetir intent N vezes = 1 efeito | A, B | ausente |
| FAN-R06 | REQ-033, 16 | N: `Resolution` persistida (rolagens reais, efeitos, origem) antes do ACK. F: falha de persistência não confirma | R05 | log reproduz o estado | A, B | parcial (eventos texto) |
| FAN-R07 | REQ-031 | N: rolagem registrada (fórmula, resultado, fonte); servidor sorteia em remoto. F: modelo nunca fornece resultado | R06 | teste de propriedade: nenhum caminho aceita número do modelo | A | parcial (dado real; sem registro) |

## Regras, conteúdo, licenças (FAN-E01, E05)

| ID | Fonte | N / F | Dep. | Aceite | Prova | Estado |
|---|---|---|---|---|---|---|
| FAN-R10 | E01, I06, REQ-052 | N: ruleset declarativo (atributos, dados, ações, efeitos, restrições) sem programar. F: ruleset inválido recusado com diagnóstico | §04 | criar sistema simples só por dados e jogar um combate | A | ausente |
| FAN-R11 | E01 | N: validador com diagnóstico no autor. F: ciclo, limite excedido, tipo inválido | R10 | corpus de rulesets inválidos | A | ausente |
| FAN-R12 | I06 | N: `hp/strength/defense` viram parâmetros do ruleset. F: ruleset sem recurso de vida define seu fim de combate | R10 | BasicD20 declarativo equivale ao C# atual | A | ausente (hard-coded `CombatEncounter.cs:92,167,197`) |
| FAN-R13 | E01, E06 | N: ruleset versionado; campanha fixa `(id, revision)`; migração explícita. F: revisão ausente/incompatível recusa | R10 | upgrade com diagnóstico, rollback | A | ausente |
| FAN-R14 | E05, 16 | N: item/compêndio preserva proveniência e restrições no Resource comum de 17; não cria esquema próprio. F: campos de origem/restrição não se perdem em derivação/export e direito desconhecido bloqueia divulgação pública | DP-FAN-06 | auditoria documental de roundtrip; depois testes de export/derivação | revisão documental; técnico futuro | ausente |
| FAN-R15 | 16 | N: SRD empacotado com atribuição e sem marca/arte fora do SRD. F: conteúdo sem direito não entra | R14 | revisão de pacote antes de distribuir | A + parecer | ausente |
| FAN-R16 | E05, LUN-E07 | N: derivar regras de projeto Lunet por grant, adaptação por autoria, validação do motor, origem/direitos preservados. F: grant revogado, direitos incompatíveis | R10, R14, R60, 17 Grant | derivar de projeto de teste autorizado | B | ausente |
| FAN-R17 | RPG-032 | N: estado transitório relevante (cursor de combate, perfis de IA/NPC/Director) persistido. F: retomar em combate não perde o encontro | R04 | retomar combate no mesmo turno | A | ausente |
| FAN-R18 | 16 | N (condicional a DP-FAN-05): extensão programável isolada, limitada, versionada. F: estouro de limite aborta sem mutar | DP-FAN-05 | prova isolada de sandbox | A, B | ausente |

## Segredo e audiência (FAN-E04)

| ID | Fonte | N / F | Dep. | Aceite | Prova | Estado |
|---|---|---|---|---|---|---|
| FAN-R20 | E04, REQ-020 | N: fato/evento com audiência; default `GmOnly`. F: sem audiência ⇒ `GmOnly` | §04 | todo dado tem audiência | A | ausente (fatos/eventos globais, `Perspective.cs:3`, `Campaign.cs:5-10`) |
| FAN-R21 | E04, 16 | N: projeção única por participante usada por UI/API/cache/busca/export/agentes. F: erro de projeção nega | R20 | nenhuma camada de apresentação referencia `Campaign` integral (teste de arquitetura) | A | parcial (`PlayerView` só conhecimento) |
| FAN-R22 | E04, E06 | N: export de mestre (integral, marcado) e de jogador (projeção). F: importar export de jogador como mestre recusa | R21 | sentinel de segredo ausente no export de jogador | A | ausente (`CampaignCodec.cs:158-172`) |
| FAN-R23 | E04 | N: matriz de superfícies com teste negativo por superfície ([04] §4). F: qualquer aparição do sentinel falha o teste | R21 | sentinel não aparece em UI, log, cache, busca, export, prompt de jogador, recibos | A, B | parcial (conhecimento/prompt Player Agent) |
| FAN-R24 | I02 | N: Player Agent só recebe projeção da personagem (cena/eventos/recursos incluídos). F: nenhum `GmOnly` | R21 | teste existente ampliado | A | atende [teste-declarado] para conhecimento; cena/eventos ausentes |
| FAN-R25 | E04, §1.3, REV-011 | N: audience/classificação e restrições do recurso são preservadas até cada consumidor e destino; campanha grant não autoriza provedor, export, trace, notificação ou terceiro; `GmOnly` local/manual continua possível com papel/sessão local e grant aplicável, sem exigir histórico de Mensagens salvo quando essa for a origem. F: classe/destino ausente ou desconhecido bloqueia transmissão externa; aviso prévio e capacidade de registrar recibo exigidos pela política/contrato indisponíveis também bloqueiam despacho; falha de envio ou registro não é sucesso confirmado | Resource/Grant em 17 (schema em revisão); DP-FAN-08 para gateway Fantasy | seguir dado sentinel por prompt, export, trace, notificação e consumidor de outra Product; nenhum lowering de classe; falha de aviso/recibo obrigatório não envia ou não alega sucesso | revisão documental; A/C técnico futuro | ausente (`GameMasterAgent.cs:63-74` envia) |
| FAN-R26 | E04 | N: narração do GM passa por revisão contra segredo antes de ser pública. F: reprovada/obsoleta não publica | R20, R34 | teste: narração com sentinel de fato `GmOnly` é bloqueada ou exige aprovação explícita | A | parcial (aprovação, `GameMasterView.cs:69`) |

## Agentes e IA (FAN-E03)

| ID | Fonte | N / F | Dep. | Aceite | Prova | Estado |
|---|---|---|---|---|---|---|
| FAN-R30 | I04 | N: Player Agent usa as mesmas intents (falar, atacar, testar, usar item, encerrar, passar). F: ilegal recusa sem mutar | R05, R24 | agente joga um combate completo | A, C | parcial (só speak/end_turn) |
| FAN-R31 | comunidades | N: memória longa (resumo + recuperação por gatilho). F: estouro de janela degrada de forma explicada | R37 | consistência de fatos ao longo de sessão longa | C | ausente |
| FAN-R32 | comunidades | N: verificador de consistência de estado antes de aplicar proposta. F: proposta incoerente rejeitada | R05 | casos de contradição | A, C | ausente |
| FAN-R33 | E04, I10 | N: privacidade de campanha (sem telemetria de conteúdo; cifragem opcional). F: logs sem prompt/segredo | DP-FAN-07 | auditoria de logs | A | parcial (#523 [candidata]) |
| FAN-R34 | REQ-011, 16 | N: ferramentas do Mestre IA por classe com política de aprovação configurável. F: stale/inválida não aplica | DP-FAN-04 | proposta aplicada só pelo motor | A, C | parcial (narrate/reveal com aprovação) |
| FAN-R35 | §1.3, I05 | N: custo/uso visível; pay-as-you-go sem teto obrigatório; desconhecido ≠ grátis. F: provedor sem crédito pausa o turno | — | recibo por turno | A | ausente na main (#523 [candidata]) |
| FAN-R36 | I05 | N: agentes acordados só por evento, idempotentes por sessão/sequência/assento. F: wake duplicado não duplica | R05 | zero chamadas ociosas | A | parcial (Player Agent explícito; orquestrador [candidata]) |
| FAN-R37 | RPG-011/#526 | N: perfil/estado de IA, NPC, Director e cursor persistidos com audiência. F: importação restaura | R20 | export→import→jogar | A | ausente |

## Mapas, mídia, sync, integrações, plataforma

| ID | Fonte | N / F | Dep. | Aceite | Prova | Estado |
|---|---|---|---|---|---|---|
| FAN-R40 | 16, comunidades | N: fog/informação por participante e handouts com grant. F: revelação seletiva não vaza | R21 | jogador não obtém área não revelada | A, B | ausente |
| FAN-R41 | E08, R3 | N: mapa/grid/tokens com limites mobile. F: mídia incompleta não entra | R40 | cena abre em orçamento | D (sem alegar) | ausente |
| FAN-R50 | E02, 17 | N: snapshot + delta; operação `pending→sent→accepted/conflict/rejected`. F: perda de ACK retransmite idempotente | R05, R06 | simulador de rede com perdas | B | ausente |
| FAN-R51 | E02 | N: reconexão sem duplicar ação. F: dispositivo duplo do mesmo participante | R50 | rodadas com queda forçada | B | ausente |
| FAN-R52 | E02 | N: versão incompatível recusada com mensagem. F: cliente antigo não corrompe | R50 | matriz de versões | B | ausente |
| FAN-R53 | E02, RPG-052 | N: agentes e humanos no mesmo assento remoto. F: agente cai | R50, R30 | sessão mista | B, C | ausente |
| FAN-R60 | E07, NN-006 | N: capabilities declaradas (ID, versão, inputs, outputs, erros, permissões, lifecycle). F: ausência = dado | ADR/contrato | contract test | A | ausente |
| FAN-R61 | NUM-E03 | N: ler notas/objetos Numa por Resource/Grant. F: grant revogado | R60 | leitura autorizada | B | ausente |
| FAN-R62 | E07, 17, FAN-E07 | N: uma capability de domínio Fantasy pode ser consumida por agente externo somente se publicada, concedida e compatível. F: nenhuma capability/grant inexistente é presumida; nenhuma integração Mai↔Fantasy é mandatada | R60, R20 | teste contratual após publicação e composição escolhida; sem grant não lê `GmOnly` | contrato documental; B futuro | candidata, ausente na main |
| FAN-R63 | §1.3, ADR-0033 | N: IA unificada só por contrato; sem terceiro Runtime. F: sem Ecosystem AI, Fantasy usa seu Gateway | NN-022 | análise de extração | A | parcial |
| FAN-R64 | E07, NN-023 | N: distribuição Eco sem alterar outros Products. F: Hub ausente não impede uso | — | pacote standalone | B | ausente |
| FAN-R70 | E06 | N: export/import/restore versionados por papel. F: schema futuro/checksum/duplicata recusados | R22 | roundtrip por papel | A | parcial (codec v2 **[teste-declarado]**) |
| FAN-R71 | NN-013 | N: migração v2→vN incremental e testada. F: nunca perder dado | R70 | corpus v1/v2 | A | parcial (v1→v2) |
| FAN-R72 | E06 | N: restore em novo dispositivo com diagnóstico de dependências. F: dependência ausente explícita | R70 | restore de campanha com ruleset/mídia | B | ausente |
| FAN-R73 | §1.3, REQ-048 | N: credencial do provedor em segredo nativo/Eco, nunca em campanha/export/log. F: ausência de credencial é erro claro | — | auditoria de superfícies | A | parcial (nome de variável; não serve para Android) |
| FAN-R80 | E08, RPG-I08 | N: UX mobile/desktop context-driven. F: sem UI no Core | R21 | jornadas J1..J8; verificação de fluxo e checklist pode ser documental/automatizada; observação em aparelho é opcional e, se ausente, consta em `known_issues` | documental/A; D observacional opcional | ausente na main |
| FAN-R81 | E08, AGENTS §1.4 | N: acessibilidade e checklist do contrato v2. F: nada só por cor | R80 | checklist de acessibilidade automatizado/documental; captura/uso com leitor de tela é observação opcional e, se ausente, consta em `known_issues` | documental/A; D observacional opcional | ausente |
| FAN-R82 | E08, NN-017 | N: orçamento de desempenho medido. F: regressão visível | R80 | medições repetíveis automatizadas e comparação de regressão; desempenho no aparelho é observação opcional e, se ausente, consta em `known_issues` | A automatizado; D observacional opcional | ausente |
| FAN-R83 | NN-008/021 | N: agentes e uso observáveis sem conteúdo. F: falha de agente aparece | R35 | painel/log de uso | A | parcial |
| FAN-R90 | ADR-0010 | N: ROADMAP/Issues/handoffs coerentes com a main. F: deriva detectada pelo check | DP-FAN-03 | CHK-STATE-CONSISTENCY | A | ausente (deriva RPG-010..013) |
| FAN-R84 | Direção aprovada em #1095; 17-Contratos | N: usa Mensagens Eco como conversa única, mantém Fantasy como autoridade de regras/segredo/resolução, distingue agente de domínio de agente Eco, preserva offline/standalone e pay-as-you-go. F: aceites de composição em [09](09-Mensagens-Eco-e-composicao.md) sem cópia divergente de conversa, grant implícito ou mutação de jogo por texto | R20–R26, R35, R60–R64 | revisão de cobertura documental (§10.5); depois, contract tests e jornadas reais | verificação documental; B/C futuro | proposta; contrato transversal ainda em consolidação |

## Mapeamento FAN-E → FAN-R

| Aceite | Requisitos |
|---|---|
| E01 | R10–R13, R18 |
| E02 | R02–R06, R50–R53 |
| E03 | R01, R04, R30–R37, R84 |
| E04 | R20–R26, R33, R40 |
| E05 | R14–R16 |
| E06 | R13, R22, R70–R72 |
| E07 | R60–R64, R84 |
| E08 | R41, R80–R82 |
