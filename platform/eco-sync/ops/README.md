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
