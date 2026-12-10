# Sincronização de notas: diário offline (fatia 1)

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

## Limites (não feito)

- Não há servidor, rede, transporte, autenticação nem criptografia: só o contrato e o motor. O `InMemorySyncAuthority`
  de teste implementa o contrato; um autoritativo real ainda precisa existir e ser decidido (Eco §17).
- Não há adaptador do `ISyncVault` sobre `NoteLibrary`/`FolderVaultStorage`, nem integração na interface, nem opção do
  usuário. O host precisa chamar `Record*` ao salvar. Sync é opt-in; nenhum comportamento existente muda.
- Só notas de texto (strings UTF-8; um texto que não faça ida e volta pelo disco falha na verificação, em voz alta).
  Anexos e binários ficam fora. Sem mesclagem automática: a alternativa é preservada, a pessoa decide.
- Sem DEVICE: testado só por testes automatizados (xUnit, headless); nada foi validado em aparelho.
