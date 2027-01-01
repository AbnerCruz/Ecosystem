# Mai | Edição Conta Abi e consulta contextual

## Estado

Preparação inativa no produto `institution`. A propriedade MSBuild `MaiEdition=Account` seleciona `com.abicruz.mai`, o título Mai e o prefixo de versões `institution-account-v`. A propriedade não registra pacote nem canal. Sem a seleção, o cliente mantém `invalid.local.mai.preview`. A instalação é distinta do beta histórico e não migra dados.

DeviceAccount mantém LinkEnabled falso e Reviewed nulo. Nenhum perfil, certificado, impressão digital, chave, rota ou cadastro de produção foi definido. O pacote e o prefixo propostos dependem de confirmação de titularidade e disponibilidade. Uma futura ativação depende de aprovação separada da identidade, vínculo do aplicativo, emissor, cliente, retorno, instância e audiência. Esta preparação não muda os mecanismos de assinatura ou de distribuição.

## Gerar uma proposta de instalação

O utilitário `tools/mai_profile.py` lê uma projeção pública por entrada padrão.
Usar somente o campo `installation`, com `Package` igual a `com.abicruz.mai`,
`CertificateSha256` em hexadecimal maiúsculo do certificado exclusivo e
`Instance` da instância real de Mensagens, e o campo `assetlinks` com os
vínculos Android atuais do AbiHub e do Numa. Não fornecer chaves ou credenciais.
O operador precisa verificar a titularidade, a recuperação da chave e a origem
dos dados antes da análise. O utilitário compara valores e não concede acesso.

```sh
python3 -ISB tools/mai_profile.py profile < "$public_input" > "$work/Account.review.json"
python3 -ISB tools/mai_profile.py source < "$work/Account.review.json" > "$work/DeviceAccount.cs"
```

Usar uma pasta temporária vazia. A primeira saída contém um cliente PKCE
desativado e a proposta de acrescentar apenas o App Link da Mai. A segunda é
uma cópia para revisão do host Android. Seleciona o perfil apenas na edição
Account e preserva a prévia sem conta. A proposta de Mensagens mantém
consulta de gestão, resposta final e inferência opcionais desligadas.

Para propor a ação **Perguntar à IA** em uma sala autorizada, use
`python3 -ISB tools/mai_profile.py source --mai-replies < "$work/Account.review.json" > "$work/DeviceAccount.replies.cs"`.
O arquivo de perfil permanece idêntico. A variante altera apenas o argumento
`MaiReplies` no bloco Android da edição Conta. A revisão deve fixar o SHA-256
da fonte exata escolhida em `native_sha256`. Trocar de variante invalida essa
conferência. A escolha mantém a autenticação, as concessões e a oferta de
Mensagens sob os controles existentes. O gerador não inicia o motor local.

A admissão compara o hash da fonte revisada com o registro independente e
confere o bloco de instalação contra o perfil. Rejeita qualquer alteração
fora desse bloco em relação à fonte de referência. Ao alterar o host,
revisar a referência antes de tentar uma nova emissão. As saídas ficam fora
do checkout. O gerador não habilita o cliente, não atualiza o domínio,
não registra oferta de empacotamento e não emite APK.

## Fronteira do cliente

O contrato abaixo é interno ao aplicativo. Não especifica HTTP, URL, formato de token nem representação de rede. A sessão de leitura é definida em `src/Mai.Context/ConversationWork.cs` e consumida por `src/Mai.Client/ContextConsultation.cs`. O host Android aceita apenas ContextAuthority no perfil da instalação. A conversa continua como entrada, com Organização nos dados da conversa quando houver sessão compatível.

