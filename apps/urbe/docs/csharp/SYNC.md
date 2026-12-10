# Sincronização de notas: diário offline (fatia 1) e adaptador do vault (fatia 2)

Estado: código em `apps/urbe/csharp/src/Urbe.Core/Sync/`, testes em `tests/Urbe.Core.Tests/Sync/`. Local ao Urbe
(ADR-0011): nenhum componente de plataforma novo, nenhuma dependência nova. Missão #1107; G2 **não** está aprovado
(a dispensa como pré-requisito de implementação foi decisão do proprietário no comentário de 1107). Requisitos do
dossiê: NUM-R05, NUM-R07, NUM-R18. Modelo de referência: o laboratório `sync_two_clients.py` (branch
`docs/eco-1103-fundacao-tecnica`).

## O que existe

- `SyncOperation`: `opId` (chave de idempotência), `noteId` (o id de `.urbe/notas.json`, `NoteLibrary`, única
  autoridade de ids), `baseRevision` (SHA-256; nulo = nota nova), caminho, `contentHash` e tipo `Edit | Rename | Delete`.
  O texto de uma edição fica num arquivo de carga ao lado do diário (`payload-<sha256>.txt`), apagado quando a operação se resolve.
- `SyncJournal`: um único arquivo `.urbe/sync/journal.json` com operações pendentes, o que a réplica sabe de cada nota
  (revisão, caminho, tombstone, última `seq`), deltas recebidos adiados e o cursor. Tudo commita junto. O host dá um
  `IAssistantStorage` na pasta `.urbe/sync` (`FolderAssistantStorage`: arquivo temporário + move). Cada commit é verificado
  relendo o arquivo; falha é erro (`IOException`), nunca estado só em memória. Nada é gravado antes do primeiro commit.
- `ISyncAuthority`: `Push(SyncPushRequest)` devolve `Accepted(recibo) | Duplicate(mesmo recibo) | Conflict(recibo,
  revisãoCanônica) | Rejected(motivo)` (motivos: `KeyMismatch`, `Tombstoned`, `PathCollision`, `Invalid`);
  `Pull(cursor, limite)` devolve uma página de `SyncDelta` em ordem total (`seq`), cursor opaco e `HasMore`.
  Falha de transporte = `IOException`/`TimeoutException`/`HttpRequestException`; tudo continua pendente.
- `ISyncVault`: as notas do vault vistas pelo motor (`Find`, `Put` por id criar/substituir/mover, `Remove`; idempotentes).
- `SyncEngine`: `RecordEdit/RecordRename/RecordDelete` (duráveis antes de voltar), `PushPending`, `Pull`, `Sync`.

Revisão = SHA-256 de (caminho, hash do conteúdo): renomear, mesmo só a caixa, é uma revisão nova com o mesmo id
(nunca duplica nota). Tombstone tem revisão própria e é final.

## Garantias

- **Offline**: gravar localmente nunca chama a rede; o diário sobrevive a reabrir o app (NUM-R18).
- **ACK perdido**: "possivelmente enviada" (`Attempts`) é gravado antes do envio; repetir o mesmo `opId` não cria segunda
  revisão. Mesmo `opId` com conteúdo diferente é `Rejected(KeyMismatch)`.
- **Conflito / escrita contra tombstone**: o texto local nunca é descartado; vira uma nota visível
  "`Nome (conflito xxxxxxxx).md`" (id, caminho e opId derivados de nota+texto, então refazer não duplica) que sincroniza
  como nota nova. A operação original fica no diário com o recibo e o estado `Conflict`/`Rejected`.
- **Pull**: a página é aplicada num rascunho; o vault é escrito primeiro e o diário (cursor incluído) por último. Falha no
  meio mantém o cursor antigo e a página é reaplicada (idempotente). Delta de nota com trabalho local pendente fica
  adiado e é aplicado quando esse trabalho se resolve. Texto local que o host nunca registrou é preservado como cópia
  antes de ser sobrescrito. Tombstone: nada ressuscita a nota. Delta cuja revisão não confere com o conteúdo é recusado
  (`SyncProtocolException`) sem aplicar nada.
- **Diário corrompido**: o arquivo não é tocado; guarda-se uma cópia `journal.corrupt-<hash>.json` e lança
  `SyncJournalCorruptException`. Versão mais nova: `SyncJournalVersionException`. `SyncJournal.ResetAfterCorruption`
  afasta o arquivo (já copiado) para recomeçar, só por ação explícita do host.

## Fatia 2: o motor sobre vaults reais (pasta)

Código em `src/Urbe.Core/Sync/NoteSyncSettings.cs` e `src/Urbe.Client/NoteSync/`; testes em
`tests/Urbe.Client.Tests/FolderSyncVaultTests.cs` e `NoteSyncHookUiTests.cs`.

- **Opt-in por vault**, em `.urbe/sync/settings.json` (`{"version":1,"enabled":true}`; ausente, ilegível ou de outra versão
  = desligado). Desligado (padrão): nenhum motor, nenhum arquivo, nenhum hash, nenhuma mudança de comportamento; o diretório
  `.urbe/sync` nem existe. Ligar é `NoteSyncSettings.Set(storage.OpenSyncStorage(), true)` (ainda não há tela).
