# Numa na Conta Abi · Eco Sync para Linux x64

## Limite da autorização

A [DEC-0078 A](../../../docs/governance/responses/DEC-0078.md) e o [ADR-0059](../../../docs/adr/0059-cofre-da-conta-abi-no-numa.md) aprovam a composição com Keycloak no realm existente e duas bases SQLite do Sync na Qnax sob TLS, mais a identidade Android exclusiva permanente do Numa, convivendo com a beta. A chave exclusiva foi emitida em custódia protegida na Qnax; o [registro candidato](../../../docs/architecture/numa-account-candidate/README.md) documenta somente valores públicos. Esta entrega não instala nem publica. Continuam exigidos revisão do certificado, perfis e domínio, backup protegido fora da VPS, concessão individual e provas. O PostgreSQL do IdP e a Instituição não são usados pelo Sync.

**Já cabe à operação** conferir os hashes da entrega, a disponibilidade de Linux x64, glibc, OpenSSL, Python 3.11+, systemd, o armazenamento e a custódia de cópias. Identificar, em leitura, qual proxy termina o HTTPS da origem aprovada, se aceita upstream em socket Unix por caminho de arquivo e qual é seu grupo exclusivo já autorizado. Confirmar que `/run/eco-sync.sock`, as unidades, a conta e os diretórios próprios estão livres ou pertencem exatamente a esta instalação. Se o proxy só alcançar TCP, não abrir uma porta nem substituir o proxy. A adaptação requer revisão da operação. O teste da bancada usou o SO local e um socket descartável.

**Antes de ativar** conferir a integração oficial desse código, os valores de registro, o binário vinculado à revisão, as permissões do destino, a política de cópia externa e a rota do proxy. A habilitação do cliente continua separada da instalação do servidor. Não enviar um token real para uma origem provisória.

## Registro do aplicativo

Os dois registros abaixo vêm do mesmo lote revisado do APK. Um registro por arquivo, UTF-8 com LF final. As variáveis são **valores conferidos**, sem defaults extraídos do aparelho, do disco ou do Hub.

| Entrada | Valor ou autoridade |
| --- | --- |
| `NumaIssuer` | `https://conta.abicruz.com.br/realms/eco`. Confirmar `issuer`, endpoints OIDC da mesma origem, PKCE S256, revogação e chaves públicas na descoberta do realm `eco` |
| `NumaClient`, `NumaAppLinkHost`, `NumaCallbackPath` | A proposta existente é `eco-numa`, `conta.abicruz.com.br`, `/numa/account/callback`. URI única proposta `https://conta.abicruz.com.br/numa/account/callback`, sem curingas |
| `NumaPackage`, `NumaSigningSha256` | Pacote e impressão SHA-256 pública do APK de distribuição aprovado, 64 dígitos hexadecimais em maiúsculas. Faltam os valores de emissão. A beta `app.urbe.csharp`, o certificado de desenvolvimento, o preview e o Hub são rejeitados |
| `NumaAudience` | Recurso único do registro P12. Precisa coincidir, byte a byte, com o mapper de audiência e o resolvedor. Não deduzir do nome do aplicativo |
| `NUMA_SYNC_ORIGIN`, `NUMA_SYNC_INSTANCE` | Origem HTTPS canônica com barra final e sem caminho, identificador estável da instalação autorizada. Ainda dependem do registro da operação. Não assumir a origem do IdP |

No checkout aprovado, examine a representação antes de executar qualquer administração. Os argumentos `SHA_*` vêm do registro de revisão independente. Não aceite o cálculo local como autorização.

