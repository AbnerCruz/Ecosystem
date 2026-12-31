# Abihub | Publicação de um APK aprovado

O [incidente #1182](https://github.com/AbnerCruz/Ecosystem/issues/1182) e a
[ordem em #1113](https://github.com/AbnerCruz/Ecosystem/issues/1113#issuecomment-7896162990)
exigem que o site entregue os mesmos bytes assinados que abriram no Android. Esta
implementação usa o [verificador do #1184](https://github.com/AbnerCruz/Ecosystem/pull/1184).
O empacotamento do #1183 é independente.

## Preparar e aprovar

1. Na bancada Android 13 ARM64 autorizada, selecionar um emulador limpo em
   `ANDROID_SERIAL` e usar versões confiáveis de Bash, awk, GNU timeout, adb, apkanalyzer e apksigner.
   O gerador e as sondas exigem sucesso de `apksigner verify --verbose --print-certs`,
   um único assinante e uma única impressão SHA-256 do certificado fixado.
   Admitem o rótulo clássico `Signer #1` ou `V3.0 Signer:` do Build Tools 37.
   Este último também exige confirmação do esquema v3. Uma impressão da
   chave pública não substitui a do certificado.
   Depois da assinatura, executar na raiz do checkout
   `python3 -EsB apps/abi-site/publish.py ARQUIVO_ASSINADO PASTA_PRIVADA_NOVA`.
   A entrada equivalente em Python é `prepare(signed, work)`.
   Manter a rede disponível durante a instalação. A sonda aguarda até 60 segundos
   pela rede padrão antes de instalar (código 15 se ausente ou inconclusiva).
   Uma rota ativa não comprova acesso à internet nem valida o domínio. Após conferir os bytes instalados,
   a sonda consulta `pm get-app-links` por até 60 segundos. Só o estado
   `conta.abicruz.com.br: verified` do pacote piloto permite iniciar as duas partidas.
   O código 13 da sonda indica prazo esgotado e o 14 indica falha de consulta.
   Nenhum dos dois comprova fechamento do app. A prova sem rede é separada e
   não gera recibos para publicação.
2. Conferir o pacote, o certificado, o código e o nome da versão, o SHA-256 do APK,
   as duas partidas a frio, a revisão do verificador e o hash da árvore gerada.
   Como referência histórica, os códigos 6 e 7 tinham o mesmo nome visível.
   A alfa pública tem código 9. A próxima candidata deve ser uma atualização
   assinada com `versionCode` superior a 9 e ao último código publicado.
   Medir o hash após a assinatura e validar a atualização sobre o APK público.
   Na próxima validação assinada, guardar uma captura da Biblioteca na instalação
   limpa, sem dados pessoais, identificada pelo código e pelo hash do APK.
   A preparação, o gerador direto e o registro
   recusam indicadores de desenvolvimento (dev, development, debug e snapshot)
   inclusive em versão assinada com depuração desligada. Um APK que contenha
   esses marcadores exige nova compilação a partir da configuração de release,
   assinatura e provas sobre os novos bytes. Conferir também a origem do build.
3. O JSON de saída descreve `Evidence`. O registro de aprovação deve cobrir todos
   os campos e vir de uma fonte autenticada independente. O operador deve avaliar
   também os avisos de instalação, a retomada e a variação de rede previstas no
   #1182. A prova de abertura não certifica cadastro ou login.

### Atualização sobre uma versão já publicada

Uma preparação limpa não autoriza substituir um APK ativo. Para toda atualização,
o operador deve instalar a candidata **por cima dos bytes públicos atuais**, com o
mesmo pacote e assinante e `versionCode` maior, e conferir na bancada autorizada a
preservação dos dados locais e da sessão/entrada com uma conta de teste. Depois da
prova, o operador cria uma nova decisão manual no registro protegido. Ela traz
`upgrade_from_sha256` com o SHA-256 do APK ativo e
`upgrade_approval_reference` igual à referência opaca dessa própria decisão. O
registro já liga a referência ao pacote, certificado, versionCode, hash candidato
e evidências da bancada. A referência não contém conta, token ou dados pessoais e
não pode ser calculada por uma função pública a partir dos hashes.

O receptor reconfere o APK ativo e recusa a troca se a decisão manual estiver
ausente, referenciar outro APK anterior ou repetir a decisão ativa. Retirar o APK do
site não permite rebaixar aparelhos já atualizados; a correção seguinte continua
exigindo código superior. A aprovação da primeira alfa pode omitir os dois campos,
pois não substituía outra versão aprovada. Uma cópia limpa do site não transforma
uma prova de instalação limpa em prova de atualização.

O `versionCode` 9 é a primeira alfa pública canônica. Todo código superior a 9
exige os dois campos de atualização mesmo quando o site estiver limpo, o APK tiver
sido retirado ou a decisão anterior estiver revogada. A ausência temporária do
download não reinicia a história do canal.

Com o site limpo, a entrega local confere o hash de origem com o último APK
confirmado pelo diário privado, respeitando o piso histórico. Sem essa referência
ou com hash divergente, a atualização para antes da troca. A chamada direta de
`activate` sem o leitor do diário também recusa a atualização de um site vazio.
O registro independente continua sendo a única fonte de aprovação da candidata.

Não há assinatura criptográfica adicional nem um ledger global de nonces: a
autenticidade e a unicidade operacional dependem do registro pertencente ao UID
separado. Portanto, este contrato não chama a referência de prova criptográfica
nem de anti-replay.

## Diagnóstico separado de abertura e retomada sem rede

Use outro emulador descartável Android 13 compatível com ARM64, limpo,
desbloqueado, sem contas e **já desconectado**. Selecione-o em `ANDROID_SERIAL`.
Use o mesmo APK assinado da bancada online e o SHA-256 que ela mediu, em hexadecimal minúsculo.

```sh
python3 -EsB apps/abi-site/offline.py ARQUIVO_ASSINADO SHA256_ASSINADO
```

O estado [legacy_failure](https://developer.android.com/training/app-links/verify-applinks) indica recusa do verificador antigo, sem explicar a causa. Só vale como ausência de vínculo na prova desconectada. A prova conectada continua exigindo verified.

O comando instala o piloto e compara os bytes instalados. Exige ausência de
rede padrão nos pontos de observação e domínio sem verificação. Mede duas
aberturas a frio de 12 segundos com processos diferentes, botão de entrada
desabilitado e aviso de vínculo indisponível. Depois confirma a ida à tela
inicial do Android e a volta ao mesmo processo com a interface ainda utilizável
sem login. Descarte o emulador após o ensaio.

Nas duas sondas, uma partida recusada registra apenas a classe esperada e observada, se o status foi positivo e se a atividade coincidiu. Valores desconhecidos e campos duplicados não validam a partida. Não publicar a saída bruta de `am start` ou o conteúdo da tela.

A saída `OFFLINE ONLY` identifica o APK e a versão. Não cria site nem recibos.
O teste observa a conectividade em instantes específicos. Uma saída Android
inconclusiva, inclusive estado de retomada diferente de `HOT`, exige investigar
a bancada antes de concluir que o app fechou. A prova de instalação conectada,
o cadastro e a avaliação dos avisos de instalação continuam separados.

Na sonda conectada, se o Android devolver um único status de timeout
para a atividade esperada, a recusa continua com código 12. Antes de sair,
a sonda registra o tempo informado em milissegundos e tenta obter dois
contadores de quadros do mesmo processo novo, separados por dois segundos.
Uma leitura de zero seguida de valor positivo indica renderização observada
apenas na segunda amostra. Um valor positivo na primeira leitura não prova
que a entrada já estava utilizável. Dados ambíguos ou troca de processo deixam
a medição inconclusiva. O diagnóstico não relança o app nem emite aprovação.
A revisão da sonda faz parte da evidência. Reexecutar a preparação antes de
usar a nova revisão.

## Contrato das chamadas

A página inicial, o guia de instalação e a página de atualizações exibem
`versionName` e `versionCode` ao lado do mesmo link `/Abihub.apk`. Assim é
possível distinguir duas compilações mesmo que o nome visível seja igual.
Ambos os dados vêm do manifesto dos bytes assinados. O gerador aceita para
exibição nomes de 1 a 128 caracteres ASCII entre letras, dígitos, ponto,
sublinhado, sinal de mais e hífen, sujeitos ao bloqueio de desenvolvimento.
O código deve ser decimal canônico de 7 a 2147483647.

A preparação e o receptor conferem os rótulos das três páginas contra a
evidência. Uma página externa que ainda exiba a versão antiga reprova a
troca mesmo que o APK esteja correto. O novo HTML muda o hash da árvore.
Preparar e aprovar a saída completa antes de usá-la. Não editar uma saída
aprovada. O reconhecimento das páginas antigas permanece disponível para
retirada. A página sem download não anuncia versão.

- O evento de aprovação chama `send_approved(work, evidence, lookup, transfer, get)`.
  `lookup(sha256)` consulta a aprovação vigente e retorna `Approval(reference, evidence)`
  ou `None` quando o registro autenticado confirma que não há aprovação vigente.
  Em caso de indisponibilidade ou resposta inconclusiva, o conector deve lançar
  uma exceção. Converter uma falha de consulta em `None` retiraria uma versão do ar.
  Ao recuperar a evidência, manter `starts` como tupla. Para uma atualização,
  preservar também o par `upgrade_from_sha256`/`upgrade_approval_reference`; um campo sem o
  outro é inválido. Nunca derivar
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
  Preparar a transição da bancada e do receptor em conjunto. Um recibo da
  sonda anterior não autoriza revalidação nem restauração com a nova revisão.
  Antes de substituir um APK aprovado, o receptor confere também a revisão
  da sonda registrada para o APK ativo. Se divergir, a troca para antes de
  alterar a árvore pública. Conferir a evidência autenticada, sem inferir a
  sonda pela data do APK ou pelo commit que o compilou. Se a prova vigente
  já usa a mesma sonda, preservá-la. Caso contrário, preparar a prova atual
  dos mesmos bytes e obter decisão do operador para o retorno. Preservar o
  histórico, as decisões originais e o cursor de versões. Não reenviar a
  versão anterior como atualização nem substituir o hash em recibo antigo.

  O retorno ainda depende da aprovação vigente e da confirmação externa.
  Se a decisão mudar ou a leitura falhar durante a recuperação, a página
  pode ficar sem download. A retirada por revogação explícita continua ativa.

## Consumir notificações de aprovação

O operador pode conectar a notificação do registro autenticado à função
`approved_event.consume_approved(journal, notification, lookup, work_for, transfer, get, after_version_code=...)`.
A notificação é `ApprovedReleaseEvent(sha256, approval_reference)`: uma referência,
não uma aprovação. Tags, releases do GitHub, resultado de CI, arquivos enviados e
booleanos não autorizam publicação. O consumidor busca a aprovação vigente pelo
hash e exige a referência exata. `work_for(approval)` resolve a saída privada da
bancada por meio do operador; o evento nunca fornece o caminho.

Use um diretório dedicado, privado (modo 0700), persistente, fora da raiz servida,
exclusivo do escritor autorizado. O cursor local de entrega não é uma autoridade
de aprovação. Ele registra o maior versionCode **tentado** depois de conferida a
aprovação e a árvore, o hash do APK, a impressão da evidência e a fase. O operador
fornece `after_version_code` a partir do histórico autorizado anterior ao início
do consumidor (no mínimo 6, versão inelegível do incidente); nunca a partir de uma
notificação. Não iniciar com cursor recriado ou piso arbitrariamente menor após
perda do histórico: reconciliar primeiro o maior código já publicado/tentado.
Preservar o cursor nos reinícios.

Ao reservar uma atualização, o cursor `pending` conserva em `last_verified`
o código e o SHA-256 da última entrega confirmada a partir da alfa pública.
A própria tentativa nunca serve como antecessora. O registro volta ao formato
`verified` após as leituras externas e a reconfirmação da decisão. Os recibos
anteriores sem campos de atualização conservam sua impressão original.

O lock de diretório serializa as entregas. O cursor é substituído atomicamente e
sincronizado em disco antes da transferência; uma queda entre troca pública e
ACK permite repetir exatamente a mesma aprovação pelo receptor idempotente.
Uma tentativa nova pendente reserva sua versão, recusando versões inferiores e
bytes/evidência conflitantes com igual versionCode, mesmo que o site fique sem APK.
Assim uma tentativa mais nova que falha pode impedir a publicação de uma anterior:
repetir/reconciliar a candidata nova em vez de fazer downgrade por um evento
atrasado. O retorno interno a uma versão anterior ainda aprovada, estritamente
para recuperação de uma troca malsucedida, continua regido por `activate`.

A duplicata de uma entrega já confirmada não reenvia os arquivos: reconsulta a
aprovação, a árvore privada retida e todos os GET externos. Se divergirem, a
operação fica sem confirmação; não sobrescreve um estado externo desconhecido.
O consumidor só devolve o hash após os GET e a aprovação vigente; o adaptador
de eventos deve reconhecer sucesso somente nesse retorno. Em falha transitória
ou perda de ACK, repetir a mesma notificação. Um evento sem aprovação, obsoleto
ou conflitante não é elegível. A revogação tem sua própria operação de retirada;
este consumidor não é uma sonda contínua de revogações.

O código não instala serviço nem cria webhook, credenciais, registro de
aprovação, mecanismo de assinatura ou conexão ao ambiente real. O adaptador
autenticado de eventos, a identificação do histórico/piso, a localização da
bancada, transferência e GET externo autorizado têm de ser conectados pela operação
antes de afirmar publicação automática em produção. Os testes usam os
`send_approved` e `activate` reais, com diretórios temporários, Android simulado
e HTTP loopback — sem APK real ou site público.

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

Ao recuperar a versão anterior, o receptor consulta a aprovação antes da troca
e novamente depois de conferir o APK e as três páginas por HTTPS. Se a aprovação
mudar durante essa leitura ou não puder ser reconfirmada, a recuperação falha
e o receptor retorna ao site sem download. A tentativa original continua com erro.
