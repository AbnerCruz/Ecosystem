# Teste instável `TheWorker_SyncsAfterTheDebounce…` (revisão independente #1108) — reprodução, causa e prova

Lab local. Teste: `tests/eco-sync-numa/CoordinatorOverHttpTests.cs`.

## Reprodução (antes)
- Estado de `1b877f0` (worktree limpo), neste contêiner: **13 falhas em 15** execuções direcionadas (`dotnet test --no-build --filter-method`). Com a árvore atual (antes da correção): 27/30.
- Sintoma: `Assert.Equal(1, await RevisionsAsync(host))` com `Actual: 0` logo após `UntilAsync(... UpToDate)`.

## Causa raiz (condição de corrida do teste, não do servidor)
`Write()` só faz `coordinator.NotifyChanged()`, que enfileira um `Reconcile` no trabalhador. O status inicial do coordenador já é `UpToDate` com `Pending 0` (nenhuma operação registrada ainda; `NoteSyncCoordinator.Publish`, `apps/urbe/csharp/src/Urbe.Client/NoteSync/NoteSyncCoordinator.cs:423`). O teste esperava só `Phase == UpToDate`, que é verdadeiro **antes** da primeira revisão chegar ao servidor. Variante residual (1 em ~320 sob carga de 8 processos): o primeiro ciclo do cofre vazio termina, com `LastSyncedAt` já preenchido, antes de o `Reconcile` da escrita ser registrado.

Observação de produto (NÃO editada, `apps/urbe` fora da minha área): o coordenador publica "Tudo sincronizado" (`UpToDate`, `LastSyncedAt` nulo) antes de qualquer ciclo ter rodado e enquanto há um `Reconcile` enfileirado. Pode ser aceitável, mas é o que o teste tropeçava; considerar publicar `Pending` ou "Aguardando" até o primeiro ciclo (`NoteSyncCoordinator.cs:423`, `Publish`).

## Correção (sem aumentar timeouts)
- Esperar o **fato observável**: o servidor tem a revisão (`UntilRevisionsAsync(host, 1)`), e só então o status `UpToDate && Pending == 0 && LastSyncedAt != null`. Também, depois do retorno do servidor, esperar `UpToDate && Pending == 0` (antes aceitava `UpToDate` com pendências).
- Outra causa de flake, achada sob carga: `TestHost` sonda uma porta livre e a solta antes de o Kestrel ligar (outro processo pode pegá-la: `address already in use`, 1 caso). `TestHost.StartAsync` agora tenta de novo com outra porta (até 8); `StopAsync` tolera `Http` nulo.

## Prova de estabilidade (depois)
Executável do teste direto, só o teste direcionado: **200/200** sequenciais (primeira versão da correção); **240/240** com 8 processos concorrentes (carga); **220/220** com 4 concorrentes (versão final). Falhas: 0. (Durante a investigação, versões intermediárias falharam 1/320 por cada uma das duas causas acima, antes de serem corrigidas.)
