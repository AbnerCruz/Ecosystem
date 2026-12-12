# Contrato do pedido `eco-job.numa-artifacts.v1` (lado do Numa)

Descrição versionada do que o Numa (`Urbe.Core.Mai`) fala e espera, escrita só pelo contrato (NN-002, NN-007): o Numa não referencia projeto nem código de quem executa o trabalho. Estado: **proposto** (ADR-0054, G2 dispensado, não aprovado). Transporte de desenvolvimento: HTTP com token de portador em loopback.

## Chamadas (todas `POST api/v1/commands/{nome}`, corpo JSON, `Authorization: Bearer <token>`; resposta `{"data":…}` ou `{"error":{"code","message"}}`)

| Nome | Entrada | Saída |
|---|---|---|
| `numa.jobs.submit` | `job_key` (chave de idempotência), `link_id`, `agent_id`, `brief`, `expected_paths[]`, `budget[{unit,amount}]` | o pedido (abaixo); `duplicate:true` se a mesma chave com o mesmo conteúdo já existia; `idempotency_conflict` se a chave nomeia outro pedido |
| `numa.jobs.list` / `numa.jobs.get` | `link_id` / `id` | lista de pedidos / um pedido |
| `numa.links.list` | nada | vínculos visíveis (`id`, `space`, `path_prefix`, `state`); usado por "Testar conexão" |
| `approvals.decide` | `id`, `decision: approved\|rejected` | exige a pessoa dona da Mai |
| `executions.cancel` | `id` (o `execution_id` do pedido) | cancela |

## O pedido (resposta)

`contract`, `id`, `job_key`, `execution_id`, `state`, `wait_reason`, `error`, `result`, `expected_artifacts[]`, `missing_artifacts[]`, `artifacts[{path,record_id,content_sha256,revision,seq,outcome,detail,at}]`, `pending_approvals[{id,action,params}]`, `cost{unidade:valor}`, `budget[{unit,limit,remaining,reserved}]`, `cost_ledger[]`, `created_at`, `updated_at`.

Estados: `queued`, `running`, `waiting-approval`, `blocked` (com `wait_reason` começando em `budget` = parou no limite de custo), `done`, `failed`, `cancelled`.

## Regras que o Numa conta ter (e testa)

1. `done` só existe com **todas** as `expected_artifacts` confirmadas gravadas (`outcome: written` no livro de artefatos); senão o estado é `failed` com `artifacts_unconfirmed`. O que o modelo diz no fim não conta.
2. Notas entregues vão só para a pasta designada do vínculo e chegam ao Numa **pela Sincronização** (`numa.note` do contrato de fio eco-sync v1, perfil `numa.note-write`), como notas comuns. Nota editada pela pessoa nunca é sobrescrita (`conflict`).
3. A mesma `job_key` com o mesmo conteúdo é o mesmo pedido, antes e depois de terminar.
4. O limite de custo é por pedido e rígido; esgotado, o pedido para (`blocked`) até a dona aumentá-lo.
5. Sem Mai, ou sem resposta, o Numa funciona por inteiro (NN-003): o cliente é opt-in, desligado por padrão, com token em armazenamento privado do aparelho (nunca no vault).
