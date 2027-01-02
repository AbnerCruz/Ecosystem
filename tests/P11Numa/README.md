# Conta própria do Numa

Use Linux e .NET SDK 10.0.405 com o empacotador da plataforma integrado
em #1173 (ADR-0057). A origem da identidade é exclusivamente local. Use o
cache das dependências normais de Urbe.Client já restauradas com o piloto
desligado. Na raiz, execute em Bash com um diretório privado novo.

```bash
set -e
work=$(mktemp -d)
python3 platform/eco-sync/tools/pack-identity.py "$work/feed"
bash tests/P11Numa/verify-feed.sh "$work"
opts=(--artifacts-path "$work/sep" -p:Configuration=Release -p:NumaIdentityPilot=true
      -p:EcoIdentityPackageProps="$work/IdentityPackage.props" -p:EcoIdentityFeed="$work/feed")
dotnet restore tests/P11Numa "${opts[@]}" --source "$work/feed"
dotnet build tests/P11Numa "${opts[@]}" --no-restore
dotnet "$work/sep/bin/P11Numa/release/P11Numa.dll"
dotnet "$work/sep/bin/P11Numa/release/P11Numa.dll" --store
```

O primeiro comando de execução usa o adaptador de Urbe.Client, transporte
sintético e armazenamento em memória. O segundo exercita o arquivo cifrado
com chaves em memória. O adaptador Android requer validação no dispositivo.
O perfil normal e o beta excluem a composição. O login por navegador ainda
depende do perfil próprio autorizado do Numa e de retorno verificado.

A fixture também exercita ForBrowser e SignInAsync com transporte sintético.
O host privado deve fornecer os endpoints aprovados, registro público e cofre
exclusivos do Numa, HttpClient sem redirecionamento automático e navegador
do sistema que devolva somente o App Link HTTPS verificado para essa tentativa.
O host deve cancelar a tentativa ao abandonar o navegador. A solicitação PKCE
fica em memória e um retorno sem tentativa ativa não inicia uma sessão.
O adaptador confere o destino e o SDK valida o estado e troca o código.
Nenhuma atividade Android, associação de domínio ou credencial é provisionada aqui.

## Entrada de dispositivo e concessão de sincronização (P11/P25)

A composição privada recebe os parâmetros aprovados pelo responsável pelo registro. Nenhum desses valores é deduzido dos dados do cofre, da conta do Hub ou do nome da pessoa.

| Campo | Fonte e requisito |
| --- | --- |
| `NumaIssuer` | Emissor HTTPS da Conta Abi. A descoberta OIDC deve devolver o mesmo emissor, endpoints da mesma origem, revogação e PKCE S256. |
| `NumaClient` | Identificador de cliente público próprio do Numa Android, liberado pelo provedor e pelo resolvedor P12. Não há segredo de cliente. |
| `NumaAudience` | Audience aceita pelo Eco Sync para esta instalação. O emissor inclui o cliente correto no access token. A confirmação P25 valida o sujeito e a audience no servidor. Os valores de `client_id` e `aud` vêm de seus respectivos registros, sem deduzir um pelo outro. |
| `NumaAppLinkHost`, `NumaCallbackPath` | Retorno exato `https://${NumaAppLinkHost}${NumaCallbackPath}`, sem curinga, query ou fragmento no registro. Caminho exclusivo do Numa. O servidor deve cadastrar essa mesma URI. Nenhuma URI nativa para desktop, Windows ou iOS é definida aqui. |
| `ApplicationId`, `NumaPackage`, `NumaSigningSha256` | Mesmo pacote Android privado aprovado nos dois primeiros campos. Passe o valor aprovado como propriedade global `-p:ApplicationId="$NumaPackage"` para não usar o padrão de prévia. O último é a impressão SHA-256 pública em 64 dígitos hexadecimais maiúsculos, correspondente ao único certificado do APK e ao Digital Asset Links do domínio. As identidades de prévia, beta e Hub são recusadas. |

