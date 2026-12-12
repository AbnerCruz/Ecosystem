# Cliente real de notas do Numa contra um servidor Eco Sync restaurado (Prova C, #1107, 12/12/2026)

Escopo: o cliente real de notas (`FolderVaultStorage`, diário `SyncJournal`, `SyncEngine`, `HttpSyncAuthority`, `NoteSyncCoordinator`) contra o servidor eco-sync real, em loopback, com notas sintéticas, token de laboratório e banco restaurado de um backup **anterior ao último sync** do cliente. Complementa `RECUPERACAO-ECO-SYNC.md` (lado do servidor) e `ProvaCRecoveryTests` (só HTTP); nada daquilo é repetido. Sem credencial real, produção, gasto, workflow, gate ou release; **nenhum código de produto alterado, nenhum reset ou semântica nova criada.** Teste automatizado headless em Linux; não é validação em aparelho (NN-017).

## Normatizado ou não
O contrato (`platform/eco-sync/contract/eco-sync-wire.v1.md`, autoria/cursor) e o runbook dizem: após restaurar um backup mais antigo, o **cliente recomeça sem cursor** e reenvia o que ainda estiver pendente com os mesmos `opId`. **O cliente do Numa não implementa esse passo**: não há detecção de restauração, nem ressincronização total, nem reenvio de notas que o servidor perdeu. Logo a recuperação do lado do cliente **não está normatizada para o Numa**; os testes abaixo registram o comportamento atual.

## Cenário (`tests/eco-sync-numa/RestoredServerTests.cs`, 4 testes)
O aparelho sincroniza `Estudo.md` (v1) e `Outra.md`; o servidor é copiado (API de backup do SQLite); o aparelho edita `Estudo.md` (v2) e cria `Terceira.md` e sincroniza (cabeça 4, cursor `c1.4`); o servidor volta ao backup (cabeça 2, `-wal`/`-shm` apagados).

### Verificado (sem perda, sem sobrescrita silenciosa)
`LocalNotesAndThePendingQueueSurvive_AConflictIsShown_...`: com `Estudo.md` editado (v3) e `Nova.md` criada depois da restauração, um ciclo de sincronização mantém todas as notas locais (incluindo `Terceira.md`), as duas edições eram 2 operações pendentes antes do ciclo, `Nova.md` chega ao servidor, o texto conflitante chega **somente** como cópia “Estudo (conflito …)” (visível no vault e no servidor), a nota canônica do servidor continua `v1` (não foi sobrescrita), e o estado mostrado é **Conflito (1 conflito para revisar)**, não “tudo sincronizado”.

### Lacunas (fixadas por testes `Gap_*`; uma correção futura deve atualizá-los de propósito)
1. **400 mostrado como falha de servidor/conexão** (`Gap_APullRefusedWithA400…`): sem edição local, o pull com cursor além da cabeça recebe 400; o cliente mostra *“Aguardando para sincronizar · sem conexão — O servidor está com problema agora (400). O Numa tenta de novo sozinho.”*, para sempre, com o cursor parado. Nada local se perde, mas o diagnóstico é enganoso e o estado não se resolve sozinho.
2. **Nota perdida na janela não é reenviada** (`Gap_ANoteSyncedOnlyInTheLostWindow…`): `Terceira.md` foi sincronizada antes da restauração e perdida com ela; o diário a considera sincronizada e **nunca a reenvia**. Quando a cabeça do servidor alcança o cursor antigo (outro escritor), o 400 some e o cliente diz **“Tudo sincronizado”** com `Estudo.md` = v2 local contra v1 no servidor e `Terceira.md` só no aparelho. Nada local é perdido, mas a divergência é invisível.
3. **Operações de outro aparelho abaixo do cursor antigo são puladas** (`Gap_OperationsOfAnotherDeviceBelowTheOldCursor…`): com o cursor `c1.4` e três notas de outro cliente real nos `seq` 3, 4 e 5, o aparelho recebe só a de `seq` 5 e fica “Tudo sincronizado”; as de `seq` 3 e 4 nunca chegam. É o risco que o servidor documenta (“cursor… emitido por um backup mais novo”) e só protege enquanto a cabeça está abaixo do cursor.

**Contraprova:** desligar a preservação de cópia de conflito em `SyncEngine.Fail` (mutação temporária, revertida, não commitada) faz o primeiro teste falhar.

## Mínima próxima ação (proposta, não implementada; mexe em semântica do cliente: exige decisão/ADR, NN-011)
Ao receber `400` com “cursor além da cabeça” no pull, o cliente descarta o cursor (pull idempotente: `ApplyDelta` ignora o que já conhece), mostra uma frase própria (“o servidor voltou a um estado anterior”) e reenvia como pendentes as notas que o servidor não tem mais. Sem isso, o operador deve restaurar também os aparelhos (apagar o diário de sincronização) ou aceitar as lacunas 2 e 3.

## Limites
Um aparelho (e um segundo cliente de motor, sem UI) em loopback; sem rede móvel, sem TLS, sem Android; só notas (pastas e anexos não foram exercitados após restauração); Linux headless, não é aparelho. Reproduzir: `dotnet test --project tests/eco-sync-numa/Ecosystem.Sync.NumaTests.csproj -c Release --filter-class "*RestoredServerTests"` (esse projeto roda no `eco-sync-ci`).
