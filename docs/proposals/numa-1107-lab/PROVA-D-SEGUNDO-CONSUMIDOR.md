# Prova D — segundo consumidor independente (fatia 2: identidade, persistência, sincronização)

Cliente: `platform/eco-sync/tests/Ecosystem.Sync.MiniClient` (escrito só a partir do esquema, `tasks.item`, esquema de revisão próprio, sem referência ao Numa nem ao servidor). Servidor: o real (`Ecosystem.Sync.Server`) em Kestrel/loopback com SQLite em arquivo, dentro do processo do teste. Comando: `(cd platform/eco-sync && dotnet test --project tests/Ecosystem.Sync.Tests/Ecosystem.Sync.Tests.csproj)` — 79/79.

## O que cada afirmação tem de prova

| Aspecto | Provado com o cliente independente | Teste |
|---|---|---|
| Sincronização, remoções, conflito, outro locatário | sim (fatia 1) | `ProvaDTests` |
| Autoria carimbada pelo servidor a partir do token, não pelo `replicaId` | **sim (nova)** | `AuthorIsStampedByTheServer…` |
| Concessão somente leitura lê; a escrita falha com 403, fica pendente e nada é gravado | **sim (nova)** | `AReadOnlyGrantReads…` |
| Token revogado é recusado (401) e a escrita fica pendente | **sim (nova)** | idem |
| O reconhecido sobrevive a reinício do servidor; réplica nova reconstrói o fluxo; o mesmo cliente continua | **sim (nova)** | `WhatWasAcknowledgedSurvives…` |
| Resposta perdida + reenvio com a mesma operação = `duplicate`, sem segunda revisão | **sim (nova)**; falha se o cliente trocar o id da operação (mutação feita) | `ALostAnswer_…` |
| Mesmas garantias com o cliente de produto (Numa) | sim, mas por outros testes (`tests/eco-sync-numa`, Prova C) | não é desta fatia |

## O que NÃO está provado
- **Execução de IA pelo mesmo contrato.** O lado de IA (Instituição, `numa.jobs.*`) é testado com **modelo roteirizado**; isso prova o contrato no laboratório, não provedor real. Não há teste que ligue o cliente independente a um job de IA. Sem credencial externa, nada foi contratado nem gasto.
- Identidade real: os tokens são de laboratório (`DevStaticTokenResolver`); não há login, emissão nem rotação real.
- Servidor em rede real, outro processo/máquina e carga (Prova C cobre carga e recuperação).
- O MiniClient guarda a réplica só em memória; "persistência" aqui é a do servidor.

## Fatia 3 — consumidor independente do contrato de jobs (integração de bancada, não IA real)
`tests/eco-sync-mai-numa/IndependentJobClient.cs` fala com `POST /api/v1/commands/{name}` (`numa.jobs.submit`/`numa.jobs.get`) e **não referencia** Numa, Mai (Institution) nem o servidor (teste-guarda `TheIndependentClientReferencesOnlyTheFrameworkInCode`). Usa um principal próprio com só duas concessões (`numa.jobs.submit`, `numa.jobs.read`) na organização, criado por `principals.create_human` + `grants.create`: nenhuma permissão foi alargada.

REAL (processos/serviços do repositório): o servidor da Mai (`institution serve`, SQLite, fila com lease, worker) e o eco-sync (Kestrel/loopback). SIMULADO: o modelo, um endpoint HTTP local compatível com chat/completions que responde por roteiro. **Não é IA real, provedor real, credencial ou rede real**; token de laboratório, loopback, sem TLS.

| Verificação | Teste (`IndependentJobConsumerTests`) |
|---|---|
| Submissão → execução → recebimento → verificação: 3 notas no espaço compartilhado, corpo idêntico, `content_sha256` do job = SHA-256 do corpo, `missing_artifacts` vazio | `SubmitRunReceiveAndVerify…` |
| Modelo que "afirma sucesso" sem gravar, com conjunto declarado: `failed`/`artifacts_unconfirmed` | `AModelThatClaimsSuccess…` |
| Sem `expected_paths` (opcional no contrato) e sem gravação: `failed` — **falha se a correção do recibo for retirada (mutação feita no processo real)** | `AJobWithNoDeclaredSet…` |
| Mesma chave = mesmo job (`duplicate`), modelo roda uma vez; chave igual com outro conteúdo = `idempotency_conflict` | `ResubmittingTheSameKey…` |
| Concessão estreita: não escreve nota, não cria agente (`forbidden`), sem concessão não lê job (`forbidden`), token inexistente `unauthenticated` | `TheConsumersGrantIsNarrow…` |

Limitação concreta do contrato: nenhuma que bloqueasse; `expected_paths` ser opcional é o que permitia a lacuna do recibo, hoje coberta. Mudança em arquivo de outro: apenas `private`→`internal` em `ScriptedProvider`, `MaiProcess` e `Repo()` de `CourseEndToEndTests.cs`, para reuso.

**Limite de CI:** `tests/eco-sync-mai-numa` **não roda em nenhum workflow** (`eco-sync-ci.yml` cobre `eco-sync-numa`, não `eco-sync-mai-numa`); só roda local. Não alterei workflows (fora do escopo autorizado). Reproduzir: `dotnet build apps/institution/src/Institution.Server -c Release` e `(cd tests/eco-sync-mai-numa && dotnet test --project Ecosystem.Sync.MaiNumaTests.csproj -c Release)` — 20/20.

## Fatia 4 — persistência local do MiniClient (só em teste)
`MiniClient.ExportState/ImportState` (apoio de teste; o MiniClient vive em `tests/`, não há código de produto novo de réplica): réplica, cursor e operações não enviadas, sem o token. `ProvaDLocalPersistenceTests`: reiniciar a partir do arquivo retoma do cursor e envia o trabalho pendente; operação enviada e reenviada do arquivo após a "morte" vira `duplicate`, sem segunda revisão; o arquivo não contém o token. Mutação: ignorar o cursor ao importar quebra o primeiro teste. Prova que o contrato basta para retomar; **não** prova o armazenamento local de nenhum produto. eco-sync 82/82.
