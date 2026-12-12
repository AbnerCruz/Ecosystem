# #41 — contenção local do cliente Numa após restauração do servidor (12/12/2026)

**O que é e o que não é.** Contenção *local e não destrutiva* com o sinal que o servidor já dá. **Não** é a solução do #41: não detecta restauração em geral, não reconcilia, não recupera o que se perdeu no servidor, não muda wire nem contrato e não adota DEC pendente (a decisão de geração de histórico/reconciliação, `RECUPERACAO-DETECCAO-RESTAURACAO.md`, continua com o proprietário).

## Sinal usado (e o que NÃO é sinal)
- **É sinal:** `GET …/pull` que levou `cursor` e recebeu **400 cujo erro cita o cursor** (o servidor responde "cursor além da cabeça do espaço…" ou "cursor inválido"). O cliente só diz que *o servidor recusou o cursor*; não afirma que foi restauração (cita "por exemplo, restaurado de backup").
- **Não é sinal:** 400 sem cursor enviado, 400 sobre outro parâmetro, 5xx, 404, 401/403, rede. Continuam como antes (teste `Http_NoOtherFailureIsReadAsARestore`).

## Comportamento
1. O diário (`.urbe/sync/journal.json`) ganha o campo opcional `review` (`scope`, `cursor`, `reason`, `at`), gravado só quando há recusa. Diário antigo abre normal; sem `review` nada muda no arquivo.
2. Em revisão, **nada é puxado nem enviado**. Com cursor, o ciclo faz antes do envio uma **verificação de cursor de 1 item** (nada dela é aplicado; o pull real continua depois do envio, na ordem normal push→pull, sem segunda leitura completa). **Recusa** → revisão persistente, fila preservada. **Falha ao verificar** (rede/timeout/5xx) → **falha fechada**: nada é enviado nem confirmado, o ciclo fica interrompido (nunca "Tudo sincronizado"), a fila fica intacta e sem tentativa registrada; volta ao normal quando a verificação passar. Verificação aceita → ciclo normal. Depois da recusa nem pergunta mais. Cofre, fila de pendentes e cursor ficam como estão (nada apagado, nada reescrito, cursor não zerado, sem cópia de conflito automática). Edições locais continuam sendo **registradas** na fila.
3. Estado visível e persistente: fase `NeedsReview`, "Sincronização precisa de revisão", com explicação acionável (não é mais "problema do servidor (400)"). Sobrevive a fechar/reabrir o app. "Sincronizar agora" fica desabilitado. Uma resposta vazia/limpa posterior **não** vira "Tudo sincronizado".
4. A revisão vale para o servidor+espaço em que foi vista (`scope`). Mudar servidor ou espaço em Conexão a descarta (outra história); se o novo também recusar o cursor, marca de novo.

## Provas (sintéticas; Linux, headless; não é aparelho)
- Core `SyncCursorReviewTests` (7): sinal só no 400 do cursor; revisão mantém cofre/fila/cursor e não envia; resposta vazia depois não limpa nem consulta; durável ao reabrir; outro escopo não é segurado; diário antigo abre. Mutação (remover o bloqueio do pull/ciclo) derruba o teste.
- Cliente `NoteSyncUi_ARejectedCursor_StaysInReview_…`: UI real (headless), edita com recusa → "precisa de revisão", resposta vazia → continua, reabrir → continua, outro espaço → sai; captura `native-sync-needs-review-phone.png`.
- Servidor real (`tests/eco-sync-numa`): `RestoredServerTests` (restauração por backup, servidor real): revisão em vez de conflito/"400", nada enviado ao servidor restaurado, nada local perdido; head alcança o cursor depois da recusa → continua em revisão.
- Suites: Client 826/826, Core 2195 (0 falhas), eco-sync-numa 124/124.

## Mudança deliberada em testes existentes
`RestoredServerTests`: o teste que esperava "Conflito" após restauração agora espera revisão (o ciclo para antes de enviar a fila); `Gap_APullRefused…` e `Gap_…HeadCatchesUp` viraram prova de contenção. `RestoreDetectionProofTests.DetectsByCursorError` aceita a exceção tipada (mesmo cenário, mesmo resultado esperado). Nenhum teste foi enfraquecido para passar.

## Limite honesto (o que NÃO é resolvido)
- **Cabeça já ultrapassou o cursor antes de o cliente perguntar:** não há recusa para ver; o cliente ainda diz "Tudo sincronizado" com divergência e pula o que está abaixo do cursor (`Gap_OperationsOfAnotherDeviceBelowTheOldCursor…` continua fixado). Sem geração de histórico (contrato), não há sinal suficiente.
- **Saída da revisão:** só trocar servidor/espaço. Voltar a sincronizar o mesmo servidor com segurança exige a política de reconciliação (decisão do proprietário). Trocar para um espaço novo mantém o cursor antigo e pode recusar de novo (comportamento já existente do cursor global).
- **Tabelas tipadas (Duet) e anexos** têm cursores próprios e não foram alterados.
- Só Linux/headless; Android/iOS/Windows/macOS reais não testados.


## Revisão da Mai no 551d8537b (corrigida no commit seguinte)
Apontado: a verificação inicial chamava `Pull(pageSize)` inteiro e só olhava `NeedsReview`; com `Interrupted` o ciclo caía no envio, e um ciclo saudável lia o histórico duas vezes. Correção mínima (sem contrato novo): `CheckCursor()` = leitura de 1 item sem aplicar nada; recusa → revisão; falha transitória → ciclo interrompido sem envio. Testes: `ATransientFailureOfTheFirstPull_FailsClosed_…` (vermelho antes) e `AHealthyCycle_KeepsTheNormalOrder_ChecksTheCursorWithOneItem_AndAppliesWhatArrivesOnce` (limites de leitura 1 e depois a página real; aplicação única). O teste de cliente `NoteSyncUi_Offline_…` passou a afirmar a nova semântica (ao ficar sem rede, repete a verificação e não tenta enviar), em vez de contar envios.
