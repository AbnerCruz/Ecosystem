# Eco Sync no Linux x64 para a Conta Abi

Este kit prepara uma instância privada em diretório próprio. A entrada `numa-lab` continua restrita ao loopback. A [operação do Numa por socket Unix](SERVICO.md) usa uma revisão distinta, um processo sem privilégios e o proxy HTTPS autorizado. A preparação não registra um serviço no sistema, não configura o proxy, não escolhe porta e não admite tokens estáticos. A conta do operador deve ser a proprietária dos diretórios privados, sem privilégios de root.

A [DEC-0078 A](../../../docs/governance/responses/DEC-0078.md) resolve a escolha conjunta exigida pela DEC-0074: Keycloak existente, duas bases SQLite separadas para o Sync e uma instância na Qnax sob TLS, conforme [ADR-0059](../../../docs/adr/0059-cofre-da-conta-abi-no-numa.md). A identidade exclusiva permanente também foi autorizada; publicação depende dos registros, backup externo e provas operacionais. O binário exige a autoridade instalada, com acesso ao banco atual, para restaurar uma cópia. Ele não resolve perda simultânea da autoridade e do backup.

## Gerar e conferir os bytes

Na raiz do checkout revisado, use o SDK .NET 10.0.405 em Linux x64, Bash, Git, GNU tar, gzip e um cache NuGet local no layout de pastas globais. O script confere os pacotes de runtime 10.0.16 e o grafo em `linux-x64.lock.json`. O diretório de saída precisa ser novo. O comando de publish do .NET só escreve arquivos locais.

```bash
set -euo pipefail
umask 077
ops="$PWD/platform/eco-sync/ops"
bash "$ops/build-linux.sh" "$NUGET_OFFLINE" "$NOVO_DIST"
(cd "$NOVO_DIST" && sha256sum -c SHA256SUMS)
cat "$NOVO_DIST/BUILD.txt"
dotnet build tests/NumaPackageJourney.cs -c Release --artifacts-path "$SAIDA_CONSUMIDOR" \
  --disable-build-servers -p:NuGetAudit=false -p:RestoreSources="$NUGET_OFFLINE" -p:UseSharedCompilation=false
python3 -I "$ops/test-numa-ops.py" "$NOVO_DIST/eco-sync-linux-x64.tar.gz" "$SHA_PACOTE_CONFERIDO" \
  "$SAIDA_CONSUMIDOR/bin/release/NumaPackageJourney.dll"
```

O ensaio usa dois processos do núcleo real do Numa com diretórios segregados e credenciais efêmeras de teste geradas em memória. O primeiro grava uma nota e uma tabela. Após revogação, troca de binário e restauração, o segundo só recebe os dados depois da concessão e nova emissão explícitas. A prova compara autoria e conteúdo pela API, lê a nota reaberta e compara os dados canônicos da tabela reaberta. Não usa o navegador, uma tela Android ou a Conta Abi operacional.

A instalação usa Python 3.11 ou posterior, Linux x64 com glibc, bibliotecas nativas de sistema compatíveis com o runtime .NET 10, OpenSSL, `/proc/self/fd`, `memfd_create`, bloqueio de diretórios por `flock` e armazenamento local com troca atômica. O runtime e o motor SQLite acompanham o tarball. Apenas o teste sintético precisa de `cryptography` no Python. A máquina de destino precisa do script de operação, do leitor de perfis em `platform/eco-sync/tools/provision-numa-client.py` e da impressão pública em `apps/urbe/tools/urbe-dev.certificate.sha256`, na disposição do repositório.

## Insumos externos à cópia dos dados

Use uma pasta privada absoluta para o conjunto de entrada e outra, inicialmente vazia, para a instância. Nenhuma delas pode ser link simbólico. Os arquivos de entrada são públicos ou hashes de bytes públicos. O kit não precisa de chave de assinatura, senha, token de uma pessoa ou acesso administrativo ao provedor.

