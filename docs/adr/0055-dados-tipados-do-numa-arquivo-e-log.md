# ADR-0055 — Dados tipados do Numa: arquivo (snapshot + log de operações) atrás de uma interface, SQLite adiado

## Status

Proposto. Fatia de laboratório da missão #1107, em que o proprietário dispensou o G2 para iniciar a implementação; **o G2 não foi aprovado** e este ADR não o substitui. Muda modelo de dados e acrescenta responsabilidade ao `Urbe.Core` (NN-011), por isso fica Proposto. A tela Tabela de dados grava neste armazenamento, neste aparelho, fora da pasta do vault. A sincronização desses dados não faz parte desta fatia. Aceitar este ADR continua com o proprietário.

## Contexto

O dossiê ([03](../product-plans/numa-dinamico/dossie/03-Banco-de-dados-e-Inspector.md), [05](../product-plans/numa-dinamico/dossie/05-Autoria-semantica-e-linguagem.md); requisitos NUM-R06, NUM-R12, NUM-R22 em [12](../product-plans/numa-dinamico/dossie/12-Requisitos-gates-e-estado-Eco.md)) pede que o usuário crie tipos e entidades com campos tipados e derivados, com integridade, transações, evolução de esquema, backup consistente que nunca copie um banco ativo, e uma forma de operação que possa depois viajar no `eco-sync` sem presumir autoridade remota. O dossiê trata SQLite como "candidato inicial, não decisão final" e alerta que URI do SAF (`AndroidVaultStorage`) não garante locking, journaling nem fsync.

## Problema

Qual armazenamento e qual forma de operação entregam, com prova, integridade, transação, migração, backup interrompível sem corrupção e restauração verificável, sem criar dependência que o Core não admite hoje e sem decidir no escuro a pilha final?

## Opções

Fatos observados no repositório: o conjunto de pacotes do `Urbe.Core` é fixado por `ArchitectureTests.CoreRunsWithoutUiNativeOrOtherProducts` (lista exata; acrescentar pacote exige editar esse teste, fora do escopo desta fatia); `Institution.Core` e o servidor do `eco-sync` já usam `Microsoft.Data.Sqlite` 10, mas são outros Products e não o Urbe; nenhum pacote SQLite existe no Urbe. Conhecimento geral, **não reverificado em fonte externa nesta fatia**: o SQLite em WAL depende de memória compartilhada e de locks de arquivo e não é suportado em sistema de arquivos de rede; uma URI de SAF não é caminho POSIX; `Microsoft.Data.Sqlite` traz binário nativo por RID via SQLitePCLRaw, o que pesa em AOT/Android e exige licença/proveniência próprias (`tools/check-license.mjs`).

| # | Opção | Prós | Contras |
|---|---|---|---|
| A | SQLite (`Microsoft.Data.Sqlite`) no Core | SQL, índices, transações maduras | binário nativo por ABI; teste de pacotes do Core bloqueia; SQL de uso geral e consultas ainda sem requisito; backup seguro exige `VACUUM INTO`/Backup API e disciplina de WAL; inseguro em pasta SAF |
| B | **Arquivo: snapshot autoverificável + log append-only de operações tipadas** (escolhida) | zero dependência; formato é a própria forma de sincronização; backup = serialização do estado em memória; recuperação de cauda rasgada simples | estado inteiro em memória (escala de dezenas de milhares de registros, não milhões); sem SQL; índices lineares |
| C | JSON/arquivo por entidade na pasta do cofre | legível, sincroniza com o cofre | sem transação multi-registro; SAF não dá rename atômico confiável; conflito de cópia |
| D | LiteDB/outro embutido | sem SQL nativo | dependência nova gerenciada de manutenção incerta; mesma questão de pacote e de backup |

## Decisão

Proposta: **opção B**, atrás de `ITypedDataStore` (`Urbe.Core/Data/Typed`), para que SQLite (opção A) possa ser a implementação posterior sem mudar chamadores se escala ou consulta o exigirem. A decisão de **adotar SQLite fica adiada**: depende de requisito de consulta/escala e da prova de custo em Android, que esta fatia não mede.

