# 09 — Roadmap proposto, mandato e gates

**Autoridade:** o `ROADMAP.md` raiz (Fases 3–5, P3-*, P4-*, P5-*, HUB-201..205) continua sendo a autoridade de escopo e IDs de tarefa do Hub. Este documento **propõe**; não cria roadmap concorrente. Itens abaixo só viram tarefas no ROADMAP/Issues por processo existente, depois das decisões da [07](07-Confronto-e-decisoes.md). Sem prazos artificiais; ordem por dependência (18-Transicao).

## 1. Mandato proposto do Hub do Eco 1.0 (candidata)
Entregar o Hub do Eco com: biblioteca real dos produtos selecionados; catálogo assinado com fallback independente; instalação/atualização verificadas em Android (primeiro) e desktop; conta Eco por OIDC nativo; sessões/dispositivos; convites; status de sync por produto; UX sem painel de desenvolvimento; autonomia dos produtos provada. Sem alegar estágio (do proprietário), sem chave de produção sem decisão (extreme), sem antecipar sync de produtos (domínio de cada um) além do status.

## 2. Fatias propostas (ordem por dependência)
| Fatia | Conteúdo | Reqs | Pré-condições |
|---|---|---|---|
| F0 | Decisões DP-01..DP-08 respondidas; ADRs: Hub de acesso (supersede ADR-0013 conforme DP-02), identidade/conta, catálogo assinado | — | proprietário |
| F1 | Correção do catálogo (H1) e mapa produto→tag; seleção Eco; remover painel dev da UX | R29, R30, R28 | G2 da fatia; testes A |
| F2 | Biblioteca com estados reais e detecção de atualização (Android); download retomável | R01, R11, R12, R15 | F1 |
| F3 | Identidade (OIDC nativo) e sessão/dispositivos | R04–R07, R22 | prova isolada SSO; ADR identidade |
| F4 | Catálogo assinado + pins + rotação | R10, R13, R21 | DP-04, DP-06 |
| F5 | Atividade: convites, status de sync | R18, R23 | contratos 17 congelados; produtos |
| F6 | Desktop e paridade | R27 | DP-07 |
| F7 | Privacidade, exportação/exclusão, telemetria | R20, R31 | L13 |
| F8 | Fiscalização de autonomia e provas standalone | R26, R32 | DP-07 |
Trabalho independente que não depende de decisão do proprietário e pode avançar após G1: auditoria de acessibilidade e UX do Hub atual, protótipos, baseline de testes, pesquisa de comunidades, prova H1.

## 3. Gates (protocolo §10.3) — o que falta
| Gate | Situação | Falta |
|---|---|---|
| **G0 mandato** | Direção em DEC-0072/ADD-0038 [main]; mandato e escopo propostos aqui [candidata] | DP-01..DP-03 e DP-05 respondidas; registrar mandato no ROADMAP por processo |
| **G1 entendimento** | **Parcial.** Auditoria interna rastreável ([02](02-Auditoria-interna-por-subsistema.md)), lacunas e hipóteses explícitas | baseline executada (L9); auditoria de UX/acessibilidade (L8); comunidades e referências não lidas (L10, [03](03-Pesquisa-externa-e-comunidades.md)); mapa de fluxos com protótipos; alternativas de IdP/sync/empacotamento; política Android de instalação (R-ANDROID); leitura do código do Lunet que usa o IPC (L11); L4 (domínio essencial por produto) |
| **G2 produção** | **Não atingido.** Sem G2, nenhum scaffolding ou código produtivo | especificação por fatia fechada, ADRs aceitos, contratos 17 reconciliados com host-api, threat model, provas críticas (T2) concluídas ou impedimentos tratados, **teste de reconstruibilidade** |
| **G3 integração** | n/a | DoD, CI e evidências da fatia pelo integrador existente |
| **G4 lançamento** | n/a | critérios do produto, **estágio do proprietário**, artefato, chave de produção, migração e recuperação; nenhuma evidência DEVICE é alegada. Seguir [ADD-0035 — automação plena sem validação no aparelho](../../governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md), não a ADD-0035 de Lunet |

**Nota de 10/12/2026 — dispensa de G2 na Operação Fundação (#1107).** Por decisão do proprietário ([comentário](https://github.com/AbnerCruz/Ecosystem/issues/1107#issuecomment-7583537691)), G2 deixou de ser pré-requisito para **iniciar implementação e testes em branches da #1107**. Isto **não** declara G2 aprovado, não altera o protocolo nem checks, não substitui integração pelo fluxo oficial e não autoriza deploy, release, produção, despesa nem decisões reservadas. Onde este documento diz "sem G2", leia: sem G2 aprovado, a implementação segue por fatias reversíveis; G3/G4 continuam exigindo evidência.

## 4. Teste de reconstruibilidade (§10.5)
**Revisão em andamento:** #1101 já avaliou a versão anterior (`16d81344`) e pediu revalidação da versão corrigida em SHA candidato; a avaliação anterior não aprova este dossiê. A revisão deve responder: qual a primeira jornada; quem é a autoridade de cada dado ([01](01-Identidade-fronteiras-e-visao.md) §6); como identidade/audience/grants se compõem; o que acontece offline e sem Hub/Mai/rede; como instalar, atualizar e recuperar; qual o limite Hub Eco × Lunet Hub; como distinguir cliente Mai e serviço; como funcionam convite/sync; como se preserva Mensagens sem segunda autoridade; e o que acontece com o código do painel dev. Evidências de processo/gate devem linkar [ADD-0035 — automação plena sem validação no aparelho](../../governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md) explicitamente.

## 5. Riscos principais
R1 acoplamento Hub/produtos (testar standalone); R2 perda de dados no sync (conflitos/restore); R4 assinaturas e migração do próprio Hub (provas de atualização); R5 arquitetura prematura (NN-020/022); R6 Qnax insuficiente (medir antes); R-ANDROID restrições de instalação fora das lojas ([06](06-Seguranca-privacidade-desempenho-e-operacao.md) §5); R-HUB-1 duas autoridades de papel do Hub no registro (DP-01); R-HUB-2 catálogo de releases invisível para o Numa (H1).

## 6. Observações de processo
- Concorrência: PRs ativos em outras frentes não são interrompidos; este dossiê não toca código, workflows ou `ecosystem.json`.
- Um agente não responde as DP no portal nem cria a Issue de resposta (MANIFEST §23.2).
- Handoff desta missão: a integração deve registrar `docs_consulted` e NN considerados (NN-001, 002, 003, 006, 007, 009, 010, 011, 016, 017, 018, 020, 021, 022, 023).
