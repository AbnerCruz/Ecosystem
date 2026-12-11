# Adendo proposto ao ADR-0055 — dados tipados sincronizados pelo eco-sync v1

## Status

**Proposto. Não vigente.** Laboratório da missão #1107 (Prova A). Não altera o [ADR-0055](../../../adr/0055-dados-tipados-do-numa-arquivo-e-log.md), não define contrato nem perfil de escrita e não promete capacidade que não foi medida. Código na branch `dados-tipados-sync` (sem PR), sobre o head `1e51b317` da #1108. Decisão de adotar, mudar ou descartar é do proprietário.

## O que o ADR-0055 deixou aberto

O ADR-0055 descreve uma forma *possível* de levar `DataOp` ao `eco-sync-wire.v1` (um registro por operação, `recordType` próprio) e diz que transporte e perfil ficam fora dele. Este adendo descreve o que foi de fato implementado e testado, onde difere dessa forma e o que continua sem decisão.

## Semântica implementada

- **Unidade = transação, não operação.** Cada `Commit` local vira um registro `numa.data.tx`: `recordId` = `tx-` + SHA-256 dos `opId`s; corpo `{"format":"numa.data.tx/1","ops":[...]}` em `TypedJson`; `revision` = SHA-256 do corpo; `expectedRevision` nulo. Motivo: o ADR-0055 já define a transação como tudo-ou-nada; mandar operação por operação deixaria outro aparelho aplicar metade de uma transação.
- **O servidor só ordena.** Ele guarda corpos opacos e devolve a sequência do espaço. Nenhuma regra do Numa roda no servidor; nenhuma versão nova de wire.
- **Dois estados locais, ambos fora do cofre.** `confirmed/` aplica as transações do espaço na ordem do servidor, uma a uma. `working/` (o que a tela lê e escreve) = backup do confirmado restaurado em pasta nova + transações locais pendentes reaplicadas. Nunca copia arquivo ativo (NUM-R12).
- **Recusa decidida pela ordem e igual em todo aparelho.** Uma transação que o `confirmed` recusa (conflito de mesmo campo, unicidade, inválida) é recusada da mesma forma em todos os aparelhos, porque todos aplicam a mesma sequência ao mesmo estado. Fica visível como aviso, nunca some em silêncio (NUM-R06). Campos diferentes mesclam pela revisão por campo do ADR-0055.
- **Diário antes de aplicar.** `sync.json` guarda pendências, cursor, avisos e o espaço; gravação atômica (temporário, `Flush(true)`, rename). Se o diário não grava, nada é aplicado nem enviado. Uma pendência sai do diário quando volta do servidor na sequência ou, se ainda não foi enviada, quando a reaplicação local a recusa; nesse caso fica um aviso.
- **Idempotência.** Reenvio após resposta perdida chega como duplicata ou conflito com a mesma revisão e conta como enviado; reaplicar uma transação já vista não muda nada (`opId`).
- **Um espaço por diário.** A primeira sincronização liga o diário a servidor + espaço (só o hash é guardado). A ligação só vale depois de gravada: se o diário não grava, nenhuma requisição sai, nem numa nova tentativa na mesma sessão, e a ligação não fica na memória. Sincronizar para outro espaço não faz requisição nem envia pendência.
- **Adoção única de tabela antiga.** Uma tabela que existia só no aparelho entra uma vez, como uma transação local, sem alterar os arquivos originais. Cada registro entra depois daquele para o qual aponta, qualquer que seja o id; uma referência em ciclo entra por atualização depois. As revisões recomeçam em 1: o histórico anterior não viaja.
- **Limite de corpo do servidor.** Uma adoção é feita de registros independentes, então é enviada em partes que cabem no limite, na mesma ordem. Uma alteração que sozinha passa do limite não é descartada: fica neste aparelho, pendente e visível, com aviso, e não vai para os outros. Uma transação comum acima do limite tem o mesmo tratamento (não é partida, para não quebrar o tudo-ou-nada).

## Custo de reprocessar (descrição, não medida)

- Cada transação recebida de outro aparelho faz o `working` ser reconstruído: backup do `confirmed`, restauração em pasta nova e reaplicação de **todas** as pendências locais. O custo cresce com o tamanho do estado inteiro (o ADR-0055 já guarda tudo em memória) mais o número de pendências, e acontece no máximo uma vez por sincronização, não por transação recebida.
- Um aparelho novo, ou que perdeu o cursor, puxa e aplica a sequência inteira do espaço desde o início; não há snapshot servido pelo servidor. Cresce com o histórico total, não com o estado atual.
- `opIds` vistos e avisos crescem; avisos têm teto de 200 no diário, `opIds` não têm compactação (limite já listado no ADR-0055).
- **Nada disso foi medido.** Não há número de tempo, memória ou tamanho para estados grandes, Android ou SAF. Qualquer limite de capacidade fica para uma prova própria.

