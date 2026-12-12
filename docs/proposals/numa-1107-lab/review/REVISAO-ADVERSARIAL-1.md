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

| 5 | Média | `WriteProfile.PathViolation` (Mai) comparava `reservedPrefixes` com `Ordinal`: `.URBE/x.md` passava, e um vínculo podia ter `path_prefix` `.Urbe/`. Com a correção 2 o leitor do Numa passou a recusar `.URBE/` (e o motor então para o pull inteiro, achado 7), então o escritor precisava concordar | `ReviewAdversarial1Tests` (apps/institution) falhava (versão neutra do teste: lê o prefixo reservado do próprio perfil) | corrigido (`OrdinalIgnoreCase`) |
| 6 | Média | `HttpSyncAuthority` e `HttpMaiClient` bufferizam a resposta inteira com o limite padrão de 2 GB de `HttpClient` (timeout 20 a 30 s): um servidor hostil ou defeituoso esgotava a memória do aparelho. Reproduzido: 400 MiB lidos de uma única resposta | 2 testes falhavam (`AdversarialReview1HttpTests`) | corrigido (limite de 128 MiB no sync e 16 MiB na Mai, aplicado no construtor; excedê-lo vira falha de transporte, tenta de novo depois) |
| 7 | Média | Delta "veneno": um delta aceito pelo servidor mas recusado pelo leitor (chave inválida, revisão que não confere) faz `SyncEngine.Check` lançar `SyncProtocolException` a cada pull; o cursor nunca avança e as notas boas depois dele nunca chegam, em todas as réplicas | teste escrito, `Skip` (falha hoje) | ABERTO: corrigir muda o contrato "nada de uma página inválida é aplicado" (exige decisão: pular e relatar o delta, ou quarentena) |

## Revisado sem defeito reproduzido
- **platform/eco-sync/src** (isolamento por espaço, recibos, corpo, autoria, cursor, tombstones): recibos com escopo (principal/replicaId), 404 igual para "não é seu" e "não existe", autoria só do token (campo `author` recusado por `UnmappedMemberHandling.Disallow`), idempotência dentro da transação IMMEDIATE, impressão digital do recibo, cursor canônico e recusa de cursor além da cabeça, tombstone final, SQL parametrizado, logs desligados. Observação de projeto (sem teste): uma página de pull é limitada em número (500) e não em bytes (até 500 x 1 MiB na memória do servidor); recibos legados (autor nulo) valem para qualquer principal do espaço que conheça replicaId/opId, só em bancos anteriores à autoria.
- **apps/institution** (`numa.notes.write`, `numa.jobs.submit`, `NumaJobJson`): caminho validado pelo perfil e pelo prefixo do vínculo antes de gravar, contexto de job obrigatório e do mesmo vínculo, autoridade e delegação (escopo do agente dentro do escopo do solicitante) checadas antes de enfileirar, chave de idempotência por autor, linha `written` nunca rebaixada, `done` rebaixado a `failed` sem confirmação do ledger dos caminhos esperados, sem redirecionamento HTTP, token nunca em mensagem. Observação: sem `expected_paths` declarado, um job que escreveu zero notas aparece como `done` (o contrato declara o conjunto; o Numa sempre o declara).

## Descartado
- **Thread-safety do `SyncEngine`:** o motor não é thread-safe por contrato, mas só é usado por um consumidor (o worker único de `NoteSyncCoordinator`, fila serializada); não há chamada concorrente, então nenhuma corrida reproduzível.

## Fora do escopo desta passada
- Memória de página no servidor (acima) e o limite de bytes por página ficam como proposta, não defeito reproduzido.
