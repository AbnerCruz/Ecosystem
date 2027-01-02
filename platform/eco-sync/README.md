# eco-sync — autoridade de sincronização do Eco (fatia 3, pré-produção)

Estado: implementação inicial sob a missão #1107 (G2 **não** aprovado; a dispensa para implementar foi decisão do
proprietário). Decisão arquitetural: [ADR-0053](../../docs/adr/0053-eco-sync-autoridade-de-plataforma.md), **Aceito para laboratório P00**.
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
| Cliente independente (Prova D, semente) | `tests/Ecosystem.Sync.MiniClient` | registros `tasks.item`, esquema de revisão próprio, sem referência a servidor nem a Product |

O adaptador real `HttpSyncAuthority` do Numa Core é consumidor opcional do contrato no laboratório (ver `tests/eco-sync-numa-contract`); não altera o host padrão, a UI, Android, SSO ou uma release. O MiniClient é independente e não é um Product registrado. Não há consumidor de produção nesta fatia.

### Entrega de trabalho ao cliente independente (P34)

Em loopback, execute `dotnet run --project tests/Ecosystem.Sync.MiniClient -- delivery PORTA` a partir de `platform/eco-sync`.
O processo lê da entrada padrão um token descartável na primeira linha e um objeto JSON na segunda.
Informe `instance`, `principal`, os recibos `request` e `message` (cada um com `conversation_id`, `id` e `seq`),
`artifact` com `id`, `version`, `size` e `sha256`, e `expected` com `agent_id` e `execution_id`.

O cliente confere OpenAPI v1 e catálogo, pedido próprio anterior na mesma conversa, resposta do agente,
artefato integral da execução e estado concluído com o mesmo pedido como gatilho. A saída inclui os IDs
e o hash verificado, sem texto ou token. Uma execução invisível ou fora da janela das 100 mais recentes
do agente não comprova entrega. A recusa não cancela o trabalho nem concede acesso. Códigos 10 e 11
indicam HTTP 403 e 401. Código 12 indica que a entrega não pôde ser confirmada.

## Rodar

```bash
export PATH=$HOME/.dotnet:$PATH
(cd platform/eco-sync && dotnet test --project tests/Ecosystem.Sync.Tests/Ecosystem.Sync.Tests.csproj)   # servidor + Prova D + capacidade
# servidor de desenvolvimento (só loopback):
ECO_SYNC_DEV_TOKENS='[{"token":"dev","principal":"eu","spaces":{"meu-espaco":"rw"}}]' \
  dotnet run --project platform/eco-sync/src/Ecosystem.Sync.Server   # ECO_SYNC_URL (padrão http://127.0.0.1:5077), ECO_SYNC_DB
```

## Recuperação, backup e limites (Prova C)

Backup, restauração e capacidade operacional pertencem a P13/P61. A composição dedicada do Numa autorizada pelas DEC-0078 e DEC-0080 tem instruções em [ops/SERVICO.md](ops/SERVICO.md); as sondas privadas distinguem processo vivo de dependências locais prontas, sem criar autoridade ou alterar rotas públicas. Este README não autoriza implantação.
Autoria: cada revisão leva `author` (aditivo, opcional), carimbado pelo servidor a partir do token; recibos de idempotência são por principal.

## Capacidade (medida local, indicativa)

`CapacityTests` mede pushes de 1 KiB neste contêiner (4 CPUs, loopback, SQLite WAL com fsync por commit): ordem de
**~300 ops/s sequencial e ~1.000 ops/s com 16 clientes** em paralelo. Isso **não** é capacidade de produção: outro disco,
outra rede e TLS mudam o número. Servem apenas para mostrar que o desenho não tem um gargalo evidente em escala de
protótipo. O valor da última execução é impresso pelo teste (`ECO_SYNC_CAPACITY_OUT` grava em arquivo).

## Composição P10/P12 em loopback

O cenário HTTP persistente de `OidcPrincipalTests` chama `VerifiedSyncHost.CreateLaboratory` no servidor.
O chamador confiável fornece uma raiz privada absoluta por instância, emissor HTTPS, audiência, chaves RSA
públicas fixadas e clientes autorizados. A rotação das chaves requer substituir a composição.
O caminho de `VerifiedSyncHost.AuthorizationPath` é provisionado separadamente pelo operador do laboratório.
A inicialização exige a base de autorização existente e usa a mesma autoridade para grants e revogações.
A presença de tokens estáticos impede essa composição. A entrada padrão em `Program.cs` continua isolada.

