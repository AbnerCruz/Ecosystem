# Mai (Instituição) — dossiê de fundação

> **Estado:** especificação candidata, não normativa. Este dossiê descreve direção e requisitos propostos; não demonstra implementação, teste ou gate concluído. O estado de branches, commits, revisão e integração pertence às Issues e aos handoffs, não a este documento.

Mai é o nome público do Product de ID técnico `institution` (DEC-0072 / [ADD-0038](../../governance/addenda/ADD-0038-fundacao-eco.md)). Paths, pacotes, tags e IDs históricos permanecem (`apps/institution`, `io.ecosystem.institution`, `institution-v*`). O padrão de cobertura é o [pacote original do dossiê Numa 00–10](../numa-dinamico/dossie/00-Indice.md).

## Precedência

Decisão registrada do proprietário > MANIFEST > ADRs aceitos (ADR-0052 / DEC-0070: loop próprio) > [docs/eco/15-Mai.md](../../eco/15-Mai.md) e [17-Contratos](../../eco/17-Contratos.md) > `apps/institution/SPEC.md` (M01–M18, evidência e base de estudo) > este dossiê > relatórios de investigação. Este dossiê **não decide** nada reservado ao proprietário e não substitui as fontes acima. Onde há contradição, ele a registra e aponta a autoridade.

## Legenda obrigatória de estado (vale para todos os documentos)

| Marca | Significado |
|---|---|
| **[main]** | Existe no código ou documento da `main` observada na revisão indicada pelo handoff. Foi lido, mas não necessariamente executado. |
| **[teste-declarado]** | Há teste automatizado no repositório. O resultado vem de handoff, PR ou relatório de terceiros e **não foi reproduzido** nesta missão (sem .NET SDK no ambiente). |
| **[candidata]** | Proposta deste dossiê ou de outra fonte ainda não adotada como regra normativa. |
| **[não testado]** | Nenhuma prova automatizada, em aparelho, com IA real ou em servidor real. |
| **[lacuna]** | Nem mecanismo nem especificação suficiente. |

Todas as provas automatizadas existentes usam `ScriptedModel`, um modelo roteirizado (`apps/institution/tests/Institution.Tests/Harness.cs:12-48`, marcado "SIMULATED… never evidence of real AI"). Elas provam a plataforma, **não a capacidade da Mai de realizar uma missão**. Uma prova de capacidade só vale se a própria Mai, com IA real, executar a missão. Falha observada é dado, e roteiro externo (inclusive de agente de desenvolvimento) nunca substitui essa prova.

## Índice

| Doc | Conteúdo | Estado |
|---|---|---|
| [01-Auditoria-interna.md](01-Auditoria-interna.md) | Auditoria por subsistema (S1–S14), confronto com doc 15 e MAI-E01..E08, PRs relacionados | candidata |
| [02-Perguntas-lacunas-e-requisitos.md](02-Perguntas-lacunas-e-requisitos.md) | Cobertura das perguntas do proprietário (#1099), princípio de prova, requisitos candidatos MAI-R01..R15, referência Temporal, pendências de G1 | candidata |
| [03-Referencias-e-comunidades.md](03-Referencias-e-comunidades.md) | Referências (Temporal, LangGraph, MCP, A2A, AutoGen/MAF, CrewAI, n8n, Odoo/ERPNext, GitHub/Linear, Claude Code/Codex, Devin, Dots/Grok Bot) com licença, adotar/rejeitar e confiança; escuta de comunidades | candidata |
| [04-Identidade-produto-e-jornadas.md](04-Identidade-produto-e-jornadas.md) | Identidade, público, produto acabado, jornadas J1–J10, UX, acessibilidade e estados visíveis | candidata |
| [05-Dominio-estados-e-falhas.md](05-Dominio-estados-e-falhas.md) | Entidades, máquinas de estado, invariantes I1–I17, modos de falha F1–F29, MAI-R16..R24 e R57–R58 | candidata |
| [06-Arquitetura-dados-e-operacao.md](06-Arquitetura-dados-e-operacao.md) | Subsistemas e ownership, ADR-0052, dados, migração, backup, offline/online, operação e limites, MAI-R40..R47 | candidata |
| [07-Seguranca-permissoes-e-integracoes.md](07-Seguranca-permissoes-e-integracoes.md) | Autoridade, permissões delegáveis, segurança, privacidade, direitos/proveniência, integrações por contrato Eco, agentes externos, MAI-R48..R56 | candidata |
| [08-Matriz-de-capacidades-e-validacao.md](08-Matriz-de-capacidades-e-validacao.md) | Matriz MAI-E × MAI-R × estado × prova; missões de prova PV-01..14 pela própria Mai; falha como dado | candidata |
| [09-Confronto-roadmap-e-mandato.md](09-Confronto-roadmap-e-mandato.md) | Contradições C1–C14, decisões pendentes propostas, roadmap proposto F0–F6 (autoridade: `apps/institution/ROADMAP.md`), mandato e gates | candidata |

### Pesquisa organizacional — laboratório #1109

- [Organização dinâmica do trabalho humano–agente](../../../apps/institution/docs/research/organizacao-dinamica-de-agentes.md): estudo exploratório, dados de comunicação, análise de falhas e colaboração, composição agnóstica, continuidade, autoridade, hipóteses e provas propostas. Não é organograma predefinido nem alteração normativa.
- [Plano de retomada do Eco](../../proposals/eco-retomada-20261214/PLANO.md): aplicação contextual à #1107, sem ampliar a implementação integral da Mai nesta missão.

Revisar o dossiê e o diretório do produto confrontando o estudo com código, requisitos existentes e novas evidências; não presumir reescrita nem promover proposta a decisão. A pesquisa não bloqueia a entrega prioritária do Eco.

### Mapa de IDs de requisito

MAI-R01..R15 em 02 §3 · MAI-R16..R24 e R57..R58 em 05 §8 · MAI-R40..R47 em 06 · MAI-R48..R56 em 07. A faixa R25..R39 não é usada. Matriz única em 08 §3. Decisões pendentes propostas aparecem em 04, 05 e 09, mas **nenhuma está registrada em `decisions.json`**: cabe ao proprietário decidir.

## Retomada

Para retomar, leia este README, depois 02 (princípio de prova), 08 (matriz) e 09 (mandato e gates); 01 e 03–07 são a base de evidência. O estado e o próximo passo estão registrados na Issue #1099 e no handoff. PRs concorrentes devem ser conferidos pela referência e reconciliados quando aplicável, pois números de linha de `apps/institution` podem mudar.