| Arquivo | Origem exigida |
|---|---|
| `eco-sync-linux-x64.tar.gz` | Arquivo conferido por quem revisa a instalação |
| `NumaAndroid.profile` | Mesmo registro de sete campos aceito pelo aplicativo. Pacote e certificado próprios, emissor, cliente, audiência, host do App Link e caminho do retorno |
| `NumaSync.profile` | Os mesmos bytes do Numa, `origem-https-com-barra-final\|instância` em uma linha UTF-8 com LF |
| `public.jwks.json` | Conjunto público RS256 do emissor conferido pela autoridade. Somente `keys` com `kty`, `kid`, `n`, `e` e, opcionalmente, `use=sig` e `alg=RS256` |
| `review.json` | Quatro hashes SHA-256 em hexadecimal minúsculo, cada um sob o nome literal do arquivo, e o campo `listen` com o socket de serviço ou o endereço HTTP de laboratório |

No serviço, `listen` é `unix:/run/eco-sync.sock`. Somente no laboratório, o valor de `listen` deve usar `127.0.0.1` e uma porta explícita não privilegiada. Não copie a porta do provedor ou do banco. O hash de `review.json` deve vir do registro independente da revisão. Calcular o hash da cópia recebida não comprova sua origem. Os hashes de ambos os perfis devem coincidir com os do [preflight do APK](../../../tests/P11Numa/README.md). O script fixa os bytes das chaves públicas em memória entre verificação e início. A rotação exige um novo conjunto revisado.

## Preparação e concessões

As variáveis abaixo identificam parâmetros já conferidos pelo operador. Um nome de exibição ou nome de pasta não serve como sujeito. A geração do histórico é um identificador externo à cópia das bases e fica no seletor preservado da instalação. Use diretórios absolutos de modo 0700. Só execute os três comandos de concessão se as três decisões existirem para aquela pessoa e espaço.

```bash
sync=(python3 -I "$ops/numa-ops.py" "$RAIZ_PRIVADA" "$KIT" "$SHA_REVISAO")
"${sync[@]}" prepare "$GERACAO"
"${sync[@]}" migrate
"${sync[@]}" check
"${sync[@]}" owner-assign "$SUJEITO" "$ESPACO" "$OPERADOR"
"${sync[@]}" grant-rw "$SUJEITO" "$ESPACO" "$OPERADOR"
"${sync[@]}" bind "$SUJEITO" "$COFRE_OPACO" "$ESPACO" "$OPERADOR" --allow-local-edits
```

Repetir `prepare` conserva os bancos. Repetir `migrate` não duplica o esquema. `check` lê o perfil, as chaves e o esquema com as bases paradas. Se encontrar journal, WAL ou SHM, suspenda a operação e confira a recuperação SQLite sob a autoridade do operador. Nunca remova os arquivos auxiliares para satisfazer o preflight.

Em bancada autorizada, `"${sync[@]}" run-lab` usa a mesma configuração validada em primeiro plano e só escuta em loopback. A entrada de rede é `/eco-sync/v1`, inclusive `GET /me/vault` sob esse prefixo. A posse de uma sessão ou o cadastro no provedor não gera vínculo. Pela DEC-0080, o POST /me/vault/activate sem parâmetros, iniciado explicitamente pelo titular, emite o primeiro cofre privado em uma transação; a descoberta GET continua somente leitura. `grant-revoke "$SUJEITO" "$ESPACO"` e `revoke "$SUJEITO" "$COFRE_OPACO"` permitem retirar, respectivamente, a concessão e o vínculo com o processo em execução. A manutenção e as ampliações administrativas exigem parada; a emissão inicial autônoma serializa as três inserções e a revogação no servidor ativo. Uma emissão retirada não é reaberta por nova concessão. Aquele identificador de cofre continua reservado.

## Cópia, reversão do programa e recuperação de dados

Pare o processo e use dois diretórios privados de custódia fora da instalação, um para a cópia e outro para o recibo. Os dois destinos precisam estar ausentes para cada cópia nova. A conferência local ainda exige o ensaio independente de guarda e recuperação fora da VPS.