O diretório do histórico e das permissões varia com emissor e audiência. A separação depende da integridade
da raiz privada. Não copiar bases entre diretórios nem permitir que terceiros substituam os arquivos.
A consulta de histórico utilizada ao atribuir um proprietário exige as cinco tabelas do SyncStore
e um marcador `meta.schema` suportado. Ausência, formato desconhecido ou erro ao consultar os
registros significam histórico desconhecido (`HistoryUnknown`), não espaço vazio; o provisionamento
não cria proprietário nesse caso. Se uma restauração parcial conservar apenas recibos de
idempotência, o espaço continua na lista de espaços com histórico e requer atribuição explícita.
O marcador identifica o formato esperado, não autentica a origem
do arquivo: a raiz privada e a custódia continuam indispensáveis.
O host verificado exige as duas bases provisionadas. Para uma instância nova, o operador inicializa
explicitamente o histórico em `VerifiedSyncHost.HistoryPath` e a autorização em
`VerifiedSyncHost.AuthorizationPath`. A falta de histórico impede abrir a instância.
A implantação permanece desativada
até a decisão conjunta de IdP, banco e hospedagem da [DEC-0074](../../docs/governance/responses/DEC-0074.md).

## Recuperação offline da composição verificada (P13)

Com o serviço parado e diretórios privados sob custódia, `VerifiedSyncHost.BackupOffline` reserva
ambas as bases contra gravação enquanto `BackupSet` copia e confere os arquivos. Guarde o recibo
de origem e hash do manifesto separadamente, em local confiável. O hash não autentica a origem sozinho.

`VerifiedSyncHost.RestoreOffline` exige o recibo, a raiz original com a autoridade atual acessível
e uma nova raiz de recuperação. O conjunto precisa incluir ambas as bases. O fluxo preserva a união
das revogações e só conserva concessões presentes nos dois momentos, pelo menor acesso. Recusa um
titular do backup que não seja mais o titular atual. Não transfere concessões posteriores ao histórico antigo.
Verifique os acessos antes de qualquer retomada. Perder a autoridade atual exige recuperação separada e
impede este procedimento. Um arquivo antigo não substitui a fonte atual de revogações.

A restauração usa os dois arquivos de `BackupSet` dentro de um diretório temporário irmão do destino
e publica o diretório por renomeação sem sobrescrever. Sob interrupção, mantenha resíduos em quarentena
offline. Não há garantia de durabilidade sob perda de energia, nem autorização de implantação ou execução
em produção. A interface de rede e a entrada padrão permanecem inalteradas.

## Limites (leia antes de usar)

- **Sem provedor de identidade real.** A entrada padrão usa somente `DevStaticTokenResolver` com tokens estáticos em memória, sem
  hash, expiração ou rotação, **somente desenvolvimento e teste**. O servidor se recusa a iniciar sem `ECO_SYNC_DEV_TOKENS`.
  O IdP é decisão aberta (ADR-0053).
- **Sem TLS.** A inicialização recusa endereços externos para o perfil de tokens estáticos; terminação TLS fica para a implantação (decisão aberta).
- **Sem deploy.** Nada foi publicado, nem em Qnax nem em outro lugar; não há Dockerfile, workflow de release ou segredo.
- **SQLite é do protótipo.** PostgreSQL versus SQLite em produção é decisão aberta; um único escritor serializa os pushes.
- **Sem quotas por espaço/tenant, sem retenção/compactação do log, sem cifragem em repouso, sem rate limit, sem
  observabilidade além do básico.** Isto é a fundação, não o serviço.
- **Sem DEVICE.** Nada foi validado em aparelho; os testes são de CI/headless, com HTTP em loopback.
- A prova liga somente o adaptador Numa Core ao serviço local em teste; nenhum app ou vínculo operacional muda.

## Renovação da Conta Abi

O Abihub, o Numa e a Mai consomem a versão 0.2.0 de `Ecosystem.Identity.Client` pelo [pacote local verificado](../../docs/adr/0057-cliente-interno-da-conta-eco.md). Cada app usa o próprio cliente e o próprio armazenamento protegido.

Quando a tela fecha durante a renovação, o SDK termina a troca iniciada dentro do prazo HTTP do app e guarda a credencial sucessora antes de devolver o cancelamento. Um cancelamento anterior ao envio evita a requisição. A saída espera uma rotação em andamento para remover e revogar a credencial correta. A perda integral da resposta ou a morte do processo antes da gravação ainda pode exigir nova entrada. O SDK não repete a troca às cegas.

O emissor pode encerrar a sessão com `invalid_grant`. Falha de autenticação do cliente (`invalid_client`), rede indisponível ou falha do emissor interrompem a operação e conservam a credencial para uma tentativa posterior. Veja [RFC 6749, seção 5.2](https://www.rfc-editor.org/rfc/rfc6749#section-5.2).

Depois de um 401 na consulta do cofre, no UserInfo do Numa ou no whoami da Mai, o app pede outra credencial e repete a leitura uma vez. Respostas atrasadas para a mesma credencial recusada aproveitam a renovação já feita. O app confere os vínculos antes de conceder acesso. Na Mai a recusa persistente encerra a sessão de Mensagens. Nenhum envio ou ativação é repetido por esse mecanismo.

Para reproduzir, use a etapa de sessão portátil do [Hub](../../.github/workflows/hub-ci.yml), o [P11 do Numa](../../tests/P11Numa/README.md) e os cenários `--mai-reply-http` e `--cold` da Mai. A [auditoria de prazos](ops/SERVICO.md#prazos-da-conta-abi) distingue os limites do emissor das falhas locais.