1. **Vínculo.** Após a identificação em Mensagens, ManagementFactory chama ContextAuthority.Bind. O host verificado poderá fornecer uma política de gestão com origem HTTPS, cliente e audiência próprios da consulta e uma sessão de leitura previamente autorizada. A audiência deve diferir da de Mensagens. Open recebe somente ContextPerson e o cancelamento da sessão, sem token, transporte, comando ou grant de Mensagens. Open não deve iniciar autenticação ou tráfego em segundo plano. Neste estágio só se admite a mesma instância verificada, mesmo emissor, sujeito e participante. Correspondência entre instâncias distintas continua pendente.
2. **Consulta.** Supports verifica a disponibilidade local e não concede acesso. IContextSession.ReadAsync recebe apenas a conversa e o cancelamento. A autoridade da Mai deve revalidar a credencial própria, emissor, sujeito, sessão, instância, participante humano e vínculo ativo com a conversa e a organização, incluindo ancestrais ativos. Deve exigir as concessões diretas vigentes organizations.get, missions.read e agents.read no escopo correto. Deve recusar aprovações pendentes e limites que não possa aplicar. O cliente não envia uma organização para selecionar o escopo.
3. **Resposta.** Uma consulta autorizada deve produzir uma visão coerente em um único instante. ConversationWork contém Viewer, Room, OrganizationId, Name, Complete, Members e Missions. Cada integrante visível tem ID, nome e papel de exibição. Cada missão tem ID, título, estado, responsável visível ou indicação de ocultação e IDs das dependências diretas. Nenhum dado de outro escopo. O servidor deve garantir a coerência do grafo, recusar ciclos e evitar truncamento. A consulta não pode ser construída juntando respostas administrativas no celular.
4. **Projeção.** O cliente confere conta, política e conversa, exige conjunto completo, até 100 integrantes visíveis incluindo o próprio participante, IDs únicos, responsáveis visíveis e dependências resolvidas. Recusa missão pronta com dependência pendente. Não calcula autorização com base em nomes ou papéis. Exibe o estado informado, sem interpretar conclusão como prova de execução ou aceite. OrgView fica sem Controls, atividade, planos e execuções. Não restaura rascunhos de edição sobre a consulta. Não há comandos, custos, concessões, ferramentas, perfis de configuração ou acesso administrativo.
5. **Perda de acesso.** O host deverá cancelar Ended quando a sessão de gestão perder validade. A consulta observa também o encerramento de Mensagens e o cancelamento da navegação. Revogação fecha a projeção da tela. Falha de consulta descarta o resultado e permite voltar à conversa. O chat continua sob suas próprias regras. Não há cache de respostas de gestão em disco. O atalho local preexistente guarda só o destino e exige nova leitura.

## Leitura do domínio no servidor

A preparação autorizada em 29/12/2026 (Sentinel_75938c2db5d08191a232ca8490a1af00) cobre a identidade proposta e esta consulta inativa. `src/Institution.Server/ContextQuery.cs` não registra rotas, comandos ou ferramentas. O servidor e o cliente compilam a mesma projeção interna de `src/Mai.Context/ConversationWork.cs`. A consulta do servidor implementa diretamente `IContextSession`. A verificação local compila a fonte da consulta no processo de teste e a entrega à mesma fábrica do cliente, sem outro adaptador de sessão. Em instalações separadas, cada lado compila sua própria cópia interna do contrato. Não há dependência do cliente Android em SQLite, no servidor ou no worker.

Sem perfil e autoridade de gestão, `Open` devolve nulo. O futuro adaptador confiável do servidor deverá verificar a credencial específica e consultar a política independente e vigente a cada chamada de `IContextProof.Revalidate`. Ele responderá pelo emissor, sujeito, sessão, vencimento e revisão do vínculo daquela pessoa. Nenhum deles pode vir de parâmetros da consulta. A única entrada de negócio é a conversa.

A leitura resolve o escopo pelo vínculo da conversa no SQLite, exige participante humano ativo sem administração, associação vigente e as três concessões diretas da organização, sem aprovação ou limites pendentes. Os integrantes e o grafo inteiro vêm de uma única transação de leitura. Um responsável invisível perde também o ID. Dependências incompletas ou cíclicas invalidam a resposta. Antes de devolvê-la, a consulta confere novamente a sessão e reabre a leitura das autorizações para observar retiradas. O resultado não contém controles de mudança, instruções, orçamento, evidências ou credenciais.

## Adaptador HTTP inativo

