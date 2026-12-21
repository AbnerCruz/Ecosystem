# Hub Android — recuperação de falhas gerenciadas na abertura (HUB-205)

O Hub não pode apresentar uma falha de leitura do cache/Registry como instalação
autorizada. Caso uma exceção **gerenciada** interrompa a montagem inicial da
Activity ou o início do lifecycle, o cliente bloqueia os controles de
instalação/abertura, cancela a atualização e substitui a tela incompleta por
uma página nativa de diagnóstico.

A tela mostra apenas uma categoria genérica e um identificador SHA-256
truncado do tipo/HResult/stack da exceção. **Não exibe mensagem original,
caminhos de armazenamento, conteúdo de cache, token, arquivo ou stack trace.**
A ação **Tentar novamente** recria a Activity sem apagar dados nem reabrir
automaticamente o fluxo de instalação. Repetição de falha continua visível
para o operador.

O erro não altera o Registry, a assinatura, o download, o PackageInstaller,
as sessões IPC nem o armazenamento de outros Products. Este fallback é apenas
de apresentação/controle de inicialização: não recupera gravações inconsistentes
nem confirma integridade de estado. Não apaga cache automaticamente.

## Limites e testes

- Testes determinísticos em `Hub.Tests`: códigos opacos, mensagem privada não
  exposta, seleção de explicação genérica e identidade estável para o mesmo erro.
- CI `hub-ci`: Core + compilação do APK Android, além de consistency.
- **DEVICE pendente (NN-017)**: abrir o Hub normalmente, sem rede e com rede;
  validar retorno após interrupção de rede e lifecycle; em APK de teste, injetar
  uma falha gerenciada na fase de montagem (sem mexer em usuário real) e
  verificar que a tela de diagnóstico aparece e o botão reinicia a Activity.
  Verificar que nenhum botão de instalação/abertura fica acessível nesse estado.
- Um **SIGABRT nativo antes de `OnCreate`** não passa pelo `catch` de C#.
  Nesse caso coletar `adb logcat` e examinar a pilha nativa separadamente.

Sem stack trace do relato original de fechamento imediato do Hub, esta
mudança não deve ser apresentada como correção comprovada daquela causa.

## Biblioteca com cache incompleto

Antes de projetar o estado anterior, o leitor confere os campos dos produtos,
as coleções da linha do tempo e as entradas do catálogo. Se o JSON contiver
uma estrutura incompatível, a Biblioteca inicia sem estado anterior e pode
usar a próxima leitura válida. A rejeição não apaga o arquivo nem autoriza
instalações. Continuam aceitos os caches antigos sem canais, artefatos ou
texto de lançamento. Um dado marcado indisponível pode ter valor nulo.

## Abertura com biblioteca salva

O Hub lê e interpreta o arquivo uma vez por atualização em segundo plano.
A primeira abertura pode exibir a prévia marcada como antiga antes da consulta
de rede. Na atualização manual a tela conserva o conteúdo já exibido durante a
leitura. Se a Activity for recriada durante uma transferência, o Hub restaura
apenas o catálogo salvo e mantém a transferência sob controle do serviço.
Uma Activity cancelada não aplica a prévia ou o resultado posterior.
O histórico de releases reaproveitado serve para exibição. A consulta de
confiança recebe a resposta original, separada da projeção. A gravação ocorre fora da interface. No mesmo diretório privado, o Hub
prepara e relê um arquivo temporário antes de substituir o catálogo salvo.
Os escritores do processo são serializados e conferem o cancelamento antes
da troca. A próxima gravação pode reutilizar um temporário interrompido.
Se o disco recusar a gravação, a resposta atual ainda pode ser exibida.
O cache continua dispensável e não serve como autorização de instalação.

Na bancada, comparar as duas partidas do mesmo APK com e sem arquivo salvo,
verificar o botão de entrada, a retomada de download e o cancelamento. Os testes
do núcleo não medem o tempo até o primeiro quadro no Android.