Antes do build Android, forneça os sete campos públicos já aprovados como variáveis de ambiente e execute `bash tests/P11Numa/verify-feed.sh "$work" --android` em área privada nova. A verificação de integração rejeita os identificadores do outro aplicativo e grava os sete valores como dados em `NumaAndroid.profile` junto a `IdentityPackage.props`. O alvo privado compara esses valores com os que entrarão no app. Essa conferência detecta troca de entradas e não substitui autorização, registro no provedor nem assinatura.

Para compor também o Eco Sync, forneça `NUMA_SYNC_ORIGIN` e
`NUMA_SYNC_INSTANCE` com o par aprovado da mesma instalação. A origem
deve ser HTTPS canônica, terminada em `/`, sem caminho adicional,
usuário, consulta ou fragmento. A instância aceita de 1 a 64 caracteres
ASCII em `[A-Za-z0-9._:-]`. O preflight grava o par em uma linha
`ORIGIN|INSTANCE` no arquivo separado `NumaSync.profile`, sem alterar
os sete campos da identidade. A etapa de build usa esses mesmos dados em
`-p:NumaSyncOrigin="$NUMA_SYNC_ORIGIN"` e `-p:NumaSyncInstance="$NUMA_SYNC_INSTANCE"`.
Com as duas variáveis ausentes, só a
identidade é preparada. Par incompleto, entrada inválida ou qualquer
registro anterior exige corrigir a entrada e usar um diretório novo.

O perfil requer Release, `NumaIdentityPilot=true`, canal vazio, fora da compilação de emulador do CI, e os mesmos `EcoIdentityPackageProps` e `EcoIdentityFeed` conferidos acima. A verificação de associação nativa exige Android 12 ou posterior. O manifesto da Conta declara o App Link e `ACCESS_NETWORK_STATE` para observar a disponibilidade da rede padrão. A assinatura permanece separada.

`MainActivity.OnCreate` registra `AndroidNumaLogin`. Na abertura ou em `OnResume`, o Numa tenta usar uma sessão própria. Na primeira visita usa o navegador do sistema e a sessão normal do emissor, com `openid` e PKCE. O aproveitamento do SSO depende de perfil de navegador, sessão, consentimento e política do emissor. O app nunca recebe a credencial do Hub. A associação do domínio precisa estar verificada na ida e na volta. O retorno só serve à tentativa em memória, por até três minutos.

A credencial de renovação fica cifrada em `NoBackupFilesDir`, com chave do Android Keystore vinculada a pacote, emissor e cliente. A renovação usa a assinatura do pacote e o emissor configurado, sem abrir o navegador. Uma falha transitória conserva a credencial. Recusa definitiva do emissor encerra a sessão. Um marcador privado sem credencial impede uma nova entrada automática depois da saída. O menu de Notas permite retomar, entrar explicitamente ou sair do aparelho.

`AndroidNumaLogin.Register` recebe o par opcional `grant` e `confirm`. O primeiro resolve **localmente** a chave do cofre para um vínculo previamente autorizado e uma concessão offline cancelável. O segundo revalida com a autoridade da mesma instalação o token e o identificador opaco do cofre. Deve retornar apenas o vínculo vigente de leitura e escrita ou recusa definitiva. Indisponibilidade transitória deve resultar em erro de transporte. O par exige emissor, audience, cliente, origem HTTPS, instância, sujeito, identificador opaco e espaço coincidentes. Saída, troca de conta, revogação ou histórico incerto devem encerrar a concessão. O aplicativo não descobre servidores por nomes, não cria vínculos e não envia o caminho local.

O host de validação pode fornecer o par acima ou a descoberta pela origem HTTPS e instância conferidas na preparação. Não aceita ambos. Com a descoberta, o Numa consulta somente o vínculo canônico da sessão. Em um aparelho novo, monta uma área privada para os documentos e tabelas dessa conta. Se já houver uma pasta local aberta, a pessoa escolhe a mudança de cofre. O app nunca converte essa pasta em dados de conta.