```bash
"${sync[@]}" backup "$COPIA" "$RECIBO"
"${sync[@]}" verify-backup "$COPIA" "$RECIBO"
proxima=(python3 -I "$ops/numa-ops.py" "$RAIZ_PRIVADA" "$NOVO_KIT" "$SHA_NOVA_REVISAO")
"${proxima[@]}" select "$SHA_REVISAO" "$COPIA_TROCA" "$RECIBO_TROCA"
"${proxima[@]}" check
# Somente se for preciso reverter a troca anterior, com o processo parado.
"${sync[@]}" rollback "$SHA_NOVA_REVISAO" "$COPIA_RETORNO" "$RECIBO_RETORNO"
```

A troca exige os mesmos perfis e uma verificação de compatibilidade com a base vigente. Seleção e reversão fazem sua própria cópia verificada antes de trocar o seletor. A reversão mantém o banco, a geração e as retiradas de acesso. Só a revisão imediatamente anterior pode ser escolhida por `rollback`. Guarde o kit anterior íntegro. A validação com duas compactações do mesmo binário não certifica compatibilidade de versões futuras.

Para recuperar uma cópia da raiz vigente, com o processo parado e sob decisão específica, use `"${sync[@]}" restore "$COPIA" "$RECIBO" "$GERACAO_INEDITA"`. A operação confere o recibo, cruza permissões e vínculos com a autoridade vigente, valida a cópia em uma pasta nova e seleciona a nova geração sem ligar o serviço. O histórico anterior fica preservado. Se a troca for interrompida, confira o seletor `install/current.json`. Uma pasta não selecionada não autoriza retomada. Se o seletor ainda aponta para a origem, repetir a operação prepara outra pasta. Proteja o seletor e o registro das gerações já usadas fora das cópias dos bancos. Não restaure um seletor antigo. A mudança de geração suspende o envio dos aparelhos até a reconciliação. Não descarte o diário e não force o reenvio.

## Perda integral da instalação

Use `recover-host` somente se uma **autoridade atual independente** sobreviver. Uma cópia íntegra da semana passada não prova que um acesso continua válido. O procedimento abaixo recupera o Sync após a recuperação da Conta Abi. Não recupera o Keycloak por conta própria.

### Custódia antes do incidente

1. Defina o responsável e o destino externo autorizado. Pode ser mídia cifrada sob controle do titular e um registro independente protegido contra substituição, sem conta externa. Separe cópia, recibo, autoridade, recuperação de identidade, kit revisado e registro de decisões. Use caminhos absolutos privados (0700, arquivos 0600) em volumes protegidos. Não envie bancos, credenciais, caminhos privados ou recibos operacionais ao repositório, ao chat ou à Library. A ferramenta escreve arquivos sensíveis locais e não cifra o volume.
2. Com socket, serviço e outros escritores parados, faça `backup` como acima. Exporte também a autoridade vigente associada àquele recibo. Confira a leitura da cópia externa e registre o SHA-256 impresso fora do host. A operação exige um destino inédito e não altera o seletor.

```bash
"${sync[@]}" export-authority "$COPIA" "$RECIBO" "$NOVO_CHECKPOINT"
```

3. A exportação contém `authorization.db` e `checkpoint.json` com os hashes da autoridade e do recibo, revisão, perfis, slot e histórico de gerações. Renove após alterações de titularidade, concessões, vínculos, retiradas, revisões ou geração. Se o slot mudar, faça outra cópia e outro recibo. Preserve a sequência das decisões e as reservas mesmo depois de um desastre. Um export periódico sozinho não prova a atualidade. Se houve intervalo sem cobertura de alterações ou se o registro independente se perdeu, **mantenha o serviço fechado**.

### Reposição em raiz vazia

Isole definitivamente a instalação antiga. Restaure primeiro a identidade pelo procedimento autorizado do provedor e confira emissor, sujeitos estáveis, chaves públicas, invalidações e retiradas até o corte. Não reconstrua identidades por nome ou e-mail. A custódia deve atestar a continuidade e a atualidade do checkpoint comparando com o registro independente, inclusive as reduções de acesso posteriores ao backup. Sem essa comprovação não emita decisão.

