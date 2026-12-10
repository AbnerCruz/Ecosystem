# Prova B (curso): o Numa pede, fecha, e a Mai entrega notas reais

Missão #1107, G2 dispensado (não aprovado). Evidência de nível **A/B headless e processo real em loopback**: **não é teste de aparelho** (sem DEVICE) e **não usa IA real**.

## O que foi provado

A pessoa pede um curso no Numa ("Pedir à Mai"), o app é **fechado**, a Mai (processo real `institution serve`) executa o pedido, e ao **reabrir** há notas reais, normais e editáveis, que voltam editadas pelo sync sem perder a entrega da Mai.

- **REAL:** servidor da Mai como processo separado (SQLite, fila durável com lease e fencing, aprovação presa à ação exata, orçamento por pedido, auditoria), servidor eco-sync (Kestrel, loopback), cliente do contrato de pedido do Numa (`Urbe.Core.Mai`, HTTP), cofre de pasta do Numa com sync ligado (`FolderVaultStorage` + `NoteSyncHost` + `HttpSyncAuthority`).
- **SIMULADO:** o modelo. Servidor HTTP compatível com `chat/completions` que responde por roteiro, em função das mensagens (a mesma pergunta recebe a mesma resposta; sobrevive a reexecução). Cada nota entregue traz a linha "SIMULADO". Nenhuma chamada paga, nenhuma chave real. Nunca é evidência de qualidade de IA.
- Contrato do pedido: [job-contract.v1.md](job-contract.v1.md). O Numa o conhece só por ele (sem referência de projeto; `CHK-ARCH-REFS` verde).

## Peças

| Peça | Onde |
|---|---|
| Cliente do contrato, conexão local, redação do pedido | `apps/urbe/csharp/src/Urbe.Core/Mai/` (`MaiClient`, `MaiConnection`/`MaiDeviceStore`, `MaiCourseRequest`, `MaiContract`) |
| Tela "Pedir à Mai" (menu Configurações e busca rápida), pedido de curso, lista com chips, "notas entregues", conexão | `MainView.Mai.cs`, `UrbeDialogs.Mai.cs` |
| Conexão | desligada por padrão; endereço, token, vínculo, agente e pasta ficam no armazenamento privado do aparelho, no mesmo lugar da conexão do sync (`mai-connections.v1.json` ao lado de `sync-connections.v1.json`), **nunca no vault**; https (http só em loopback) |
| Sem Mai / sem resposta | o Numa segue por inteiro (teste cria e salva nota nos dois casos); a entrada mostra estado desabilitado com a razão |

## Comandos exatos

```bash
export PATH=$HOME/.dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1
dotnet build apps/institution/src/Institution.Server                     # o teste E2E sobe este binário como processo
(cd tests/eco-sync-mai-numa && dotnet test --filter-class "*CourseEndToEndTests")      # ~2 min (o kill -9 espera o lease de 60 s expirar)
URBE_SNAPSHOT_DIR=$PWD/docs/proposals/numa-1107-lab/course/screens \
  dotnet test apps/urbe/csharp/tests/Urbe.Client.Tests --filter "FullyQualifiedName~Mai_"   # capturas
```

## Resultados (commit de trabalho `e499bfd`; Linux x64, .NET 10.0.405)

| Suíte | Resultado |
|---|---|
| Urbe.Core.Tests | 2003 passam (4 novos: contrato, cliente, conexão) |
| Urbe.Client.Tests (completa, 5 min 41 s) | 778 passam, 0 falham (inclui 5 novos de "Pedir à Mai", 1 de regressão do sync e `DesignTokensRatchetTests`, sem aumentar o baseline) |
| eco-sync-numa | 87 passam |
| eco-sync-mai-numa | 13 passam (5 novos em `CourseEndToEndTests`) |
| Institution.Tests | 53 total, 0 falham (48 executados; os demais são pulados pela própria suíte) |
| `dotnet run tests/consistency/Check.cs` | 22/22 |
| `node apps/urbe/tools/vault-contract.mjs check` | verde |

### As cinco provas ponta a ponta (`tests/eco-sync-mai-numa/CourseEndToEndTests.cs`)

