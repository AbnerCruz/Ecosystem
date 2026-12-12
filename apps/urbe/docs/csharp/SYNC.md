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
  `.urbe/sync` nem existe. Ligar é `NoteSyncSettings.Set(storage.OpenSyncStorage(), true)`; a tela é a da fatia 4 (abaixo).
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
- A tela e o disparo pela interface existem desde a fatia 4 (abaixo). Servidor e conta continuam fora do app: a pessoa informa
  endereço, espaço e token.
- `OpenSyncStorage` existe no adaptador de pasta e, desde a fatia 4, no Android (`AndroidVaultStorage`: pasta privada do app,
  `FilesDir/sync/<chave do vault>`). **O código Android não foi compilado nem testado em aparelho** (a carga de trabalho Android
  não existe neste ambiente): sem DEVICE, tratar como não validado.
- Nota restaurada da lixeira depois de excluída na sincronização continua local (tombstone é final): `Reconcile` registra o
  problema em `NoteSyncHost.Problems`, não a ressuscita. `.urbe/identity.json` não sincroniza. Pastas e anexos sincronizam desde a fatia 5 (abaixo).
- Arquivos de vault que só diferem pela caixa (F3) nunca são escritos pelo sync: a recusa de escrita do vault vale.
- Notas são só texto (strings UTF-8; um texto que não faça ida e volta pelo disco falha na verificação, em voz alta).
  Anexos e pastas têm o motor próprio da fatia 5. Sem mesclagem automática: a alternativa é preservada, a pessoa decide.
