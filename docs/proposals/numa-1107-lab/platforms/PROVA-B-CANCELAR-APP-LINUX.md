# Prova B: cancelar com a autorização pendente (app real, Linux), 12/12/2026

**Limite (leia primeiro).** Não é validação em aparelho (NN-017, ADD-0035): `Urbe.Desktop` linux-x64 real sob Xvfb com entrada X11 real, servidor real da Mai e eco-sync em loopback, modelo HTTP roteirizado ("SIMULADO", não IA real), tokens de desenvolvimento, sem TLS, sem gasto. A regra de aprovação é a existente (`ECO_PROVAB_APPROVAL=1`); nada foi relaxado; contrato, permissões, gates, Qnax e produção intactos. Não mexe na UX da **recusa** (A-1, equipe da Mai) nem em tabelas do Duet.

## Jornada (tudo pelo app; leituras só de verificação)
| # | Passo | Observado | Evidência |
|---|---|---|---|
| 1 | Curso "Osmose" (2 tópicos) pedido pela interface | "Aguarda você", "0 de 2 notas entregues", aprovação pendente para "01 Membrana" | `c01`, `snap-antes-cancelar.txt` (Mai `waiting-approval`, `artifacts: []`; servidor só `Lab.md`) |
| 2 | **Cancelar pedido** | Chip **"Cancelado"**, 0 de 2; Mai `cancelled`, **zero artefatos**; servidor inalterado | `c02`, `snap-depois-cancelar.txt` |
| 3 | Fechar o app (kill -9) e reabrir | Mesmo pedido/execução, **"Cancelado"**, 0 de 2; Mai e servidor inalterados; vault só `Lab.md` | `c03`, `snap-reaberto.txt` |
| 4 | Controle: **Aprovar** no pedido já cancelado | **Nada é escrito** (Mai `cancelled`, `artifacts: []`, servidor e vault inalterados); o cartão se limpa | `c04`, `snap-aprovar-cancelado.txt` |

## Achado C-1 e correção local
Nos passos 2 e 3 o cartão **"Cancelado" continuava mostrando "Aguarda sua aprovação… Aprovar / Recusar"** (decisão obsoleta de um pedido encerrado). Segurança preservada (passo 4), mas a interface oferecia uma ação sem sentido. Correção **local ao Numa**, sem tocar contrato/permissões: `UrbeDialogs.Mai.cs` só desenha aprovações de pedido não encerrado (`job.IsFinished ? [] : job.PendingApprovals`).
- Teste novo `Mai_AFinishedJob_NeverOffersApproveOrRefuse_EvenIfTheExecutorStillListsAPendingApproval` (pedido cancelado com aprovação listada não oferece "Aprovar"; pedido que aguarda a pessoa segue oferecendo). **Contraprova:** vermelho antes da correção (`pedido cancelado não pode oferecer Aprovar`), verde depois. Suíte do cliente: **822/822** (821 + 1).
- App real reaberto com a correção, mesmo laboratório: o cartão "Cancelado" aparece **sem** Aprovar/Recusar (`c05`).

## Não provado
Cancelar com o app fechado; cancelar no meio da execução (já em testes HTTP `ApprovalBound_…`); Android/iOS/macOS/Windows; IA real; TLS. A-1 (recusa exibida como "Falhou") segue com a equipe da Mai.
