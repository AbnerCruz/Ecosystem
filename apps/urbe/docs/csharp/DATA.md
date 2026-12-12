# Dados tipados do Numa (fatia de laboratório, NUM-R06/R12/R22)

Estado: **proposto**, sem uso em tela. Decisão e alternativas rejeitadas: [ADR-0055](../../../../docs/adr/0055-dados-tipados-do-numa-arquivo-e-log.md) (Proposto; o G2 da missão #1107 foi dispensado para iniciar, não aprovado). Este arquivo descreve o código; não é o catálogo de dados do assistente ([DATA-CATALOG.md](DATA-CATALOG.md)).

Código: `src/Urbe.Core/Data/Typed*.cs`, `FileTypedDataStore.cs`. Testes: `tests/Urbe.Core.Tests/Data/TypedDataStoreTests.cs`.

## Tecnologia (resumo)

Arquivos próprios: `data.snapshot.json` (cabeçalho com tamanho e SHA-256 + corpo), `data.log` (uma linha por transação: `16 hex de SHA-256`, espaço, JSON `{seq, ops}`), `data.lock` (escritor exclusivo). SQLite foi estudado e **adiado** (pacote do Core travado por `ArchitectureTests`, binário nativo por ABI, inseguro em SAF); a interface `ITypedDataStore` permite trocar a implementação.

Onde mora: **armazenamento privado do app**. A pasta do cofre (SAF no Android) nunca guarda o banco ativo; o formato portátil é o arquivo de backup. Não verificado em SAF/aparelho.

## Modelo

- Tipos criados pelo usuário: campos `Text`, `Number`, `Boolean`, `Date` (`aaaa-mm-dd`), `Reference` (a outro tipo), `Derived` (expressão `a * b + 2` sobre campos numéricos armazenados; calculado na leitura, nunca gravado).
- Restrições: `Required`, `Unique`, referência existente, exclusão restrita se referenciado.
- Entidade: id, revisão (sobe a cada mudança) e revisão por campo.

## Operações (única via de escrita)

`DataOp`: `CreateType`, `MigrateType` (`AddField`/`DropField`/`RenameField`, versão do tipo +1), `Insert`, `Update` (exige revisão esperada), `Delete` (exige revisão exata). `Commit(lista)` é atômico: tudo ou nada, em memória e no disco. `opId` repetido é `Duplicate` (idempotente).

## Conflito

Campos diferentes mesclam; mesmo campo com valor diferente lança `DataStoreException(Conflict)` com `Conflicts` (campo, revisão do campo, valor atual, valor tentado); valor igual converge. Migração com versão de esquema velha: `Conflict`.

## Backup e restauração

`Backup(dir)` serializa o estado da memória (nunca copia arquivo ativo), grava `.partial`, descarrega e renomeia para `typed-data-<seq>.backup.json`. `FileTypedDataStore.VerifyBackup` confere hash e tamanho; `Restore(backup, pastaNova)` recusa pasta não vazia e produz snapshot idêntico byte a byte; `ExportCanonical()` igual linha a linha. Interrupção no meio: o nome final nunca aparece incompleto; `.partial` sobra e é recusado/removido; a cauda rasgada do log é descartada na abertura; corrupção no meio do log é erro (`Corrupt`), não é escondida.

## Forma para sync

O log é a lista de `DataOp` em JSON estável (`TypedJson.OpToJson`); `ReadOps(afterSeq)` entrega as operações após um `seq` (ou `null` se já compactadas). Mapeamento candidato ao `eco-sync-wire.v1`: `recordType` `numa.data.op`, `recordId`=`opId`, `body`=JSON da operação, `revision`=SHA-256 do corpo. A revisão da entidade fica no corpo; o Numa decide ao aplicar, nenhuma autoridade remota é presumida. Transporte e perfil de escrita **não** implementados.

**Por que ainda não há perfil `numa.data.op` (verificado, não suposto).** O esquema de perfil de escrita v1 ([`eco-sync-write-profile.v1.schema.json`](../../../../platform/eco-sync/profiles/eco-sync-write-profile.v1.schema.json)) só aceita `key.source = path`, exige o objeto `path` (sufixo obrigatório, prefixos reservados) e a concessão com pasta designada, e `revision.parts` só admite `path` e `contentHash`. Uma operação de dados é identificada por `opId`, não por caminho de nota. Um perfil para ela exigiria **estender o esquema** (nova origem de chave, `path` opcional) e, portanto, mudar o contrato de perfis lido pelo leitor do Numa e pelo escritor da Mai; isso não é só um arquivo de dados e fica fora desta fatia (NN-006/NN-011: ADR próprio e vetores novos). O fio `eco-sync/v1` em si não precisaria mudar. Guarda automática: `tests/eco-sync-numa/DataOpProfileGapTests.cs` falha quando o esquema crescer, lembrando de publicar o perfil e seus vetores.

## Pontos de contato com a trilha semântica/dinâmica

- Tipos e campos aqui são a fonte; a trilha semântica deve **referenciar** `TypeDef`/`FieldDef` (nome, tipo, versão), não redefini-los (NN-001).
- Expressões derivadas aqui são mínimas (`+ - * /` sobre números); a linguagem de fórmulas do Numa, quando existir, deve entrar como outra forma de `Expression` com o mesmo contrato (derivado é só leitura).
- Mutações de outras trilhas devem passar por `Commit(DataOp)`.

## Limites honestos

Estado inteiro em memória; únicos e referências por busca linear; `opIds` crescem sem limite; sem criptografia em repouso; descarga de diretório após rename não garantida (pior caso: backup novo não aparece, nunca aparece incompleto); sem prova em SAF, Android ou aparelho; sem SQL; a UI é só a tabela mínima abaixo. Verificado por testes automáticos, não validado em aparelho.

## Tabela tipada na interface (mínima)

Restrições pela interface: na especificação de colunas, `Nome*:texto` marca a coluna como obrigatória, `Código!:texto` como única (as marcas se combinam, `Nome*!:texto`) e `Cliente>Clientes` (ou `Cliente*>Clientes`) cria uma coluna de referência a outra tabela. Todas já são semântica do `ITypedDataStore` (`FieldDef.Required/Unique/RefType`); a tela não inventa regra nenhuma. Na referência, a pessoa digita o texto da primeira coluna de texto da tabela de destino (sem diferenciar maiúsculas e acentos) e a tela grava o id; célula mostra o nome, não o id. Violação (obrigatório vazio, valor duplicado, referência inexistente ou ambígua, excluir linha ainda referenciada, tabela referenciada inexistente) aparece em palavras e nada é gravado; conflito de revisão recarrega o valor atual. Limites: as marcas só valem ao criar a tabela (a tela não migra colunas existentes); a referência é resolvida pelo texto, então duas linhas de destino com o mesmo nome obrigam a distingui-las (ou colar o id); a coluna de destino mostrada é sempre a primeira de texto, sem escolha; a tela não lista as opções (sem seletor). Teste `TypedDataViewUiTests.cs` (`TypedDataTable_Constraints...`). Verificado por teste automático e capturas headless, não em aparelho (NN-017).

`Urbe.Client/Ui/TypedDataTableView.cs`: criar tabela com colunas tipadas (`Nome:texto|número|sim/não|data`, `Nome=expressão` para calculada), adicionar e editar linhas (Enter ou sair do campo), excluir; cada mudança é um `DataOp` no `ITypedDataStore`, recusas e conflitos aparecem em palavras e a linha recarrega o valor atual. Teste headless `TypedDataViewUiTests.cs` inclui reabrir o banco; capturas de celular e desktop com `URBE_CAPTURE=<pasta>`. Ligada à navegação: comando “Tabela de dados” em Comandos (`data.table`, `MainView.TypedData.cs`, `Ui/TypedDataPanel.cs`) abre a tabela sobre o banco do vault, em armazenamento privado do app (`LocalApplicationData/Urbe/typed-data/<hash do vault>`, ajustável por `MainView.TypedDataFolder`), um por vault, criado só ao abrir o comando; Voltar do sistema fecha; o banco é fechado ao trocar de vault ou sair da tela. Teste `TypedDataNavigationUiTests.cs` (reabrir o app mostra a mesma tabela). Não foi validada em aparelho nem em SAF/Android (NN-017); o head Android ainda não define `TypedDataFolder` (usa a pasta local padrão).
