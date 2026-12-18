# P32 · sessão e conversas do Numa

O projeto ativa `NumaMessagesLab` no cliente compartilhado. A versão normal continua sem o perfil. Em **Explorer → Mais opções → Mensagens**, o Numa consulta as conversas da conta. Selecione uma para ler, atualizar pelo cursor e enviar texto. A lista não exige pasta, ID de conversa, host ou credencial digitados. Cada conversa tem seu próprio rascunho em memória. Uma confirmação incerta conserva a chave e o texto para repetir naquela sessão. O recibo confirma gravação.

## Execução isolada

Use Linux com SDK .NET 10, Python 3 e o executável local do serviço compilado conforme HO-20261217-eco-s1-p30-http-proof. SERVER é o caminho absoluto desse binário. O script de build extrai o projeto original Ecosystem.Identity.Client de e2e3d862 fora do checkout. Se o objeto não estiver local, obtenha a branch codex/s1-p11-hub-return-1218 pelo Git autorizado. Nenhum arquivo do Hub é compilado.

```sh
out=$(mktemp -d)
bash tests/P32Numa/build-lab.sh "$out" -p:RestoreLockedMode=true
dll="$out/bin/P32Numa/release/P32Numa.dll"
python3 -O tests/P32Numa/session.py "$dll" "$SERVER"
# Com display local, use a janela interativa em vez do controle headless
python3 -O tests/P32Numa/session.py "$dll" "$SERVER" --window
```

A fixture cria um banco e contas sintéticas em loopback. Dados de sessão passam ao processo de laboratório em memória por stdin, jamais na linha de comando. Não usar dados reais. O endpoint de renovação é simulado por HttpMessageHandler e retorna uma credencial local do servidor descartável. A leitura, seleção, escrita e conferência do outro participante usam HTTP real. A prova anterior de perda de confirmação e reenvio permanece reproduzível no checkpoint 84a70229.

## Consumidor independente do pacote interno (prova não operacional)

Preserve o procedimento padrão acima para comparação. Para provar o consumo do pacote, gere o mesmo artefato da plataforma aprovado no #1170 com `platform/eco-sync/tools/pack-identity.py` e o SDK indicado pelo candidato exato, sem publicar feed. Forneça `EcoIdentityPackageProps` como arquivo de entrada transitório de verificação da plataforma (fora do Numa e sem importar ou compilar o Hub); use os hashes e a versão exata de lá, nunca copie o mecanismo de verificação para os fontes do Numa.

Em pasta privada, use o mesmo cache NuGet novo nas duas etapas:
1. Restaure o grafo comum de P32Numa com o modo de pacote desligado nas fontes normais, para preparar apenas as dependências já existentes.
2. Restaure o P32Numa com `-p:EcoIdentityPackageProof=true -p:EcoIdentityPackageProps="$platform_props" -p:EcoIdentityFeed="$work/feed"`, usando somente o feed local do pacote e o cache da etapa anterior. Use diretório de artefatos e arquivo de lock separados para o segundo grafo. Compile com `--no-restore` e as mesmas propriedades; rode `session.py` conforme acima, com serviço descartável. Na evidência, confira `project.assets.json`: Ecosystem.Identity.Client deve ser `package` 0.1.0 e não `project`. O adaptador compilado continua sendo NumaAccount, com sessão própria, não a do Hub.

Essa prova não autoriza origem remota, login real, concessões P25/P32, publicação ou assinatura.

## Fronteiras

- O host de confiança fornece o vínculo de origem, emissor, cliente, audiência, sujeito, instância e principal. Deve usar uma sessão dedicada, validar a credencial e o vínculo antes de liberá-la, e descartar o inbox antes de logout ou troca de conta. A sessão é renovada via AccountSession. O host de laboratório simula a verificação de emissor e audiência. Não há conversão de credenciais nem validação criptográfica do token Eco nesta prova.
- O Numa confere compatibilidade v1 por OpenAPI sem bearer e pelo catálogo autenticado, em caminhos fixos da origem fornecida. Ignora referências externas e não segue redirecionamentos. Confere instância e principal por whoami antes de usar a mesma credencial nas operações. Os nomes são apenas de apresentação. O serviço decide acesso e autoria.
- Isto descobre capacidades em origem confiável. Faltam a fonte aprovada da origem, o vínculo oficial de identidade e a aceitação do token próprio de Mensagens pelo serviço. A descoberta OIDC do emissor não resolve esse endereço. Fechar a sessão cancela operações pendentes no cliente, sem desfazer efeitos já aceitos no servidor.
- O controle headless simula dois usuários com o mesmo nome, troca de principal na renovação e incompatibilidades de perfil. Verifica seleção na MainView em 360 × 640, autoria pelo ID e fechamento da conversa no descarte da sessão. Ficam pendentes Android instalado, estado de entrega entre duas superfícies e pedido de trabalho autorizado.