A convenção do servidor em `Institution.Server/Program.cs` usa POST JSON para consulta de comandos e envelope de resposta `data`. O adaptador de gestão reaproveita essa convenção sem selecionar comando administrativo. Nenhum caminho foi reservado ou registrado. O formato local candidato em `src/Mai.Context/ContextHttp.cs` recebe somente `conversation_id`. A resposta leva a projeção validada em `data` com nomes em snake_case. Até 2 KiB de entrada com comprimento conhecido e 4 MiB de saída, sem truncar, sem cache e sem campos adicionais. A consulta não envia identidade ou concessão no corpo.

O ponto de entrada do cliente é `ContextHttpSession.Prepare`. Ele devolve a fábrica já prevista por `Installation.Consultation`. O host revisado é responsável por manter e descartar o `DirectManagementChannel` de uma única sessão. Sem autorização vigente, o canal não transmite a consulta. Usa HTTPS com a validação normal da plataforma, sem proxy, cookies, redirecionamento ou credenciais do sistema. A aquisição da sessão continua fora desse código.

No servidor, `ContextHttpHandler.Prepare` só produz um delegado com perfil, política de domínio e resolvedor de autoridade próprios. Ele não registra rota em `Program.cs`. O resolvedor deverá validar a autorização da requisição na audiência exclusiva da gestão e obter `IContextProof` de uma fonte vigente e independente. Nenhuma autenticação de Mensagens ou administração serve de substituta. A consulta verifica novamente a mesma sessão, pessoa, instância, revisão e concessões antes de liberar o resultado. Ausência de sessão gera HTTP 401, retirada da concessão gera 403 e indisponibilidade impede devolver dados. A chamada não busca outra conta nem tenta outra rota.

### Valores ainda não admitidos

| Entrada obrigatória | Fonte necessária |
|---|---|
| `ContextHttpProfile.Policy` e `Target` | Origem HTTPS canônica, cliente de gestão, audiência distinta e URL completa de leitura na mesma origem, sem query ou fragmento. Somente configuração revisada. |
| `Issuer` e `Instance` | Emissor verificado da Conta Abi e ID da mesma instância da Mai que mantém a conversa. A identidade da instância é confrontada com o domínio. |
| `ContextProfile.MessagesClient` e `MessagesAudience` | Os valores da instalação de Mensagens, exclusivamente para verificar a separação. Os identificadores de `MaiProfile` não preenchem a gestão. |
| `IManagementAccess` e resolvedor de `IContextProof` | Mecanismo aprovado de sessão, validação e retirada. Vínculo sujeito-participante, revisão, validade e cancelamento independentes. A instalação de gestão deve ser desativada ao perder o vínculo. |

O perfil executável é validado em `ContextHttpProfile.Valid`, nas duas fábricas e em `ContextQuery.Open`. A ausência de perfil mantém a função desligada. Ainda falta aprovar a representação em rede e a forma de vincular a sessão. DEC-0077 e ECO-X01/06 não atribuem esses valores. Conservar `LinkEnabled=false`, `Reviewed=null`, o perfil de consulta ausente e o servidor sem rota até decisão e verificação reais.

## Conferência sem emissão

No diretório do produto, usar o feed de identidade já verificado e uma saída temporária privada. Conservar a conferência de SHA-256 de ambos os insumos em `tools/check-mai.sh` antes de importar o arquivo MSBuild. Com o cache local disponível, a partir da restauração portátil daquele script, executar somente os cenários relevantes.

~~~sh
dotnet exec --additionalprobingpath "$NUGET_PACKAGES" "$out/build/bin/Mai.Tests/debug/Mai.Tests.dll" --context-read
dotnet exec --additionalprobingpath "$NUGET_PACKAGES" "$out/build/bin/Mai.Tests/debug/Mai.Tests.dll" --context-domain
dotnet exec --additionalprobingpath "$NUGET_PACKAGES" "$out/build/bin/Mai.Tests/debug/Mai.Tests.dll" --context-http
~~~

