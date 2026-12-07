# Provas técnicas isoladas e reproduzíveis

Não executar em host com dados reais, assinaturas, sessions ou segredos. Não subir portas públicas, cobradores ou chaves de terceiros. Resultados locais são observações dessa configuração e não recomendação de produção.

| Prova | Comando e versão | Resultado observado |
|---|---|---|
| L01 | `python3 -B l01_recovery.py`, Linux/Python 3.12.16/SQLite 3.53.1. | Três execuções; SIGKILL antes/depois do commit, um único efeito, digest e ausência no restore detectados. |
| L02/L03 | [Mai](mai/README.md), runtime source recompilado no SHA base, SDK 10.0.404. | 3× morte/retomada real de processo, com fonte de resposta roteirizada; reserva parcial confirmada com usuário/recursos sintéticos. |
| L04 | [Hub](hub/README.md), código real do validador local, SDK 10.0.100. | Seis verificações de política em console, APK público/hash; sem instalação. |
| L05 | Keycloak 26.8.0 real, Java OpenJDK 21.0.13, Python 3.12/OpenSSL. | PKCE exigido, assinatura e estados/nonce, code de uso único, SSO entre dois clientes fictícios e negativa de audience errada no verificador de teste; ver abaixo. |
| L06 | PGlite 0.6.1, PostgreSQL 19.0 real em WASM, Node 24.22.3. | Dados sintéticos: consulta só no escopo, contexto ausente vê zero, escrita fora do escopo e role sem acesso recusadas. Nenhuma alteração em linhas. |

## L05 · Identidade em loopback

