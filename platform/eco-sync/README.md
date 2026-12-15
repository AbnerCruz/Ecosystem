# eco-sync — autoridade de sincronização do Eco (fatia 3, pré-produção)

Estado: implementação inicial sob a missão #1107 (G2 **não** aprovado; a dispensa para implementar foi decisão do
proprietário). Decisão arquitetural: [ADR-0053](../../docs/adr/0053-eco-sync-autoridade-de-plataforma.md), **Proposto**.
Contrato lógico de origem: [docs/eco/17-Contratos.md](../../docs/eco/17-Contratos.md) (linha Sync).

## O que é

Um servidor que guarda, por **espaço** isolado, o histórico canônico e ordenado de **registros** opacos e o entrega a
réplicas. Não sabe o que é uma nota ou uma tarefa: guarda `(recordType, recordId)`, um corpo de texto, uma chave única
opcional (o caminho da nota, por exemplo) e uma revisão escolhida pelo cliente.

- **Contrato de fio v1** (JSON sobre HTTP): [`contract/eco-sync-wire.v1.schema.json`](contract/eco-sync-wire.v1.schema.json)
  é a autoridade; [`contract/eco-sync-wire.v1.md`](contract/eco-sync-wire.v1.md) é o guia de leitura. Push com chave de
  idempotência e revisão esperada resulta em `accepted | duplicate | conflict | rejected`; pull paginado por cursor opaco;
  tombstones finais.
- **Servidor** (`src/Ecosystem.Sync.Server`): ASP.NET Core minimal API; SQLite em WAL com `synchronous=FULL`
  (`Microsoft.Data.Sqlite`). Cada push é uma transação `IMMEDIATE` que confere recibo, revisão e chave e grava cabeça,
  log ordenado (`seq` por espaço, alocada na mesma transação) e recibo juntos.
- **Isolamento**: todo pedido (exceto `GET /info`) leva `Authorization: Bearer`, resolvido a cada requisição por um
  `IPrincipalResolver`. O principal só enxerga os espaços que lhe foram concedidos: espaço alheio ou inexistente
  responde **404** (mesma resposta), concessão somente leitura que escreve responde **403**, token ausente, desconhecido
  ou revogado responde **401**.
- **Limites**: corpo <= 1 MiB (UTF-8, configurável) -> 413; ids, chaves e tipos com tamanho e alfabeto limitados -> 400;
  campos desconhecidos -> 400; `limit` de pull 1..500.

## Quem consome

| Consumidor | Onde | Como |
|---|---|---|
| Numa (Urbe) | `apps/urbe/csharp/src/Urbe.Core/Sync/HttpSyncAuthority.cs` | implementa `ISyncAuthority` só pelo esquema; **nenhuma referência de projeto** a esta pasta |
| Cliente independente (Prova D, semente) | `tests/Ecosystem.Sync.MiniClient` | registros `tasks.item`, esquema de revisão próprio, sem referência a servidor nem a Product |

Os tipos de registro que o Numa usa sob a v1 (nenhum muda o contrato): `numa.note`, `numa.folder` (pasta, vazia inclusive), `numa.attachment`
(manifesto de anexo) e `numa.blob:<prefixo do hash>` (partes endereçadas por conteúdo, um tipo por arquivo para o pull filtrar). O servidor
só guarda corpo de texto de até `maxBodyBytes`; anexos grandes são partes em base64 e o limite de um anexo deriva desse valor (ver SYNC.md do Urbe).

A integração das duas pontas só existe em testes de raiz: [`tests/eco-sync-numa`](../../tests/eco-sync-numa) (dois cofres
de pasta reais do Numa contra o servidor real em Kestrel/loopback).

## Rodar

```bash
export PATH=$HOME/.dotnet:$PATH
(cd platform/eco-sync && dotnet test --project tests/Ecosystem.Sync.Tests/Ecosystem.Sync.Tests.csproj)   # servidor + Prova D + capacidade
(cd tests/eco-sync-numa && dotnet test --project Ecosystem.Sync.NumaTests.csproj)                      # Numa contra o servidor
# servidor de desenvolvimento (só loopback):
ECO_SYNC_DEV_TOKENS='[{"token":"dev","principal":"eu","spaces":{"meu-espaco":"rw"}}]' \
  dotnet run --project platform/eco-sync/src/Ecosystem.Sync.Server   # ECO_SYNC_URL (padrão http://127.0.0.1:5077), ECO_SYNC_DB
```

## Recuperação, backup e limites (Prova C)

Runbook de backup/restauração, defeitos corrigidos, limites medidos (64 clientes, corpo máximo, crescimento do banco) e riscos residuais:
[`docs/proposals/eco-sync-defensive/prova-c-recuperacao-e-limites.md`](../../docs/proposals/eco-sync-defensive/prova-c-recuperacao-e-limites.md).
Autoria: cada revisão leva `author` (aditivo, opcional), carimbado pelo servidor a partir do token; recibos de idempotência são por principal.

## Capacidade (medida local, indicativa)

`CapacityTests` mede pushes de 1 KiB neste contêiner (4 CPUs, loopback, SQLite WAL com fsync por commit): ordem de
**~300 ops/s sequencial e ~1.000 ops/s com 16 clientes** em paralelo. Isso **não** é capacidade de produção: outro disco,
outra rede e TLS mudam o número. Servem apenas para mostrar que o desenho não tem um gargalo evidente em escala de
protótipo. O valor da última execução é impresso pelo teste (`ECO_SYNC_CAPACITY_OUT` grava em arquivo).

## Limites (leia antes de usar)