O primeiro cenário verifica o contrato de projeção. O segundo usa a implementação da consulta, o SQLite do produto e os comandos de gestão com dados sintéticos. A autoridade é sintética. A sessão é a implementação do servidor, exercitada no mesmo processo, sem transporte de rede. O terceiro faz a requisição do cliente atravessar um canal em memória até o delegado ASP.NET, o domínio e a projeção de volta. Só a autoridade e a conexão são substituídas. Também cobre a parada do canal direto antes de transmitir quando falta autorização. Nenhum cenário abre porta ou comprova TLS em rede, autenticação em produção, publicação ou continuidade de execução MAI-E02.

Com o workload Android disponível, incluir as mesmas propriedades verificadas do modo Android de `tools/check-mai.sh`, selecionar `-p:MaiEdition=Account` e limitar a compilação a `-t:Compile`. Referências do repositório incluem ADR-0052, DEC-0077, docs/eco/15-Mai.md e docs/eco/17-Contratos.md.

## Compilação e fronteira de emissão

O CI usa o SDK 10.0.405 e o pacote interno verificado. A opção `--ci` de
`tools/check-mai.sh` cria um cache vazio, reserva `Ecosystem.*` ao feed local
e restaura as demais dependências pelo lock. O cenário portátil inicia um host
novo e retoma a missão. No Android Account o limite do CI é `Compile`. O APK
beta do projeto histórico não é entrada, prova nem saída dessa etapa.

O alvo `ValidateUnsignedMaiInputs` confere a forma da edição Release ARM64,
com nome estável, código Android e tag explícitos em `MaiAccountVersionName`,
`MaiAccountVersionCode` e `MaiAccountTag`. Não deduz esses valores de
`VERSION`, do preview ou de outra aplicação. `PackageUnsignedMaiAccount`
está bloqueado incondicionalmente em `_AdmitMaiIssuance` (MAI006).
Não há opção de ambiente para ativá-lo. A sequência de compilação e dex
precede a cópia do pacote, sem chamar o alvo de assinatura.

Uma futura mudança revisada terá de ligar a admissão à intenção oficial,
ao commit integrado e perfil aprovados, ao certificado exclusivo verificado
e ao predecessor publicado. Exigir código crescente, versão e tag únicas,
uma única ABI e prova do manifesto e digest do arquivo sem assinatura.
O término bem-sucedido do empacotamento deve acionar a validação diretamente.
O registro durável deve vincular intenção, origem, versão, código, execução,
tentativa, ID e SHA-256 do artefato. Uma entrega repetida consulta o recibo.
Divergência, versão publicada ou tentativa iniciada sem recibo interrompem
nova assinatura até reconciliação. Cada nova emissão exige novo ticket e
destinatário. Agendamento serve apenas para recuperação. A assinatura isolada
e a aprovação do titular sobre os bytes finais continuam separadas.
Não há gatilho, cadastro, versão oficial ou credencial de emissão nesta etapa.

## Resposta de texto da Mai com intenção explícita

Proposta inativa para uma sala direta da edição Conta Abi. O domínio, a fila, o registro de comandos e o histórico continuam na Instituição (ADR-0052). O transporte só leva a intenção ao comando existente por `RequestReplyV1`. O texto comum continua em `messages.send`. A edição de prévia mantém o perfil ausente. Esta implementação conserva a desativação da emissão e do App Link. As decisões sobre a operação, cadastro e perfis permanecem separadas.

### Entrada no aplicativo

O perfil de instalação revisado pode selecionar `MaiReplies`, falso por padrão. A sessão autenticada verifica o vínculo em `whoami`, inclusive após renovar o token. A ação **Perguntar à IA** só aparece ao listar uma conversa com oferta compatível e leitura de execuções. **Só enviar** deixa o texto no histórico sem solicitar inferência nessa sala. O nome completo permanece disponível ao leitor de tela. O botão usa o estilo v2 local da Mai, com altura mínima 48, cor de ação sobre superfície de destaque e corte de texto longo na largura disponível.

A oferta é uma dica de interface, sem poder de acesso. A sessão termina com a conta. O cliente grava o alvo e a chave do envio no diário privado antes de transmitir. Uma perda de confirmação pode ser reconciliada com a mesma chave e o mesmo alvo. Uma mudança de política impede transformar o envio anterior em pedido para outro modelo. Retirar o perfil ou a oferta oculta a ação. Uma revogação no servidor bloqueia o próximo comando mesmo antes de uma nova leitura da lista.

