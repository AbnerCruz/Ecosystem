# Laboratório isolado Numa (ECO-1107): NUM-R21, NUM-R23 e NUM-R24

Evidência de estudo (protocolo §10.3, G1/E7). **Não altera código de produto** (`apps/**` intocado; `git status` só mostra este diretório). Não é teste de aparelho: nível A/B headless (ver Limites). Requisitos: [12-Requisitos-gates-e-estado-Eco.md](../../product-plans/numa-dinamico/dossie/12-Requisitos-gates-e-estado-Eco.md) linhas NUM-R21/R23/R24. Não repete a prova L12 (criar/editar/hash obsoleto via `FolderVaultStorage`) do laboratório `eco-technical-foundation/lab/numa`.

## Método

Console `NumaR21R23Lab` com `ProjectReference` ao `Urbe.Client` real (que traz `Urbe.Core`). Cada cenário cria um vault descartável em diretório temporário, com `.urbe/mapa.json` e `.urbe/mundo.json` sintéticos (formato 1.8.4) cujos SHA-256 são conferidos no fim de cada cenário (ADD-0028: nunca reescritos). Todas as operações de arquivo usam as APIs reais: `FolderVaultStorage` (`PickAsync`, `MoveTextFileAsync`, `TrashTextFileAsync`, `SaveExistingNoteAsync`, `SaveNotesRecordAsync`, `SaveIdentityAsync`, `ReadAllFilesAsync`, `ImportStorage`), `NoteLibrary` (`Ids`, `Open`, `PlanRename`, `MoveDocument`, `Serialize`), `LegacyIdentity.Reconcile`, `LinkRename`/`DocumentModel.RewriteLinks`, `LegacyTrash`, `KnowledgeIndex`, `VaultArchive.Export`, `ImportPipeline` + `ImportTransaction`. A classe `Session` do laboratório **reencena** o fluxo de `MainView` (`OpeningIds` MainView.cs:491, `RenameNoteAsync`, `RelinkAsync`, `DeleteNoteAsync`, `StartNotesSaves`/`SaveIdentityAsync`), pois a `MainView` Avalonia não roda headless aqui (limite L-REPLAY).

## Comandos exatos

```bash
export PATH=$HOME/.dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1
cd docs/proposals/numa-1107-lab
dotnet build -c Release
dotnet bin/Release/net10.0/NumaR21R23Lab.dll "$(mktemp -d)"      # saída bruta em observed.txt; exit 1 = há FAIL
```

SDK: 10.0.405 (`dotnet --version`), runtime 10.0.16, Linux 6.18 x64, filesystem **sensível a maiúsculas**. Commit de produto testado: **pós-correção `adf778e`** (correções F1 `ad08970` e F2 `adf778e`; suítes do Urbe: Core 1946, Client 738, todas passando; o laboratório em si não as roda). Resultado agregado **pós-correção: 50 PASS, 0 FAIL, 8 PROBE** (`observed.txt`). **Antes** (commit `ef73168`, `observed.pre-fix.txt`): 45 PASS, 2 FAIL, 8 PROBE. A reencenação da `MainView` no laboratório (`Session.OpenAsync`) foi atualizada para espelhar os avisos novos de `MainView.OpeningIds`; R21.3c foi reescrita (nota minúscula: sem id adivinhado, mas anunciado) e R21.3d/R21.3e foram adicionadas.

## Resultado por verificação