1. **Pedir, fechar, matar o worker, reabrir.** O pedido sai do cliente real; o objeto do cliente é descartado (app fechado); o modelo simulado segura a terceira chamada; com duas notas entregues o teste dá `kill -9` no processo da Mai; o cliente reaberto vê `Unreachable`; a Mai reinicia sobre os mesmos dados, outro worker retoma depois do lease e termina. Nenhum olhar mostra `done` antes das 4 notas confirmadas; o pedido nunca vira `failed`; o servidor tem 4 registros (a etapa interrompida não duplicou). Um cofre do Numa com sync ligado recebe as 4 notas com o texto exato, como notas comuns; uma é editada, o sync leva a edição; a revisão original da Mai continua no log e o livro do pedido segue com as 4 `written`. Reenviar o mesmo pedido devolve o mesmo pedido (idempotente).
2. **Aprovação e cancelamento com o app fechado.** Com concessão que exige aprovação, o pedido espera (`waiting-approval`), nada é entregue antes; o cliente reaberto aprova cada nota (presa ao caminho) e conclui; um segundo pedido é cancelado em espera e não entrega nada.
3. **Modelo diz "pronto" cedo.** Duas de quatro notas: o pedido é `failed` com `artifacts_unconfirmed`, 2 entregues e 2 faltando. "Pronto" só depois da confirmação dos artefatos.
4. **Parada por orçamento.** Preço declarado e limite do pedido; o pedido para (`blocked`, "Parou no limite"), o número de notas no servidor bate com o entregue, não escreve nem chama o modelo enquanto parado; a dona aumenta o limite e o pedido termina com as 4 notas.
5. **Concessão revogada.** Com o pedido no meio, a concessão do agente é revogada: nenhuma nota a mais chega ao espaço e o pedido não vira `done`.

### Capturas (`screens/`, vistas e corrigidas: rótulo "Intermediário" cortado virou "Médio"; aprovar/recusar esticados; frase de espera sem ponto)

Telefone 412 x 860: `mai-lista-off-phone` (desligada, entrada desabilitada), `mai-connection-empty-phone`, `mai-connection-refused-http-phone`, `mai-connection-saved-off-phone`, `mai-lista-online-empty-phone`, `mai-course-empty-phone`, `mai-course-problem-phone`, `mai-course-filled-phone`, `mai-lista-queued-phone`, `mai-lista-states-phone` (em andamento, aguarda você, parou no limite, falhou, pronto, notas entregues, aprovar/cancelar), `mai-lista-unreachable-phone`, `mai-lista-refused-phone`. Desktop 1100 x 760: `mai-lista-states-wide`, `mai-course-filled-wide`, `mai-connection-wide`. O estado no aparelho real não foi visto.

## Limites (sem rodeios)

- **Sem modelo real** e sem aparelho: nenhuma afirmação sobre a qualidade dos textos nem sobre o toque/layout no Android (headless Avalonia). **Sem TLS e sem IdP:** o transporte é token de desenvolvimento em loopback; https é exigido fora de loopback pelo cliente, mas não foi exercitado.
- **Quem é o cliente:** a aprovação e o cancelamento exigem a pessoa dona da Mai (`approvals.decide` é de dono); um token restrito só pede e consulta. O teste usa o token do dono.
- **Configuração manual:** vínculo (`link`) e agente são digitados (ou vindos da dona da Mai); "Testar conexão" confere o vínculo e traz a pasta designada. Não há descoberta automática do agente.
- **Chave de idempotência:** nasce com o pedido e vive na tela; se o app morrer entre enviar e ouvir a resposta, reenviar pela tela cria um pedido novo (o mesmo objeto de pedido reenviado é o mesmo pedido, como provado).
- **Atualização da lista:** consulta a cada ~4 s com a tela aberta; sem notificação com o app fechado (o pedido anda sozinho; o resultado aparece ao reabrir ou sincronizar). Sem notificação push.
- O kill -9 mata o processo todo (servidor e worker juntos); o worker separado do servidor não existe como processo. O reinício espera o lease de 60 s.
- Recuperação ainda manual: alterar a concessão ou o limite é decisão da dona na Mai; o Numa só mostra a causa.
- Defeitos do laboratório Android tratados à parte (commit `32b193e`): view que sai da tela agora para o worker de sync (teste de regressão; a sobreposição de duas telas pode deixar uma cópia de conflito a revisar, nunca um Erro permanente) e `network_security_config` só para localhost, 127.0.0.1 e 10.0.2.2 (**não compilado nem testado em aparelho**).
