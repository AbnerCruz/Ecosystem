# Numa nativo e Mensagens · P32/P33

## Composição do cliente dedicado · S2 R5

O perfil Android da edição Conta Abi está **inativo**. Sem instância aprovada, o aplicativo conserva o menu e o comportamento anteriores. O host de confiança pode registrar `NumaMessagesProfile` com a instância revisada e um armazenamento de refresh exclusivo. Esse modo recusa injeção de concessão pelo adaptador anterior. A configuração não vem da rede, de um intent ou de uma preferência.

Ao abrir Mensagens, o Numa confirma o sujeito da sessão primária em `userinfo` no emissor fixado. Usa o navegador de sistema e SSO com `prompt=none`, escopo `openid`, PKCE S256 e estado novo para `eco-numa-mensagens`. O retorno verificado usa o mesmo App Link da Conta Abi. Exige a sessão original, estado único, emissor exato e o código correspondente. O servidor de Mensagens determina o participante por `whoami` com a audiência exclusiva `abi-mensagens-numa-v1`. Nenhum nome, participante, nota ou dado do cofre concede esse acesso.

O Android usa dois registros privados separados por pacote, emissor e cliente na área sem backup com chaves do Android Keystore. A atualização do token de um recurso não substitui o outro. A saída cancela a conversa e tenta revogar ambos os refresh tokens no emissor, inclusive com a conversa fechada. Sem rede, o encerramento local não é prova da revogação remota. A sessão do navegador e os outros aplicativos não são apagados pelo Numa.

### Ativação futura

1. Seguir o [roteiro de segregação, concessão e rollback](../../apps/institution/deploy/messages/README.md) com autorização de operação. Medir CPU, memória e disco em pico com os serviços atuais, consumo e tráfego contratado. Parar se faltarem margem para o limite proposto, espaço para recuperação ou cobertura sem custo adicional. Conferir restauração isolada e custódia independente da política atual, sessões e dados. Uma política restaurada junto com o histórico não prova acesso vigente.
2. Conferir o emissor real, cliente dedicado, mappers, audiência distinta de Sync, descoberta, `userinfo`, `revoke`, SSO e associação do callback com pacote e certificado oficiais. Confirmar o ID da instância independente, a autoridade humana de concessão, os participantes e as conversas. Não importar o realm nem aproveitar permissões da Instituição.
3. Somente por alteração de fonte revisada, fixar esse ID em `AndroidNumaLogin.ReviewedMessagesInstance` na edição autorizada. Validar no APK exato o App Link, o armazenamento seguro, a retomada e a saída. A publicação depende da própria decisão de versão e do fluxo oficial. Em caso de retirada, bloquear as rotas, revogar a concessão e as sessões do cliente dedicado, preservar o histórico e manter o cliente Sync inalterado.

### Prova com o emissor real de laboratório

Após a compilação descrita abaixo, usar as dependências do [laboratório do servidor](../../apps/institution/deploy/messages/README.md). A quarta entrada seleciona a jornada do Numa em vez do ensaio isolado do servidor.

```bash
python3 -B tests/P32Numa/keycloak.py "$work/server/bin/Institution.Server/release/institution.dll"   "$(command -v caddy)" "$KEYCLOAK_ARCHIVE" "$client/bin/Release/net10.0/Urbe.Client.Tests.dll"
```

Dois participantes descartáveis, três processos do cliente Avalonia sem tela. O navegador HTTP mantém os cookies do Keycloak apenas no processo do teste. A prova usa os menus de conexão, Mensagens e saída, verifica envio, resposta e leitura posterior com autoria, recusa de estado duplicado antes da troca de código, revogação nos dois clientes e saída antes da restauração. Não comprova Android instalado, Keystore ou implantação.

## Jornada isolada

Use uma cópia descartável da árvore, .NET 10.0.405, Python 3, OpenSSL 3, Caddy 2.11.9 e os caches normais dos projetos. Linux sem privilégios com 443 de loopback livre e disponível ao usuário, sem mudar o host. O servidor v1 existente usa somente a pasta temporária. O Caddy não abre interface externa nem API administrativa. O certificado local dura até um dia, pertence exclusivamente ao laboratório e é descartado junto com a pasta. Somente os processos da prova o usam.

