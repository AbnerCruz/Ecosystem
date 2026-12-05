# 17 — Contratos lógicos e estados de plataforma

Complementa [06](../proposals/eco-foundation/06-Plataforma-dados-sync.md) e [07](../proposals/eco-foundation/07-Composicao.md). Interfaces lógicas exemplares, não API publicada. Reconciliar host-api/capabilities/permissões atuais e ADRs antes de congelar wire format.

| Responsabilidade | Operações lógicas | Autoridade |
|---|---|---|
| Identity | authenticate/refresh/revoke/profile/device | identidade Eco |
| Catalog | list/resolve product/version/platform/artifact | catálogo assinado |
| Resource | resolve/list/export/ref | domínio dono |
| Capability | discover/describe/invoke/cancel/status | provider, registry derivado |
| Grant | request/issue/inspect/revoke | autoridade do recurso |
| Sync | push/pull delta/snapshot/conflicts | domínio e réplicas |
| Blob | reserve/upload/verify/commit/download | storage autorizado + domínio |
| Event | subscribe/resume/ack | domínio emissor |
| Job | enqueue/lease/checkpoint/complete/cancel | executor autorizado |
| Invitation | create/inspect/accept/revoke | domínio que concede acesso |

Chamada: identidade, audience, autorização, versão e correlation ID; mutação com idempotency key e revisão pertinente. Erros: unauthenticated, forbidden, not found sem vazamento, conflict, invalid input, unavailable, unsupported version, quota, cancelled. Paginação, limites, timeout/cancelamento. Retry somente quando seguro. Recurso identifica provider/tipo/ID/revisão/seletor, nunca caminho ou e-mail como identidade.

### Sequências
SSO: app → navegador/IdP PKCE/state/nonce quando OIDC → redirect específico → token por cliente/audience → API valida e autoriza; Hub não repassa tokens. Sync: journal local → operação/base revision → validação → commit → ACK → delta/reconciliação; perda de ACK provoca retry idempotente, conflito preserva versões. Blob: reserva/quotas → transferência retomável → checksum/scan → commit metadados → referência; incompleto não entra no catálogo. Grant: autoridade define destinatário, recurso, ações, expiração e orçamento → preview/registro → revalidar em cada operação → resultado e proveniência → revogação. Job: fila/lease/fencing → worker isolado → checkpoint/result → confirmação única; indisponibilidade explícita. Convite: token limitado → login → validar identidade, papel, estado → membership transacional; expiração/revogação.

Estados recurso live/tombstoned/archived; referência resolvível/ausente/sem permissão/incompatível/revisão expirada; operação pending/sent/accepted/conflict/rejected; job queued/leased/running/checkpointed/completed/failed/cancelled. UI é projeção. Retenção/exclusão precisa de regra explícita.

Acesso: dono delega dentro da autoridade; colaborador só ações concedidas; agente não lê credenciais/root/outro tenant; serviço não consulta SQL de outro produto; worker recebe payload mínimo; administrador opera infraestrutura conforme função auditada, não lê conteúdo indiscriminadamente. Compatibilidade por versão; consumidor falha explicitamente sem contrato compatível. Novo produto declara identidade, requirements, capabilities, permissões, ownership, migração, distribuição e provas standalone/interoperáveis. Teste de fluxo emergente escolhido após contratos congelados, sem integração específica nova.
