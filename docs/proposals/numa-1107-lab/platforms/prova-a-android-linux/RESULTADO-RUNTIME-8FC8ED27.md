# Prova A — fatia de notas: instalação Android executada, sync bloqueado

**Estado:** bloqueada no controle inicial, antes da edição offline. **Não é aprovação da Prova A integral.** Fonte exata `8fc8ed27a3a0c005d6fee2c004bc2a199ac497d1`, três artefatos vinculados pelo [manifesto local do build](build-manifest-8fc8ed27.json); sessão de teste com conteúdo sintético, eco-sync local, nenhum login do Eco de produção.

## Fatos observados em 11/12/2026 (UTC)

1. Às 16:40:12, o AVD de laboratório reportou `sys.boot_completed=1`, API 33 e ABI `x86_64`. Era um emulador por software TCG, **não** um dispositivo físico. A compilação, a instalação e o lançamento da prévia Android foram verificados separadamente; após ANRs de serviços do sistema do Android, a aplicação ficou em primeiro plano com a nota sintética `ProvaA` visível. O Numa Linux autocontido do mesmo SHA também abriu em X11 sem ajuste Fontconfig externo.
2. Pela interface dos dois apps, o operador configurou o mesmo espaço de teste com tokens efêmeros separados. O [Linux mostrou “Tudo sincronizado”](linux-sync-local-ok-8fc8ed27.png) com seu servidor de teste, mas **não** recebeu a nota inicial do Android. Essa tela não demonstra troca entre aparelhos.
3. A UI Android confirmou que salvou as configurações, iniciou a sincronização e mostrou **“A sincronização parou: Operation is not supported on this platform.”** O botão **Sincronizar agora** repetiu exatamente o erro na [captura Android](android-sync-platform-error-8fc8ed27.png).
4. Às 16:51:38, um **GET sem autenticação de aplicação** ao endpoint de metadados `/eco-sync/v1/info`, feito no shell do emulador pela mesma ponte `adb reverse`, respondeu **HTTP 200**, eco-sync 1.0. Isso verifica alcance da ponte até o servidor, não o token nem a requisição do cliente Numa. [Trechos de log sem credenciais](LOG-RUNTIME-8FC8ED27.txt).
5. Não foi confirmada a baseline no runner: não havia `ProvaA.md` no vault Linux. O operador não avançou por Enter. Portanto **não** se realizou a etapa de editar/reabrir offline, reconectar, conferir autoria ou repetir o sync sem duplicata.

## Diagnóstico e contraprova proposta

O [host do Numa](https://github.com/AbnerCruz/Ecosystem/blob/8fc8ed27a3a0c005d6fee2c004bc2a199ac497d1/apps/urbe/csharp/src/Urbe.Client/MainView.NoteSync.cs#L60-L63) usa `new HttpClient` padrão e a autoridade de sincronização chama [`_http.Send` síncrono](https://github.com/AbnerCruz/Ecosystem/blob/8fc8ed27a3a0c005d6fee2c004bc2a199ac497d1/apps/urbe/csharp/src/Urbe.Core/Sync/HttpSyncAuthority.cs#L201-L205). No [runtime móvel .NET v10.0.16](https://github.com/dotnet/runtime/blob/v10.0.16/src/libraries/System.Net.Http/src/System/Net/Http/HttpClientHandler.AnyMobile.cs#L763-L779) o override síncrono lança `PlatformNotSupportedException`, ao contrário de `SendAsync`. É a explicação que concorda com a mensagem e o caminho de código observados; a interface não expõe a pilha da exceção. Não se deduz que o transporte, autenticação ou todo o sync funcionariam depois de mudar a chamada.

Próximo passo: o dono do #1108 corrige o transporte para usar API assíncrona no worker, preservando timeout, autenticação, restrições de URL e segurança. Teste de regressão com handler só assíncrono; depois compilar novo APK e repetir **desde a baseline** no mesmo runner, sem suprimir o erro atual nem contabilizar o GET manual como sync. A Prova A integral ainda exige dados tipados, contas reais e as demais evidências normativas.

As capturas não contêm tokens. SHA-256 Android: `646e4f0cb0fb312075b14a76f22df06b7154bc0c5c6dd4e424019bc8a31af437`; Linux: `1b57515e751c3139b170da0504b1bf533a4e5232ecfa2b798af1916832275cfd`. [Achado registrado no #1108](https://github.com/AbnerCruz/Ecosystem/pull/1108#issuecomment-7627805783).