```bash
set -eu
work=$(mktemp -d)
python3 platform/eco-sync/tools/pack-identity.py "$work/feed"
bash tests/P11Numa/verify-feed.sh "$work"
client=apps/urbe/csharp/tests/Urbe.Client.Tests
opt=(-c Release -p:NumaIdentityPilot=true -p:EcoIdentityPackageProps="$work/IdentityPackage.props" -p:EcoIdentityFeed="$work/feed")
dotnet build "$client" "${opt[@]}" -p:RestoreSources="$work/feed"
dotnet build apps/institution/src/Institution.Server/Institution.Server.csproj -c Release --artifacts-path "$work/server"
python3 tests/P32Numa/native.py "$work/server/bin/Institution.Server/release/institution.dll" \
  "$client/bin/Release/net10.0/Urbe.Client.Tests.dll" "$(command -v caddy)"
```

O condutor não recebe endereços nem credenciais. O condutor inicia um processo de cliente novo por fase. Uma identidade de teste abre uma nota física no editor, escolhe uma linha e envia esse texto explicitamente no menu de Mensagens. Outro participante responde. A segunda abertura recupera o histórico pelo mesmo participante e o servidor confere autores, ordem, conteúdo e quantidade. O emissor OIDC e os registros são sintéticos. O serviço verifica a assinatura, aplica os vínculos e observa a retirada durante a segunda conversa. O servidor de conversas, TLS, descoberta, menu e escrita são reais em laboratório. Não há agente pago, emissão de APK ou operação externa.

## Autoridade opcional do serviço v1

A [DEC-0077](../../docs/governance/responses/DEC-0077.md) atribui o histórico a um serviço único. Esta composição usa o servidor existente e os comandos P32/P33. Não cria uma rota de cadastro, altera o esquema do banco ou ativa uma infraestrutura. Sem `--messages-profile` permanece o modo anterior. O cenário executável acima mostra os campos e o ciclo de vida com dados descartáveis.

1. O operador do serviço identifica uma instância já inicializada, um emissor confiável e uma origem HTTPS exclusiva (443). A API interna permanece em loopback, atrás do terminador TLS que preserva o host. O host nunca substitui autenticação. Não expor a API administrativa. O perfil opcional só aceita tráfego local a montante, sem `--allow-remote`.
2. O operador fornece ao processo `serve --messages-profile /caminho/absoluto/perfil.json` fora da árvore de dados. Os campos são `Origin` (HTTPS canônico com barra final), `Instance`, `Issuer`, `Client`, `Audience` (recurso exclusivo da instância), `SyncAudience` (distinta), `KeyId` e `PublicKey` (PEM de chave pública RSA). Uma rotação do perfil requer reiniciar o processo com o perfil revisado. Não confiar em endereços ou chaves indicados pelo JWT.
3. A autoridade de concessões mantém `perfil.json.grants` em diretório privado, separado de restaurações. O servidor deve ter apenas leitura. `Profile` é o SHA-256 hexadecimal minúsculo dos bytes do perfil. `Grants` lista `Subject`, `Participant`, `Session` e `TokenId`, vinculando um único humano ativo sem administração ao sujeito e aos identificadores assinados `sid` e `jti`. Permitir mais de um aparelho somente com registros explícitos e consistentes. Não incluir bearers. O operador deve garantir caminhos reais sem redirecionamentos e impedir restauração de registros antigos.
4. Cada renovação exige admissão explícita do novo identificador. Revogar retirando os registros pertinentes por substituição atômica. Um registro vazio, indisponível ou inconsistente fecha o acesso federado. O servidor relê a concessão em cada operação e dentro da transação de envio, inclusive para repetir um recibo. A retirada não desfaz uma operação já admitida nesse ponto. Não há emissor ou replicação de revogações configurado em produção.
5. O host nativo pode fornecer `NumaMessagesRegistration.FromAuthority` com o mesmo perfil público. A fonte de `NumaMessagesCredential` deve obter o sujeito verificado da sessão efetiva e acesso dedicado do emissor. A filtragem local só impede envio inadequado. O serviço valida assinatura RS256, tipo `at+jwt`, emissor, audiência única, cliente, sujeito, sessão, validade e concessão. O identificador do participante vem do serviço. O recurso expõe somente identificação pessoal, catálogo restrito e os três comandos de conversa. O envio requer uma conversa existente e chave de idempotência. Não inclui poder de convidar, anexar referências, controlar execução ou ler arquivos.

