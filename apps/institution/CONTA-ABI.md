# Mai | Edição Conta Abi e consulta contextual

## Estado

Preparação inativa no produto `institution`. A propriedade MSBuild `MaiEdition=Account` seleciona `com.abicruz.mai`, o título Mai e o prefixo de versões `institution-account-v`. A propriedade não registra pacote nem canal. Sem a seleção, o cliente mantém `invalid.local.mai.preview`. A instalação é distinta do beta histórico e não migra dados.

DeviceAccount mantém LinkEnabled falso e Reviewed nulo. Nenhum perfil, certificado, impressão digital, chave, rota ou cadastro de produção foi definido. O pacote e o prefixo propostos dependem de confirmação de titularidade e disponibilidade. Uma futura ativação depende de aprovação separada da identidade, vínculo do aplicativo, emissor, cliente, retorno, instância e audiência. Esta preparação não muda os mecanismos de assinatura ou de distribuição.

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