- **`.urbe/sync/` é estado do aparelho**, não conteúdo do vault: `FolderVaultStorage` não o lista no baseline, no export nem na
  restauração (senão o motor escrevendo o diário faria o guarda `VaultChangedOutsideException` recusar outras gravações, e um
  backup restaurado em outro aparelho clonaria o `ReplicaId`). Não replique `.urbe/sync` com ferramenta de terceiros.
- **`FolderSyncVault : ISyncVault`** sobre `IUrbeVaultStorage` + `NoteLibrary` + `LegacyTrash` do host. Ids só da
  `NoteLibrary` (`.urbe/notas.json`): nota que chega recebe o id da autoridade e é registrada lá, então o id é o mesmo em
  todos os vaults. `Find` lê o disco (não o cache). `Put` cria/substitui/move pelos caminhos verificados do storage
  (`CreateTextFileAsync`, `SaveExistingTextFileAsync`, `MoveTextFileAsync`; mudança só de caixa mantém a nota). Se o storage
  recusa com `VaultChangedOutsideException`, relê a pasta e tenta **uma** vez, apenas se o arquivo alvo continua exatamente
  como estava; senão a exceção sobe, o cursor não avança e a página é reaplicada depois (o texto de fora vira cópia de
  conflito). `Remove` **nunca apaga de vez**: grava a lixeira (`.urbe/trash.v2.json`, texto primeiro) e só então remove o
  arquivo; repetir é no-op. Cópias de conflito são notas comuns, registradas na `NoteLibrary`. Caminho já ocupado por outra
  nota local: a que chega entra em "nome (2).md" (nada local é tocado).
- **`NoteSyncHost`** (um por vault aberto) é o gancho do host: `Reconcile()` roda a cada `NotesChanged()` do `MainView`
  (já chamado em salvar, criar, renomear, mover, lixeira, restaurar...) e grava no diário o que a `NoteLibrary` mudou desde o
  que o motor sabe: edição/criação (`RecordEdit`), renomear puro (`RecordRename`), nota que saiu (`RecordDelete`). Só
  `.md`, `.markdown`, `.txt`. É durável e offline; nunca chama rede. Sem autoridade configurada usa
  `UnreachableSyncAuthority` (tudo fica pendente).

## Limites (não feito)

- Não há servidor, rede, transporte, autenticação nem criptografia: só o contrato e o motor. O `InMemorySyncAuthority`
  de teste implementa o contrato; um autoritativo real ainda precisa existir e ser decidido (Eco §17).
- Não há tela para ligar/desligar, nem disparo de `Sync()` pela interface, nem autoridade real: o host só **registra**
  (`Reconcile`). Empurrar/puxar na interface exige decidir a thread (o motor é síncrono; `NoteLibrary`/`DocumentStore` não são
  thread-safe e o host não pode usá-los enquanto uma página é aplicada) e uma autoridade; fica para a próxima fatia.
- Só o adaptador de pasta (`FolderVaultStorage`) tem `OpenSyncStorage`; o Android (`AndroidVaultStorage`) não, então lá o
  sync fica indisponível (desligado) até ser implementado e testado em aparelho.
- Nota restaurada da lixeira depois de excluída na sincronização continua local (tombstone é final): `Reconcile` registra o
  problema em `NoteSyncHost.Problems`, não a ressuscita. Pastas (inclusive vazias), anexos e `.urbe/identity.json` não sincronizam.
- Arquivos de vault que só diferem pela caixa (F3) nunca são escritos pelo sync: a recusa de escrita do vault vale.
- Só notas de texto (strings UTF-8; um texto que não faça ida e volta pelo disco falha na verificação, em voz alta).
  Anexos e binários ficam fora. Sem mesclagem automática: a alternativa é preservada, a pessoa decide.
- Sem DEVICE: testado só por testes automatizados (xUnit, headless); nada foi validado em aparelho.

## Cliente HTTP (fatia 3)

`HttpSyncAuthority` (`Urbe.Core/Sync/`) implementa `ISyncAuthority` sobre o contrato de fio eco-sync v1 (JSON sobre
HTTP; esquema em `platform/eco-sync/contract/eco-sync-wire.v1.schema.json`). Foi escrito só a partir do esquema: o Urbe
**não** referencia o projeto do servidor (NN-002, NN-007). Nota = registro `numa.note`, caminho = chave única, revisão =
a revisão por conteúdo que o motor já prevê. Falhas de transporte (sem resposta, tempo esgotado, 5xx, 401/403/404) viram
as exceções que o motor já trata como "tentar depois"; 400/413 viram `Rejected(Invalid)` visível. O host decide
se o injeta; nenhuma interface o liga por padrão. Testes de ponta a ponta (dois cofres de pasta reais contra o servidor
real): `tests/eco-sync-numa`. ADR-0053 (proposto).
