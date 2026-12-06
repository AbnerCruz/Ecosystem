# 09 — Confronto crítico, roadmap proposto, mandato e gates

> Parte do [dossiê Mai](README.md), como especificação candidata, não normativa. Marcas: **[main]**, **[teste-declarado]**, **[candidata]**, **[não testado]**, **[lacuna]**. Este documento **não decide** nada reservado ao proprietário e **não substitui** o ROADMAP do Product: a autoridade de escopo e IDs é [`apps/institution/ROADMAP.md`](../../../apps/institution/ROADMAP.md). O que aparece aqui como roadmap é **proposta** a ser levada a esse arquivo por quem tem autoridade, em missão própria.
> Fontes: [01](01-Auditoria-interna.md), [02](02-Perguntas-lacunas-e-requisitos.md), [06](06-Arquitetura-dados-e-operacao.md), [07](07-Seguranca-permissoes-e-integracoes.md), [08](08-Matriz-de-capacidades-e-validacao.md), [protocolo §10](../../governance/protocolo-estudo-desenvolvimento.md), [ADD-0034](../../governance/addenda/ADD-0034-autonomia-integracao-releases.md), [ADD-0035](../../governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md), [ADD-0038](../../governance/addenda/ADD-0038-fundacao-eco.md).

## 1. Decisões vigentes e alternativas rejeitadas