- **Motor transacional e diário privados do app, nunca usados diretamente dentro da pasta do cofre.** O banco ativo (`data.snapshot.json`, `data.log`, `data.lock`) mora em armazenamento privado do aplicativo; sua forma portátil é o snapshot autoverificável (também usado em backup/export). A evolução candidata de 25/12, descrita abaixo, acrescenta a publicação de conteúdo portátil na pasta física escolhida, sem transferir a autoridade transacional ou de sincronização para SAF. Isso contorna a restrição do SAF por construção; o comportamento no provedor Android real permanece sem prova em aparelho.
- **Toda mudança é operação tipada** (`DataOp`): `CreateType`, `MigrateType`, `Insert`, `Update`, `Delete`, com `opId` (idempotência), `expectedRevision` (entidade) e `expectedVersion` (esquema). Uma transação é um `Commit` de várias operações: valida e aplica na memória com desfazer; só então grava **uma** linha do log com checksum, descarregada em disco (`Flush(true)`). Falha: desfaz e o log não ganha linha.
- **Integridade:** tipo do valor, obrigatório, único, referência existente, exclusão restrita quando referenciado, campos derivados só leitura (calculados na leitura, nunca gravados; operando ausente ou divisão por zero dá vazio, nunca palpite).
- **Conflito (NUM-R06):** cada campo guarda a revisão em que mudou. Edição com revisão esperada antiga mescla se os campos diferem; no mesmo campo com valor diferente lança `Conflict` expondo campo, valor atual e valor tentado; valor igual converge. Exclusão com revisão velha conflita.
- **Migração:** passos `AddField` (obrigatório exige padrão), `DropField`, `RenameField`, versão do tipo +1, tudo-ou-nada, recusando o que quebraria campo derivado. Esquema desatualizado no escritor dá `Conflict`.
- **Backup:** `Backup(dir)` serializa o estado da memória para `.partial`, descarrega, renomeia; o nome final só existe completo. `VerifyBackup` confere tamanho e SHA-256. **Nunca copia o arquivo ativo.** `Restore` só em pasta nova ou vazia e devolve estado igual byte a byte (o snapshot) e linha a linha (`ExportCanonical`).
- **Escritor único:** `data.lock` com acesso exclusivo; segundo processo/instância recebe `Locked`. Dentro do processo, um cadeado serializa `Commit`.
- **Forma de operação para sync (sem autoridade remota presumida):** o log já é a sequência de `DataOp` em JSON estável (`TypedJson`). Mapeamento possível para um contrato de sincronização futuro (não incluído nesta fatia): `recordType` próprio (ex.: `numa.data.op`), `recordId` = `opId`, `body` = JSON canônico da operação, `revision` = SHA-256 do corpo, `expectedRevision` do registro nulo (cada operação é imutável). A revisão da entidade vive **dentro** do corpo e é decidida pelo próprio Numa ao aplicar; o servidor continua opaco. Este ADR não define o perfil nem implementa transporte; isso exigiria um perfil de escrita próprio, ainda fora desta fatia.

### Evolução candidata da pasta física (25/12/2026)

A direção autorizada de produto da jornada inicial (ADR-0061) exige que os dados portáveis acompanhem a pasta Numa escolhida. Esta extensão não aprova o G2, não muda o status proposto deste ADR, não adota SQLite e não usa uma URI SAF como caminho POSIX.

