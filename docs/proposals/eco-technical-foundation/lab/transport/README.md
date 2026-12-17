# L10 · Eco — notificação em tempo real versus histórico durável (ECO-DP-02)

Ensaio isolado, sem produto ou rede externa, não benchmark. A hipótese é que
o transporte de notificações possa cair e reiniciar sem perder mudanças
quando o cliente retém o cursor e o histórico é persistido fora da conexão.
A alternativa mais simples para Mensagens Eco nesta fatia não requer um hub
bidirecional só para entregar mudanças do servidor para o cliente.

## Baseline observado

No commit base `6e90b2c7e260f1df00495561da2aa617fcd7a668`:

- [Mai, servidor](https://github.com/AbnerCruz/Ecosystem/blob/6e90b2c7e260f1df00495561da2aa617fcd7a668/apps/institution/src/Institution.Server/Program.cs#L136-L166):
  `/api/v1/events` autentica, lê `after` antes de `Last-Event-ID`, inicia no
  final do histórico quando nenhum cursor é fornecido, oferece SSE e
  JSON/long-poll. O wake-up é local ao processo; SSE também relê
  periodicamente. Não é um backplane entre instâncias.
- [Mai, feed](https://github.com/AbnerCruz/Ecosystem/blob/6e90b2c7e260f1df00495561da2aa617fcd7a668/apps/institution/src/Institution.Server/Program.cs#L213-L233):
  lê eventos por sequência e filtra visibilidade. Um cursor numérico
  global é aceitável nesta bancada de um único usuário sintético, não um
  contrato para escopos/membros do Eco.
- [Mai, cliente Android](https://github.com/AbnerCruz/Ecosystem/blob/6e90b2c7e260f1df00495561da2aa617fcd7a668/apps/institution/src/Institution.Android/Client.cs#L80-L85):
  usa JSON com `wait=25&after=…`, não SSE ou SignalR.
- Se um dia for adotado `EventSource` no navegador, não reaproveitar à
  cegas a URL com `after` fixo: a precedência atual pode neutralizar o
  cabeçalho de retomada durante reconexão automática. É consequência da
  leitura do código e do padrão, não falha reproduzida no Android.

## Reproduzir

Em Linux com SDK .NET 10 e Node 24, execute `bash run.sh`. Se necessário
defina `DOTNET` como caminho absoluto para o binário. A execução usa
Kestrel em porta efêmera de loopback, arquivos sintéticos e temporários
removidos após o teste; nenhum pacote NuGet adicional. O cliente SSE usa
`fetch` com cabeçalho explícito, o SignalR usa WebSocket do Node e implementa
apenas o protocolo JSON necessário para handshake, receber evento e
invocar ping/pong. Não é o SDK do cliente SignalR.

1. Com clientes conectados, escrever evento 1 e confirmar ID/conteúdo por
   SSE e notificação + delta por SignalR.
2. Matar o processo real com SIGKILL após a confirmação, verificar as duas
   conexões perderem a sessão e reiniciar usando o mesmo arquivo.
3. Escrever eventos 2, 3 e 4 antes de reconectar qualquer cliente. SSE com
   `Last-Event-ID: 1` recebe exatamente 2, 3 e 4, em ordem.
4. Nova conexão SignalR recebe primeiro a notificação viva 5, não o
   histórico 2–4. O delta HTTP após 1 devolve 2–5, em ordem e sem
   duplicação; após 5 não devolve eventos. SSE também recebe 5.

Resultado observado: 3/3 ensaios consecutivos passaram todas as assertivas
com .NET SDK 10.0.404, runtime ASP.NET Core 10.0.15, Node v24.22.3 e Linux
x86-64. Saída normal preservada em `observed.txt`.

## Decisão proposta e limites

Começar com escrita HTTP transacional, histórico canônico e delta por
cursor de visibilidade; SSE como aviso de avanço onde validado e long-poll
como alternativa. Uma reconexão, suspensão ou erro nunca transforma o
transporte em autoridade sobre histórico ou autorização. Autorizar e
aplicar mudanças por escopo no domínio, confirmar cursor depois da gravação
local, deduplicar por ID e fazer resync autenticado quando o cursor ficar
obsoleto. Se for usado SignalR futuramente, subscribe + confirma sessão +
lê delta + revalida cursor na reconexão; o push não precisa conter dados da
mensagem. Manter SignalR como opção se presença, tráfego bidirecional ou
evidência de desempenho exigirem. Socket puro exigiria implementar
protocolo/fallback; Matrix teria semântica e infraestrutura adicionais,
só justificadas por requisito real de interoperabilidade/federação.

O SSE da bancada entrega o payload sintético para tornar a sequência
observável; não é proposta para enviar dados de domínio em notificações.
O arquivo tem flush antes do ACK; não se testou escrita rasgada, retenção,
backup, latência, carga, TLS/proxy, tráfego móvel, offline duradouro,
SignalR Stateful Reconnect habilitado, escala horizontal, navegador
`EventSource` real, autenticação/expiração/revogações, ou aplicativo Mai
em execução. O risco de token em query string em alguns clientes de
navegador é razão para não colocar credencial duradoura na URL; o desenho
de autenticação para clientes reais ainda precisa de prova. Não é G2.

## Referências confrontadas

- [WHATWG SSE: semântica de ID e retomada](https://html.spec.whatwg.org/multipage/server-sent-events.html#the-last-event-id-header)
- [ASP.NET 10: TypedResults.ServerSentEvents e SseItem](https://learn.microsoft.com/aspnet/core/release-notes/aspnetcore-10.0?view=aspnetcore-10.0)
- [Código aberto: protocolo SignalR Hub](https://github.com/dotnet/aspnetcore/blob/v10.0.0/src/SignalR/docs/specs/HubProtocol.md)
- [SignalR: configuração e buffer finito opcional](https://learn.microsoft.com/aspnet/core/signalr/configuration?view=aspnetcore-10.0), [escala, conexões e afinidade](https://learn.microsoft.com/aspnet/core/signalr/scale?view=aspnetcore-10.0) e [segurança de URL/browser](https://learn.microsoft.com/aspnet/core/signalr/security?view=aspnetcore-10.0)
- [Discussão da comunidade SignalR #61809](https://github.com/dotnet/aspnetcore/issues/61809):
  critica duplicação de avisos quando grupos se sobrepõem; indica o
  próximo oráculo de deduplicação, não prova que o nosso ensaio reproduziu
  esse caso nem que haja duplicação na configuração testada.
- [Matrix Client-Server API](https://spec.matrix.org/v1.16/client-server-api/):
  referência para sincronização e cursor, não alternativa executada.
