# Abihub | Publicação de um APK aprovado

O [incidente #1182](https://github.com/AbnerCruz/Ecosystem/issues/1182) e a
[ordem em #1113](https://github.com/AbnerCruz/Ecosystem/issues/1113#issuecomment-7896162990)
exigem que o site entregue os mesmos bytes assinados que abriram no Android. Esta
implementação usa o [verificador do #1184](https://github.com/AbnerCruz/Ecosystem/pull/1184).
O empacotamento do #1183 é independente.

## Preparar e aprovar

1. Na bancada Android 13 ARM64 autorizada, selecionar um emulador limpo em
   `ANDROID_SERIAL` e usar versões confiáveis de Bash, GNU timeout, adb, apkanalyzer e apksigner.
   Depois da assinatura, executar na raiz do checkout
   `python3 -EsB apps/abi-site/publish.py ARQUIVO_ASSINADO PASTA_PRIVADA_NOVA`.
   A entrada equivalente em Python é `prepare(signed, work)`.
   Manter a rede disponível durante a instalação. Após conferir os bytes instalados,
   a sonda consulta `pm get-app-links` por até 60 segundos. Só o estado
   `conta.abicruz.com.br: verified` do pacote piloto permite iniciar as duas partidas.
   O código 13 da sonda indica prazo esgotado e o 14 indica falha de consulta.
   Nenhum dos dois comprova fechamento do app. A prova sem rede é separada e
   não gera recibos para publicação.
2. Conferir o pacote, o certificado, o código e o nome da versão, o SHA-256 do APK,
   as duas partidas a frio, a revisão do verificador e o hash da árvore gerada.
   As versões 6 e 7 têm o mesmo nome visível. A candidata seguinte ao incidente
   deve ter código 7 e hash medido após a assinatura.
3. O JSON de saída descreve `Evidence`. O registro de aprovação deve cobrir todos
   os campos e vir de uma fonte autenticada independente. O operador deve avaliar
   também os avisos de instalação, a retomada e a variação de rede previstas no
   #1182. A prova de abertura não certifica cadastro ou login.

## Diagnóstico separado de abertura e retomada sem rede

Use outro emulador descartável Android 13 compatível com ARM64, limpo,
desbloqueado, sem contas e **já desconectado**. Selecione-o em `ANDROID_SERIAL`.
Use o mesmo APK assinado da bancada online e o SHA-256 que ela mediu, em hexadecimal minúsculo.

```sh
python3 -EsB apps/abi-site/offline.py ARQUIVO_ASSINADO SHA256_ASSINADO
```

O comando instala o piloto e compara os bytes instalados. Exige ausência de
rede padrão nos pontos de observação e domínio sem verificação. Mede duas
aberturas a frio de 12 segundos com processos diferentes, botão de entrada
desabilitado e aviso de vínculo indisponível. Depois confirma a ida à tela
inicial do Android e a volta ao mesmo processo com a interface ainda utilizável
sem login. Descarte o emulador após o ensaio.

A saída `OFFLINE ONLY` identifica o APK e a versão. Não cria site nem recibos.
O teste observa a conectividade em instantes específicos. Uma saída Android
inconclusiva, inclusive estado de retomada diferente de `HOT`, exige investigar
a bancada antes de concluir que o app fechou. A prova de instalação conectada,
o cadastro e a avaliação dos avisos de instalação continuam separados.

## Contrato das chamadas

- O evento de aprovação chama `send_approved(work, evidence, lookup, transfer, get)`.
  `lookup(sha256)` consulta a aprovação vigente e retorna `Approval(reference, evidence)`
  ou `None` quando o registro autenticado confirma que não há aprovação vigente.
  Em caso de indisponibilidade ou resposta inconclusiva, o conector deve lançar
  uma exceção. Converter uma falha de consulta em `None` retiraria uma versão do ar.
  Ao recuperar a evidência, manter `starts` como tupla. Nunca derivar
  a aprovação de um arquivo enviado, do resultado da CI ou de um sinal booleano.
- `transfer(approval, files, external)` recebe apenas caminhos relativos e bytes
  conferidos de `work/public`. A transferência deve usar uma área privada nova.
  A referência de aprovação segue pelo canal de controle autenticado. O receptor
  chama `activate(base, incoming, approval, lookup, external)` e devolve o resultado.
  A operação escolhe a raiz dedicada. Os arquivos enviados não decidem o destino.
- `get(path, limit)` usa `https_get` a partir de fora do servidor. O canal de
  controle deve encaminhar os pedidos de `external` com prazo limitado. O resultado
  exige GET integral de `/Abihub.apk`, sem redirecionamentos, e conferência das três
  páginas com link. Repetir o hash esperado sem obter a resposta não confirma a entrega.
- A bancada e o receptor precisam da mesma cópia confiável de
  `check-pilot-launch.sh`. O campo `probe_sha256` distingue revisões que emitem
  as mesmas linhas de sucesso. Alterar o APK ou o verificador exige nova prova.

## Falhas e limites

O site pode iniciar sem download. A operação `withdraw_v6(base, get)` retira
o arquivo conhecido do incidente, mantém a home e verifica HTTP 404 ou 410 para
o APK. Se o operador já retirou o arquivo e a operação foi interrompida,
reconhece exclusivamente a árvore sem APK que ainda contém as três páginas
exatas da versão 6 geradas com o SHA-256 conhecido. Guarda as páginas antigas
em custódia privada e substitui atomicamente pela árvore sem download. Páginas
customizadas ou de outra versão não são substituídas por esse diagnóstico. A v6 nunca pode servir de retorno. Uma falha de leitura após a troca exige
reconferir a versão anterior aprovada ou manter a página sem APK. Se a leitura
externa da recuperação falhar, o estado público continua sem confirmação.

Antes de avaliar a nova candidata, `activate` consulta a aprovação do APK ativo.
Se o registro confirmar a revogação e a árvore corresponder à saída do gerador,
o receptor troca o site pela versão limpa em uma operação atômica. Ele guarda a
árvore retirada em diretório privado fora da raiz servida e dos caminhos de retorno.
Confere as três páginas e o HTTP 404 ou 410 do APK, encerra a tentativa e exige
uma nova operação para ativar a próxima versão. Se o GET falhar, a versão retirada
permanece em custódia. Uma árvore desconhecida ou falha de consulta ao registro
interrompe a operação antes da troca.

A troca depende de Linux, diretórios no mesmo volume, escritor exclusivo e
`renameat2(RENAME_EXCHANGE)` com as permissões existentes. O receptor recusa
arquivos estranhos, referências por link e alterações de proprietário ou modos.
Para um site com diretórios `0755` e arquivos `0644`, conferir se o escritor
autorizado cria a árvore com esses mesmos modos, proprietário e grupo.
Após interrupção abrupta, reconferir o estado externo antes de declarar sucesso.

Este módulo não instala serviços nem assina o APK. Os conectores autenticados de
aprovação, transferência e leitura externa permanecem a cargo da operação.
Para reproduzir os testes em Linux com Python 3.11 ou posterior, executar
`python3 -B -m unittest discover -v -s apps/abi-site -p 'test_*.py'`.
Os testes usam ferramentas Android simuladas e HTTP em loopback.