## Vínculo nativo e escopo de participante

O host privado compila `apps/urbe/csharp/adapters/NumaAccount.cs` junto de Identity.Client. Para cada login do Numa, cria um NumaAccount com a AccountSession do próprio aplicativo. Ao receber do provisionamento confiável a origem HTTPS, a instância, o vínculo de principal e o perfil de emissor, cliente, sujeito e audiência, chama Connect com o verificador do host. O verificador precisa validar a credencial antes de devolver o vínculo. Não obtenha esses valores da UI, do catálogo ou de um token apenas decodificado. Na saída use SignOutAsync e ao perder o login descarte o NumaAccount. A troca invalida o escopo anterior, inclusive durante outra conexão. A tela nativa consulta a sessão corrente ao abrir o menu. Não há dependência do processo do Hub.

Na base atual, só o projeto de composição de teste compila esse adaptador. Não há perfil de origem e verificador aprovados para ativá-lo no Android. A fixture de loopback injeta sua caixa separada e não é aceita como perfil nativo. A lista e a conversa mostram os nomes informados por conversations.list no momento da consulta. Esses nomes não concedem acesso e podem coincidir. A conta administrativa é recusada porque o serviço v1 inclui todas as conversas para owner. A checagem pontual de whoami não substitui autorização por participação no servidor.

Controles independentes sem repetir a interação de painel, após o build acima:

```sh
dotnet "$dll" --scope
python3 -O tests/P32Numa/session.py "$dll" "$SERVER" --membership
```

O primeiro verifica publicação concorrente, recusa de HTTP, cancelamento e saída sem rede com AccountSession e armazenamento em memória. O segundo usa o servidor HTTP local descartável para conferir participantes e recusa do owner. Nenhum deles verifica login no aparelho.

## Retomada privada no cliente nativo

Na segunda etapa acima, valide a cópia privada de IdentityPackage.props antes de iniciar o MSBuild. O SHA-256 de #1170 em 69ae8c45 é `9a72b316e998584e0f96a8ad938c738b2182a26ef87e6eb7bc1a38b012c5f1a7`. Use os mesmos argumentos no restore e no build Release, com o diretório de artefatos separado e `-p:NuGetLockFilePath=packages.proof.lock.json`. Acrescente `-p:NumaMessagesLab=true -p:NumaIdentityPilot=true` a ambos. Execute `dotnet "$dll" --native-resume`. A montagem Urbe.Client compila NumaAccount uma única vez e importa o pacote local. O perfil padrão exclui ambos.

O host nativo deve fornecer AccountSession exclusiva do Numa, com cofre próprio e cliente registrado para o emissor e o retorno autorizado. Para compilar somente a conta, use o projeto Urbe.Client com o pacote verificado, `NumaIdentityPilot=true` e `NumaMessagesLab=false`. Criar NumaAccount com credencial armazenada ainda não comprova uma renovação. Chame `await owner.ResumeAsync(ct)` para obter ou renovar o acesso da conta. Um resultado positivo não concede acesso a serviços. Somente com o perfil de Mensagens habilitado, o vínculo provisionado e o verificador confiável, chame `owner.ResumeMessagesAsync(vinculo, verificar, ct)`. A ausência dessa autorização não encerra a conta. O Sync precisa de vínculo e permissão próprios. A MainView consulta a sessão corrente somente após a verificação. Ao trocar a conta, descarte o proprietário antigo. Ao sair, use SignOutAsync. Nunca derive o vínculo de campos da tela.

A prova usa credenciais sintéticas em memória e não envia mensagens. Faltam configuração aprovada de cliente, domínio e callback verificados, armazenamento nativo protegido, origem de Mensagens e verificação das permissões do destinatário. O ensaio não habilita login, concessões ou sincronização na distribuição.

## Armazenamento Android do perfil privado

O host Android Release com `NumaIdentityPilot=true` fora do canal beta pode fornecer `new AndroidRefreshStore(context, issuer, clientId)` à única AccountSession do Numa. Use somente o emissor e o identificador de cliente já verificados pelo host. Não há configuração ou login automático. O arquivo fica em NoBackupFilesDir, separado das notas. A chave AndroidKeyStore e os dados autenticados são específicos do pacote, emissor e cliente. Falhas de leitura exigem recuperação explícita ou saída com Save(null), sem substituição silenciosa de chave.

No build privado da prova acima execute `dotnet "$dll" --refresh-store`. O teste do arquivo usa AES-GCM com chaves efêmeras em memória. A validação no Android ainda requer rotação e reabertura após morte do processo, perda da chave e saída no Keystore do dispositivo.
