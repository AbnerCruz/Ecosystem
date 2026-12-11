# PASS de laboratório: notas Android → Linux, 51290c0

**Fatia de notas validada ponta a ponta no laboratório** em 11 dez 2026: app Android 13 x86_64 em emulador TCG, Numa Linux x86_64 sob X11 e Eco Sync real em loopback. A [Prova A integral](../README.md) segue aberta.

- Mesma revisão nos três builds: `51290c0a657f1396ae08fc44fb5cdf3edf13a6ab`. Artefatos recompilados e confirmados pelo manifesto local de hashes, guardado no [resultado](result.json). Todos dados e tokens efêmeros locais, novo cofre nos dois clientes, sem tocar Qnax ou produção.
- Após comprovar que a nota inicial chegou ao Linux com autoria `android-lab`, encerrou-se o processo Android para não manter conexão já aberta, removeu-se a ponte ADB e confirmou-se que uma nova conexão do emulador era recusada.
- Edição digitada na **interface** do Android por eventos de teclado ADB, sem escrever o resultado diretamente no arquivo. A fixture inicial era sintética. O app mostrou que havia uma alteração pendente sem conexão. Foi encerrado e reaberto **sem ponte**; a linha nova permaneceu no arquivo e na tela Android, e ainda não constava no arquivo Linux nem no servidor. [PNG Android offline](01-android-offline-reaberto.png).
- A ponte foi restabelecida. Após comandar sincronização nos dois clientes, o Linux recebeu e exibiu a nova linha. [PNG da janela do processo Linux](02-linux-app.png). A segunda sincronização manual nos dois clientes concluiu sem nova edição: o runner exigiu mesmo ID, mesma revisão final e uma única ocorrência da edição no histórico. [PNG Android depois da repetição](02-android-reconectado.png).
- O [histórico saneado após a segunda sincronização](historico-final.json) contém somente a nota sintética: exatamente duas revisões (inicial e editada), mesmo ID, ambas sob `android-lab`; a última e o arquivo Linux coincidem byte a byte. A autoria é autenticada pelo token de desenvolvimento do servidor local, não por conta/IdP real.
- Não reutiliza como PASS nem a [primeira contraprova](../RETESTE-51290C0-CONTROLE-OFFLINE.md) nem o [segundo ensaio que encerrou antes da repetição](../reteste-51290c0-isolado/README.md). O runner atual produziu `passed_notes_lab_only` e `proof_a_integral:false`.

Não prova tabelas, conflito concorrente, login/TLS reais, modo avião, aparelho físico, distribuição ou release. Sem merge, mudança de app/CI ou deploy neste checkpoint.