- **Sem provedor de identidade real na rota.** O executável só usa `DevStaticTokenResolver` (tokens estáticos,
  `ECO_SYNC_DEV_TOKENS`), **somente desenvolvimento e teste**, e se recusa a iniciar sem ele. Existem como biblioteca de
  laboratório, **não ligadas ao executável** até fechar a revisão P10 e a prova P11 (#1113): `OidcAccessTokenResolver`
  (P10: emissor, audiência exata, `typ` de token de acesso e claims `client_id`, `jti` e `iat` do RFC 9068, validade e
  assinatura assimétrica; principal = `sub` estável; revogação obrigatória; chaves de um JWKS em arquivo trocadas sem
  reinício, com atualização ruim ignorada e a última boa mantida) e `SqliteAuthorization` (P12: permissões por espaço e revogações de sessão, token e conta
  num arquivo próprio, separado do histórico, valendo na requisição seguinte; titularidade do espaço em registro próprio,
  distinta das permissões: só o primeiro dono de um espaço **novo** o provisiona, histórico preexistente sem dono só ganha
  dono por associação explícita do operador, um dono nunca é substituído, e histórico ilegível ou ausente é tratado
  como desconhecido, nunca como vazio; `orphans` lista os espaços com histórico e sem dono, por exemplo após uma restauração). Comandos de operador no arquivo de laboratório:
  `Ecosystem.Sync.Server authz provision|assign-owner|owner|orphans|grant|revoke|revoke-session|revoke-token|revoke-subject|show`
  (`ECO_SYNC_AUTHZ_DB`). O modo de desenvolvimento **recusa iniciar** fora de loopback ou com qualquer `ECO_SYNC_OIDC_*`
  presente. P11 (laboratório): `src/Ecosystem.Identity.Client` é o adaptador de cliente da sessão de conta (código de
  autorização + PKCE S256, renovação com rotação do refresh, revogação RFC 7009, armazenamento do refresh fornecido pela
  plataforma), sem dependências além da biblioteca base; `tests/.../Support/LabIssuer.cs` é um emissor **só de teste**, em
  memória e sem senha, para provar a jornada (dois clientes, mesma conta, encerrar uma sessão fecha só ela no servidor).
  Descoberta OIDC (`OidcDiscovery`, emissor exato, https salvo loopback, PKCE S256 exigido) e `HttpJwksKeySource` no
  servidor (rebusca periódica, falha mantém as últimas chaves boas, primeira busca falha fechada).
  `FileRefreshTokenStore`: o refresh sobrevive a reiniciar o app num arquivo selado por um `ISecretProtector` da
  plataforma (Keystore, DPAPI, Keychain; a biblioteca não traz nenhum), gravação atômica, só o dono lê no Unix; arquivo
  estranho, adulterado ou de outro aparelho lê como sessão encerrada (`LastProblem` diz o motivo).
  Não é candidato a IdP. IdP, banco e hospedagem são decisão aberta (DEC-0074).
- **P13 (preparação, sob as escolhas vigentes):** `Ecosystem.Sync.Server backup create|verify|restore` faz um conjunto de
  backup do histórico **e** do arquivo de autorização juntos (API de backup online do SQLite, um arquivo por banco, sem WAL),
  com `manifest.json` (hash e tamanho de cada arquivo, esquema, cabeça/log/registros por espaço). `verify` roda em qualquer
  máquina e recusa cópia alterada, manifesto editado, arquivo faltando, cabeça diferente do log ou esquema mais novo que o
  programa (o servidor também recusa abrir um histórico de esquema mais novo). `restore` só grava em caminhos vazios (sem
  `-wal`/`-shm` velhos) e, com `--carry-revocations <authz antigo>`, mantém revogações feitas depois do backup; permissões
  dadas ou retiradas depois do backup não são refeitas e o comando avisa. PostgreSQL, agendamento, retenção, cifragem e cópia
  para fora do host continuam com DEC-0074/ADR-0055 e com a implantação (P61).
  **Após interrupção no laboratório:** mantenha o serviço parado. Confirme o código de saída da restauração e a presença dos destinos esperados para este conjunto (histórico sempre; autorização se constava no manifesto ou se houve `--carry-revocations`). Se faltar a confirmação de sucesso, houver apenas parte do par esperado, sobrar `.restoring` ou houver sidecars inesperados, não inicie o serviço. Preserve os arquivos parcial/antigos fora dos destinos, verifique novamente o backup de origem e repita a restauração em caminhos vazios. O `verify` valida o conjunto de origem, não a atomicidade do par restaurado. O teste de falha de publicação não prova sobrevivência a `kill`/queda de energia e não implementa checagem automática na inicialização.
- **Sem TLS.** Escuta HTTP em loopback por padrão; terminação TLS fica para a implantação (decisão aberta).
- **Sem deploy.** Nada foi publicado, nem em Qnax nem em outro lugar; não há Dockerfile, workflow de release ou segredo.
- **SQLite é do protótipo.** PostgreSQL versus SQLite em produção é decisão aberta; um único escritor serializa os pushes.
- **Sem quotas por espaço/tenant, sem retenção/compactação do log, sem cifragem em repouso, sem rate limit, sem
  observabilidade além do básico.** Isto é a fundação, não o serviço.
- **Sem DEVICE.** Nada foi validado em aparelho; os testes são de CI/headless, com HTTP em loopback.
- O Numa só usa `HttpSyncAuthority` quando um host o injeta; o Numa o liga por uma tela de configurações (fatia 4), só quando a
  pessoa informa endereço, espaço e token; o sync continua opt-in e desligado por padrão.
