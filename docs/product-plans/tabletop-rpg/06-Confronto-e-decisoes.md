# 06 — Confronto crítico e decisões

## 1. Posições de design propostas neste dossiê (não são decisões nem IDs de decisão)

| ID local de proposta | Posição proposta | Razão | Alternativa rejeitada (e por quê) |
|---|---|---|---|
| PFAN-01 | Motor determinístico é autoridade; modelo só propõe intents tipadas | RPG-I01; feedback público critica IA que inventa estado ([03] §3) | IA narra e muta estado por texto livre: inconsistência, rolagem inventada |
| PFAN-02 | Audiência explícita em fato/evento, **projeção única** por participante | única forma testável de FAN-E04 em todas as superfícies | filtros ad hoc em cada UI; confiar segredos a todo cliente |
| PFAN-03 | Ruleset declarativo versionado; extensão programável é hipótese opcional isolada | FAN-E01 pede autoria sem programar; 16 condiciona regras programáveis a isolamento | somente código compilável ou script irrestrito |
| PFAN-04 | Direitos e proveniência se alinham ao Resource comum de 17; sem esquema local concorrente | CC-BY exige atribuição; conteúdo tem regimes distintos | licença única de pacote sem metadados por origem; ignorar restrições |
| PFAN-05 | Solo local sem conta; compartilhado exige identidade e autoridade remota conforme DP-FAN-01 | RPG-I10/I07 e FAN-E02 | conta obrigatória para solo; sync P2P sem autoridade |
| PFAN-06 | Resolução persistida antes do ACK; sem CRDT para combate | 16/17 | CRDT arbitrário em combate (16 rejeita) |
| PFAN-07 | Integração com Numa/Lunet/agentes externos só por capability/grant/referência | NN-002/006/015/007; 13/14/15/17 | import direto de código; GitHub como IPC; Mai como dependência de domínio |
| PFAN-08 | Uso de inteligência é pay-as-you-go, custo transparente, sem teto obrigatório presumido | AGENTS §1.3 e política #523 [candidata] | quota fixa implícita; tratar desconhecido como grátis |
| PFAN-09 | Agentes só recebem audiência/classificação e restrições que podem honrar até o destino autorizado | FAN-E04; NN-016; requisito transversal REV-011 | grant de campanha implica envio a provedor/export/trace; rebaixar restrição na derivação |
| PFAN-10 | PRs #521/#523/#526/#528 permanecem não adotados por este dossiê | escopo da missão | absorver código desses PRs aqui |

## 2. Contradições e deriva (decisões pendentes propostas; não resolvidas)