- Sem DEVICE: testado só por testes automatizados (xUnit, headless); nada foi validado em aparelho.
- **Trânsito http no Android (achado do laboratório #1107):** o cliente só aceita `http://` para loopback (`NoteSyncConnection.Problem`). O
  Android 9+ bloqueia cleartext por padrão; `Resources/xml/network_security_config.xml` (ligado em `MainActivity` por
  `NetworkSecurityConfig`) libera cleartext **somente** para `localhost`, `127.0.0.1` e `10.0.2.2` (servidor de desenvolvimento no
  emulador); qualquer outro endereço precisa de https. **Não compilado nem testado em aparelho** (sem carga de trabalho Android aqui).
- **Um motor por diário:** a `MainView` que sai da tela (`OnDetachedFromVisualTree`) para o seu worker de sincronização (idempotente) e
  o reinicia ao voltar; antes, uma segunda `MainView` sobre o mesmo vault disputava o diário com a primeira e as duas ficavam em
  Erro ("Não foi possível gravar o diário de sincronização") sem se recuperar.

## Cliente HTTP (fatia 3)

`HttpSyncAuthority` (`Urbe.Core/Sync/`) implementa `ISyncAuthority` sobre o contrato de fio eco-sync v1 (JSON sobre
HTTP; esquema em `platform/eco-sync/contract/eco-sync-wire.v1.schema.json`). Foi escrito só a partir do esquema: o Urbe
**não** referencia o projeto do servidor (NN-002, NN-007). Nota = registro `numa.note`, caminho = chave única, revisão =
a revisão por conteúdo que o motor já prevê. Falhas de transporte (sem resposta, tempo esgotado, 5xx, 401/403/404) viram
as exceções que o motor já trata como "tentar depois"; 400/413 viram `Rejected(Invalid)` visível. O host decide
se o injeta; desde a fatia 4 a interface o liga, só quando a pessoa configura (desligado por padrão). Testes de ponta a ponta (dois cofres de pasta reais contra o servidor
real): `tests/eco-sync-numa`. ADR-0053 (proposto).

## Interface e threads (fatia 4)

**Onde.** Configurações > Sincronização (também no QuickOpen `workspace.sync` e tocando a linha de estado do Explorer).
A pessoa liga o vault, informa endereço (https; http só em loopback), espaço e token. Desligado por padrão, por vault.
**Segredo.** O token fica no armazenamento nativo privado do app, o mesmo da chave de IA (`UrbeApp.AssistantFolder`), no
arquivo `sync-connections.v1.json`, por vault (`ReaderSessionCatalog.VaultKey`). Nunca no vault, em `notas.json`,
em `.urbe/sync/settings.json` (só o liga/desliga) nem em log (`NoteSyncConnection.ToString` mascara). O campo usa máscara.
"Esquecer token" apaga a conexão. Os conflitos já vistos também ficam nesse arquivo (por id de operação).

**Estados** (`NoteSyncStatus`): desligado; pendente N (com "sem conexão" quando for o caso); sincronizando; em dia;
conflito N (cópias "Nome (conflito xxxxxxxx).md"; "Já vi os conflitos" reconhece); erro com mensagem legível.
Sem rede = pendente, sem alerta nem repetição de aviso, com nova tentativa por recuo (15 s a 5 min). 401/403/404 = erro,
**sem** tentar de novo sozinho (a pessoa corrige o token/espaço); 5xx = pendente com o motivo.

**Gatilhos.** Salvar/renomear/excluir: registro imediato e sync após `Debounce` (3 s), nunca além de `MaxWait` (30 s).
Voltar ao primeiro plano: sync na hora. "Sincronizar agora": sync na hora e devolve o estado.

**Modelo de threads (decisão).**

- Com servidor configurado, **um único worker** (`NoteSyncCoordinator`, fila `Channel` serializada) é dono do motor, do
  diário e da autoridade; mais ninguém os toca, então o diário nunca é compartilhado (o coordenador anterior para antes
  de o novo começar).
- `NoteLibrary`, `DocumentStore`, o vault e o conteúdo em memória pertencem à thread de UI. O worker só os toca por
  `ISyncUiThread.Invoke`, uma chamada curta por vez (`UiThreadSyncVault`: achar/gravar/remover uma nota). A rede e o
  disco do diário correm fora da UI; a UI nunca espera o worker.
- A cada `Reconcile` o worker pede à UI a lista atual de documentos (imutáveis) e registra a diferença sozinho.
- Depois de um ciclo que escreveu ou removeu notas, a UI é avisada (`VaultChanged`) e atualiza Explorer/abas.
- Sem servidor configurado vale o modo antigo: `Reconcile` síncrono na UI, só registra (offline), sem worker.
- **Nota aberta no editor:** o pull dela é adiado (`NoteSyncDeferredException`, tentativa a cada 10 s, não é erro) para não
  sobrescrever o que a pessoa digita; o cursor só avança quando a nota é fechada. Limite conhecido.
- Uma falha em um comando nunca derruba o worker: vira estado de erro.

**Testes.** `tests/Urbe.Client.Tests/NoteSyncUiTests.cs` (MainView headless: ligar, editar, transições, offline e volta,
retomada, "Sincronizar agora", conflito e reconhecimento, erros de autenticação sem laço, nota aberta, diálogo);
`tests/Urbe.Core.Tests/Sync/NoteSyncConnectionTests.cs`; `tests/eco-sync-numa/CoordinatorOverHttpTests.cs` (worker contra o
servidor real em loopback, com parada e volta do servidor). Capturas em `docs/proposals/numa-1107-lab/screens/native-sync-*.png`.
**Sem DEVICE:** nada disso foi validado em aparelho; o Android não foi compilado.

## Pastas e anexos (fatia 5)

Código: `Urbe.Core/Sync/AssetSyncModel.cs`, `AssetSyncEngine.cs`, `SyncRecords.cs`, `HttpSyncAuthority` (face de registros);
`Urbe.Client/NoteSync/FolderAssetVault.cs`. Testes: `Urbe.Core.Tests/Sync/AssetSyncEngineTests.cs` (21, dois cofres em memória contra
`InMemorySyncAuthority`), `Urbe.Client.Tests/FolderAssetSyncTests.cs` (dois cofres de pasta reais), `NoteSyncUiTests` (o worker) e
`tests/eco-sync-numa/AssetsOverHttpTests.cs` (servidor real). **Sem versão nova do contrato de fio**: são tipos de registro opacos sob a v1.

**Motor à parte, mesmo worker.** `AssetSyncEngine` tem seu próprio diário (`.urbe/sync/assets.json`, mesma gravação verificada, estado do
aparelho) e é do mesmo `NoteSyncCoordinator`: depois do motor das notas (uma pasta renomeada já viu suas notas se mexerem), o mesmo ciclo
roda `Reconcile`, `Push` e `Pull` das pastas e anexos. Só existe quando o servidor tem a face de registros (`ISyncRecordAuthority`; o
`HttpSyncAuthority` e o `InMemorySyncAuthority` de teste têm). O cofre é visto pela UI como o das notas: `UiThreadAssetVault`, uma chamada
curta por vez.

**Pastas** (`numa.folder`): registro com id próprio (`fld_…`), chave = caminho, revisão derivada do caminho. Criar, renomear (um `rekey`, mesmo
id; a troca só de caixa também) e excluir (tombstone final). Pastas vazias contam: o que vale é a pasta no disco. Renomeação é detectada
quando some uma pasta de topo e aparece outra no mesmo pai; as de baixo seguem. Pasta criada e excluída antes de qualquer envio nunca chega ao
servidor. A mesma pasta criada em dois aparelhos vira uma só (o `keyCollision` do segundo descarta o seu pedido e o pull adota).
**Exclusão remota:** só apaga a pasta daqui se ela estiver realmente vazia (nenhum arquivo, nenhuma nota, nenhuma subpasta); senão a pasta
é **mantida**, um aviso diz isso (“… foi excluída em outro aparelho, mas ainda tem arquivos aqui. Ela foi mantida…”) e ela volta a ser
sincronizada como pasta nova (nada local se perde).

**Anexos** (`numa.attachment` + `numa.blob:<32 hex do hash>`): arquivo que não é nota nem documento de texto, não oculto e de tipo que o
Numa grava. O conteúdo é cortado em pedaços de até 512 KiB (menos se o servidor tiver limite menor), cada pedaço é um registro
**endereçado pelo conteúdo** (id = SHA-256 do pedaço, corpo em base64) do tipo `numa.blob:<prefixo do hash do arquivo>`; o tipo por arquivo
deixa quem baixa pedir só o que precisa (o servidor filtra o pull por tipo). Por fim vem o **manifesto** (`numa.attachment`: chave =
caminho, corpo = `{v,sha256,size,chunks[]}`).
- **Parte nunca vira referência (NUM-R08).** O manifesto só é enviado depois de todas as partes aceitas, então um envio cortado no meio
  deixa partes soltas e **nenhum manifesto**: os outros cofres não veem nada, nem um arquivo parcial. Retomar não reenvia o que subiu
  (`ChunksSent` no diário, e as partes são idempotentes por conteúdo). Quem baixa lê as partes do próprio tipo, confere o hash de cada
  uma e o do todo (tamanho incluído) e **só então** escreve o arquivo (`CreateBinaryFileAsync`, que relê e confere); hash que não bate é
  `SyncProtocolException` e nada é gravado; conexão cortada no download deixa o item na fila e ele é tentado de novo.
- **Limite = o máximo do servidor, sem limitador nosso.** `GET /eco-sync/v1/info` dá `maxBodyBytes`; o maior anexo é o número de pedaços que
  cabe na lista do manifesto vezes o tamanho do pedaço (1 MiB de corpo: ~15 mil pedaços, ~7,6 GB; o limite prático do aparelho é a
  memória, pois o arquivo é lido inteiro). Acima disso o anexo **não sobe**, fica só aqui, e o estado diz por quê, com os números
  (“O anexo “x.mp4” tem 175.105 bytes e o servidor aceita no máximo 175.104 bytes por anexo. Ele continua só neste aparelho.”). Se o limite do
  servidor crescer, o item é reavaliado no ciclo seguinte e sobe.
- Renomear/mover é um `rekey` sem reenviar conteúdo; trocar o conteúdo no mesmo caminho é um `put` com a revisão esperada; excluir é tombstone.
- **Nada local se perde.** Outro arquivo no caminho (mesmo hash: adotado, sem cópia; hash diferente), ou o mesmo anexo alterado nos dois
  lados, vira uma cópia visível “nome (conflito xxxxxxxx).ext” que sincroniza como anexo novo; o canônico é o que chegou primeiro ao servidor.
  Exclusão remota de um anexo que foi alterado aqui: mantido, com aviso, e sobe como anexo novo.
- Para não ler todos os anexos a cada mudança, o app guarda um carimbo (tamanho e data; `IUrbeVaultStorage.FileStampAsync`) por anexo; só um
  arquivo com carimbo diferente é lido e conferido. Onde o host não dá carimbo (Android, por ora), o arquivo é lido.

**Estado.** Avisos (pasta mantida, cópias) e itens recusados ou grandes demais entram na contagem de “conflitos para revisar” e “Já vi”
os reconhece (mesmo mecanismo das notas). Pendências de pastas e anexos entram em “N alterações para enviar”.

**Garantia do laboratório.** Nada disso lê, escreve ou apaga `.urbe/mapa.json` nem `.urbe/mundo.json`: os testes de dois cofres reais e do
servidor real comparam os **bytes** dos dois arquivos nos dois cofres depois de criar, renomear, excluir e conflitar pastas e anexos.

**Limites (não feito).** O limite de memória acima; a detecção de renomeação de pasta vazia sob pais diferentes (é excluir e criar); anexo de
tipo que o Numa não grava não sincroniza; trocar o conteúdo de um anexo por outro remoto apaga e recria o arquivo (uma queda no meio
reaplica do servidor na próxima vez); o código Android não foi compilado e não tem carimbo. **Sem DEVICE.**
