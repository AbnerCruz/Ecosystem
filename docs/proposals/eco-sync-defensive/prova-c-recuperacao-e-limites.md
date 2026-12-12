# eco-sync — Prova C (recuperação, consistência, isolamento): resultados, runbook e limites medidos

Missão #1107, **somente laboratório local** (servidor próprio em loopback, tokens de desenvolvimento, dados sintéticos). Nenhum alvo real,
nenhum deploy, nenhuma exploração. Estado: pré-produção, G2 não aprovado ([ADR-0053](../../adr/0053-eco-sync-autoridade-de-plataforma.md), Proposto).
Os testes vivem em `platform/eco-sync/tests/Ecosystem.Sync.Tests/ProvaC*Tests.cs`; a verificação estrutural do arquivo SQLite está em `Support/Invariants.cs`.

## 1. O que foi provado (e como)

| Item da Prova C | Teste | Resultado |
|---|---|---|
| Cliente cai no meio do corpo; corpo truncado; cliente lento; cliente parado | `ProvaCNetworkAndInputTests` | nada gravado; servidor segue saudável; cliente parado não bloqueia outros; cliente lento (30 ms/20 B) é aceito |
| `kill -9` no meio de escritas (processo real, 24 clientes, 4 mortes) e reinício | `ProvaCRecoveryTests.Kill9_*` | `PRAGMA integrity_check = ok`, seq sem buracos, cabeça = último log, todo recibo `accepted` aponta para uma linha de log, uma linha de log por recibo; tudo que foi confirmado ao cliente sobrevive; reenvio com o mesmo `opId` dá `duplicate` com o recibo original; uma linha por operação no fim |
| Reinício durante pull paginado | `ServerKilledAndRestartedDuringAPagedPull_*` | o cliente retoma do cursor sem buraco nem repetição (250 deltas, 2 mortes) |
| `opId` idêntico em paralelo (64) | `ProvaCIsolationAndConcurrencyTests` | exatamente 1 `accepted`, 63 `duplicate`, 1 linha; com conteúdos diferentes: 1 vencedor, o resto `keyMismatch` |
| Adulteração/replay/expiração de cursor | `TamperedCursor_*`, `CursorFromTheFuture_*` | formas não canônicas e cursor além da cabeça: 400; replay de cursor antigo é determinístico; cursor não dá acesso a outro espaço |
| Revogação/redução de concessão no meio da sessão | `GrantChanges_MidSession_*`, `RevocationDuringAPagedPull_*`, `RevocationRacingWithWrites_*` | token revogado: 401 já no pedido seguinte; leitura apenas: 403 na escrita; concessão removida: 404 byte a byte igual ao de espaço inexistente; nenhuma escrita passa depois do retorno do `Revoke` |
| Adivinhar ids/blobs de outro tenant; existência de espaço alheio | `CrossTenant_IdGuessing_*`, `ExistenceOfAnotherTenantsSpace_*`, `ErrorBodies_NeverLeak_*` | mesmas respostas (status, corpo, cabeçalhos); mediana de latência equivalente (limite frouxo, guarda só contra oráculo grosseiro); erros não contêm token, caminho, SQL nem nome de tenant |
| Chaves/ids enormes, malformados, unicode, caminho-like | `EdgeIdsAndKeys_*`, `LoneSurrogates_*`, `MalformedStructures_*`, `PathishSpaceNames_*` | ida e volta byte a byte (sem normalização); controles/NUL/substitutos solitários/UTF-8 inválido/JSON profundo: 400, nunca 500, nunca gravado |
| Injeção de cabeçalhos | `HeaderInjection_*` | nada refletido; CR/LF em valor de cabeçalho não vira segundo cabeçalho |
| `limit` gigante | `PullLimit_*` | 1..500 estrito (400 fora disso, inclusive `+5`, ` 5`, `1e2`, `0x10`, dígitos largos, parâmetro repetido) |
| SQLite ocupado/lock | `SqliteWriteLockHeldByAnotherProcess_*`, `ReadersHoldingASnapshot_*` | leituras continuam (WAL); escrita espera 5 s e responde **503 + Retry-After**; depois do lock, o mesmo `opId` entra normalmente |
| Backup/restauração | `OnlineBackup_WhileWriting_*`, `VacuumIntoSnapshot_*` | backup online (API de backup do SQLite) durante escrita é consistente e verificável; restaura em servidor novo; histórico continua da cabeça restaurada; arquivo corrompido é recusado e **não** recriado |
| Autoria (revisão #1108) | `ProvaCAuthorshipTests` | ver §2 |

## 2. Defeitos encontrados e corrigidos (todos com teste de regressão; contrato v1 preservado)

1. **`limit`/`cursor` aceitavam formas não canônicas** (sinal `+`, espaços, zeros à esquerda; parâmetro repetido lia só o primeiro, divergindo de um proxy). Agora estrito (`SyncApp.cs`, `Cursor.TryDecode`).
2. **Cursor além da cabeça do espaço era aceito** e devolvia `nextCursor` no futuro: depois de **restaurar um backup mais antigo**, um cliente com cursor novo pulava em silêncio as operações posteriores. Agora 400 `invalid_input` com mensagem "recomece sem cursor" (o cliente refaz o pull completo; a mescla é idempotente).
3. **Lock de escrita de outro processo travava o pedido ~30 s** (timeout de comando padrão do provedor, apesar de `busy_timeout=5000`) e terminava em 500. Agora 5 s, **503 + `Retry-After: 1`**, nada gravado, operação reenviável (idempotente). O 503 está fora do envelope de erro v1 (transporte), sem corpo.
4. **Recibos de idempotência eram globais por `(space, replicaId, opId)`**: um segundo principal no mesmo espaço podia envenenar o `opId` futuro do primeiro (`keyMismatch`) ou receber o recibo dele. Agora o recibo é por principal (chave interna `principal/replicaId`); recibos antigos (autor nulo) continuam honrados.
5. **Autoria** (pedido #1108): o servidor carimba cada revisão com o principal autenticado (campo aditivo opcional `author` em deltas e recibos accepted/duplicate; schema atualizado). Nunca vem do corpo (`author` é membro desconhecido: 400) nem do `replicaId`. Bancos antigos migram no lugar (`ALTER TABLE ... ADD COLUMN author`), linhas antigas ficam sem autor (desconhecido, não adivinhado).

Sem defeito encontrado em: `kill -9` repetido, pull paginado com reinício, backup online/restauração, vazamento de existência entre tenants, NUL/UTF-8/substitutos, injeção de cabeçalhos.

## 3. Runbook de recuperação e backup (SQLite, pré-produção)

Arquivo único: `ECO_SYNC_DB` (+ `-wal` e `-shm` ao lado enquanto o servidor roda; WAL, `synchronous=FULL`).

**Backup (servidor ligado, sem parar)** — use a API de backup do SQLite, nunca `cp` do arquivo vivo (cópia do `.db` sem o `-wal` é inconsistente):

```bash
sqlite3 "$ECO_SYNC_DB" ".backup '/backups/eco-sync-$(date +%Y%m%dT%H%M%S).db'"   # ou VACUUM INTO '...'
sqlite3 /backups/eco-sync-XXXX.db "PRAGMA integrity_check;"                      # deve imprimir: ok
```

Em código: `SqliteConnection.BackupDatabase(destino)` (é o que o teste faz). **Verifique** o artefato antes de confiar nele: `integrity_check = ok`, e as consultas de `Support/Invariants.cs` (seq sem buracos, `spaces.head_seq = MAX(log.seq)`, um recibo `accepted` por linha de log).

**Restauração (servidor parado)**:
1. Pare o processo. 2. Guarde o arquivo atual (`.db`, `-wal`, `-shm`) fora do caminho, não apague. 3. Copie o backup para `ECO_SYNC_DB` e **apague `-wal` e `-shm` antigos** (um WAL de outra história sobre o backup corrompe). 4. Rode `integrity_check`. 5. Suba o servidor.

**Efeito sobre clientes**: um cliente cujo cursor veio da história perdida recebe **400 "cursor além da cabeça"**; ele deve refazer o pull sem cursor (idempotente) e reenviar o que ainda estiver pendente com os mesmos `opId`: o que já estava no backup volta `duplicate`, o que se perdeu depois do backup é `accepted` de novo. Edições feitas por outros clientes e perdidas só reaparecem se algum cliente ainda as tiver (o servidor não é cópia de segurança dos clientes, e vice-versa).

**Queda (`kill -9`, falta de energia)**: basta reiniciar; o SQLite recupera o WAL. Cada push é uma transação (cabeça, log e recibo juntos): não existe operação meio aplicada. Cliente que não recebeu resposta reenvia o mesmo `opId`. Banco que não abre ("file is not a database") é **recusado, não recriado**: restaure do backup.

**503 do servidor**: outro processo segura o lock de escrita do arquivo (backup mal feito, ferramenta aberta). Espere `Retry-After`; nada foi gravado.

Lacunas conhecidas (não resolvidas aqui): sem rotina de backup agendado, sem retenção, sem criptografia em repouso, sem teste em disco de produção (o `fsync` do contêiner não representa o de um disco real; `synchronous=FULL` é o que sustenta a promessa).

## 4. Limites medidos (LOCAL, indicativos)

Contêiner de 4 CPUs, loopback, SQLite WAL `synchronous=FULL`, sem TLS, runtime de teste (Debug). **Não são capacidade de produção.**

| Medida | Valor (execução registrada) |
|---|---|
| 64 clientes paralelos, push de 1 KiB | ~1.400 ops/s; latência p50 35 ms, p99 176 ms (`ProvaCRecoveryTests.MeasuredLocalLimits_*`; varia entre execuções, 600–1.400 ops/s com 16 clientes no `CapacityTests`) |
| Corpo máximo (padrão 1 MiB) | aceito; push de 1 MiB ~38 ms em média; 1 byte acima: 413 (contado em bytes UTF-8, não em caracteres) |
| Requisição máxima | `2 x maxBody + 64 KiB` (413 antes de ler o corpo se o `Content-Length` declara mais) |
| Crescimento do banco | ~4,4 KiB por operação de corpo de 1 KiB (cabeça + log duplicam o corpo; mais recibo e índices; inclui WAL) — o log nunca é compactado (ver README) |
| Espera por lock externo | 5 s, depois 503 |
| Páginas de pull | `limit` 1..500, padrão 100 |

Para repetir: `ECO_SYNC_LIMITS_OUT=/caminho/limites.txt dotnet test --project platform/eco-sync/tests/Ecosystem.Sync.Tests/Ecosystem.Sync.Tests.csproj --filter-class "*ProvaCRecovery*"`.

## 5. Riscos residuais

- Autenticação é de desenvolvimento (tokens estáticos, sem TLS, sem rate limit, sem quotas): flood, tamanho de espaço e tenant ruidoso não estão cobertos.
- O oráculo de tempo foi testado com limite frouxo (mediana); sem análise estatística fina nem rede real.
- `fsync`/disco real e falha de disco cheio não foram exercitados (a corrupção por kill foi, o disco cheio não).
- Um único escritor serializa os pushes; backup pesado compete por I/O.
- `author` expõe o id do principal a outros principais do mesmo espaço (intencional, é o que a autoria significa); ids de principal devem ser pseudônimos no IdP real (decisão aberta).
- Chaves Unicode NFC/NFD são distintas para o servidor; colisões de caminho no sistema de arquivos são problema do cliente.