| ID | Contradição | Fontes | Opções (PROPOSTA) | Quem decide |
|---|---|---|---|---|
| **DP-FAN-01** | **RPG-I07** "MVP não cria rede, conta ou servidor" × **FAN-E02** (conta Eco, convite, sessão remota) e SPEC RPG-REQ-050 ("produto final suporta remotos; fora do MVP") | `apps/tabletop-rpg/AGENTS.md:25`; `16-Fantasy`; `SPEC.md` | (a) manter I07 como regra do MVP solo e declarar R5 (RPG-050..054) como fase após G2 do remoto, reescrevendo I07 como "solo sem rede; compartilhado exige autoridade remota"; (b) antecipar remoto. Recomendação: (a), via alteração formal de AGENTS local (NN-011) | proprietário (muda direção/limite local) |
| **DP-FAN-02** | Nome: SPEC/ROADMAP/AGENTS/ecosystem.json usam "Tabletop RPG"; ADD-0038 define Fantasy | ADD-0038, 18-Transicao | atualizar rótulos públicos sem mudar `id`, path, tags, assinatura, dados | coordenador (atualização documental local) |
| **DP-FAN-03** | **Deriva** ROADMAP RPG-010..013 `[~]` × código na main (PRs mergeados, Issues abertas) | ROADMAP:20-23; `state-drift.md`; insumo §1 | reconciliar: `[x]` + Issue fechada + handoff `done`, ou manter `[~]` com Issue/`state:*` e justificar o que falta (CI/definição durável do perfil) | coordenador/agente do Product (não por este dossiê) |
| **DP-FAN-04** | Política de autonomia do Mestre IA (aprovação por classe de ação) | README "aprovação explícita"; 16 ("IA não é autoridade de regras") | padrão = aprovação para narrar/revelar; auto-aprovação opcional por classe, configurada pelo usuário | proprietário (direção de produto) |
| **DP-FAN-05** | Regras programáveis (extensão) sim/não e modelo de isolamento | 16 "se adotadas"; 18 lista como decisão técnica aberta | não no primeiro ruleset; avaliar após provar núcleo declarativo (prova isolada de interpretador/sandbox) | delegado ao técnico com evidência (18-Transicao) |
| **DP-FAN-06** | Direitos/licenças: política de pacotes SRD/ORC e conteúdo importado pelo usuário | 16, [03] §4 | só autoria própria + SRD com atribuição inicialmente; importação do usuário local sem redistribuição; parecer jurídico primário antes de catálogo | proprietário (comercial/jurídico) |
| **DP-FAN-07** | Cifragem em repouso do arquivo de campanha (segredos do mestre) | RPG-I10 local-first; checksum não é autenticação | aceitar arquivo local em claro como "do dono" + marca no envelope; cifrar opcional | técnico |
| **DP-FAN-08** | Política padrão de envio de segredo ao provedor (Mestre IA) | AGENTS §1.3; [03] §3 | consentimento por provedor + provedor local suportado; sempre informar jogadores | proprietário |
| **DP-FAN-09** | Moderação em sessão compartilhada | 16 (R5) | adiar para R5; só ferramentas de mestre (expulsar/bloquear) | proprietário |
| **DP-FAN-10** | Targets iniciais da UI (Android primeiro? Windows?) e shell | ROADMAP RPG-020 `[ ]`; #528 [candidata] | seguir padrão Ecosystem (nativo, sem WebView) | coordenador |
| **DP-FAN-11** | Risco de #528: workflow novo/alterado e prerelease com APK Debug de assinatura efêmera | AGENTS §7; ADD-0034/0035 (governança, workflows, `extreme`: portão de integração e chaves) | revisão do coordenador antes de qualquer promoção; **sem afirmar violação**; não tocado | coordenador/proprietário (classe reservada) |
| DP-FAN-12 | Destino dos 4 PRs draft (rebase, adoção, fechamento) | insumo L12 | adotar na ordem da pilha após G2 de cada requisito (#521 → #523 → #526), #528 só após DP-FAN-11 | coordenador |

## 3. Confronto crítico com documentos normativos (sem resolução)

- **16-Fantasy × SPEC local:** coerentes no essencial (motor valida, solo local, remoto exige autoridade). Diferenças: SPEC trata Mestre IA como futuro; 16 simétrico — ver §2 DP-FAN-04. 16 diz "Solo funciona local onde permitido": isso depende de DP-FAN-01.
- **FAN-E04 × `RPG-REQ-047` ("Export e import usam o mesmo formato da persistência local e preservam… conhecimento e memória"):** a preservação integral conflita com "export não vaza segredo" **se** o export for de jogador. Resolução proposta: dois exports (mestre/jogador), sem alterar RPG-REQ-047 para o caso mestre. Pede atualização do SPEC (decisão local, NN-011 pois muda contrato de formato).
- **RPG-I02/RPG-I04 × estado atual do Player Agent:** invariantes valem, mas a implementação é mais pobre que o necessário ([02] §3.11), o que é lacuna, não contradição.
- **ADD-0034 × #528:** workflows são zona reservada; só registro.
- **NN-017/[ADD-0035 automação plena sem validação no aparelho](../../governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md):** nenhum requisito aqui alega teste no aparelho; lacunas do nível D são registradas em `known_issues`, sem marca ou validação pendente do proprietário.
- **Hipóteses não confirmadas por fonte primária:** papéis do Foundry; licenças ORC/OGL; concorrência (Tabletop Simulator, Fantasy Grounds…).

## 4. Riscos principais (INFERÊNCIA; reproduzir antes de tratar como falha)

1. Vazamento de segredo por superfície não protegida (eventos globais, export): **alto**.
2. Prompt do Mestre IA enviando segredo a terceiros sem consentimento: **alto** (privacidade/confiança).
3. Ruleset declarativo insuficiente para sistemas reais; mitigar com testes de equivalência com BasicD20 e um sistema SRD real.
4. Sync/idempotência sem prova de rede real: **alto**; depende de DP-FAN-01.
5. IA sem memória longa quebra a jornada solo: **alto**.
6. Deriva de governança/estado (ROADMAP × código) esconder o que existe.
7. Direitos de conteúdo: **médio/alto** até parecer.