Obter [tar da release Keycloak 26.8.0](https://github.com/keycloak/keycloak/releases/tag/26.8.0), SHA-256 observado `9e41da899f838a58cd510fc98ed4f7cadc715aed5683e42aca20a0c9a2a3980a` (não é comparação com assinatura). Extrair em diretório descartável e copiar `l05-realm.json` para `KEYCLOAK/data/import/eco-lab-realm.json`. Em um mesmo ambiente local isolado:

```bash
KEYCLOAK/bin/kc.sh start-dev --db=dev-mem --http-host 127.0.0.1 --http-port 17610 --import-realm
# outro terminal do MESMO ambiente, após discovery responder 200:
python3 -B l05_oidc.py
```

O login é real no IdP, UI e troca de clientes são do harness HTTP (não apps Eco). Capturar autorização sem PKCE → recusada, login → assinatura valida, estado/nonce batem, reutilização de code recusada, segundo cliente sem digitar senha, audience distinta, verificador errado recusado. Fixture usa cookies em loopback explicitamente; **não** transplante este bypass para navegador/cliente real. Uma rodada completa levou 1,064 s, valor diagnóstico, não p95. As tentativas anteriores identificaram um erro no oráculo (Keycloak retorna erro OAuth por redirect válido, não só HTTP 400) e cookie em HTTP local. Corrigido sem relaxar o IdP. Esse processo usa DB de memória, sem reprovar/provar PostgreSQL do IdP, TLS, revogação/restore, escalabilidade, uso móvel, claims do produto ou homologação do provedor. Encerrar o processo e apagar o diretório após a prova.

## L06 · Políticas SQL em um motor PostgreSQL embutido

Criar diretório fora do checkout, instalar `npm install --ignore-scripts --save-exact @electric-sql/pglite@0.6.1` e dali rodar `node <checkout>/docs/proposals/eco-technical-foundation/lab/l06-postgres.mjs`. O script usa role sem privilégio e contexto declarado só pela fixture. O backend real deve configurar tenant de grant já validado, não confiar em entrada do cliente. Controle positivo de leitura e três negativos (contexto omitido, escrita para outro tenant, role sem permissão); contagem final = 2. Uma execução levou 2.537 ms incluindo SQL; sem inferência sobre carga/tecnologia escolhida. Não mede backend remoto/TLS, conexão simultânea, pooling, concorrência, segurança do app, RPO/PITR ou restore.

## L07 · Duas conexões TCP reais em PostgreSQL 17.12

Linux x64, Node 24.22.3, `pg@8.23.1`, distribuição de laboratório `@embedded-postgres/linux-x64@17.12.0-beta.19` (o binário reporta PostgreSQL 17.12; empacotamento não é recomendação de produção). Instalar dependências em diretório isolado. Fornecer servidor nativo efêmero ouvindo **somente loopback**, na porta 17620, cluster novo, papel sintético `eco_lab`, banco `postgres`. Não apontar para servidor existente: o harness cria e reinicializa a tabela sintética `eco_lab_jobs`.

```bash
npm install --save-exact @embedded-postgres/linux-x64@17.12.0-beta.19 pg@8.23.1
bin="$PWD/node_modules/@embedded-postgres/linux-x64/native/bin"
export LD_LIBRARY_PATH="$(dirname "$bin")/lib"
data=$(mktemp -d)
"$bin/initdb" -D "$data" -U eco_lab --auth-local=reject --auth-host=trust --encoding=UTF8 --locale=C
"$bin/postgres" -D "$data" -h 127.0.0.1 -p 17620 -c unix_socket_directories='' -c dynamic_shared_memory_type=mmap
# Em outro terminal do mesmo ambiente, a partir do diretório das dependências:
node <checkout>/docs/proposals/eco-technical-foundation/lab/l07-native-pg.mjs
```

Observado: duas sessões com transações sobrepostas receberam jobs distintos via `SKIP LOCKED`; token antigo de lease foi recusado; repetir a finalização não produziu nova transição. 22 ms englobam conexão, DDL e consultas em uma execução diagnóstica, não um SLO. Expiração foi induzida pela fixture, não pelo relógio/worker da Mai. Sem TLS, autenticação real, failover, restore, corrida prolongada, outbox ou efeito externo. Encerrar o servidor e apagar o diretório sintético. **Nunca usar trust de laboratório em serviço real.**

## L08 · Snapshot lógico PostgreSQL durante commits e verificação de blobs

A partir de um host de laboratório isolado e diretório descartável Linux x64 (usuário sem root), extrair os pacotes Debian [postgresql-17 e postgresql-client-17](https://deb.debian.org/debian/pool/main/p/postgresql-17/) versão `17.12-0+deb13u1` com `dpkg-deb -x <pacote> <destino>`. Rodar `python3 -B l08-live-backup.py <destino>/usr/lib/postgresql/17/bin`. O script cria dois clusters novos com portas locais 17623 e 17624; não usar em um banco ou host de produção. Os comandos oficiais são [pg_dump](https://www.postgresql.org/docs/17/app-pgdump.html) e [pg_restore](https://www.postgresql.org/docs/17/app-pgrestore.html).

Um lock em outra tabela segura o dump em andamento (observado em `pg_stat_activity`); oito transações de novos arquivos entram no banco enquanto o dump está vivo. Snapshot = 8 linhas; fonte após escritas = 16; restauração em outro cluster = as 8 revisões exatas. Todos os hashes conferiram. Alterar e retirar um blob referenciado foram detectados separadamente. Uma rodada observada: arquivo de 2.920 B, 0,071 s para restore e verificação; não é uma meta de RPO/RTO.

O ensaio prova o recorte lógico PostgreSQL + objetos imutáveis em filesystem, não snapshot de volume, PITR, credenciais/roles, recuperação de host/perda de energia ou S3. Os objetos continuam retidos na fonte e são selecionados usando o índice restaurado; não houve GC concorrente. Em produção, a cópia de objetos precisa ser concluída e validada **antes** de publicar o manifesto como backup pronto; o coletor não pode apagar objetos protegidos por uma cópia em curso. Artefatos e histórico do produto ainda não participaram.

## L09 · Conflito explícito entre dois clientes

[Reprodução, resultados e limites](sync/README.md). As réplicas e o servidor de ensaio foram reabertos após perda de ACK; o mesmo comando não criou outra revisão. Mantiveram-se as duas alternativas até a resolução; tombstone recusou ressurreição. Em PostgreSQL, não se pode transportar diretamente a ordem do SQLite para um cursor: [sequências não transacionais](https://www.postgresql.org/docs/17/functions-sequence.html) e [visibilidade em Read Committed](https://www.postgresql.org/docs/17/transaction-iso.html) justificam testar commit fora de ordem. Reproduzido separadamente no L11 abaixo.

## L10 · SSE, SignalR e recuperação por cursor

[Reprodução, baseline e limites](transport/README.md). Após reinício por SIGKILL, SSE retomou o histórico pelo cursor. A nova conexão SignalR entregou o aviso novo, sem histórico das notificações antigas; delta HTTP recuperou a sequência completa. Mantém SSE/long-poll como candidatos de aviso após validar clientes e rede, com histórico/cursor durável no domínio sempre. Não descarta a opção de SignalR para presença ou comunicação bidirecional.

## L11 · Cursor não pode seguir a sequência de inserção

Em host Linux isolado, usar os binários PostgreSQL 17.12 descritos no L08. Comando: `python3 -B l11-pg-cursor.py <destino>/usr/lib/postgresql/17/bin`. O cluster novo usa só loopback 17625 com dados sintéticos. A fixture não serve de configuração de produção.

**Contraprova:** sessão A reservou ID 1 sem confirmar; sessão B recebeu 2 e confirmou; o cliente leu 2 como cursor. Depois A confirmou, mas a consulta `pos > 2` nunca viu A. O dado não sumiu do banco; sumiu das atualizações do cliente. Observado em PostgreSQL 17.12, não em sync produtivo.

**Candidato:** contador transacional por stream junto à inserção do evento. Com A em aberto, a segunda sessão do mesmo stream ficou bloqueada por A; uma terceira do outro stream confirmou. Ao liberar A, o feed do primeiro stream entregou 1:A e 2:B. Rollback não consumiu posição nem publicou linha. Três reexecuções com resultados idênticos. [Regras de visibilidade](https://www.postgresql.org/docs/17/transaction-iso.html); [sequências](https://www.postgresql.org/docs/17/functions-sequence.html); [decodificação lógica](https://www.postgresql.org/docs/17/logicaldecoding-explanation.html).

Começar a prova de integração com cursor por stream autorizado, não com um único ID global. O mecanismo depende de todas as gravações passarem pela mesma transação e as serializa dentro de um stream; ainda não medimos contenção, muitos streams, assinantes, resync pós-retenção ou revogação, queda no fan-out, nem comportamento de múltiplos DBs. Uma opção futura para streams comprovadamente muito quentes é publicar a partir da ordem de commit da decodificação lógica, com consumidor idempotente e orçamento para retenção e reemissão do WAL. Não assumir que sequência maior, timestamp de cliente ou último cursor recebido garantem ordem de commit.

## L12 · Markdown editável no armazenamento real de pasta do Numa

[Ensaio e limites](numa/README.md): três processos reais, arquivo criado, editado, reaberto, verificado por hash. Duplicata e edição com hash velho não sobrescrevem. A atribuição e origem são texto declarado e verificável por comparação de bytes, não prova de autoria autenticada ou de operação da Mai. Para a lacuna entre os apps, ver [recibo cruzado](../10-Recibo-cruzado.md).

## L13 · Backup selado e recuperação depois de perder a origem sintética

Mesma versão de PostgreSQL e preparação do L08. Rodar `python3 -B l08-live-backup.py <destino>/usr/lib/postgresql/17/bin --sealed`, loopback 17626 e 17627, em host de laboratório isolado. [Saída observada](l13-observed.txt).

1. Tirar o dump com a mesma sobreposição controlada do L08. Excluir duas referências **da origem descartável** depois do snapshot. Uma passagem de coleta explicitamente ordenada mantém as duas cópias ainda apontadas pelo snapshot em preparo e coleta um órfão de controle.
2. A selagem sem um blob necessário é recusada e o diretório final não aparece. Depois da cópia íntegra, o pacote inclui dump, manifesto de referências/hashes e os blobs. Arquivos e diretórios são sincronizados antes da publicação por rename no mesmo volume.
3. Encerrar e remover o cluster fonte, o dump avulso e os blobs originais criados pela fixture. Restaurar apenas pelo diretório selado; PostgreSQL no segundo cluster devolve as oito referências esperadas e os bytes conferem. Alterar o dump depois de selar é detectado pelo verificador antes de nova restauração.

A lista de proteção é calculada pelo ensaio com limites conhecidos, não um serviço real de pin/GC concorrente. O destino é um diretório separado, **mas está no mesmo host/volume de laboratório**; apagar a origem da fixture não prova sobreviver à perda do host, energia, credenciais, mídia ou site. Sem PITR, RTO/RPO de carga real, autenticação/deploy ou endpoint S3. O ensaio valida integridade contra uma cópia incompleta ou alteração de bytes mantendo o manifesto; não assinatura, confiabilidade do armazenamento ou adulteração de dados e manifesto juntos.

### L14 — logout e refresh revogado em Keycloak real

Ver [confronto, comandos e limites](../12-Identidade-e-revogacao.md) e [saída L14](l14-observed.txt). Não confundir decisão online do IdP com validação local do token e, principalmente, com autorização do Eco. Não passou uma jornada nativa ou uma capability de produto.

### L15 — restauração Keycloak/PostgreSQL e quarentena do domínio

Ver [procedimento, oráculos e limitações](../14-Recuperacao-de-identidade.md) e [saída observada](l15-observed.txt). Um novo login em IdP real restaurado não torna uma decisão de domínio antiga utilizável. Barreira de domínio de ensaio, não condição de produção comprovada.

### L16 — checagem de grants no Hub, Lunet e Mai

Ver [prova, matriz e próximos oráculos](../15-Autorizacao-e-entrega.md) e [saída L16](l16-observed.txt). São componentes reais em testes isolados; não é revogação cross-product ou uma sessão nativa.

### L17 — Wasmtime/WASI em classe restrita

Ver [reprodução e decisão por perfil](../16-Isolamento-de-workers.md) e [observação L17](l17-observed.txt). Isto não substitui o ensaio de isolamento do worker nativo.

## L18 — recibo durável entre autoridades sintéticas

Host Linux **descartável**, Python 3 e PostgreSQL nativo 17.12. Usar binários verificados e a porta 17418 livre; o PostgreSQL da fixture inicia e encerra seu próprio cluster em loopback com `trust`, nunca perto de usuários/dados reais. O diretório do cluster é criado por `mktemp` e removido no fim. O laboratório não usa dependências Python externas.

Os pacotes Debian 13 amd64 usados foram `postgresql-17_17.12-0+deb13u1_amd64.deb` (SHA-256 `72443dcedfa0bdfa79dafdf414c18498b89929eeee1555e987c87154f3082fea`) e `postgresql-client-17_17.12-0+deb13u1_amd64.deb` (SHA-256 `53466b127f3f6e95c7a30352db7fcdd7b83d2143a03efbdcd005032b5047aa83`), extraídos com `dpkg-deb -x` para o mesmo diretório temporário, sem instalação. A partir desta pasta:

```bash
bash l18-run.sh /caminho/da/extracao/usr/lib/postgresql/17/bin
```

[Oráculos/limites](../10-Recibo-cruzado.md#resultado-l18--edição-e-recibo-em-duas-autoridades-sintéticas) · [Saída das três rodadas](l18-observed.txt). Observado em SQLite 3.53.1; o SQLite representa a intenção local do solicitante, não autorização para escrever no alvo.