### Contrato interno candidato v1

| Elemento | Regra |
|---|---|
| Origem | Somente `https://conta.abicruz.com.br`, emissor do realm `eco`, cliente `eco-mai-mensagens`, audiência única `abi-mensagens-mai-v1`, humano ativo vinculado à instância. |
| GET autenticado em `/api/v1/catalog` | Mantém `data` e pode acrescentar `mai_reply` com `version=1`, `conversation_id`, `agent_id`, `name`, `revision` e `policy`. O resumo de política serve para comparação. O catálogo não escolhe URL, credencial ou provedor no dispositivo. |
| POST em `/api/v1/commands/mai.reply` | Corpo JSON de até 524288 bytes, sem compressão, parâmetros, campos extras ou duplicados. Campos exatos `conversation_id`, `agent_id`, `revision`, `policy` e `body` de até 100000 caracteres. Uma chave `Idempotency-Key` igual ao GUID da intenção em formato N minúsculo. |
| Sucesso | HTTP 200 com o recibo em `data` incluindo mensagem, conversa, sequência, execução, agente e revisão. Só confirma a admissão. A resposta é lida no histórico. O estado de processamento vem de `executions.list`. |
| Recusa | 400 para dados inválidos, 401 para sessão inválida, 403 para ausência de autorização, 404 sem o modo selecionado, 409 em conflito. Em perda da resposta, não reenviar automaticamente. |

### Limites de instalação

Apenas no host isolado de [Mensagens](deploy/messages/README.md), com política e sessões independentes, socket Unix existente, `--messages-deliveries` e `--mai-replies` seguido do SHA-256 previamente admitido de `<perfil>.mai-worker`. O arquivo usa os campos de `MessageWorkerProfile` e tem seu próprio vínculo com o perfil de autoridade e a revisão do participante. A opção é incompatível com `--messages-worker`. Não substituir um worker operacional por outro nem ocupar uma sala já usada por outra política.

Exige sala direta criada anteriormente por `OpenParticipantRoomV1`, com recibo verificável e participação ativa, dois integrantes, concessões diretas e limite rígido em tokens. O serviço não cria esses vínculos nem deriva identidade do nome. Uma instância sem essa preparação permanece fechada. O provedor precisa ser um serviço de inferência existente e comprovadamente local, sem encaminhamento a terceiros ou cobrança. A declaração `declared_free` sozinha é insuficiente. O adaptador só admite um socket Unix local ou o endpoint de loopback já aprovado. Não há segredo, proxy, redirecionamento ou ferramentas. As tarifas de entrada e saída devem estar ausentes ou ser um zero decimal explícito. O adaptador HTTP direto exige o modelo correto e `usage.cost` numérico em zero decimal explícito. Recusa campo ausente, repetido, texto, valor negativo ou arredondado a zero. Custo positivo, custo não verificável ou HTTP 402 suspendem novos pedidos e chamadas pendentes da Mai para o provedor, inclusive após reinício. O histórico distingue custo informado de bloqueio sem valor conhecido. Conciliar o incidente e revisar a origem e uma nova configuração de provedor antes de retomar, sem apagar registros. Nenhuma porta adicional deve ser aberta.

O host isolado ignora os endpoints externos de configuração do Kestrel e escuta apenas o socket de Mensagens. A consulta de saída à Conta Abi pela porta 443 permanece autorizada. No adaptador direto, o HTTP 402 basta para suspender o provedor antes de ler o corpo. Depois dos cabeçalhos, há até cinco segundos para receber o corpo UTF-8 sem compressão, com limite de 64 KiB no socket Unix e 640 KiB no loopback. Corpos de erro não vazios e leituras incompletas impedem verificar o custo.

Entre as recusas HTTP pelo socket Unix, só o 429 vazio com `Retry-After: 5` permite nova tentativa automática. O motor envia essa recusa quando a fila enche, antes da inferência. O loopback mantém a espera para 429 e 503 vazios.

