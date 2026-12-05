# 06 — Confronto crítico e decisões

## 1. Decisões deste dossiê (PROPOSTA; nenhuma altera norma)

| ID | Decisão proposta | Razão | Alternativas rejeitadas (e por quê) |
|---|---|---|---|
| D1 | Motor determinístico é autoridade; modelo só propõe intents tipadas | RPG-I01; comunidade critica IA que inventa estado ([03] §3) | IA narra e muta estado por texto livre: inconsistência, rolagem inventada |
| D2 | Audiência explícita em fato/evento, **projeção única** por participante | única forma testável de FAN-E04 em todas as superfícies | filtros ad hoc em cada UI (esquecimento); criptografar tudo e confiar no cliente (cliente jogador não deve conter segredo) |
| D3 | Ruleset declarativo versionado + extensão programável opcional e isolada | FAN-E01 exige "sem programar obrigatoriamente"; 16 admite programável com isolamento | só código C# (exige compilar; rejeita FAN-E01); só script livre (superfície de ataque e segredo) |
| D4 | Licença e proveniência por registro de conteúdo | SRD/CC-BY exige atribuição; PF2e mostra regimes distintos por acordo | "licença do pacote" única (esconde mistura); ignorar licença (risco jurídico) |
| D5 | Solo local sem conta; compartilhado exige conta Eco e autoridade remota | RPG-I10/I07 mantidos para solo; FAN-E02 para remoto | exigir conta sempre (viola RPG-I10, NN-003); sync P2P sem autoridade (não garante FAN-E04/idempotência) |
| D6 | Resolução persistida antes do ACK; sem CRDT para combate | 16/17 | CRDT arbitrário em combate (16 rejeita) |
| D7 | Integração com Numa/Lunet/Mai só por capability/grant/referência | NN-002/006/015/007; 13/14/15 | import direto de código; GitHub como IPC |
| D8 | Custo de IA pay-as-you-go sem teto financeiro obrigatório; sem presumir grátis | AGENTS §1.3; #523 [candidata] | quota fixa imposta (contraria diretriz); ignorar custo (opaco) |
| D9 | Mestre IA recebe `GmOnly` só com consentimento e política de provedor | segredo é pré-requisito do papel; privacidade é expectativa forte ([03] §3) | esconder segredos do Mestre IA (inutiliza); enviar sempre sem aviso |
| D10 | Não adotar #521/#523/#526/#528 por decisão deste dossiê | escopo: [candidata], decisão do coordenador | absorver código desses PRs aqui (proibido) |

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
- **NN-017/ADD-0035:** nenhum requisito aqui declara teste no aparelho; nível D é "sem alegar".
- **Hipóteses não confirmadas por fonte primária:** papéis do Foundry; licenças ORC/OGL; concorrência (Tabletop Simulator, Fantasy Grounds…).

## 4. Riscos principais (INFERÊNCIA; reproduzir antes de tratar como falha)

1. Vazamento de segredo por superfície não protegida (eventos globais, export): **alto**.
2. Prompt do Mestre IA enviando segredo a terceiros sem consentimento: **alto** (privacidade/confiança).
3. Ruleset declarativo insuficiente para sistemas reais; mitigar com testes de equivalência com BasicD20 e um sistema SRD real.
4. Sync/idempotência sem prova de rede real: **alto**; depende de DP-FAN-01.
5. IA sem memória longa quebra a jornada solo: **alto**.
6. Deriva de governança/estado (ROADMAP × código) esconder o que existe.
7. Direitos de conteúdo: **médio/alto** até parecer.