```bash
set -euo pipefail
umask 077
ops="$PWD/platform/eco-sync/ops"
tool="$PWD/platform/eco-sync/tools/provision-numa-client.py"
beta="$PWD/apps/urbe/tools/urbe-dev.certificate.sha256"
android="$KIT/NumaAndroid.profile"
python3 -I "$tool" release-profile "$android" --sha256 "$SHA_ANDROID" --beta-certificate "$beta" >/dev/null
python3 -I "$tool" release-sync-profile "$KIT/NumaSync.profile" --sha256 "$SHA_SYNC" >/dev/null
python3 -I "$tool" render "$android" --sha256 "$SHA_ANDROID"
```

Formato de `NumaAndroid.profile` em ordem exata
```text
NumaPackage|NumaSigningSha256|NumaIssuer|NumaClient|NumaAudience|NumaAppLinkHost|NumaCallbackPath
```
Formato de `NumaSync.profile`
```text
NUMA_SYNC_ORIGIN|NUMA_SYNC_INSTANCE
```

Para uma sessão administrativa **já autorizada** no listener local do Keycloak, após as conferências anteriores, o operador do realm pode preparar o cliente desativado. Os argumentos recebem caminhos, não conteúdo de credenciais. Verifique qual listener local pertence ao Keycloak. Não adivinhe pela lista de portas.

```bash
python3 -I "$tool" stage-disabled "$android" --sha256 "$SHA_ANDROID" \
  --kcadm "$KCADM" --admin-config "$CONFIG_AUTORIZADA" --admin-origin "$ORIGEM_ADMIN_LOOPBACK"
```

Esta operação não reimporta o realm nem edita o Hub. Exige RS256, rotação do refresh token e reutilização máxima zero. O cliente público OIDC usa Authorization Code e PKCE S256, apenas o escopo padrão `basic` com `sub`, sem fluxo implícito, senha direta, conta de serviço, escopos opcionais, `offline_access` ou segredo. Os mappers `numa-client-id` e `numa-sync-audience` emitem `client_id` próprio e somente a audiência P12 no access token RFC 9068. Cadastro repetido idêntico e ainda desativado é idempotente. Configuração divergente é recusada. Não alterar o realm inteiro para fazer a checagem passar.

### Prazos da Conta Abi

Com uma consulta administrativa autorizada, selecione exclusivamente os prazos de sessão e os identificadores de cliente ilustrados em `SAMPLE` de [test-session-timeouts.py](test-session-timeouts.py). Em `attributes`, inclua somente `client.session.idle.timeout` e `client.session.max.lifespan` quando configurados. Nunca exporte o realm completo, usuários ou segredos.

Na raiz do repositório, execute `python3 -I platform/eco-sync/ops/audit-session-timeouts.py < prazos.json`. Compare os limites em segundos com o intervalo sem atividade e o tempo desde a entrada original. A saída estima uma sessão online nova, sem atividade de outros clientes. Ela não consulta a VPS nem modifica o provedor. A leitura de exemplo é sintética. Confira os limites reais antes de atribuir uma desconexão a inatividade ou expiração absoluta. Um login encerrado ou revogado exige nova autenticação.

