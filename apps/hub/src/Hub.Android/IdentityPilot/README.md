# Hub identidade · fonte do piloto privado, sem APK
`HubIdentityPilot=true` só prepara configuração Release para pacote separado. O alvo bloqueia explicitamente a geração de APK até revisão da integração e prova no Android; não use flags para contornar. Debug normal e o diagnóstico sintético continuam inalterados.
A ligação ao cofre exige pacote e assinatura esperados (a assinatura pública de desenvolvimento é recusada), app não depurável, domínio `.ts.net` autorizado explícito, App Link realmente verificado (não apenas escolhido à mão), e descoberta OIDC HTTPS na mesma origem. Emissor, ID público de cliente e fingerprint entrarão com configuração aprovada; nenhuma senha, token, chave ou hostname real está neste patch.

## Jornada do perfil privado

O adaptador exclusivo do piloto oferece `PilotAccountSession.BeginAsync` para abrir o navegador e `ReturnAsync` para receber o Intent ACTION_VIEW da atividade de App Link. O coordenador mantém uma tentativa PKCE por processo por até três minutos. A troca exige a URL HTTPS do perfil, state correspondente e nova conferência de pacote, assinatura e domínio. Se presente, o parâmetro iss precisa coincidir com o emissor. Não registrar URL, código ou exceções do provedor. Ao perder o processo, reiniciar o login. `CancelPendingAsync` descarta a tentativa pendente e aguarda uma troca já iniciada. A saída da conta usa `AccountSession.SignOutAsync`.

A partir da raiz, com .NET 10, execute os comandos abaixo.

```sh
dotnet run -c Release --project platform/eco-sync/tests/P11Lab/pilot-profile/PilotProfile.csproj
dotnet run -c Release --project platform/eco-sync/tests/P11Lab/session-failures/SessionFailures.csproj
```

O primeiro ensaio liga o coordenador e AccountSession a transporte e cofre em memória. Não resolve DNS nem abre navegador. Ele simula retorno concorrente, falha de gravação, reabertura da sessão no mesmo processo, rotação e pedido de revogação. O segundo cobre falhas de sessão.

Apenas no piloto Release com `EcoPilotAppLinkHost` fornecido o manifesto e a atividade permitem receber o retorno externo. O host precisa coincidir com o emissor aprovado. O Android deve verificar o domínio. A atividade reabre o Hub com um Intent explícito sem parâmetros de autorização somente após a troca válida e a conferência do cofre. Uma tentativa pendente pode ser cancelada. O retorno duplicado não reinicia o fluxo.

Ao voltar ao Hub, a tela reaproveita a sessão em memória ou pede a renovação pela credencial do Keystore. O estado local não comprova revogação remota em tempo real. Uma falha de comunicação mantém a possibilidade de sair. Mesmo se o App Link perder a verificação ou o envelope não puder ser lido, a instalação local validada pode tentar a limpeza. Falha na limpeza não é exibida como sucesso.

Faltam configuração autorizada de emissor, cliente, domínio, assinatura e assetlinks.json, conferência do manifesto mesclado e prova de vínculo, Keystore e retorno em Android. O bloqueio de pacote permanece. O ensaio em memória não atribui grants de P12.
