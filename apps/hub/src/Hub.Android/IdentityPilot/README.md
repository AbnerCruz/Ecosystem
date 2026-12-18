# Hub identidade · fonte do piloto privado, sem APK
`HubIdentityPilot=true` só prepara configuração Release para pacote separado. O alvo bloqueia explicitamente a geração de APK até revisão da integração e prova no Android; não use flags para contornar. Debug normal e o diagnóstico sintético continuam inalterados.
A ligação ao cofre exige pacote e assinatura esperados (a assinatura pública de desenvolvimento é recusada), app não depurável, domínio `.ts.net` autorizado explícito, App Link realmente verificado (não apenas escolhido à mão), e descoberta OIDC HTTPS na mesma origem. Emissor, ID público de cliente e fingerprint entrarão com configuração aprovada; nenhuma senha, token, chave ou hostname real está neste patch.

## Jornada do perfil privado

O adaptador exclusivo do piloto oferece `PilotAccountSession.BeginAsync` para abrir o navegador e `ReturnAsync` para receber o Intent ACTION_VIEW da atividade de App Link. O coordenador mantém uma tentativa PKCE por processo por até três minutos. A troca exige a URL HTTPS do perfil, state correspondente e nova conferência de pacote, assinatura e domínio. Se presente, o parâmetro iss precisa coincidir com o emissor. Não registrar URL, código ou exceções do provedor. Ao perder o processo, reiniciar o login. `CancelPendingAsync` descarta a tentativa pendente e aguarda uma troca já iniciada. A saída da conta usa `AccountSession.SignOutAsync`.

## Consumo local do pacote

Na raiz, em Linux com Python 3 e SDK .NET 10.0.405, use uma pasta temporária privada.

```sh
work=$(mktemp -d)
mkdir "$work/feed"
python3 platform/eco-sync/tools/pack-identity.py "$work/feed"
export NUGET_PACKAGES="$work/cache"
dotnet build apps/hub/tests/Hub.IdentityPilot.Tests -c Release -p:EcoIdentityFeed="$work/feed" --artifacts-path "$work/out"
dotnet "$work/out/bin/Hub.IdentityPilot.Tests/release/Hub.IdentityPilot.Tests.dll"
```

O teste portátil usa o mesmo IdentityPackage.props do perfil privado para iniciar e cancelar o login sem rede. O restore do perfil Android requer também o workload e as demais dependências do Hub previamente disponíveis localmente. Passe `--source "$work/feed" -p:EcoIdentityFeed="$work/feed" -p:Configuration=Release -p:HubIdentityPilot=true` ao restore e mantenha as propriedades no build. Use cache privado confiável. A versão é exata e o build confere SHA-256 do pacote de origem, do pacote restaurado e da biblioteca.

Apenas no piloto Release com `EcoPilotAppLinkHost` fornecido o manifesto e a atividade permitem receber o retorno externo. O host precisa coincidir com o emissor aprovado. O Android deve verificar o domínio. A atividade reabre o Hub com um Intent explícito sem parâmetros de autorização somente após a troca válida e a conferência do cofre. Uma tentativa pendente pode ser cancelada. O retorno duplicado não reinicia o fluxo.

Ao voltar ao Hub, a tela reaproveita a sessão em memória ou pede a renovação pela credencial do Keystore. O estado local não comprova revogação remota em tempo real. Uma falha de comunicação mantém a possibilidade de sair. Mesmo se o App Link perder a verificação ou o envelope não puder ser lido, a instalação local validada pode tentar a limpeza. Falha na limpeza não é exibida como sucesso.

Faltam configuração autorizada de emissor, cliente, domínio, assinatura e assetlinks.json, conferência do manifesto mesclado e prova de vínculo, Keystore e retorno em Android. O bloqueio de pacote permanece. O ensaio em memória não atribui grants de P12.