Um aparelho que já montou o cofre pode reabri-lo offline após falha de transporte. A seleção cifrada com a credencial só localiza a área existente e exige o mesmo perfil e geração. Ao enviar, o aplicativo sempre renova a sessão se necessário e exige a confirmação atual. Uma recusa do vínculo (403 ou 404) retira a seleção. Sair apaga a sessão local. Os arquivos e as operações pendentes permanecem separados pelo vínculo original.

Se o Sync responder 401 à consulta do cofre, o Numa pede a renovação ao próprio emissor e repete o GET uma vez, verificando novamente todo o vínculo. Outro 401 bloqueia o acesso sem apagar a seleção nem liberar a abertura offline por esse motivo. A recusa definitiva da renovação pelo emissor encerra a sessão. Esse fluxo não repete o POST de ativação nem envia alterações.

O editor salva automaticamente. O estado da nota distingue gravação no aparelho, pendência, falta de conexão, envio, confirmação, erro e conflito. O recibo identifica a operação, nota e revisão. A confirmação de uma edição anterior não confirma a próxima. O menu da nota permite tentar outra vez após uma falha ou consultar a cópia em conflito. Uma pasta sem vínculo mostra somente o estado local.

Pela DEC-0080, o comando explícito **Ativar sincronização / abrir cofre** no menu do Numa chama POST /eco-sync/v1/me/vault/activate sem enviar parâmetros ou corpo. Uma conta nova recebe seu cofre privado vazio; uma conta com acesso vigente recebe o mesmo vínculo. Uma conta anteriormente desvinculada permanece bloqueada. A descoberta na abertura e a revalidação nos envios continuam GET, sem criar ou ressuscitar acessos. Validar a ação em dois aparelhos da mesma conta e contas independentes.

A fila dispara após gravar, na abertura, ao voltar ao primeiro plano e na retomada da rede. O mesmo despachante cuida de notas, tabelas e criação de anexos. Consulte abaixo os intervalos de leitura com o app aberto. A confirmação do texto de uma nota não atesta a chegada de seu anexo.

A verificação em Linux com Avalonia sem aparelho cobre o editor e as tabelas unidos a um servidor HTTPS em loopback. A prova instalada permanece pendente, incluindo associação de domínio, SSO após login no Hub, renovação pelo Keystore, reinício do aparelho, desconexão, reconexão, segundo aparelho e revogação.

## Registro do Numa em realm existente

O operador usa o mesmo `NumaAndroid.profile` aceito pelo build, com o
SHA-256 conferido na revisão do registro. O emissor do piloto já existente
e o perfil do Hub são referências de configuração. Para o Numa, `eco-numa`
e `/numa/account/callback` são propostas para revisão. A audience deve vir
do registro da instalação P12. O pacote Android privado, o certificado de
distribuição e a associação Digital Asset Links do Numa ainda precisam de
fonte autorizada. O pacote da beta e o perfil do Hub não servem a esse fim.

Na raiz, a revisão offline usa a representação exata que seria enviada.

```bash
python3 platform/eco-sync/tools/provision-numa-client.py render \
  "$work/NumaAndroid.profile" --sha256 "$reviewed_profile_sha256"
python3 tests/P11Numa/test-provision-numa-client.py -v
```

Em uma etapa operacional separada e autorizada, confirme que a descoberta
OIDC do Keycloak daquele listener local devolve o `NumaIssuer` aprovado,
os endpoints do próprio realm e PKCE S256. Então o operador pode usar
`stage-disabled` com o mesmo arquivo e hash, `--kcadm` apontando para o
`kcadm.sh` oficial, `--admin-origin` com a origem administrativa loopback
e `--admin-config` com o caminho absoluto da sessão administrativa já
autorizada nesse listener. Nunca passe credenciais ao provisionador.
Nenhuma chamada de administração ocorre em `render`.

Antes de chamar o cliente administrativo, `stage-disabled` confere o
certificado contra a impressão beta versionada e exige o mesmo domínio
HTTPS no emissor e no retorno. Consulte a [preparação do serviço Sync](../../platform/eco-sync/ops/SERVICO.md)
para usar os dois perfis da mesma revisão.

