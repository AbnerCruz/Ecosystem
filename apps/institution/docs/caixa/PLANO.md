# Caixa simulado e folha fictícia — pesquisa, comparação e jornadas

Estado: beta, frente INST-5. **Tudo é SIMULADO.** Não há dinheiro real, banco, OAuth, Mercado Pago, PayPal, eSocial, cobrança ou credencial. O "provedor de pagamento" é uma tabela local (`cx_gateway_calls`) idempotente por chave. As fontes abaixo foram lidas só como referência de desenho; o que não foi confirmado está marcado.

## 1. Pesquisa e o que cada fonte ensina

| Fonte | O que observei (fato) | Decisão aqui |
|---|---|---|
| LangGraph, interrupts ([docs](https://docs.langchain.com/oss/python/langgraph/interrupts), [fórum: código antes do interrupt reexecuta](https://forum.langchain.com/t/pre-interrupt-code-re-runs-on-resume-anti-pattern-or-is-there-a-sanctioned-way-to-detect-resume/3809), [execução dupla](https://forum.langchain.com/t/twice-execution-of-agent-when-using-the-interrupt/2964)) | Ao retomar, o nó recomeça do início; efeito colateral antes do `interrupt()` repete, a menos que seja idempotente. A issue #7780 **não foi localizada** pela busca; não é citada como evidência. | Cada passo com efeito externo é gravado como intenção (`pending`) com chave estável antes de chamar o provedor; a retomada reutiliza a chave. |
| Paperclip ([README](https://raw.githubusercontent.com/paperclipai/paperclip/master/README.md)) | Agentes com papel, permissões e orçamento mensal; alertas e parada por limite; alegam checkout/orçamento atômico (não verificado no código). | Orçamento e dinheiro ficam em contas do ledger; autoridade vem só de concessões (já é regra do Product). |
| Formance Ledger ([idempotência](https://docs-git-main-formance.vercel.app/modules/ledger/working-with/idempotency), [source/destination](https://docs-git-main-formance.vercel.app/modules/ledger/core-concepts/source-destination)) | Postings origem→destino por ativo; transação agrupa postings; chave de idempotência devolve o resultado guardado e rejeita mesma chave com parâmetros diferentes; `reference` única. (Página em domínio de preview; conferir na oficial.) | Ledger de partidas dobradas, postings imutáveis (gatilhos bloqueiam UPDATE/DELETE), `idem_key` única por transação. |
| ERPNext/Frappe HR ([Payroll Entry](https://docs.frappe.io/hr/payroll-entry.md), [processar folha](https://docs.frappe.io/hr/how-to-process-payroll-in-erpnext), [bank entry](https://docs.frappe.io/hr/payroll-articles/make-bank-entry-from-payroll-entry)) | Fluxo: Payroll Entry → gerar holerites em rascunho → submeter (provisiona despesa) → lançamento bancário separado do pagamento. | Lote: rascunho → reservar (provisão) → aprovar → enviar → confirmar. Pagamento é etapa distinta do compromisso. |
| Mercado Pago ([split 1:N](https://www.mercadopago.com.br/developers/en/docs/checkout-api-orders/resources/split-payments-1-n), [idempotência obrigatória](https://www.mercadopago.com.br/developers/en/news/2023/01/04/Idempotency-key-usage-will-be-mandatory)) | `X-Idempotency-Key` obrigatório em pagamentos e estornos; 409 se a chave é reusada com outro corpo; 423 se concorrente; split por valor ou percentual; estorno por participante. | Chave por item (`payroll:<item>`), estorno por item, alocação por percentual em pontos-base. Nenhuma chamada real. |
| PayPal Payouts ([API](https://developer.paypal.com/api/payouts/customize.md), [países](https://developer.paypal.com/payouts/supported-features.md)) | `sender_batch_id` rejeitado se repetido em 30 dias; `PayPal-Request-Id` idempotente por 30 dias. **Suporte no Brasil não confirmado** (a busca não trouxe a tabela de países). | Só o desenho de idempotência de lote/item. Não depender dele para o Brasil sem confirmar. |
| OpenRouter, recarga automática ([termos espelhados](https://conductatlas.com/platform/openrouter/openrouter-terms-of-service/credit-expiration-and-auto-recharge/)) | Cobra cartão salvo quando o saldo cai abaixo de um limite que o usuário define. Limites exatos **não confirmados** (doc oficial não apareceu). | Recarga automática **não implementada**: seria cobrança real. Entra só como política futura do dono, e só com escalonamento. |
| eSocial / FGTS Digital ([manual doméstico](https://www.gov.br/esocial/pt-br/documentacao-tecnica/manuais/manual-do-esocial-empregador-domestico-versao-13-08-2026.pdf), [manual FGTS Digital](https://www.gov.br/trabalho-e-emprego/pt-br/servicos/empregador/fgtsdigital/manual-e-documentacao-tecnica/manual-do-orientacao-do-fgts-digital-versao-1-30-01-07-2025.pdf)) | Etapas: fechar a folha do mês, gerar guia (DAE no doméstico), pagar até o vencimento (dia 20 do mês seguinte, segundo fonte de terceiros; confirmar no manual). | Só referência de etapas para jornadas futuras. **Nada é enviado nem calculado** (sem encargos, sem impostos). |

Não foram contatadas comunidades.

## 2. Modelo implementado

- **Dinheiro:** inteiros em unidade mínima por moeda (`Money`: BRL 2, JPY 0, KWD 3). Texto de entrada estrito ("1000.00"), mais casas que a moeda → recusa, sem arredondar. Percentual em pontos-base com `Int128` e arredondamento para baixo (sobra fica na conta de origem). Sem `double`/`decimal` em valores.
- **Ledger:** `cx_accounts` (kinds `cash`, `holding` nunca negativos; `expense`; `external`), `cx_transactions` (chave de idempotência única, `reversal_of`), `cx_postings` (soma zero por moeda; sem conversão implícita). Append-only por gatilho.
- **Política configurável (só o dono):** `cash.policies.create` com evento (`inflow`|`transfer`), condições (`campo op valor`) e ações (`allocate`, `escalate`, `notify`). **Não existe política padrão:** sem política, entrada não aloca nada.
- **Escalonamento:** política com `escalate` transforma a movimentação em intenção `pending_owner` (única por `ref`); só o dono resolve (`cash.intents.resolve`), uma vez. O dono não escala para si.
- **Estados do item de folha:** `draft` → `reserved` → `pending` (enviado ao provedor simulado, resultado ainda não gravado) → `sent` → `confirmed`; `reversed` (estorno) a partir de reserved/sent/confirmed. `pending` bloqueia estorno (`outcome_unknown`) até reenviar.
- **Retomada:** `cash.payroll.send` grava a intenção, chama o provedor (idempotente por chave) e só então lança no ledger, em três transações. Queda no meio deixa `pending`; reexecutar não paga duas vezes.
- **Autoridade:** todos os comandos usam o registro (`Platform.Execute`): concessão por ação e organização, `requires_approval` com aprovação ligada ao hash, chave de idempotência do comando, auditoria. Criador do lote não aprova o próprio (o dono pode).
- **Rótulo:** toda resposta carrega `simulated: true` e `label: "SIMULADO"`; o texto de cada comando começa com `[SIMULADO]`.
- **Trilha:** eventos `cash.*` por organização (`cash.trail`) e a auditoria geral.

### Esquema e reversão

`Migrations.Current` continua 1. As tabelas `cx_*` são criadas com `CREATE TABLE IF NOT EXISTS` ao abrir o banco, sem alterar `schema_version`: um build antigo abre o mesmo banco e ignora as tabelas. Reverter = apagar as tabelas `cx_*` (estado SIMULADO, sem valor real). Backups (`VACUUM INTO`) as incluem. Se um dia o esquema precisar de migração formal, será outra decisão.

## 3. Jornadas

1. **Entrada sem regra:** dono (ou agente com `cash.entry.record`) registra R$ 1.000,00 → caixa 1.000,00; nada alocado.
2. **Entrada com regra do dono:** dono cria "alocar 10% em Reserva" → mesma entrada gera R$ 100,00 na Reserva; repetir o aviso (mesma `ref`) não duplica.
3. **Iniciativa do agente:** agente com `cash.transfer` no escopo da organização move valor; se uma política do dono manda escalar acima de um limite, fica `pending_owner` até o dono decidir.
4. **Folha fictícia:** criar lote → reservar → aprovar (outra pessoa) → enviar (simulado) → confirmar; estornar um item devolve só ele ao caixa.
5. **Queda no meio:** reiniciar e reenviar conclui os itens restantes sem repetir os já pagos.
6. **Reconciliação:** `cash.reconcile` confere somas do ledger, valores do provedor simulado, saldos de reserva/trânsito/pago contra os itens e um extrato declarado.

## 4. Fora do escopo e pendências

Dinheiro real, provedores reais, OAuth, encargos/impostos/eSocial, recarga automática, cobrança. Sem cliente Android para o caixa. Sem validação no aparelho. Limites por valor em concessão (`limits`) não são aplicados pelo kernel; o limite hoje é por política de escalonamento. Não houve teste de carga.