| Req | Verificação | Resultado |
|---|---|---|
| R21.1 | Renomear no app: bytes idênticos, id estável (memória e após reabrir), `notas.json` sem chave antiga, links `[[A]]`, `[[A\|apelido]]`, `[[A#seção]]`, `[x](A.md)` reescritos, `[[Fantasma]]` intocado, mapa/mundo intactos | PASS (a–h) |
| R21.2 | Renomear **fora do app** (mesmos bytes), app fechado: id mantido via `identity.json`, aviso exibido; referentes continuam com `[[Alpha]]` e isso é detectável | PASS (a–c, e); PROBE d: referentes não são reescritos (esperado) |
| R21.3 | Renomear **e editar** fora do app, app fechado | Antes: **FAIL (c)**: id novo, nenhum aviso. **Depois: PASS.** Nota de 3 linhas (Alpha): continua id novo por desenho (pouco texto), mas agora com aviso (R21.3c). Nota de 12 linhas, candidato único: id mantido e anunciado (R21.3d). Duas candidatas parecidas: ambíguo, nenhuma herda id, aviso (R21.3e). R21.3b: nenhum texto perdido |
| R21.4 | Editar fora do app e depois renomear/salvar no app | PASS: `VaultChangedOutsideException`, disco intacto, nada criado |
| R21.5 | Excluir fora do app e depois salvar no app; editar fora e depois excluir no app; excluir→reabrir→restaurar | PASS: não recria arquivo, texto não salvo fica em memória, lixeira não escrita, restauração devolve mesmo id e bytes |
| R21.6 | Renomear só caixa `Nota.md`→`nota.md` | PASS (a–d, f); PROBE e: `[[Nota]]`→`[[nota]]` e `(Nota.md)`→`(nota.md)` reescritos |
| R21.7 | Duas notas só diferindo por caixa (`Dup.md`/`dup.md`) | PROBE + PASS parcial: vault **recusado inteiro** com `InvalidDataException: Caminho duplicado`; arquivos não modificados (ver F3) |
| R24 | Referência quebrada após exclusão | PASS 1, 2, 3, 5 (links não resolvidos listados, texto do referente preservado, volta a resolver ao restaurar); PROBE 4 e 6 (ver F4) |
| R23 | Snapshot→restauração em diretório novo (`ReadAllFilesAsync`→`VaultArchive.Export`→`ImportPipeline`/`ImportTransaction`) | PASS: manifesto com SHA-256 de todos os 10 arquivos; 10/10 restaurados byte a byte (inclui PNG binário, CRLF, sem newline final, acentos); `notas.json` e `identity.json` idênticos; ids iguais ao reabrir; lixeira preservada; `mapa.json`/`mundo.json` byte-idênticos na origem e na cópia; chave de IA não exportada; backup adulterado (1 byte) recusado em `InspectAsync` antes de qualquer escrita |
| R23.11 | Pasta vazia sobrevive ao backup/restauração | Antes: **FAIL** (ver F2). **Depois: PASS** (`PastaVazia` restaurada; `notas.json` a mantém) |
| R23.12 | Plugins/dependências ausentes diagnosticados | PROBE: só aprovações de plugin viajam; nenhum diagnóstico de ausência (F5) |

## FINDINGS

**F1 (CORRIGIDO em `ad08970`; texto abaixo descreve o defeito original) (real, id perdido): renomear + editar fora do app com ele fechado perde a identidade e não avisa.** `LegacyIdentity.Pair` (apps/urbe/csharp/src/Urbe.Core/LegacyIdentity.cs:31) só casa por fingerprint exata do conteúdo (`VaultIdentity.Fingerprint`, VaultIdentity.cs:34; `Reconcile`, LegacyIdentity.cs:65). Basta uma linha acrescentada: a nota entra com id novo `doc_…`, sem notice (MainView.cs:491 só avisa em rename reconhecido ou ambíguo). Consequência: histórico, memória do assistente, composições e leitura vinculados ao id ficam órfãos. Nenhum dado de texto se perde (R21.3b). Não há heurística de similaridade nem pergunta ao usuário. Relevante para NUM-E (sincronização por Obsidian/Syncthing).

**F2 (CORRIGIDO em `adf778e`; texto abaixo descreve o defeito original) (real, lacuna de backup): pasta vazia não sobrevive a backup/restauração.** O zip só tem arquivos (`ReadAllFilesAsync`, FolderVaultStorage.cs:268 -> `VaultArchive.Export`); `notas.json` restaurado byte a byte ainda lista `PastaVazia`, mas `NoteLibrary.Open` troca as pastas registradas pelas do disco quando o host as lista (NoteLibrary.cs:63, intenção "app = pasta 1:1"). Resultado: o Explorer não a mostra e o primeiro `Serialize` seguinte a remove do registro (R23.11b: antes True, depois False). Perda silenciosa de estrutura, não de texto. Mesmo comportamento vale no vault de origem se a pasta vazia for apagada fora do app (decisão de projeto), mas o backup promete "vault completo".

**F3 (UX/robustez): vault com dois arquivos que só diferem por caixa não abre.** `VaultReader.Read` lança `InvalidDataException("Caminho duplicado no vault: dup.md")` (VaultReader.cs:134; também VaultWriter.cs:411/463) e nada abre, nem em somente leitura. Evita sobrescrita (R21.7c: nada modificado), mas a mensagem não orienta e o usuário perde acesso a todas as notas. Vault criado em Linux/Syncthing e aberto em qualquer host é o caso real. Só testável aqui em FS sensível à caixa; o inverso (Windows/Android com FS insensível) não foi exercitado (L-CASE).