**Modo de ensaio com arquivo estático.** Confirmar instância, origem, audiência exclusiva, registro do cliente e fonte administrativa que vincula, renova e revoga em conjunto com o emissor da Conta Abi. Não usar o arquivo de ensaio, dados da antiga implantação ou a credencial de Sync. Não habilitar se a autoridade não puder garantir a atualização e impedir regressão do registro.

## Pedido persistente e entrega editável · S2 P31/P33

Usar o mesmo preparo do emissor e do cliente acima. O quinto argumento seleciona o ensaio de entrega. O processo de testes usa o worker da aplicação com `ScriptedModel` e sem provedor externo.

```bash
dotnet build apps/institution/tests/Institution.Tests -c Release --artifacts-path "$work/worker"
python3 -B tests/P32Numa/keycloak.py "$work/server/bin/Institution.Server/release/institution.dll" \
  "$(command -v caddy)" "$KEYCLOAK_ARCHIVE" "$client/bin/Release/net10.0/Urbe.Client.Tests.dll" \
  "$work/worker/bin/Institution.Tests/release/Institution.Tests.dll"
```

O Caddy local descarta a confirmação depois do envio e da repetição com a mesma chave. O processo sai e só então o worker lê o pedido persistido. A reabertura recupera o histórico, sem reenviar a nota. O ensaio exige uma única execução, uma resposta e um artefato. Em processos separados, o cliente recusa, perde a autorização após a prévia e, com acesso renovado, aceita, verifica a origem e edita a cópia no cofre local. Nenhuma sessão recebe permissão de sincronizar essa cópia.

O serviço isolado aceita `--messages-deliveries` somente como opção explícita. O proxy de operação continua sem essas duas consultas. Para habilitá-las, revisar em conjunto:

- Limitar a exposição aos POST de `executions.list` e `artifacts.read` na mesma rota protegida. Somente quem pediu, ainda participante da conversa na organização do agente, pode consultar. Exigir concessão direta e vigente para cada leitura na organização exata, inclusive a cadeia de delegação. Uma concessão que pede aprovação não habilita a consulta.
- Revisar trabalhador, isolamento, modelo, orçamento e ferramentas do agente antes de qualquer execução real. Manter separado o acesso de participante. A sessão nativa não administra agentes, execuções ou ferramentas.
- O host precisa fornecer `NumaMessagesProfile.MayCopyToNotes` por uma autoridade confiável que revalide o destinatário, agente, organização, conversa, revisão e destino local. Nunca inferir essa permissão de uma leitura, do login ou de uma mensagem. A edição atual não seleciona esse perfil. Para recuar, retirar a concessão e o perfil, remover as duas consultas do proxy e iniciar o serviço sem a opção. Preservar os recibos e notas já criados.

## Autorização local de uma revisão

No host confiável do Numa, vincular `NumaMessagesProfile.MayCopyToNotes` a `new NumaNoteCopyGrant(entregaAutorizada, validade, revogacao).AllowsAsync`. A autorização independente deve conter o destinatário, pedido, artefato, versão, digest e cofre exatos. Nunca construir a autorização a partir do próprio retorno. Sem essa decisão do host, deixar a propriedade vazia. O aceite local continua obrigatório.

Após a compilação com identidade, conferir a revogação na autorização do host.

```bash
dotnet "$client/bin/Release/net10.0/Urbe.Client.Tests.dll" -class Urbe.Client.Tests.NoteCopyGrantTests
```

O [procedimento do worker](../../apps/institution/deploy/messages/README.md) exige decisão separada da ativação de conversas.

### Borda e verificação local de sessão

Para a topologia com IPs distintos, usar o arquivo oficial do Keycloak acima, o executável Linux x64 ou a DLL do servidor, Caddy 2.11.9 e os pré-requisitos de laboratório. Executar em ambiente Linux descartável sem privilégios e com o 443 disponível nos três endereços de teste. Não mudar o host para isso.

```sh
python3 -B tests/P32Numa/keycloak.py "$SERVER" "$CADDY" "$KEYCLOAK_ARCHIVE" --session-edge
```

Somente no laboratório, substituir o nome por `conta.invalid` e a porta interna pela porta descartável do IdP. Os IPs 127.0.0.2 e 127.0.0.3 representam as duas interfaces anteriores, sem expor listener fora de loopback. O ensaio começa sem 127.0.0.1:443, recarrega a configuração sem API administrativa, exige desafio local e verifica SSO, audiência, admissão, perda e volta da consulta, logout e restauração. Não usa worker, aparelho, produção ou conta real.