São duas entradas JSON externas. Os hashes são SHA-256 hexadecimais minúsculos dos bytes exatos. O operador obtém o pin da decisão diretamente da custódia vigente, nunca da mídia perdida ou do diretório recebido.

* `$ATESTADO` tem campos exatos `format` = `numa-identity-continuity-1`, `issuer`, `instance`, `jwksSha256` do kit, `recoverySha256` da evidência da recuperação do provedor, `subjectsPreserved` e `withdrawalsCurrent` booleanos verdadeiros. A evidência original permanece com o custodiante.
* `$REGISTRO/current.json` tem campos exatos `format` = `numa-recovery-1`, `checkpointSha256` do checkpoint vigente, `identityReceiptSha256` do atestado e `nextGeneration` inédita. Apresente o próprio registro independente com exclusividade, bloqueio e persistência de reservas. Não use uma cópia descartável do registro.

O programa confere o vínculo e a integridade desses atestados. Não assina nem valida sozinho a veracidade de uma declaração humana ou a ausência de escritas posteriores. Reverter a custódia junto com os pins destruiria a garantia. Mantenha o registro fora da restauração e desmonte-o antes de iniciar o serviço.

No host substituto use um volume novo, vazio, no **mesmo caminho absoluto** da raiz original para preservar o vínculo do recibo. Não use `prepare`, não reescreva o recibo e não reutilize o seletor perdido.

```bash
python3 -I "$ops/numa-ops.py" "$RAIZ_PRIVADA" "$KIT" "$SHA_REVISAO" recover-host \
  "$COPIA" "$RECIBO" "$CHECKPOINT" "$REGISTRO/current.json" "$ATESTADO" "$SHA_DECISAO"
# Leia selectorSha256 da reserva externa used-<checkpointSha256>/current.json.
# Confira também approval e generation contra a decisão original.
sync=(python3 -I "$ops/numa-ops.py" --selector-sha256 "$SHA_SELETOR" "$RAIZ_PRIVADA" "$KIT" "$SHA_REVISAO")
"${sync[@]}" check
```

A restauração usa a interseção de acessos e vínculos do binário aprovado, preserva as retiradas e reserva uma geração antes de publicar o novo seletor. Uma interrupção pode deixar uma reserva consumida ou pastas sem seleção. Isole-as, confira o registro independente e só retome com novo corte autorizado. Não apague reservas, não execute dois hosts nem inicie um slot à mão. Fixe o pin externo também na [preparação do serviço](SERVICO.md). Após `select`, `rollback` ou `restore`, confira e registre o novo pin antes de reiniciar.

A [DEC-0076 C](../../../docs/governance/responses/DEC-0076.md) exige conservar a edição não vista como conflito visível diante da exclusão local. Preserve os diários, conteúdos e lixeira dos aparelhos. Uma geração divergente impede reenvio direto. Não renomeie ou reinicialize filas para simular reconciliação. O ensaio abaixo comprova preservação dos dois lados e de um conflito existente pelo núcleo do Numa. O cliente Conta Abi confere o vínculo online e reabre a pasta selecionada. Verifique a outra versão em `Conflitos` e sua autoria quando disponível. Se o histórico ou os arquivos não corresponderem, mantenha ambas as filas e a pasta intactas para conferência. Consulte a [ADR-0059](../../../docs/adr/0059-cofre-da-conta-abi-no-numa.md).

```bash
python3 -I "$ops/test-host-loss.py" "$NOVO_DIST/eco-sync-linux-x64.tar.gz" "$SHA_PACOTE_CONFERIDO" \
  "$SAIDA_CONSUMIDOR/bin/release/NumaPackageJourney.dll"
```

Essa prova local destrói somente a raiz sintética do ensaio. Usa a autoridade e a identidade sintéticas segregadas, o binário Linux e o cliente HTTP em loopback. Não prova custódia física, perda real da VPS ou restauração do IdP operacional.
