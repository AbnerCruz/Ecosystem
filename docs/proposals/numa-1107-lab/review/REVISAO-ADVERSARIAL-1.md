# Revisão adversarial 1 (Sync, Mutation, Mai, Device stores)

**Aviso:** esta NÃO é a revisão independente exigida pelo protocolo §10.5 (mesma família de modelo, mesma operação que produziu o código). Sem alegação de DEVICE. Só defeitos reproduzidos por teste que falhava antes estão listados. Testes: `apps/urbe/csharp/tests/Urbe.Core.Tests/Review/AdversarialReview1Tests.cs`.

| # | Severidade | Defeito | Evidência | Status |
|---|---|---|---|---|
| 1 | Alta | `NoteMutationService.Require` validava segmentos só por `/`; o armazenamento lê `\` como separador. Plugin escrevia `Personalização\plugins\x.js` (autoinstalação) e qualquer ator `.urbe\notas.json`; `Notas\..\x.md` e `C:/x.md` passavam pela guarda do serviço | 5 testes falhavam | corrigido (caminho unificado antes de julgar; rejeita controle e letra de unidade; pasta de plugins sem distinção de caixa) |
| 2 | Média | `SyncRevision.Check` só bloqueava `.urbe/` em minúsculas: um delta do servidor com `.URBE/...` alcança os dados do app em sistemas de arquivos sem distinção de caixa | teste falhava | corrigido (OrdinalIgnoreCase) |
| 3 | Média | `SyncJournal.ResetAfterCorruption` tratava diário de versão mais nova como corrompido e o apagava (restava só a cópia `.corrupt-`) | teste falhava | corrigido (lança `SyncJournalVersionException`) |
| 4 | Média | `NoteSyncDeviceStore` e `MaiDeviceStore`: arquivo ilegível/mais novo lia como vazio e o próximo `Save` sobrescrevia, perdendo as conexões e tokens de todos os vaults (downgrade) | 2 testes falhavam | corrigido (cópia `.unreadable-<hash>` verificada antes de sobrescrever) |

## Inspecionado sem defeito reproduzido
- Diário: gravação verificada e atômica, "possivelmente enviado" durável antes do envio, quarentena por hash, recibos/idempotência por (réplica, opId) com fingerprint, cópia de conflito determinística.
- `SemanticMutations`: pré-checagem de todas as notas, reversão verificada.
- Mai: `FileName` neutraliza separadores e `..`; token nunca impresso em `ToString`.

## Abertos / não reproduzidos (hipóteses, sem teste)
- `HttpSyncAuthority`/`HttpMaiClient` bufferizam a resposta inteira sem limite (servidor hostil do próprio usuário poderia esgotar memória). Sem teste.
- Concorrência: `SyncEngine` não é thread-safe (clone/commit podem perder `RecordEdit` concorrente a `PushPending`); o host o chama fora da UI, sem trava no motor. Não reproduzido de forma determinística.
- `eco-sync` servidor e `apps/institution` (`EcoSyncWriter`/`WriteProfile`) não foram revisados nesta passada (tempo); ficam para a continuação.