Referências do Keycloak [prazos SSO e do cliente](https://www.keycloak.org/docs/latest/server_admin/index.html#_timeouts) e [cálculo da duração na versão 26.8.3](https://github.com/keycloak/keycloak/blob/26.8.3/server-spi-private/src/main/java/org/keycloak/models/utils/SessionExpirationUtils.java).

### Recuperação administrativa e retomada do edge

A falta de uma sessão administrativa autorizada é um bloqueio da operação, não uma razão para promover uma conta comum, abrir a administração no proxy ou editar o banco diretamente. Preferir a credencial administrativa já existente, validada no listener local. Se não houver, o [procedimento oficial de recuperação do Keycloak](https://www.keycloak.org/server/bootstrap-admin-recovery) exige todos os nós Keycloak parados para `bootstrap-admin`. A recuperação por cliente administrativo temporário requer autorização específica para a interrupção e para criar/revogar essa credencial; executar somente a operação autorizada, sem criar conta de usuário, alterar o realm inteiro ou reutilizar segredo do banco como credencial de administração.

Antes de qualquer manutenção autorizada, confirmar cópia verificada do banco dedicado e registrar dependências e estado atual das unidades. A configuração histórica do edge da Conta Abi ([6dd3b2a3](https://github.com/AbnerCruz/Ecosystem/blob/6dd3b2a3b0c87321e5ed6cf5a3244791dea27103/p11-edge.sh#L117-L118)) declara `Requires=eco-p11-keycloak.service` e `After=eco-p11-keycloak.service`; conforme [systemd.unit](https://www.freedesktop.org/software/systemd/man/latest/systemd.unit.html#Requires=), parar explicitamente a dependência pode parar também o edge. Não supor que iniciar o Keycloak depois o fará voltar.

```bash
systemctl show eco-p11-keycloak.service eco-p11-edge.service \
  --property=Requires,After,PartOf,BindsTo,ActiveState
```

Se ambas as unidades estavam ativas e a dependência for confirmada na instalação vigente, a rotina de retomada deve restaurar ambas, inclusive após falha ou interrupção da recuperação autorizada. Não reiniciar PostgreSQL, Caddy público, Eco Sync, Instituição ou serviços alheios para compensar uma falha de login.

```bash
systemctl start eco-p11-keycloak.service
systemctl start eco-p11-edge.service
systemctl is-active --quiet eco-p11-keycloak.service
systemctl is-active --quiet eco-p11-edge.service
```

Conferir discovery em loopback e na origem HTTPS autorizada, JWKS e emissor preservados, associação do Hub e metadados/discovery anônimo do Sync. Registrar duração e qualquer interrupção; a saúde de um processo não prova o caminho HTTPS. Se houve bootstrap temporário, remover somente o cliente administrativo efêmero identificado, conferir que uma nova emissão de token dele é recusada e eliminar as credenciais/configuração temporárias privadas somente após confirmar a revogação. Estado incerto ou cleanup incompleto exige interromper a próxima mutação e recuperar a custódia, sem repetir o bootstrap às cegas. O procedimento não autoriza habilitar o Numa; a habilitação continua sendo uma etapa separada, com os seus critérios próprios.

A associação Android requer uma entrada adicional autorizada para esse pacote e certificado no Digital Asset Links do domínio, mantendo a do Hub. A habilitação depende da identidade real, do retorno HTTPS verificado e do contrato aprovado. Validar o navegador de sistema com a sessão SSO existente, a renovação no Keystore próprio e o logout pela [jornada P11](../../../tests/P11Numa/README.md). Nunca copiar tokens do Hub. Reentrada no mesmo navegador só dispensa senha enquanto a sessão no provedor estiver válida.

### Conferência da autoridade e do Android

Execute `python3 -I "$ops/activate-numa.py" authority` no checkout integrado, conferido pela operação. Esta etapa é local. Exige a opção A da DEC-0078 registrada no portal ou a resposta direta exata de 22/12/2026 registrada em main (conforme communication.md §9), ADR-0059 aceito para a composição e a decisão **específica** que vincula o produto `urbe` no catálogo do AbiHub a pacote, canal, origem, certificado privado e projeto Android. A DEC-0032 se aplica a outro produto. A impressão do arquivo `urbe-dev.certificate.sha256`, a instalação de uma beta e a autorização de assinatura do Hub não conferem autoridade ao Numa. Este comando não assina nem altera o catálogo.

Preserve a beta e o cofre de origem. As betas 79, 81 e 82 usam `app.urbe.csharp`. O pacote de distribuição exige identidade própria. Siga a [transição pela Biblioteca do AbiHub](../../../tests/P11Numa/README.md), mantenha a cópia exportada pelo aplicativo e restaure em uma pasta nova. Confira a leitura dos dados antes de qualquer cópia voluntária para a conta. A primeira instalação com Conta Abi é paralela à beta.

Na bancada autorizada, o build explícito de distribuição com `prepare-account-apk.sh` inclui os dois registros públicos sob `assets/numa/`. Depois da assinatura autorizada e instalação pelo AbiHub, **antes de habilitar o cliente**, registre a conferência em arquivo novo. O identificador do dispositivo só entra no ADB. O comando verifica os mesmos bytes antes e depois de consultar a associação Android. Nenhum dado do cofre é lido.

```bash
(set -C
 python3 -I tests/P11Numa/probe-abihub-transition.py --serial "$SERIAL" account-installed \
   "$SHA_APK" "$android" "$APK" --profile-sha256 "$SHA_ANDROID" --sync-sha256 "$SHA_SYNC" \
   --version-name "$VERSAO" --version-code "$CODIGO" --assetlinks "$DAL" \
   --assetlinks-origin "https://conta.abicruz.com.br" --assetlinks-sha256 "$SHA_DAL" >"$RECIBO_ANDROID")
```

Confirme a saída zero, o registro de revisão do APK e o hash do recibo por via independente. A observação de bancada é evidência para o operador, sem poder de autorização. Não use o hash calculado de uma cópia recebida como sua própria aprovação. A verificação falha se o domínio tiver sido selecionado manualmente ou se o certificado, o perfil de login ou o de Sync não coincidirem.

## Serviço isolado

A conta dedicada `eco-sync` e seu grupo primário homônimo devem ser não privilegiados, sem login interativo ou grupos de outros serviços. Os scripts e a referência pública beta ficam na disposição do repositório em diretório versionado imutável, legível pela conta, administrado pelo operador. Não use diretórios em `/tmp`, `/home` ou links. Por exemplo, uma raiz própria em `/opt/eco-sync`, nunca em `/opt/eco-identity`. Não há instalação global de SDK, importação no banco de identidade, alteração de firewall nem porta nova.

Execute a preparação como essa conta. Use diretórios absolutos separados em armazenamento local. `RAIZ_PRIVADA` é exclusiva, modo 0700 e vazia na primeira instalação. `KIT` é 0700, propriedade da conta, contém os quatro arquivos e o registro definidos no [guia de cópia e reversão](README.md). O arquivo `public.jwks.json` é um recorte público conferido do emissor, apenas chaves de assinatura RSA de pelo menos 2048 bits com `kid` único, `n` e `e`. Não fornecer chaves de cifração, `x5c`, material privado ou uma URL. A rotação exige revisão do novo snapshot e troca offline pelo procedimento de seleção. Não há busca automática de uma chave desconhecida.

Em `review.json` use exatamente cinco campos. Os quatro valores de digest representam os SHA-256 aprovados em hexadecimal minúsculo.
```json
{
  "NumaAndroid.profile": "<sha256-android>",
  "NumaSync.profile": "<sha256-sync>",
  "public.jwks.json": "<sha256-public-jwks>",
  "eco-sync-linux-x64.tar.gz": "<sha256-tarball>",
  "listen": "unix:/run/eco-sync.sock"
}
```
O registro inteiro tem um SHA-256 independente `SHA_REVISAO`. Modelos e campos em branco falham na verificação. Use uma geração externa única, preservada separadamente dos bancos. A migração é explícita. Em instância já usada, faça a cópia verificada antes de qualquer migração, com ambas as unidades paradas.

```bash
sync=(python3 -I "$ops/numa-ops.py" "$RAIZ_PRIVADA" "$KIT" "$SHA_REVISAO")
stage=(python3 -I "$ops/stage-service.py" "$RAIZ_PRIVADA" "$KIT" "$SHA_REVISAO" --edge-group "$GRUPO_EXCLUSIVO_PROXY")
"${stage[@]}" --prepare-and-migrate "$GERACAO" --units "$UNIDADES"
"${sync[@]}" check
```

O comando pode ser repetido com os mesmos parâmetros. Ele não instala unidades ou concede acesso. O grupo exclusivo permite ao proxy comunicar-se pelo socket 0660, sem adicionar o Sync aos grupos do proxy. As unidades geradas executam somente a revisão conferida. A única área persistente gravável pelo serviço é o conjunto de dados selecionado. A proposta inicial limita CPU a 50% de um núcleo, memória a 512 MiB, sem swap para o serviço, e 32 conexões. São limites, não medição de pico. A aplicação opera com requisições de até 2.162.688 bytes.

Para casos excepcionais de associação manual de um titular confirmado, e **somente** com autorização individual de cada etapa, executar ainda com o processo parado. Pela [DEC-0080](../../../docs/governance/responses/DEC-0080.md), um titular novo pode ativar seu primeiro cofre autonomamente via servidor; a operação manual abaixo não é pré-requisito para esse fluxo. O sujeito é o `sub` verificado do emissor sob o registro Numa, nunca um e-mail. Os identificadores são opacos. A descoberta não concede titularidade ou direitos.

```bash
"${sync[@]}" owner-assign "$SUJEITO" "$ESPACO" "$OPERADOR"
"${sync[@]}" grant-rw "$SUJEITO" "$ESPACO" "$OPERADOR"
"${sync[@]}" bind "$SUJEITO" "$COFRE_OPACO" "$ESPACO" "$OPERADOR" --allow-local-edits
"${sync[@]}" backup "$COPIA" "$RECIBO"
"${sync[@]}" verify-backup "$COPIA" "$RECIBO"
```

Use diretórios distintos de custódia fora da instalação para cópia e recibo. Confira a guarda externa. O operador de sistema deve revisar as duas unidades e todos os caminhos contra a revisão aprovada, sem elevar conteúdo mutável da conta de serviço. Em cópia de revisão de propriedade do operador, verificar com `systemd-analyze verify --man=no --generators=no eco-sync.socket eco-sync.service`. Instalar somente essas duas unidades em `/etc/systemd/system/`, de propriedade de root, 0644. Preservar a revisão anterior. Não substituir uma unidade ou um socket alheios. No primeiro uso aprovado, com o proxy ainda sem expor a rota, usar `systemctl daemon-reload`, `systemctl start eco-sync.service` e conferir ambas as unidades ativas. A entrada `run-service` exige um único descritor de escuta Unix já aberto pelo gerenciador. `ExecStartPost` exige processo vivo e pronto (`GET /health/live` e `GET /health/ready` no socket privado), contrato 1.0 e recusa 401 à descoberta anônima. Repetir `"${sync[@]}" health` como conta do serviço. Só habilitar persistência com `systemctl enable eco-sync.service` depois das verificações.

### Sondas operacionais privadas (P61)

`health` exige `/health/live` em 200 (`{"status":"live"}`) e `/health/ready` em 200 (`{"status":"ready"}`). As sondas não exigem credenciais, não permitem cache e só existem na composição de laboratório ou no serviço pelo socket privado. Use o script e o binário da mesma revisão verificada; versões anteriores sem essas sondas não passam esta checagem. Não encaminhe `/health/*` pelo proxy HTTPS: os cinco caminhos públicos abaixo continuam inalterados. `/info` em 200 e a descoberta anônima em 401, sozinhos, não comprovam prontidão.

A prontidão verifica por conexões SQLite somente leitura os arquivos vigentes, a versão e as colunas do histórico e das concessões/revogações/titularidade, além do esquema exato de vínculo Numa. Se ausentes ou incompatíveis, retorna 503 (`{"status":"unavailable"}`), sem caminho, SQL, credencial ou conteúdo; não recria nem migra nada. Uma sonda por si só não comprova o IdP externo, integridade completa dos dados, capacidade de escrita, TLS, backup ou a jornada de um aparelho. Se o processo responde mas a instância não está pronta, suspenda o encaminhamento e preserve os arquivos para investigação offline antes de uma retomada autorizada. Não use uma reinicialização em ciclo para reparar autoridade ausente.

### Fronteira HTTPS

Manter a regra de acesso aprovada para a origem, o domínio TLS e os controles do proxy. Encaminhar para `/run/eco-sync.sock` via HTTP/1.1 somente os cinco casos abaixo. Recusar outros métodos e caminhos nesse prefixo, sem interferir em outras rotas. O serviço não precisa de DNS, credenciais administrativas ou conexão de saída.

| Método | Caminho exato |
| --- | --- |
| GET | `/eco-sync/v1/info` sem query |
| GET | `/eco-sync/v1/me/vault` sem query |
| POST | `/eco-sync/v1/me/vault/activate` sem query nem corpo |
| POST | `/eco-sync/v1/spaces/{space}/push` |
| GET | `/eco-sync/v1/spaces/{space}/pull` com a query original |

`space` contém 1 a 64 caracteres de `[A-Za-z0-9._:-]`. Preservar `Authorization`, `X-Numa-Vault`, `X-Numa-History`, tipo e corpo. O proxy substitui `Host` pela autoridade exata da origem aprovada e `X-Forwarded-Proto` por `https`, sem herdar esses campos do solicitante. Sem cache, redirecionamento, registro de tokens, query ou conteúdo. Nunca publicar a administração. Não interromper Instituição, web, correio ou provedor.

O POST de ativação é exclusivo do perfil Numa e não aceita IDs ou concessões do aparelho: valida o access token, cria três registros em uma transação e retorna o mesmo vínculo vigente em repetição; uma retirada anterior bloqueia reemissão. Conferir resposta sem cache, recusa a token ausente/Hub, concorrência, dois titulares isolados e dois aparelhos do mesmo titular. A alteração da rota é restrita ao método e caminho exatos, sem ampliar a rota de administração.

Antes do primeiro envio de tabela, o Numa consulta `GET /eco-sync/v1/info` para obter `maxBodyBytes`. O [contrato v1](../contract/eco-sync-wire.v1.schema.json) dispensa token somente para esses metadados. Pela origem HTTPS aprovada, conferir 200 com `contract=eco-sync`, `version=1.0`, `maxBodyBytes` e `maxPullLimit` iguais aos da instalação. A descoberta sem token deve continuar retornando 401. Dados e vínculo exigem autorização vigente. Validar a primeira edição de tabela em uma sessão nova e a reconexão entre dois clientes autorizados.

### Habilitação separada do cliente

Somente após a revisão do checkout, cópia e recuperação externas verificadas, serviço saudável e rotas autorizadas, use o operador já habilitado no realm e a cópia **dele** do kit exclusivamente público em diretório privado. Não entregue a sessão administrativa ao usuário Unix do Sync nem abra o diretório de dados ao administrador do realm. O `UUID_NUMA` é o identificador interno relido no registro desativado. Não é o sujeito, o identificador OAuth ou o identificador do cofre.

```bash
dados=("$KIT" "$RECIBO_ANDROID" --review-sha256 "$SHA_REVISAO" --device-sha256 "$SHA_RECIBO"
       --apk-sha256 "$SHA_APK" --assetlinks-sha256 "$SHA_DAL")
ativar=(python3 -I "$ops/activate-numa.py")
"${ativar[@]}" check "${dados[@]}"
"${ativar[@]}" check-routes "${dados[@]}"
"${ativar[@]}" enable "${dados[@]}" --staged-id "$UUID_NUMA" \
  --kcadm "$KCADM" --admin-config "$CONFIG_AUTORIZADA" --admin-origin "$ORIGEM_ADMIN_LOOPBACK"
```

`check` é offline. `check-routes` confere por HTTPS sem token e sem redirecionamento a associação de domínio, a descoberta do realm, PKCE, o conjunto público RS256, os limites do Sync e a recusa de descoberta anônima. `enable` repete ambas as conferências, exige o registro exato já existente e altera somente `enabled` daquele UUID. Repetição idêntica não grava. Não há cadastro de pessoa, troca de credencial, concessão ou vínculo. Se a releitura falhar após a alteração, a ferramenta tenta desabilitar o mesmo UUID e confirmar. Estado incerto exige interromper e conferir o registro no console habilitado. Para suspender o login, desabilitar somente esse UUID e retirar o acesso no Sync conforme a seção seguinte. Concluir no Numa a jornada de navegador, renovação após reinício, acesso do titular e retirada nos dois aparelhos.

### Revogação e reversão

Com o servidor ativo, `grant-revoke "$SUJEITO" "$ESPACO"` ou `revoke "$SUJEITO" "$COFRE_OPACO"` na mesma entrada `sync` retiram o acesso. Login ou concessão posterior não recriam a emissão. A revogação do provedor impede a renovação conforme a política dele. Ela não implica invalidação instantânea de todo JWT já emitido. Cada pedido consulta as revogações persistidas no Sync e revalida o vínculo. Em uma retirada urgente, retire explicitamente o acesso no Sync.

Na falha inicial retirar somente a regra do Sync e parar as duas unidades com `systemctl stop eco-sync.socket eco-sync.service`. Preservar dados e recibos. Para troca ou reversão, com ambas paradas, seguir `select` ou `rollback` no [guia de operação](README.md). Regerar as unidades com o kit e pin então vigentes, `"${stage[@]}" --units "$NOVA_SAIDA"` sem migração, e conferir de novo o slot gravável e o hash fixado antes de iniciar. Manter o serviço indisponível diante de divergência. Não restaurar banco para desfazer atualização de programa. Para perda de dados, a restauração P13 exige a autoridade vigente, cópia, recibo e uma geração inédita. Regerar as unidades para o novo slot. Não rebobinar cursores ou forçar a fila dos clientes.

## Reproduzir sem instalar

Na bancada Linux sem privilégios, conferir a árvore do servidor em `BUILD.txt` com `git rev-parse HEAD:platform/eco-sync/src/Ecosystem.Sync.Server`. Usar o binário gerado pelo [build fechado](README.md) ou o arquivo dessa mesma revisão com hash conferido. A única dependência Python adicional da prova é `cryptography`. O ensaio usa `systemd-socket-activate` em um diretório descartável e `systemd-analyze --user verify` para sintaxe. Não carrega unidades no gerenciador do sistema, não cria listener TCP, não usa sessão administrativa, proxy ou chave de distribuição.

```bash
(cd "$DIST" && sha256sum -c SHA256SUMS)
python3 -I "$ops/test-numa-service.py" "$DIST/eco-sync-linux-x64.tar.gz" "$SHA_PACOTE_CONFERIDO"
python3 -I tests/P11Numa/test-provision-numa-client.py \
  ProvisionNuma.test_disabled_staging_rejects_beta_and_foreign_callback_before_admin \
  ProvisionNuma.test_render_and_stage_use_exact_profile_then_repeat_without_write \
  ProvisionNuma.test_release_profile_requires_the_reviewed_bytes_and_independent_signer -v
```

A checagem de disponibilidade é local e não prova o navegador, a emissão de um token do realm, o domínio, o certificado, a inicialização após o reboot da VPS ou os limites de recursos sob carga.

### Serviço após perda total

Siga a [recuperação em raiz vazia](README.md#perda-integral-da-instalação) antes de preparar as unidades. Exija o SHA-256 do seletor vindo da reserva independente. Inclua `--selector-sha256 "$SHA_SELETOR"` em `stage-service.py` e antes da raiz em cada chamada de `numa-ops.py`, inclusive `health`. Não use `--prepare-and-migrate`. Confira o pin na unidade gerada e o slot gravável antes da instalação. A troca de seletor exige nova revisão do pin e das unidades. Em caso de divergência mantenha o socket e o serviço parados.
