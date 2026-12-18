# Hub identidade · fonte do piloto privado, sem APK
`HubIdentityPilot=true` só prepara configuração Release para pacote separado. O alvo bloqueia explicitamente a geração de APK até revisão da integração e prova no Android; não use flags para contornar. Debug normal e o diagnóstico sintético continuam inalterados.
A ligação ao cofre exige pacote e assinatura esperados (a assinatura pública de desenvolvimento é recusada), app não depurável, domínio `.ts.net` autorizado explícito, App Link realmente verificado (não apenas escolhido à mão), e descoberta OIDC HTTPS na mesma origem. Emissor, ID público de cliente e fingerprint entrarão com configuração aprovada; nenhuma senha, token, chave ou hostname real está neste patch.

## Retorno privado em código de laboratório

O adaptador exclusivo do piloto oferece `PilotAccountSession.BeginAsync` para abrir o navegador e `ReturnAsync` para receber o Intent ACTION_VIEW de uma futura atividade de App Link. O coordenador mantém uma tentativa PKCE por processo por até três minutos. A troca exige a URL HTTPS do perfil, state correspondente e nova conferência de pacote, assinatura e domínio. Se presente, o parâmetro iss precisa coincidir com o emissor. Não registrar URL, código ou exceções do provedor. Ao perder o processo, reiniciar o login. `CancelPendingAsync` descarta a tentativa pendente e aguarda uma troca já iniciada. A saída da conta usa `AccountSession.SignOutAsync`.

A partir da raiz, com .NET 10, execute os comandos abaixo.

```sh
dotnet run -c Release --project platform/eco-sync/tests/P11Lab/pilot-profile/PilotProfile.csproj
dotnet run -c Release --project platform/eco-sync/tests/P11Lab/session-failures/SessionFailures.csproj
```

O primeiro ensaio liga o coordenador e AccountSession a transporte e cofre em memória. Não resolve DNS nem abre navegador. Ele simula retorno concorrente, falha de gravação, reabertura da sessão no mesmo processo, rotação e pedido de revogação. O segundo cobre falhas de sessão.

Continuam pendentes a rota privada, aprovação do emissor, cliente, domínio e certificado, assetlinks.json do pacote, registro da atividade receptora e ligação à UI. O manifesto permanece sem App Link e a geração de APK segue bloqueada. Também faltam verificação do vínculo pelo Android e prova de Keystore, recuperação e retorno reais no aparelho. Nenhum grant de P12 decorre deste ensaio.
