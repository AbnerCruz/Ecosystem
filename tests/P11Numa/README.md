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

O perfil requer Release, `NumaIdentityPilot=true`, canal vazio, fora da compilação de emulador do CI, e os mesmos `EcoIdentityPackageProps` e `EcoIdentityFeed` conferidos acima. A verificação de associação nativa exige Android 12 ou posterior. O manifesto privado declara somente o App Link. Não muda a assinatura nem adiciona permissões.

`MainActivity.OnCreate` registra `AndroidNumaLogin`. Na abertura ou em `OnResume`, o Numa tenta usar uma sessão própria. Na primeira visita usa o navegador do sistema e a sessão normal do emissor, com `openid` e PKCE. O aproveitamento do SSO depende de perfil de navegador, sessão, consentimento e política do emissor. O app nunca recebe a credencial do Hub. A associação do domínio precisa estar verificada na ida e na volta. O retorno só serve à tentativa em memória, por até três minutos.

A credencial de renovação fica cifrada em `NoBackupFilesDir`, com chave do Android Keystore vinculada a pacote, emissor e cliente. A renovação usa a assinatura do pacote e o emissor configurado, sem abrir o navegador. Uma falha transitória conserva a credencial. Recusa definitiva do emissor encerra a sessão. Um marcador privado sem credencial impede uma nova entrada automática depois da saída. O menu de Notas permite retomar, entrar explicitamente ou sair do aparelho.

`AndroidNumaLogin.Register` recebe o par opcional `grant` e `confirm`. O primeiro resolve **localmente** a chave do cofre para um vínculo previamente autorizado e uma concessão offline cancelável. O segundo revalida com a autoridade da mesma instalação o token e o identificador opaco do cofre. Deve retornar apenas o vínculo vigente de leitura e escrita ou recusa definitiva. Indisponibilidade transitória deve resultar em erro de transporte. O par exige emissor, audience, cliente, origem HTTPS, instância, sujeito, identificador opaco e espaço coincidentes. Saída, troca de conta, revogação ou histórico incerto devem encerrar a concessão. O aplicativo não descobre servidores por nomes, não cria vínculos e não envia o caminho local.

O host de validação pode fornecer o par acima ou a descoberta pela origem HTTPS e instância conferidas na preparação. Não aceita ambos. Com a descoberta, o Numa consulta somente o vínculo canônico da sessão. Em um aparelho novo, monta uma área privada para os documentos e tabelas dessa conta. Se já houver uma pasta local aberta, a pessoa escolhe a mudança de cofre. O app nunca converte essa pasta em dados de conta.

Um aparelho que já montou o cofre pode reabri-lo offline após falha de transporte. A seleção cifrada com a credencial só localiza a área existente e exige o mesmo perfil e geração. Ao enviar, o aplicativo sempre renova a sessão se necessário e exige a confirmação atual. Uma recusa retira a seleção. Sair apaga a sessão local. Os arquivos e as operações pendentes permanecem separados pelo vínculo original.

O editor salva automaticamente. O estado da nota distingue gravação no aparelho, pendência, falta de conexão, envio, confirmação, erro e conflito. O recibo identifica a operação, nota e revisão. A confirmação de uma edição anterior não confirma a próxima. O menu da nota permite tentar outra vez após uma falha ou consultar a cópia em conflito. Uma pasta sem vínculo mostra somente o estado local.

A fila dispara após gravar, na abertura e ao voltar ao primeiro plano. Em caso de interrupção com pendências e aplicativo ativo, a fila faz nova tentativa após 2, 4, 8, 16, 32 e então 64 segundos por tentativa. A variante de verificação de conectividade continua isolada. Não há consulta periódica de cofre ocioso. As revisões recebidas são aplicadas em arquivos de texto compatíveis sem substituir rascunhos. Anexos, migração automática de notas antigas e sincronização completa de renomeações ou exclusões ficam fora deste recorte.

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
A beta não pode ser reaproveitada como identidade de produção.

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

Na bancada de empacotamento autorizada com o workload Android, confira
o perfil do próprio projeto antes de assinar. Use o diretório preparado
por `--android-release` e o nome e código de versão da revisão oficial.
Sem os parâmetros de apresentação o projeto herdaria o título e a versão
da prévia. Os comandos abaixo só consultam a configuração e executam o
alvo de validação. Não geram o APK.

```bash
set -euo pipefail
IFS='|' read -r package fingerprint issuer client audience host callback < "$work/NumaAndroid.profile"
IFS='|' read -r origin instance < "$work/NumaSync.profile"
[[ "$reviewed_version_code" =~ ^[1-9][0-9]*$ ]]
[[ "$reviewed_version_name" =~ ^[A-Za-z0-9.+_-]+$ ]]
profile_args=(-p:Configuration=Release -p:NumaIdentityPilot=true -p:NumaIdentityRelease=true
  "-p:EcoIdentityPackageProps=$work/IdentityPackage.props" "-p:EcoIdentityFeed=$work/feed"
  "-p:NumaReleaseProfileSha256=$reviewed_profile_sha256" "-p:NumaReleaseSyncSha256=$reviewed_sync_sha256"
  "-p:ApplicationId=$package" "-p:NumaPackage=$package" "-p:NumaSigningSha256=$fingerprint"
  "-p:NumaIssuer=$issuer" "-p:NumaClient=$client" "-p:NumaAudience=$audience"
  "-p:NumaAppLinkHost=$host" "-p:NumaCallbackPath=$callback"
  "-p:NumaSyncOrigin=$origin" "-p:NumaSyncInstance=$instance"
  -p:ApplicationTitle=Numa "-p:ApplicationVersion=$reviewed_version_code"
  "-p:ApplicationDisplayVersion=$reviewed_version_name")
dotnet msbuild apps/urbe/csharp/src/Urbe.Android/Urbe.Android.csproj \
  "${profile_args[@]}" -target:RequireNumaIdentityReleaseProfile,ValidateNumaIdentityProfile \
  -getProperty:ApplicationId,ApplicationTitle,ApplicationVersion,ApplicationDisplayVersion,AndroidManifest
```

Confira o pacote, os dois campos de versão e o manifesto de App Link.
O workflow de beta usa `app.urbe.csharp` e a assinatura de desenvolvimento.
A emissão dos bytes com esses parâmetros depende de um caminho oficial
que tenha autorização para assinar a identidade própria do Numa.

### Pré-validação estática do APK já assinado

Use ferramentas Android oficiais instaladas na bancada. A cópia do
`assetlinks.json` deve vir de
`/.well-known/assetlinks.json` no HTTPS do host aprovado, com origem e
SHA-256 registrados pelo operador. O verificador não faz GET nem atesta
de onde veio a cópia. O pacote, versão, manifesto, certificado único e
associação são conferidos contra as entradas revisadas, sem imprimir
caminhos, host ou certificado.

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