## Onde difere do ADR-0055 e pontos sem decisão

1. **Transação em vez de operação** como registro (acima). Muda o `recordType` sugerido (`numa.data.op` → `numa.data.tx`).
2. **Perfil de escrita.** O ADR-0055 diz que transporte exigiria perfil próprio, como o ADR-0054. Esta implementação funciona sem perfil porque o servidor aceita registros opacos e o único escritor é o próprio Numa. Se um escritor de terceiros (por exemplo a Mai) for escrever `numa.data.tx`, um perfil passa a ser necessário; `DataOpProfileGapTests` continua registrando essa lacuna. Decisão do proprietário.
3. **Integração.** A ligação com a tela editou cinco arquivos do escopo da #1108 com autorização do proprietário. Se entra por rebase sobre a #1108 ou por PR próprio depois dela é decisão dele.
4. **Mesmo nome de tabela criado offline em dois aparelhos** colide: o segundo `CreateType` é recusado e aparece como aviso. Não há mescla de esquemas.
5. **Limitação consciente:** a tabela só sincroniza depois de aberta pela primeira vez nesta execução do app; daí em diante o painel pode ficar oculto e a sincronização continua enquanto o app estiver aberto. Com o app fechado não há sincronização. Nada se perde (o diário guarda as pendências e o cursor), mas um aparelho só recebe as mudanças dos outros depois de abrir a tabela. Se a jornada obrigatória da #1107 exigir receber com o painel fechado, isso vira trabalho novo.
6. **Ciclo entre tipos diferentes** (A aponta para B e B para A, criado por migração) não é tratado: a adoção falha, a tela diz que não pôde abrir e o original fica intacto. Também não há leitura do original pela tela nesse caso.
7. **Dupla falha de gravação** (o store recusa e a gravação de desfazer do diário também falha). Na mesma sessão a transação já saiu da memória e o diário é regravado antes do próximo envio. Se o app morrer antes disso, o diário reaberto ainda tem a transação: ao abrir, a reaplicação a recusa, ela sai do diário com aviso e nunca é enviada. Testado montando no disco o diário que essa falha deixa; a falha de E/S em dois pontos seguidos não foi provocada de verdade.

## Evidência

Testes em `tests/eco-sync-numa/TypedDataOverHttpTests.cs`, contra o servidor eco-sync real por HTTP (16 testes): edição offline que chega ao outro aparelho; mescla de campos diferentes; mesmo campo decidido pela ordem do servidor com recusa visível nos dois; único criado offline nos dois mantém um registro; pendências sobrevivem ao app fechado; transação recusada localmente nunca vai ao diário; resposta perdida reenviada sem duplicar; destino reaberto com cursor antigo não reaplica nada (simulado com fechamento normal do app antes de gravar o cursor, não com morte do processo); tabela antiga adotada uma vez; diário que não grava não deixa pendência e nova tentativa grava uma vez; primeira ligação a um espaço que não grava não faz requisição, nem na nova tentativa, e não fica lembrada; diário deixado por dupla falha com uma transação recusada: ao reabrir ela sai com aviso e não vai ao servidor; pendência de um espaço nunca vai a outro; adoção offline sobrevive à reabertura e importa uma vez; adoção acima de um limite de 8 KiB chega em partes e o registro grande fica visível aqui; pai/filho com id fora de ordem, ciclo e fórmula conferidos depois de reabrir e no outro aparelho. A migração não traz o histórico anterior nem trata ciclo entre tipos (ponto 6). Pela tela (`apps/urbe/csharp/tests/Urbe.Client.Tests/TypedDataSyncUiTests.cs`, headless, servidor em memória): tabela que existia só no aparelho abre e vai ao espaço; linha nova vai sozinha, sem nenhuma nota alterada; depois de trocar de espaço, linha nova fica no aparelho com o aviso de outro espaço, também depois de fechar e reabrir o app; de volta ao espaço, vai uma vez; o texto do log original não muda (comparação de texto, não de hash ou bytes). Verificado automaticamente na CI; **não validado em aparelho** (NN-017).

## Referências

[ADR-0055](../../../adr/0055-dados-tipados-do-numa-arquivo-e-log.md); [ADR-0054](../../../adr/0054-perfil-de-escrita-numa-note.md); [eco-sync-wire.v1](../../../../platform/eco-sync/contract/eco-sync-wire.v1.md); issue #1107; conversa no #1109. Método de validação do diário: commit atômico do SQLite (https://www.sqlite.org/atomiccommit.html), usado como referência de método, não como troca de armazenamento.
