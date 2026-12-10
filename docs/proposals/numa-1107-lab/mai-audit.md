# Auditoria: a IA do Numa vindo da infraestrutura da Mai (Prova B, pré-requisito)

Missão #1107 (G2 dispensado, não aprovado). Snapshot de leitura de código em `cfd4773`; o estado vivo é o do repositório.
Fontes normativas lidas: AGENTS.md §1.3, DEC-0050/ADD-0027/ADR-0033, `docs/architecture/audits/ai-unification-2026-10-16.md`,
`docs/eco/15-Mai.md`, `docs/eco/17-Contratos.md` (Mensagens, Job), ADR-0052/DEC-0070, ADR-0053, NN-001/002/003/016/022.

## O que existe hoje

| Peça | Onde | Natureza | Serve a "tarefa assíncrona durável, com ferramentas, que grava notas editáveis no Numa com aprovação e auditoria"? |
|---|---|---|---|
| Laço do assistente do Numa | `apps/urbe/csharp/src/Urbe.Core/Assistant/*` (`AssistantAgent` 1440 linhas, `AssistantRunJournal`, ferramentas, delegação) + `Urbe.Android/AssistantRunService` | Laço interativo no aparelho; diário de execução append-only local (efeitos verificados por caminho/revisão), serviço em primeiro plano no Android | **Não** como execução durável: morre com o processo/aparelho; é referência funcional/UX (ADD-0027). Fica como está (offline, sem Mai). |
| `AgentRuntime.Core` | `apps/ecosystem-ai/src/AgentRuntime.Core` (+ projeção `platform/agent-runtime/projection.py` para o Lunet) | Laço em memória com log de eventos, reserva/liquidação de orçamento (`Ledger`), bloqueio/retomada, ferramentas e permissões | Parcial: tem eventos e orçamento, **não** tem fila durável com lease/fencing nem worker; ADR-0033 proíbe trocar o laço do Numa sem paridade. |
| `platform/agent-runtime` | só `ARCHITECTURE.md` + `projection.py` | Documento e gerador de cópia; **não é um runtime** | Não. |
| **Mai** (`apps/institution`, antes Instituição) | `Institution.Core` + `Institution.Server` (SQLite WAL), 44 testes | O runtime real de execução durável (ADR-0052/DEC-0070, aceito, laço próprio) | **Sim, em quase tudo** (abaixo). |

Capacidades da Mai verificadas no código (`Institution.Core`):

- **Fila durável**: tabela `jobs` com lease, `fence` (fencing token) e `attempts`; `Worker.TryClaim` retoma lease vencido (worker morto), `AgentRunner` faz um passo por lease e checkpoint transacional por chamada de ferramenta; `Fenced(...)` recusa escrita de worker que perdeu o lease. `executions` guarda estado (`queued/acquired/running/waiting/completed/failed/cancelled`), `wait_reason`, `checkpoint`, `usage`.
- **Idempotência**: `EnqueueRun(dedupe)` (chave única em `jobs`), tabela `idempotency` por (chave, principal) no kernel, chave de chamada de ferramenta `execução:passo:índice`.
- **Ferramentas e permissões**: `Platform.Execute` é a única porta (humano e agente); `grants` (ação × escopo `instance`/`org:<id>`), revalidados a cada chamada e a cada passo, inclusive em run retomado; revogação vale para trabalho já enfileirado (teste A04).
- **Aprovação**: `approvals` presa ao hash canônico de ação+parâmetros+solicitante, de uso único; o run entra em `waiting` e libera o worker.
- **Custo e orçamento**: `resource_accounts` (escopos `agent:`, `org:`, `instance`, unidades que não se misturam), reserva antes da chamada, liquidação depois, uso desconhecido cobra a reserva cheia, custo desconhecido bloqueia; `usage_entries` é o livro de custo por execução. Esgotar vira `waiting` com `budget_*` e retoma ao ajustar saldo.
- **Auditoria**: `audit` append-only (triggers recusam UPDATE/DELETE); `exec_log` público por execução.
- **Provedor falso**: `ScriptedModel`/`IModelAdapter` nos testes (declarado como simulado; nunca evidência de IA real). Sem chave real nem chamada paga.
- Sem dependência do Hub nem de outro Product (NN-002/003/023).

## O que falta (lacunas reais)

1. **Nenhuma ponte Mai → Numa.** A Mai não sabe falar com o eco-sync; o Numa não sabe pedir trabalho à Mai. Nenhuma ferramenta de agente grava em espaço do Numa.
2. **Escopo de concessão só por organização.** Não há "gravar só neste espaço"; precisa mapear espaço → organização da Mai (vínculo) e checar o caminho dentro de uma pasta designada.
3. **Orçamento por trabalho.** Os escopos de conta são agente/organização/instância; falta o escopo `job:` para parar um pedido específico.
4. **Projeção de estado do pedido** (`queued/running/waiting-approval/blocked/done/failed`) e **livro de artefatos** por pedido, para o cliente reabrir e ver o que foi entregue.
5. **Contrato** do pedido (Numa pede, Mai executa) e **perfil do registro `numa.note`** para escritores que não são o Numa (id, revisão por conteúdo): hoje só existe no código do Numa.
6. Sem identidade/IdP real, sem TLS, sem transporte do pedido do aparelho à Mai (decisões abertas em ADR-0053 e ECO-DP). Sem DEVICE.

## Conclusão

Não há motivo para um terceiro runtime nem para estender o laço do Numa: o executor durável com ferramentas, aprovação, orçamento e auditoria **já é a Mai**. A fatia mínima honesta é uma **ponte fina dentro da Mai** (`apps/institution`): vínculo espaço↔organização, ferramenta `numa.notes.write` que grava pelo contrato de fio eco-sync v1 como principal com token de escopo restrito, pedido durável `numa.jobs.*` com livro de artefatos e orçamento por pedido. Nada é extraído para `platform/` (NN-022: um só consumidor, a Mai); o contrato do pedido fica no Product, com ADR Proposto. O Numa continua funcionando sem Mai e sem IA (NN-003); o Numa recebe as notas como notas comuns, pelo sync que já existe.