O provisionador exige a política RS256 e rotação do realm, cria somente
um cliente público **desativado** quando ausente e aceita repetir se a
configuração conferida continuar igual. Divergência recusa sem atualizar
o cliente. Registra URI exata e PKCE S256, usa o escopo `basic` existente
para o sujeito e não anexa escopos opcionais ou `offline_access`. A fixture P11 de 4fc5e354 registrou o mesmo tipo e `client_id`
em um cliente Numa sintético no Keycloak 26.8.0. Os mappers próprios emitem `client_id` e a audience P12 somente no access
token de tipo RFC 9068. A preparação não reimporta o realm, edita escopo
compartilhado, habilita conta ou concede acesso a espaços.

Com o cliente ainda desativado, confira o registro e a associação Android.
Só a operação autorizada pode habilitar o cliente para validação. Depois
dessa habilitação e antes de distribuir, o validador P12 deve observar no
token real o sujeito esperado, `client_id` do Numa, exatamente a audience P12 e
`typ=at+jwt`. Aquele ensaio também deve verificar o SSO pelo mesmo
navegador do Hub, reabertura e renovação em Keystore próprio. Os testes
deste diretório usam um substituto local do CLI e não comprovam emissão
de tokens no realm, App Links ou instalação.

### Preparação do perfil Android de produção