[Exemplo de borda](deploy/messages/mai-replies.caddy.example) para análise junto com as seis rotas de Mensagens. Manter fora da configuração ativa até confirmar instância, política, revogação, perfil de Conta Abi e recursos. Em retirada, suspender a política, remover o bloco extra e reverter apenas as opções desta implantação. Preservar o diário, os recibos, a fila e o histórico. Uma chamada em curso pode terminar após a retirada. Conciliar o resultado antes de reativar.

### Inferência pelo socket Unix no Linux

A opção de transporte fica dentro de `<perfil>.mai-worker`. O hash do arquivo e a revisão autorizam o caminho e o modelo. Instalar somente se já houver serviço de inferência local revisado, isolado de provedores externos e sem cobrança. O produto não inicia um servidor de modelos, não baixa pesos e não altera a rede.

- Preencher `UnixSocket` com o caminho absoluto e canônico do socket privado, por exemplo `/run/abi-mai-model/mai-inference.sock`. O nome final é fixo. Configurar `MaxOutputTokens` de 1 a 256 para este transporte. O motor local Qwen3-0.6B-Q8_0 usa contexto de 2048 tokens e rejeita a entrada quando ela ultrapassa o espaço restante. Para novos pedidos desse modelo via socket Unix, a Mai verifica até 6000 unidades UTF-16 e até 24576 bytes no JSON completo já codificado. Rejeita conteúdo vazio, caracteres nulos e marcadores internos antes de criar a mensagem ou reservar tokens. O limite de contexto ainda depende do tokenizador do motor. A conferência não interrompe a consulta de recibos anteriores nem afeta o envio de texto comum. O caminho tem até 107 bytes em UTF-8, sem links simbólicos. Usar diretório de serviço sem escrita de grupo ou acesso de terceiros, como 0750, e socket 0600 ou 0660 com grupo restrito. Proteger também os ancestrais contra substituição.
- A configuração `base_url` do provedor e `BaseUrl` do perfil devem apontar para `http://127.0.0.1:0/v1`. Fixar o mesmo identificador de modelo em `Model` e no cadastro efetivo do agente. O endereço com porta zero é um marcador para o contrato HTTP. A única conexão deste adaptador usa `AF_UNIX`. A requisição é sempre `POST /v1/chat/completions`. O retorno precisa trazer o identificador exato do modelo, texto final e consumo compatível.
- Uma troca de transporte altera o vínculo de execução e invalida a oferta anterior. No modo Unix uma falha de conexão não tenta TCP. Sem `UnixSocket`, permanece o comportamento anterior para perfis de loopback. O marcador de porta zero é recusado nesse modo. A presença do arquivo não prova que o processo esteja saudável ou realmente sem custo.

### Verificação

Os cenários portáteis `--mai-reply-http`, `--mai-reply-ui` e `--mai-reply-cost` usam identidade e modelo sintéticos, com SQLite e execução do worker. O primeiro cobre o limite de conta, revogação, perda do recibo, reenvio pela mesma chave e recusa de parâmetros do servidor no corpo. O segundo percorre a interface em 360 dp. O terceiro verifica recusa de tarifas contraditórias e suspensão persistente. Os testes não instalam um modelo nem validam a capacidade da VPS.

O cenário `--mai-unix-policy` de `tools/check-mai.sh portable` cria um socket Unix privado e temporário no Linux. Usa respostas roteirizadas para conferir o transporte, os vínculos, a cobrança e a entrega. Não instala nem qualifica um modelo. O serviço de teste não escuta TCP. Requer permissão local para `AF_UNIX`.

O cenário manual `--mai-reply-unix /caminho/privado/mai-inference.sock` usa conta e mensagem sintéticas. Requer um serviço local de laboratório previamente revisado, sem cobrança, com identificador `Qwen3-0.6B-Q8_0`. Confere a entrega pelo adaptador do produto e imprime o texto recebido. Verificar também os registros do processo de inferência e a integridade dos pesos. Uma resposta compatível com o protocolo por si só não comprova inferência. Não apontar o teste para serviços de produção.
