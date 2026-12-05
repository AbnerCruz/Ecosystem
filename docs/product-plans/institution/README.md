# Mai (Instituição) — dossiê de fundação

> **Estado deste dossiê: rascunho em construção, não normativo e não integrado.** Branch `claude/compassionate-lamport-911dhq`, a partir do checkpoint `2009f58`. Frente #1099 da missão #1095. Base auditada: `main` `69838fca778c9f46d09de7b7577e37d4a96384b8`. Nenhum gate (G1–G4) está declarado completo.

Mai é o nome público do Product de ID técnico `institution` (DEC-0072 / [ADD-0038](../../governance/addenda/ADD-0038-fundacao-eco.md)). Paths, pacotes, tags e IDs históricos permanecem (`apps/institution`, `io.ecosystem.institution`, `institution-v*`). O padrão de cobertura é o [dossiê Numa 00–10](../numa-dinamico/dossie/00-Indice.md).

## Precedência

Decisão registrada do proprietário > MANIFEST > ADRs aceitos (ADR-0052 / DEC-0070: loop próprio) > [docs/eco/15-Mai.md](../../eco/15-Mai.md) e [17-Contratos](../../eco/17-Contratos.md) > `apps/institution/SPEC.md` (M01–M18, evidência e base de estudo) > este dossiê > relatórios de investigação. Este dossiê **não decide** nada reservado ao proprietário e não substitui as fontes acima. Onde há contradição, ele a registra e aponta a autoridade.

## Legenda obrigatória de estado (vale para todos os documentos)

| Marca | Significado |
|---|---|
| **[main]** | Existe no código ou documento da `main` 69838fc. Foi lido, mas não necessariamente executado. |
| **[teste-declarado]** | Há teste automatizado no repositório. O resultado vem de handoff, PR ou relatório de terceiros e **não foi reproduzido** nesta missão (sem .NET SDK no ambiente). |
| **[candidata]** | Proposta deste dossiê ou de PR não integrado (#1092, #1093). Não existe na `main`. |
| **[não testado]** | Nenhuma prova automatizada, em aparelho, com IA real ou em servidor real. |
| **[lacuna]** | Nem mecanismo nem especificação suficiente. |

Todas as provas automatizadas existentes usam `ScriptedModel`, um modelo roteirizado (`apps/institution/tests/Institution.Tests/Harness.cs:12-48`, marcado "SIMULATED… never evidence of real AI"). Elas provam a plataforma, **não a capacidade da Mai de realizar uma missão**. Uma prova de capacidade só vale se a própria Mai, com IA real, executar a missão. Falha observada é dado, e roteiro externo (inclusive de agente de desenvolvimento) nunca substitui essa prova.

## Índice

| Doc | Conteúdo | Estado |
|---|---|---|
| [01-Auditoria-interna.md](01-Auditoria-interna.md) | Auditoria por subsistema (S1–S14), confronto com doc 15 e MAI-E01..E08, PRs relacionados | rascunho |
| [02-Perguntas-lacunas-e-requisitos.md](02-Perguntas-lacunas-e-requisitos.md) | Cobertura das perguntas do proprietário (#1099), princípio de prova, requisitos candidatos MAI-R01..R15, referência Temporal, pendências de G1 | rascunho |
| [03-Referencias-e-comunidades.md](03-Referencias-e-comunidades.md) | Referências (Temporal, LangGraph, MCP, A2A, AutoGen/MAF, CrewAI, n8n, Odoo/ERPNext, GitHub/Linear, Claude Code/Codex, Devin, Dots/Grok Bot) com licença, adotar/rejeitar e confiança; escuta de comunidades | rascunho |
| [04-Identidade-produto-e-jornadas.md](04-Identidade-produto-e-jornadas.md) | Identidade, público, produto acabado, jornadas J1–J9, UX, acessibilidade e estados visíveis | rascunho |
| [05-Dominio-estados-e-falhas.md](05-Dominio-estados-e-falhas.md) | Entidades, máquinas de estado, invariantes I1–I17, modos de falha F1–F29, MAI-R16..R24 | rascunho |
| [06-Arquitetura-dados-e-operacao.md](06-Arquitetura-dados-e-operacao.md) | Subsistemas e ownership, ADR-0052, dados, migração, backup, offline/online, operação e limites, MAI-R40..R47 | rascunho |
| [07-Seguranca-permissoes-e-integracoes.md](07-Seguranca-permissoes-e-integracoes.md) | Autoridade, permissões delegáveis, segurança, privacidade, direitos/proveniência, integrações por contrato Eco, agentes externos, MAI-R48..R56 | rascunho |
| [08-Matriz-de-capacidades-e-validacao.md](08-Matriz-de-capacidades-e-validacao.md) | Matriz MAI-E × MAI-R × estado × prova; missões de prova PV-01..13 pela própria Mai; falha como dado | rascunho |
| [09-Confronto-roadmap-e-mandato.md](09-Confronto-roadmap-e-mandato.md) | Contradições C1–C14, decisões pendentes propostas, roadmap proposto F0–F6 (autoridade: `apps/institution/ROADMAP.md`), mandato e gates | rascunho |

### Mapa de IDs de requisito

MAI-R01..R15 em 02 §3 · MAI-R16..R24 em 05 §8 · MAI-R40..R47 em 06 · MAI-R48..R56 em 07. A faixa R25..R39 não é usada. Matriz única em 08 §3. Decisões pendentes propostas aparecem em 04, 05 e 09, mas **nenhuma está registrada em `decisions.json`**: cabe ao proprietário decidir.

## Retomada

Para retomar, leia este README, depois 02 (princípio de prova), 08 (matriz) e 09 (mandato e gates); 01 e 03–07 são a base de evidência. O próximo passo está registrado na Issue #1099. Os PRs #1092 e #1093 pertencem a outra sessão. Eles são só lidos e precisam ser reconciliados quando forem integrados, porque números de linha de `apps/institution` podem mudar.