**F4 (lacuna de diagnóstico): não há API de primeira classe para links quebrados.** `KnowledgeIndex.Links` simplesmente omite alvos não resolvidos (KnowledgeIndex.cs:128); o único diagnóstico é inline na ferramenta do assistente `get_links` (AssistantTools.cs:688-701: `Links para notas inexistentes`), baseado em nome sem acento/caixa, e cobre só wikilinks. Links Markdown `[x](A.md)` quebrados não são diagnosticados em lugar nenhum encontrado (R24.4 é a regex do laboratório, não capacidade do app). As verificações R24.1/R21.2c usam a mesma lógica do `get_links` reproduzida em `Session.Unresolved`. Estados revogado/transitivo de E/17:39 não existem: o modelo é binário (resolve ou some). Nenhum silêncio perigoso: o texto do referente nunca é apagado (R24.2).

**F5 (lacuna): dependências/plugins ausentes no restore não são diagnosticados.** `VaultExportStatePolicy.Apply` (VaultExportManifest.cs:196) grava `urbe.plugins.v1` sem checar presença/versão; o manifesto só carrega aprovações. NUM-R23 pede "ausências listadas": não há mecanismo no Numa hoje.

Positivos observados (sem defeito): conflito edição×renomear/excluir/salvar sempre recusado antes de gravar (`Known`, FolderVaultStorage.cs:731, compara disco×baseline em arquivos tocados); rename em app mantém id e reescreve links (wiki, alias, seção, Markdown); renomear só a caixa funciona via arquivo temporário e `PlanRename` não gera `(2)`; exclusão grava lixeira antes de apagar; restauração devolve id e bytes.

## Correções aplicadas (pós-laboratório)

- **F1 (`ad08970`)**: `identity.json` ganha o campo opcional `lines` (esboço bottom-k das linhas); `LegacyIdentity.Reconcile` pareia por similaridade (Jaccard >= 0,7, mesma classe de tamanho, >= 5 linhas distintas) só se o par for único e mútuo; senão a nota entra com id novo e a abertura avisa (`MainView.OpeningIds`). Cópias idênticas continuam ambíguas. Sidecars antigos (sem `lines`) seguem válidos, mas só avisam. Testes: `LegacyIdentitySimilarityTests`.
- **F2 (`adf778e`)**: pastas viajam como entradas de diretório do ZIP (manifesto `urbe-export.json` inalterado); `ImportInspection.Folders` (diretórios + `pastas` do `notas.json`) são recriadas pelo restore via `IImportStorage.EnsureFolderAsync` depois do commit; pasta registrada ausente do disco é avisada (`NoteLibrary.DroppedFolders`) em vez de sumir calada. Testes: `EmptyFolderRoundTripTests` (Core) e `EmptyFolderBackupRestoreTests` (Client, host de pasta real). A implementação Android de `EnsureFolderAsync` foi escrita mas **não compilada nem testada aqui** (sem workload Android; sem DEVICE).
- Contrato documentado em `apps/urbe/docs/csharp/VAULT-CONTRACT.md`.

## Limites

- Headless, nível A/B. **Sem Android/SAF, sem DEVICE**, sem `MainView`/UI Avalonia, sem Windows. CI/headless não é teste no aparelho (NN-017).
- L-REPLAY: `Session` reencena MainView com as mesmas APIs; um desvio da reencenação (ordem das chamadas, `WriteOrAskAsync`, `NotesSaveScheduler` com debounce) não foi coberto.
- L-CASE: um único FS (sensível a caixa). O renomear só de caixa usa o ramo `caseOnly` (arquivo temporário) mas em disco sensível ele não prova o caso real de FS insensível; R21.6 prova só ausência de regressão de lógica/ids/links.
- Concorrência real (dois escritores simultâneos) não exercitada; a "mudança externa" é sequencial (antes da operação do app).
- Backup/restauração: caminho exportar `.zip` → `ImportTransaction` em pasta nova, sem diálogos, sem `.urbe/backup/import-*` (pasta destino vazia), sem recuperação após crash no meio da transação.
- Dados sintéticos; tamanho pequeno (10 arquivos); sem medição de desempenho.
- `.urbe/trash.v2.json`, `identity.json` e `notas.json` verificados por bytes/ids, não por semântica de versões futuras.