A beta pública 2.0.0-beta.81 está no pacote `app.urbe.csharp`, versionCode
2000081. AAPT2 e apksigner do Build Tools 37 confirmaram os metadados e o
único certificado do APK público, com SHA-256 do arquivo
`d2a44111cd1c490c176af04f00aebf364bed21cc9e9c61c1c1bd88bcaf8c2e90`.
O certificado coincide com `apps/urbe/tools/urbe-dev.certificate.sha256`.
A [beta.82](https://github.com/AbnerCruz/Ecosystem/releases/tag/urbe-csharp-v2.0.0-beta.82)
tem o mesmo pacote e certificado, código 2000082 e SHA-256 do APK
`b963aaafd3fe6f5fa2b0262e899ff9ad0cba9c0be3d99f639503eb9388599f59`.
Essa identidade só serve para continuidade da beta. A emissão com Conta Abi exige autorização própria.

O registro de produção é a mesma linha de sete campos, com pacote e
certificado diferentes dos de desenvolvimento. Emissor e App Link usam
a mesma autoridade HTTPS aprovada. O identificador de cliente próprio,
a audience P12 e o caminho exato de retorno vêm do registro aprovado.
Não há valores operacionais padrão. Prepare os arquivos de build usando o
registro revisado e um registro Sync separado, ambos em caminhos
absolutos e com seus SHA-256 aprovados de forma independente.
`NumaSync.profile` contém exatamente `ORIGIN|INSTANCE` em UTF-8
terminado por LF. Neste modo, as variáveis de ambiente do Sync não
fornecem os valores ao build:

```bash
bash tests/P11Numa/verify-feed.sh "$work" --android-release \
  "$approved_profile" "$reviewed_profile_sha256" \
  "$approved_sync_profile" "$reviewed_sync_sha256"
```

A composição Android de produção usa `NumaIdentityPilot=true` para
incluir o cliente existente, mais `NumaIdentityRelease=true` e
`NumaReleaseProfileSha256` e `NumaReleaseSyncSha256` com os respectivos
digests revisados. `NumaSyncOrigin` e `NumaSyncInstance` devem coincidir
com a linha revisada pela mesma autoridade do servidor. A condição exige
`Configuration=Release`, canal vazio e build fora do emulador de CI.
Os sete parâmetros de build devem coincidir com o registro. Nenhuma
etapa prepara chave ou distribui APK. O cliente continua verificando no
Android o certificado previsto e o estado de domínio `verified` na
ida e na volta pelo navegador. O SSO usa a sessão do navegador, com
cliente e armazenamento próprios do Numa.

Na bancada autorizada com workload Android, a preparação dos dois
registros e a consulta dos alvos do projeto têm uma entrada única.
Forneça área nova, feed local e os mesmos parâmetros revisados que o
operador usará na rota oficial. Use um caminho absoluto sem espaços
nem caracteres de controle do MSBuild.

```bash
bash tests/P11Numa/prepare-account-apk.sh "$work" \
  "$approved_profile" "$reviewed_profile_sha256" \
  "$approved_sync_profile" "$reviewed_sync_sha256" \
  "$reviewed_version_name" "$reviewed_version_code"
```

O comando confere a identidade do pacote, o título, a versão, o
manifesto, o formato APK e a exigência de keystore. Após validar os dois
registros no MSBuild ele grava `NumaAccount.rsp` e imprime seu SHA-256.
Esse arquivo local contém as propriedades públicas do perfil e os
caminhos absolutos do feed. Não o versione. O operador pode repetir a
conferência no mesmo diretório.

```bash
dotnet msbuild apps/urbe/csharp/src/Urbe.Android/Urbe.Android.csproj \
  "@$work/NumaAccount.rsp" -nologo \
  -target:RequireNumaIdentityReleaseProfile,ValidateNumaIdentityProfile
```

### Empacotamento ARM64 sem assinatura

A rotina de preparo não executa empacotamento, assinatura ou publicação.
O ambiente autorizado de compilação deve possuir .NET SDK 10.0.405 com
workload Android, JDK e Android Build Tools; instale as dependências
normais apenas na bancada autorizada e preserve o cache. Com Conta Abi
desativada, restaure o projeto Android normal para aquecer o cache; gere
o feed local fixado pelo empacotador da identidade em um diretório
privado novo, fora do checkout. Confirme o SHA exato do código aprovado.

```bash
python3 platform/eco-sync/tools/pack-identity.py "$work/feed"
bash tests/P11Numa/build-unsigned-account-apk.sh "$work" \
  "$approved_profile" "$reviewed_profile_sha256" \
  "$approved_sync_profile" "$reviewed_sync_sha256" \
  "$reviewed_version_name" "$reviewed_version_code" "$reviewed_source_sha"
```

O alvo `PackageUnsignedNumaRelease` usa a sequência completa adotada
na correção do Hub (#1182), incluindo `CoreBuild` e `_CompileDex` antes
de `_CopyPackage`; proíbe os alvos de assinatura para a composição de
produção. A entrada valida os perfis, restaura e compila em saída
isolada, exige um único APK ARM64 não-debuggable e confere pacote,
versão, retorno HTTPS, bytes dos perfis embutidos, DEX, cliente nativo e
ausência de assinatura. A prova estática não substitui instalar o APK
final assinado. A saída privada contém somente `Numa-unsigned.apk`,
`SHA256SUMS` e `build-record.txt`.

A chave definitiva permanece exclusivamente na VPS autorizada: transfira
o artefato pelo caminho aprovado, confira o hash no destino e faça
zipalign/assinatura com as ferramentas oficiais no destino. Não passe
keystore, senha ou alias ao MSBuild. Valide o arquivo assinado com
`verify-apk.py`, o App Link real e a jornada Android instalada; só então
encaminhe a distribuição oficial. A beta e a prévia não têm o perfil
operacional e jamais substituem este artefato. Não reutilize o workflow
privado do Hub nem fixe no código o registro de outra autoridade.

`urbe-checks.yml` e `urbe-csharp-mobile-release.yml` atuais não aceitam
este perfil: compilam prévia e beta, respectivamente. A execução deste
alvo exige uma bancada Android autorizada ou o fluxo CI especificamente
revisado para o Numa; nenhuma mudança de workflow está implícita nesta
rotina. Não publique arquivo unsigned como release.

### Pré-validação estática do APK já assinado

Use ferramentas Android oficiais instaladas na bancada. A cópia do
`assetlinks.json` deve vir de
`/.well-known/assetlinks.json` no HTTPS do host aprovado, com origem e
SHA-256 registrados pelo operador. O verificador não faz GET nem atesta
de onde veio a cópia. O pacote, versão, manifesto, certificado único e
associação são conferidos contra as entradas revisadas. A inspeção
também exige `ACCESS_NETWORK_STATE` no manifesto do Numa com Conta Abi
para a retomada de rede. Não imprime caminhos, host ou certificado.

```bash
python3 tests/P11Numa/verify-apk.py "$work/NumaAndroid.profile" "$signed_apk" \
  --profile-sha256 "$reviewed_profile_sha256" \
  --version-code "$reviewed_version_code" --version-name "$reviewed_version_name" \
  --assetlinks "$operator_assetlinks" --assetlinks-origin "$reviewed_https_origin" \
  --assetlinks-sha256 "$reviewed_assetlinks_sha256"
python3 tests/P11Numa/test-verify-apk.py -v
```

Se necessário forneça os executáveis oficiais com `--aapt2`,
`--apkanalyzer` e `--apksigner`. Saída de assinante ambígua ou em formato
não reconhecido é recusada. O teste focal usa saídas controladas. O
SHA-256 do APK reportado pelo verificador identifica a entrada estática
para a próxima prova. O estado `verified` no Android, o retorno pelo
navegador e a sessão após reabrir exigem a bancada Android autorizada.

### Comprovação da instalação e atualização pelo AbiHub

A DEC-0032 aprova somente o Lunet. Reutilize os controles de confiança
do AbiHub (#1197) com aprovação própria do Numa para pacote, canal,
certificado e configuração do catálogo. O operador preserva os recibos
do canal e a evidência do consentimento e da confirmação pelo Android.

Numa bancada descartável autorizada, registre a beta anterior antes de
qualquer ação no AbiHub:

```bash
python3 tests/P11Numa/probe-abihub-transition.py --serial "$serial" baseline 79
```

Use `baseline 81` ou `baseline 82` conforme a versão instalada. Após a instalação consentida do Numa
com Conta Abi, confirme ambos os APKs com os hashes já revisados:

```bash
python3 tests/P11Numa/probe-abihub-transition.py --serial "$serial" coexist \
  "$beta_sha256" "$numa_sha256" "$work/NumaAndroid.profile" "$signed_apk" \
  --profile-sha256 "$reviewed_profile_sha256" \
  --version-code "$reviewed_version_code" --version-name "$reviewed_version_name" \
  --assetlinks "$operator_assetlinks" --assetlinks-origin "$reviewed_https_origin" \
  --assetlinks-sha256 "$reviewed_assetlinks_sha256"
```

Para atualizar o Numa com Conta Abi, forneça os dois APKs aprovados e a
mesma identidade revisada. A sonda valida ambos antes de consultar a
bancada. Exige hashes diferentes e `versionCode` estritamente crescente.
Confere a beta e o Numa anterior instalados, aguarda o operador
atualizar pelo AbiHub, com consentimento Android, e confere os APKs
instalados depois da confirmação:

```bash
python3 tests/P11Numa/probe-abihub-transition.py --serial "$serial" account-update \
  "$beta_sha256" "$numa_sha256" "$work/NumaAndroid.profile" "$signed_apk" \
  --previous-apk "$previous_apk" --previous-sha256 "$previous_sha256" \
  --previous-version-code "$previous_version_code" --previous-version-name "$previous_version_name" \
  --profile-sha256 "$reviewed_profile_sha256" \
  --version-code "$reviewed_version_code" --version-name "$reviewed_version_name" \
  --assetlinks "$operator_assetlinks" --assetlinks-origin "$reviewed_https_origin" \
  --assetlinks-sha256 "$reviewed_assetlinks_sha256"
```

Se a transição precisar primeiro de uma atualização da beta para obter
o exportador, use `beta-update <79|81|82> <apk> <sha256>`. Essa etapa
verifica a família beta e o código crescente e tem aprovação própria.

A sonda lê os hashes dos APKs instalados, sem transferir arquivos ou
consultar o cofre. A abertura pelo toque, a preservação dos dados, o
retorno de navegador e a sessão persistida são provas separadas.

### Copiar dados da beta com autorização do titular

1. Preserve a beta e o cofre de origem. Exporte pela beta e guarde o ZIP. Se o exportador não incluir tabelas, mantenha o banco antigo até poder gerar uma cópia completa. Para arquivos em pasta acessível pelo seletor, pode-se usar a pasta de origem diretamente no passo 3.
2. Na instalação do Numa pela Biblioteca, confira o [registro do APK e do domínio](../../platform/eco-sync/ops/SERVICO.md#conferência-da-autoridade-e-do-android). Em **Importar arquivos → Restaurar em nova pasta**, crie e confira a cópia local. Restaurar não envia dados à conta.
3. Com a conta e o cofre confirmados, escolha **Importar arquivos → Pasta inteira**. Revise o destino e a lista de notas e anexos. Cancele se não coincidirem. Ao confirmar, a cópia preserva a origem. Havendo colisão, confira o destino antes de tentar novamente.
4. Para levar as tabelas, escolha **Importar arquivos → Copiar tabelas de um backup** e selecione o ZIP original. Confira nomes e total de linhas. Só é aceita a primeira cópia em uma fila de tabelas vazia. A ação não faz mesclagem de tabelas.
5. No outro aparelho, reabra e confira o texto da nota, IDs e valores das linhas e o SHA-256 do anexo. Em dados descartáveis, renomeie e exclua uma nota, confira a lixeira e depois teste uma exclusão offline concorrente com uma edição remota. Confirme uma só cópia em **Conflitos**, a revisão remota preservada e ausência de reenvio ao reabrir.

### Sincronização com o Numa aberto em dois aparelhos

Use somente uma bancada Android descartável. Prepare duas instalações
aprovadas de mesmo hash e perfil pela Biblioteca. Confira o APK e o
App Link pelos passos acima. Reserve um espaço de teste isolado,
com titularidade, vínculo e permissão já confirmados pelo servidor.
A sonda observa a tela acessível e o PID de cada processo. Não simula
o sinal do Android, não controla a rede e não grava telas nem tokens.

1. Escolha um identificador inédito de oito dígitos hexadecimais
   minúsculos em `case_id`. Nos dois aparelhos, mantenha aberta a mesma
   nota em modo Fonte, com o único texto `Base-<case_id>`, já confirmado.
2. Desconecte A pelo ponto de acesso de laboratório, sem sair do Numa.
   Em A, substitua o texto inteiro por `Envio-<case_id>`. Aguarde a
   indicação de salvamento local. Mantenha as telas ativas e execute
   o observador. Use no conteúdo o valor escolhido, sem os sinais < e >.
3. No primeiro aviso da sonda, restaure a rede externamente. Não toque
   em A. Após as duas confirmações, edite apenas B para `Volta-<case_id>`.
   O texto deve chegar ao mesmo editor em A. Não toque em sincronizar.
4. Confira os recibos com um snapshot SQLite consistente e fechado do
   histórico do laboratório, sem WAL. O script abre a cópia só para
   leitura. Não use banco de produção.

```bash
python3 tests/P11Numa/probe-open-sync.py --case "$case_id" observe \
  --a "$serial_a" --b "$serial_b" --apk-sha256 "$numa_sha256" \
  --profile "$work/NumaAndroid.profile" --profile-sha256 "$reviewed_profile_sha256"
python3 tests/P11Numa/probe-open-sync.py --case "$case_id" receipts "$lab_snapshot"
```

O observador exige o domínio `verified` nos dispositivos e os marcadores
e estados na árvore de acessibilidade. Se a tela não puder ser lida,
a prova fica pendente. As amostras de PID e tela precisam do registro
do operador de que A ficou em primeiro plano. Uma única operação aceita
por revisão comprova o efeito no histórico. Para contar envios HTTP,
confira também a contagem do transporte descartável por operação.

O perfil da Conta usa `ACCESS_NETWORK_STATE` para perceber a troca
da rede padrão enquanto o app está visível. O sinal acorda a fila.
O cliente confirma o vínculo e a concessão em cada operação. Com a
conexão estável, a consulta incremental começa em três segundos e
dobra o intervalo em páginas sem alterações até doze segundos durante
a leitura ou até 48 segundos fora da nota e da tabela. Pausa, perda da
rede e encerramento da sessão suspendem novas consultas automáticas.