| Decisão | Registro | Alternativas rejeitadas (com razão registrada) |
|---|---|---|
| Product independente, servidor C# + SQLite, loop de agentes próprio, sem extração | ADR-0052 (Aceito), DEC-0070 `decided` 03/12/2026 | Montar sobre `AgentRuntime.Core` (muda contrato dele sem dois consumidores, NN-022); orquestrador externo Temporal/LangGraph/CrewAI (Postgres, Python, infra; não resolve autoridade central) |
| Cliente Android nativo, sem WebView/PWA | ADR-0052 | WebView/PWA (contraria a direção de cliente nativo) |
| Sandbox por `bwrap`, sem Docker obrigatório | ADR-0052 | Docker (pesado para hosts pequenos); execução sem isolamento (nunca) |
| Um adaptador OpenAI-compatível `/chat/completions`; custo desconhecido bloqueia | ADR-0052 | Fornecedor obrigatório; intermediar assinatura de chat (SPEC:29, proibido sem autorização comprovada) |
| APK assinado com chave beta **pública** versionada | DEC-0071 | Chave privada do proprietário via segredos (provaria autoria, exigiria custódia) |
| Nome público Mai; IDs, paths, tags e pacotes históricos preservados | DEC-0072, ADD-0038 | Renomear repo/pacote/tag por efeito de marca |
| Sem receitas organizacionais | `apps/institution/AGENTS.md:5` | Equipe de teste pré-definida (PR #1091, fechado sem merge) |
| Celular não é host 24/7 | ADR-0052 | Termux/Android como servidor |

Referências externas já estudadas e **não adotadas como dependência**: Temporal (mecanismo de replay e task queue; não garante efeito no máximo uma vez, reforçando MAI-R03), MCP e A2A (referência de contrato, ver [07](07-Seguranca-permissoes-e-integracoes.md) §5). Nenhuma extração ou dependência nova é proposta (NN-020, NN-022).

## 2. Contradições encontradas (apontadas, não resolvidas)

| # | Contradição | Fontes | Natureza | Quem resolve |
|---|---|---|---|---|
| C1 | `README.md:6` e `ROADMAP.md:4` dizem **44** testes; `RELATORIO-DE-TESTES.md` e o handoff dizem **46**; o commit `3711beb` dizia 44; PRs abertos dizem 49 e 56 | `apps/institution/{README,ROADMAP}.md`; 01 §0.3 | Documental, NN-001 | Missão de produção: reconciliar após rodar o baseline |
| C2 | README declara "a decisão pendente é a DEC-0070"; DEC-0070 está `decided` e o ROADMAP marca `[x]` | `README.md:11`; `decisions.json` | Estado volátil duplicado (NN-001, ADR-0010) | Missão de produção |
| C3 | ADR-0052 diz "Opção 2, como proposta" no corpo e "Aceito" no Status | `docs/adr/0052-…` | Texto × status | Ver DP-MAI-01 |
| C4 | DEC-0070 foi decidida pelo agente sob delegação ("a decisão você toma", 03/12/2026) | `decisions.json` | Autoridade da decisão: o texto registra delegação do proprietário, e a regra do repositório diz que decisão do proprietário não é respondida por agente (AGENTS.md §3) | **Decisão pendente DP-MAI-01** |
| C5 | O contrato original do MVP (`02-MVP-Plataforma-Institucional.md`) e o relatório não existem no repositório; ADR-0052, SPEC e FONTES os citam como fonte; os IDs A01–A26 dos testes só são verificáveis contra um documento ausente | 01 §0.2 | Rastreabilidade (NN-009, NN-021) | Proprietário fornece/ratifica, ou a SPEC passa a ser a fonte (DP-MAI-02) |
| C6 | 2.526 arquivos `bin/obj` rastreados (~97 MB; inclui APK e binários), apesar do `.gitignore`; #1091 os removia e foi fechado; #1092 não os remove | 01 §0.3, S13 | Dívida de repositório | Missão própria (NN-013, não misturar com feature) |
| C7 | `network_security_config.xml:6` permite texto claro global, enquanto o comentário diz "HTTPS everywhere" | 01 §S12 | Código × intenção | DP-MAI-04 |
| C8 | `limits` do grant existe no modelo e no doc 15, mas nunca é lido | 01 §S7 | Promessa sem efeito | Decisão de desenho (aplicar ou remover) dentro de R15 |
| C9 | Doc 15 (`Organization` com `owner` e `policies`) × código (sem owner por organização, sem policies); `Participant` como conta Eco × principal local | 01 §2.1 | Doc de destino × implementação | Normal para destino; entra em G2 da fatia |
| C10 | Estados de missão `failed`, `blocked`, `waiting_approval` são descritos na UI, mas nunca atribuídos; `Commands.Work.cs:13` lista `blocked` e `waiting_approval` como estados abertos, enquanto `failed` aparece no front-end | 01 §S3; conferência do código registrada em #1101 REV-028 | Código × doc 15 | R10 |
| C11 | Nome de produto: `ecosystem.json` ainda registra "Plataforma Institucional"; código/UI/AGENTS dizem "Instituição"; público é Mai | 01 §2.2 | Transição de marca | Permitido por ADD-0038/18-Transicao; reconciliar quando houver fatia de UI |
| C12 | Comentário em `Db.cs:6` cita "ADR-0001 of this Product" sem documento correspondente | 01 §5.12 | Referência morta | Missão de produção |
| C13 | Dois arquivos `ADD-0035-…` em `docs/governance/addenda/` (automação plena e lunet sem espelho) | `ls` | Colisão de ID fora do escopo Mai; **FATO** observado de passagem, **INFERÊNCIA** de impacto | Dono da governança; não tratado aqui |
| C14 | `Instalação limpa` e UX estão em PRs abertos que tocam arquivos comuns | 01 §3 | Concorrência | Integrador automático |

## 3. Decisões pendentes propostas ao proprietário (sem resolvê-las)

Cada uma deve entrar no portal como decisão `pending` com `related`, conforme AGENTS.md §3, **por quem tem esse papel**. Esta frente apenas formula.

| ID provisório | Pergunta | Alternativas | Efeito sobre o dossiê |
|---|---|---|---|
| **DP-MAI-01** | A DEC-0070, tomada por delegação, vale como decisão do proprietário, ou deve ser ratificada? Como corrigir o ADR-0052 (texto "como proposta")? | (a) ratificar e corrigir o texto; (b) reabrir; (c) manter e anotar a delegação | Hoje o dossiê trata a decisão como vigente e a contradição como pendente (C3, C4) |
| **DP-MAI-02** | A SPEC M01–M18 passa a ser a fonte dos requisitos de aceite no lugar do MVP ausente? Ou o proprietário reenvia o MVP? | (a) SPEC como fonte; (b) restaurar o MVP no repositório; (c) rastrear A01–A26 como histórico | Rastreabilidade dos testes (C5) |
| **DP-MAI-03** | Modelo de autoridade: o dono permanece root, ou passa a ser credencial de recuperação com operação por delegados? Aprovador delegável? Múltiplos donos? | (a) manter; (b) root só de recuperação; (c) desenho próprio | R48, R49, R11; MAI-E08 |
| **DP-MAI-04** | Android: texto claro permitido só em rede privada declarada, ou TLS obrigatório? | (a) lista de redes privadas; (b) TLS sempre; (c) manter | R50, C7 |
| **DP-MAI-05** | Política de orçamento padrão: sem conta aplicável é "sem limite" por escolha explícita, ou conta padrão obrigatória? (sem limitador arbitrário, mas sem ilimitado implícito) | (a) conta padrão configurável; (b) manter ilimitado documentado; (c) exigir confirmação na instalação | R12, P4 |
| **DP-MAI-06** | Consequência local da identidade humana: a Mai espera Identity/Invitation do Eco ou ganha um convite local transitório? A pergunta transversal sobre emissor/owner do serviço e principal é [ECO-DP-01/03](../../eco/17-Contratos.md#pendências-técnicas-sem-duplicar-decisões); esta DP não duplica essas alternativas. | (a) esperar; (b) convite local transitório com migração para Eco; (c) só token | R11, R43; consequência da decisão transversal e de contratos Eco |
| **DP-MAI-07** | Remoção dos arquivos `bin/obj` da árvore (e, ou não, do histórico, NN-012) | (a) remover da árvore; (b) reescrever histórico (não recomendado); (c) manter | R47, C6 |
| **DP-MAI-08** | Critério para abrir uma Extraction Review com o `AgentRuntime.Core` | (a) só com segundo consumidor real; (b) agendar estudo; (c) nunca | NN-022; sem efeito imediato |
| **DP-MAI-09** | Provedor e orçamento para as missões de prova C: o proprietário fornece credencial e teto | (a) fornece; (b) adia | Bloqueia só o nível C (A07/A12) |
| **DP-MAI-10** | Estágio de distribuição da Mai (alfa/beta/estável) | pertence exclusivamente ao proprietário (ADD-0034) | Nenhum: agente não decide |

## 4. Roadmap proposto por fatias verticais

**Autoridade:** [`apps/institution/ROADMAP.md`](../../../apps/institution/ROADMAP.md). Este roadmap é **proposta [candidata]** a ser transposta lá (com IDs e Issues) por missão autorizada. Não é roadmap concorrente. Ordem por **dependência**, sem prazo. Cada fatia é vertical (do dado à interface e à prova) e só começa com **G2 da fatia**.

| Fatia | Conteúdo | Requisitos | Depende de | Prova de saída |
|---|---|---|---|---|
| **F0 Baseline e higiene** | Rodar os 46 casos e `Check.cs` e registrar com SHA; reconciliar C1, C2, C12; resolver DP-MAI-01/DP-MAI-02/DP-MAI-07 | — | SDK disponível; decisões DP-MAI-01, DP-MAI-02, DP-MAI-07 | A (resultado real do baseline) |
| **F1 Confiabilidade da execução** | Efeito externo no máximo uma vez ou `indeterminate`; estados `blocked/failed/waiting_approval` na missão; vigia de reservas; aprovação atômica e espera com prazo; migração de esquema com backup prévio | R03, R10, R12, R49, R40 | F0 | A (testes que injetam crash entre efeito e registro) e B (`kill -9` real) |
| **F1b Primeira prova C de dados** (**em paralelo a F1**) | Smoke com provedor real, PV-01, PV-05, PV-06, PV-07, PV-10 para gerar dados reais de falha **antes** de decidir desenho | R01, R06, R07, R12, E06 | DP-MAI-09 (credencial) | C com registro de falha como dado |
| **F2 Autoridade** | `limits` aplicado ou removido; grant por recurso; pedido de recurso; delegação por mensagem sob grant; aprovador delegável; múltiplos principais de gestão | R15, R07, R08, R48, R11 (local) | F1, DP-MAI-03, DP-MAI-05 | A + C (PV-05) |
| **F3 Verificação, contexto e memória** | Verificação independente de conclusão; gestão de contexto; investigação/planejamento; memória revisada e injetada; retenção | R13, R05, R04, R09, R41 | F2 | A + C (PV-02, PV-08, PV-09) |
| **F4 Operação real** | Instalação verificada em host limpo (x64/arm64), restore em máquina limpa, backup agendado e em fluxo, observabilidade e custo total, sandbox endurecido, transporte e cache do cliente, fila offline do cliente | R42, R45, R46, R52, R50, R51, R53, R44 | F1; DP-MAI-04 | B; observação D complementar e não bloqueante |
| **F5 UX e cliente** | Reconciliar #1092 e #1093 (assistente pessoal, seletores, consumo, subtarefas); telas de gatilhos, memória, ferramentas; adaptação de tela | (UX do doc 05 quando existir) | #1092/#1093 integrados | A; observação D complementar, sem etapa manual de aceite |
| **F6 Integração Eco** | Identidade e convites; capabilities e `ResourceRef`; Numa e Lunet por contrato; proveniência e direitos; agente externo como principal; migração de instância e identidade | R14, R54, R55, R56, R43, R11 | Contratos Eco (17) congelados, consumidores reais, DP-MAI-06 | A + C (PV-11) |

**INFERÊNCIA sobre o caminho crítico:** F1 e F1b alimentam tudo; sem eles, qualquer prova C futura mede falhas de plataforma conhecidas e não capacidade. F6 depende de trabalho de outros Products e dos contratos Eco, portanto não deve bloquear F1–F4.

## 5. Mandato da próxima missão de produção (proposta)

**Natureza.** Missão de **produção**, após G2 da fatia, aberta por quem tem autoridade de mandato. Esta frente documental **não autoriza** nenhum código.

**Escopo proposto (primeira missão): F0 + F1.**
1. **F0.** Obter .NET SDK (impedimento observado: proxy recusou `builds.dotnet.microsoft.com`; na missão de produção declarar o impedimento ou usar ambiente que tenha o SDK). Rodar `dotnet test apps/institution` e `dotnet run tests/consistency/Check.cs`; registrar SHA, contagem, pulos (bwrap) e o modelo (`ScriptedModel`). Reconciliar C1, C2, C12 no `README`/`ROADMAP` do Product, preservando a regra de estado volátil (uma autoridade só, ADR-0010).
2. **F1.** Fatias verticais com TDD: (a) teste que interrompe entre efeito e registro e prova a não repetição de `exec.run`/`web.fetch`/`files.write`; (b) falha de execução leva a missão a `blocked`/`failed` com causa e progresso preservado; (c) vigia de reservas órfãs; (d) aprovação atômica e prazo de espera; (e) mecanismo de migração de esquema, com backup prévio e rejeição de meia-migração.
3. **Registro.** Handoff em `docs/governance/handoffs/` com `base_commit`, documentos normativos consultados e `NN` considerados; `reuse_assessment`; `known_issues` com o que não foi testado em B/C/D.

**Fora do escopo:** reintroduzir receita de equipe; extrair o loop para `platform/` (NN-022); qualquer modificação da Qnax; mudar estágio; integrar contratos Eco; remover `bin/obj` do histórico; tocar `apps/` de outros Products; resolver DP-MAI-01–DP-MAI-10.

**Restrições.** NN-001 (autoridade única), NN-002/003/023 (sem dependência de outro Product ou do Hub), NN-011 (mudança arquitetural exige ADR; aqui, o esquema versionado e os estados de missão devem ter registro), NN-013 (higiene do repositório em PR separado), NN-017/[ADD-0035 — automação plena](../../governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md) (nunca alegar aparelho; CI e headless não são D).

**Critério de sucesso da missão (proposta).** Todos os requisitos F0/F1 com aceite A satisfeito e o aceite B em host real, **ou** impedimento do B explicitamente declarado; baseline reproduzido; contradições C1, C2, C12 resolvidas ou registradas; nenhum nível C alegado sem missão real da Mai com registro (ver [08](08-Matriz-de-capacidades-e-validacao.md) §5.2).

**Frente paralela independente.** F1b depende só de credencial (DP-MAI-09) e de um host; não depende de F0/F1 e deve ser feita para colher dados reais.

## 6. Gates G1–G4 da frente Mai: o que falta

Definições: [protocolo §10.3](../../governance/protocolo-estudo-desenvolvimento.md). **Nenhum gate é declarado completo.**

| Gate | Situação | O que falta |
|---|---|---|
| **G0 mandato** | Issue #1099 e comentários do proprietário definem escopo e perguntas Q0..Q13 | Nada além de registrar o mandato da missão de produção (§5) quando for aberta |
| **G1 entendimento** | **Incompleto.** 03–05 foram escritos em paralelo com 06–09; esta revisão editorial verificou suas referências cruzadas principais e identificou os pontos de integração que dependem do contrato 17. A revisão independente #1101 deve revalidar coerência e reconstruibilidade neste SHA | (1) baseline dos 46 testes e `Check.cs` reproduzidos num ambiente com SDK; não executados nesta missão; (2) resposta independente #1101 ao SHA corrigido; (3) pesquisa externa apoiada por fontes primárias completas (alguns hosts permaneceram inacessíveis e a confiança das fontes secundárias está indicada em 03); (4) escuta de comunidades (Q13) com fontes primárias suficientes; (5) reconciliação com #1092/#1093 após resolução dos PRs; (6) handoff atualizado |
| **G2 produção (por fatia)** | **Não alcançado** para nenhuma fatia | Por fatia: especificação suficiente (requisitos com aceite e método de prova já esboçados em 02/06/07/08), arquitetura e contratos justificados, riscos tratados, decisões DP-MAI-01–DP-MAI-10 relevantes registradas, ADR para esquema versionado e estados de missão (NN-011); para F6, contratos Eco congelados e consumidores reais |
| **G3 integração da missão documental** | Aplicável aos documentos candidatos desta missão, não às fatias de app | revisão independente e coerência transversal documentais, referências válidas, Definition of Done e checks requeridos; integração pelo processo oficial. G3 técnico de cada fatia de app futura continua condicionado ao respectivo escopo, CI e evidências |
| **G4 lançamento** | Fora do alcance | Estágio definido pelo proprietário (DP-MAI-10); artefato e provas de distribuição, migração e recuperação (R40, R42, R45); prova C real; questões sem validação em aparelho registradas em `known_issues` ([ADD-0035 — automação plena](../../governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md)), sem etapa de validação humana pendente |

## 7. O que ficou como lacuna nesta frente

- Resultado de qualquer teste, build ou execução (sem SDK).
- Requisitos MAI-R25..R39 não são definidos; a faixa está reservada e sem requisito canônico atual.
- Contrato original do MVP (ausente do repositório).
- Verificação independente (#1101) e teste de reconstruibilidade.
- Escuta de comunidades com evidência primária, e a página indicada da Temporal (proxy 403).
- Comportamento com IA real em qualquer cenário.
