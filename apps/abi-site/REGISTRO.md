# Consulta de decisões do operador em Linux

O leitor `approval_registry.open_registry(parent_fd, name, owner_uid=...)` fornece
`lookup` durante o bloco `with`. Usar o mesmo contrato no consumidor de eventos e
no receptor de [PUBLICACAO.md](PUBLICACAO.md). Cada chamada relê a decisão.

O operador fornece o descritor do diretório pai confiável aberto de antemão, o
nome de uma única subpasta e o UID da autoridade. Manter o pai fixo em disco
local, fora do site, do transporte e da bancada. A autoridade é dona de ambos
os diretórios (0750) e dos registros (0640 ou 0440). O publicador deve ser um
usuário distinto, sem privilégios ou capacidade de escrita, com leitura pelo
grupo. A autenticação depende dessa separação e da integridade do host. Uma
troca do pai exige reabrir o descritor no operador. Atualizar cada decisão por
substituição atômica, nunca editando em lugar.

Cada arquivo `<sha256>.json` em UTF-8, com até 16 KiB, contém exatamente
`status` (`approved` ou `revoked`), `reference` e `evidence` com todos os
campos de `publish.Evidence`, inclusive as duas partidas. Somente uma revogação
explícita válida devolve `None`. Ausência, troca durante a leitura e erros de
consulta interrompem a operação. O publicador continua responsável por validar
a revisão da sonda, os arquivos, a aprovação atual e a resposta HTTPS externa.
Registros da primeira versão podem omitir os campos opcionais de atualização.
Uma versão que substitui o APK ativo deve registrar `upgrade_from_sha256` e
`upgrade_approval_reference`. A referência é opaca, escolhida pelo operador, e
deve ser igual à referência da própria decisão protegida. O registro já liga essa
decisão manual ao pacote, certificado, versionCode e bytes candidato; o receptor
liga o hash anterior aos bytes ativos. Um campo sem o outro, uma referência de
outra decisão ou o reaproveitamento da decisão ativa são rejeitados. Não existe
função pública para fabricar uma aprovação a partir dos dois hashes.
O código 9 é a primeira alfa pública canônica; qualquer decisão com
`version_code > 9` é inválida sem os dois campos, inclusive se o site estiver vazio.

Este módulo não escreve decisões, não examina avisos do instalador e não inicia
serviço. Os testes usam registros sintéticos, identidade simulada e HTTP local.

## Entrega privada no mesmo host

Quando a saída verificada da bancada já estiver na máquina do site,
usar `local_delivery.deliver_local(base, journal, notification, lookup, work_for, outside_get, after_version_code=...)`.
O operador fornece os caminhos em diretórios confiáveis, sem escrita de terceiros.
`base` é o pai de `abi-public`. A raiz servida deve ser exclusivamente
`abi-public`, sem aliases para os diretórios privados. O escritor precisa
das permissões de troca descritas em PUBLICACAO.md. O diário 0700 e a bancada
devem ficar fora da árvore servida. O registro independente fornece `lookup`.

O módulo liga o consumidor ao receptor por diretório privado temporário.
Copia somente a saída verificada, reconfere os bytes e usa o mesmo mecanismo
de ativação, leitura externa e recuperação de falha. `outside_get` exige
o canal externo autenticado do operador, inclusive para repetição do evento.
Não substituir por leitura local, atestado do servidor ou resposta simulada.
A notificação, o registro, a bancada Android e a leitura externa devem existir
antes da ativação. Esta integração não cria um serviço ou nova porta.

## Descoberta automática

O temporizador do operador chama `reconcile.poll_registry` na inicialização e
a cada ciclo. Passar o descritor fixo e a identidade do registro, o diretório
do site, o diário privado, o localizador da bancada, a consulta HTTPS externa
autenticada e o piso histórico. O ciclo escolhe o maior versionCode aprovado.
Duas aprovações distintas para o mesmo código interrompem a troca. A entrada
só é processada depois de confirmar o registro pelo descritor confiável.
Uma falha de leitura não é revogação. O ciclo seguinte repete uma entrega
interrompida. Uma revogação explícita da versão ativa exige retirada, com
releitura sob trava e confirmação externa. Em repouso verifica a cópia
local e o diário sem baixar repetidamente o APK. Não emite nova confirmação
externa em repouso. O módulo não provisiona o temporizador nem credenciais.

Sob a trava do diário, o ciclo trata primeiro a v6 do incidente #1182, ainda
que o registro aberto não contenha decisões. O SHA-256 do arquivo conhecido
ou, na ausência do APK, o hash da v6 na página de atualizações aciona
`withdraw_v6`. O receptor reconfere o destino sob trava. Sem o APK, exige
as três páginas exatas da v6 para concluir uma retirada interrompida.
Guarda a árvore em custódia privada, exige 404 ou 410 no download e compara
as três páginas externas. O ciclo encerra sem promover outra versão nem
alterar o cursor. Uma falha na leitura externa deixa a retirada sem
confirmação e exige reconferência. A próxima promoção passa pelos mesmos
controles de aprovação e leitura externa.

Para os demais APKs, o ciclo consulta a decisão da versão servida.
Se o registro confirmar a revogação, o receptor consulta novamente sob a trava
do destino, retira a versão reconhecida e verifica o site sem download.
Essa operação precede a leitura do cursor e a listagem dos demais registros.
Um cursor danificado continua bloqueando a promoção e deve ser reconciliado
sem apagar o histórico. Falha ao consultar a decisão ativa não autoriza retirada.

Veja [a execução por temporizador](TEMPORIZADOR.md) e o protocolo do leitor externo.
