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
