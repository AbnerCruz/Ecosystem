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
apps/hub/tools/restore-identity-pilot.sh "$work" --portable
export NUGET_PACKAGES="$work/restore/packages"
dotnet build apps/hub/tests/Hub.IdentityPilot.Tests -c Release --no-restore \
    -p:HubIdentityPilot=true -p:EcoIdentityVerifiedProps="$work/restore/IdentityPackage.props" -p:EcoIdentityFeed="$work/feed" --artifacts-path "$work/restore/pilot"
dotnet "$work/restore/pilot/bin/Hub.IdentityPilot.Tests/release/Hub.IdentityPilot.Tests.dll"
```

Com `--portable`, o teste inclui Hub.Core e exercita início e cancelamento do login sem rede após o restore. Para restaurar o projeto Android, repita em outra pasta privada com o workload instalado e omita `--portable`. O script não gera APK.

O empacotador da plataforma entrega o pacote e o arquivo IdentityPackage.props juntos. O script confere o SHA-256 de uma cópia privada antes de passá-la ao MSBuild. Importe somente a cópia verificada, mantendo a pasta privada até o fim da compilação.

Cada execução exige uma pasta `restore` ainda inexistente. Primeiro, o projeto comum com o piloto desativado restaura as dependências existentes nas origens já configuradas. Depois, o grafo privado usa exclusivamente o diretório local como fonte e o cache recém-preparado. Confira as origens nos arquivos `project.assets.json` em `restore/base` e `restore/pilot`. Preserve o cache privado e use `--no-restore` na compilação. A versão de identidade é exata e o build confere SHA-256 do pacote de origem, do pacote restaurado e da biblioteca.

Apenas no piloto Release com `EcoPilotAppLinkHost` fornecido o manifesto e a atividade permitem receber o retorno externo. O host precisa coincidir com o emissor aprovado. O Android deve verificar o domínio. A atividade reabre o Hub com um Intent explícito sem parâmetros de autorização somente após a troca válida e a conferência do cofre. Uma tentativa pendente pode ser cancelada. O retorno duplicado não reinicia o fluxo.

A primeira credencial de renovação permanece em memória até a conferência final da instalação após a troca. Se o processo terminar antes dessa conferência, a entrada precisa ser reiniciada. O piloto preserva uma sessão que tenha surgido no cofre durante o login, confere a leitura após gravar e encaminha as renovações posteriores ao cofre.

Ao voltar ao Hub, a tela reaproveita a sessão em memória ou pede a renovação pela credencial do Keystore. O estado local não comprova revogação remota em tempo real. O botão “Cancelar entrada” descarta apenas a tentativa aberta no navegador. Se o prazo de três minutos expirou, o toque informa a expiração. Uma tentativa já consumida deixa a sessão intacta.

Ao encerrar a sessão, o piloto invalida o acesso em memória e remove a credencial persistida antes de consultar a rede. A cópia temporária serve apenas para tentar a revogação no mesmo perfil e é descartada ao fim da operação. Se o processo acabar durante a descoberta, a próxima abertura não restaura a sessão. A revogação no servidor pode continuar pendente. A saída não encerra os cookies do navegador.

Mesmo se o App Link perder a verificação ou o envelope não puder ser lido, a instalação local validada pode tentar a limpeza. Falha na limpeza interrompe a operação antes da rede. A prova portátil bloqueia a descoberta e consulta o mesmo armazenamento sintético com uma nova instância. Ela não simula a morte do processo Android nem substitui a prova de Keystore.

Faltam configuração autorizada de emissor, cliente, domínio, assinatura e assetlinks.json, conferência do manifesto mesclado e prova de vínculo, Keystore e retorno em Android. O bloqueio de pacote permanece. O ensaio em memória não atribui grants de P12.