- Fonte de verdade **ativa**: o motor privado continua serializando transações e, no cofre sincronizado, preserva as réplicas confirmada/de trabalho, journal, IDs de operações, recibos, cursores, vínculo e geração em seu escopo privado. Nenhum desses dados de autoridade é restaurado de um arquivo compartilhado.
- A publicação local da forma portátil usa o estado consistente em memória de `urbe.typed-data/1`: esquema, entidades, valores e revisões, tamanho e SHA-256, sem o conjunto privado de IDs de operações. Assim, não copia um banco ativo ou expõe fila/credenciais. Em uma pasta gerenciada, commits locais e aplicação de deltas acionam nova geração imutável em `.numa-dados/Tabelas-*.numa`. O arquivo é lido de volta e conferido antes da atualização atômica do recibo privado. Conserva a geração anterior, limpa somente geração própria mais antiga com hash idêntico, e nunca substitui um arquivo editado externamente.
- A indicação de cópia verificada corresponde à última geração efetivamente lida e confirmada. A edição já está durável no motor privado, mas a cópia física pode estar pendente ou falhar. Uma falha não significa perda da transação privada nem confirmação de sincronização. A troca de pasta aguarda a publicação; o fechamento normal drena as gerações sem descartar o último commit. O caminho de ciclo de vida possui espera de 5 s para não afirmar confirmação indevida; atingir o prazo não cancela a escrita nem apaga a origem. A retirada do acesso não fica condicionada a uma cópia física bem-sucedida.
- A recuperação de conteúdo é um ato explícito. Com recibo privado válido, a última geração precisa coincidir com a pasta confirmada e o hash registrado. Após reinstalação, pode-se selecionar uma geração `.numa` verificável em um seletor de arquivos, mesmo sem recibo anterior; o destino é uma área de tabelas **local vazia**, sem substituir tabelas. Nenhuma credencial, réplica de conta, grant, ID de operação ou diário é obtido de uma cópia externa. O formato e conteúdo validados não demonstram que o arquivo foi criado por determinada pessoa. A recuperação não envia esses dados à conta. Um backup portátil não autoriza recuperar transações remotas nem substituir dados já sincronizados.
- Limite da recuperação portátil nesta candidata: 128 MiB por snapshot. As operações de cópia/migração conferidas em laboratório não demonstram desempenho para cofres grandes nem durabilidade no armazenamento físico depois de desligamento abrupto; uma transação cujo recibo de cópia física não chegou não é afirmada recuperável após desinstalação. Não há promessa de criptografia de arquivos em pasta compartilhada além das proteções do sistema e do armazenamento escolhido.

### NN-022: respostas

1. **Complexidade removida:** um único caminho de operações validadas para UI, assistentes e plugins, em vez de cada um gravar arquivos soltos.
2. **Consumidores reais:** nenhum ainda além dos testes (laboratório); o consumidor previsto é o Inspector/Numa dinâmico. Nada é extraído para `platform/`: fica no Product (local-first).
3. **Contrato:** `ITypedDataStore` + forma JSON de `DataOp`/snapshot (`urbe.typed-data/1`).
4. **Custo novo:** um formato versionado a manter e, se SQLite vier, uma segunda implementação.
5. **Saldo:** positivo enquanto for pequeno e sem dependência; reavaliar se o Inspector exigir consultas relacionais.

## Consequências

- Sem pacote novo e sem binário nativo; o teste de pacotes do Core permanece verde.
- Limites conhecidos (não mascarados): estado inteiro em memória; `Commit` e consultas lineares nos únicos; `opIds` vistos crescem sem limite (compactação de ids é trabalho futuro); histórico do log para pares só até a última compactação (`ReadOps` devolve `null` e o par precisa de snapshot); `Flush(true)` garante descarga do arquivo, não do diretório após o rename (em crash de energia o pior caso é o nome final não aparecer, nunca aparecer incompleto); sem criptografia em repouso; nenhuma prova em SAF/Android/aparelho (NN-017: verificado automaticamente, não validado em aparelho).
- Nada disso toca `.urbe/mapa.json` nem `.urbe/mundo.json` e não migra notas Markdown.

## Alternativas rejeitadas

- SQLite agora no Core (A): bloqueado pelo teste de pacotes do Core e pelo peso nativo em AOT sem requisito que o exija; adiado, não descartado.
- Arquivos soltos no cofre (C): sem transação nem rename atômico garantido em SAF.
- Copiar o arquivo do banco como backup: viola NUM-R12 (arquivo ativo).
- Resolver conflito de mesmo campo por "último vence": perde dado em silêncio; rejeitado em favor de expor.

## Referências

NN-001, NN-011, NN-017, NN-020, NN-022; dossiê 03/05/12; NUM-R06/R12/R22. ADR-0053 (sincronização) e ADR-0054 (perfil de escrita) continuam fora da main e fora desta fatia.
