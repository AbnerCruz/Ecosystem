# Eco — Fundação e especificação de destino

## Mapa do Abi

Use este índice para escolher a superfície certa. [ADD-0038](../governance/addenda/ADD-0038-fundacao-eco.md) e [ADD-0039](../governance/addenda/ADD-0039-webook.md) definem a seleção de produtos. [#1107](https://github.com/AbnerCruz/Ecosystem/issues/1107) delimita o trabalho atual, [#1113](https://github.com/AbnerCruz/Ecosystem/issues/1113) registra a execução e o [plano §2](../proposals/eco-retomada-20261214/PLANO.md) traz os aceites. A entrega documental original precede essa missão. A Qnax é o ambiente escolhido para a instância atual, sem se tornar dependência conceitual. O [registro técnico](../../ecosystem.json) conserva componentes e IDs. Um registro `product/active`, uma solução, um APK ou um workflow existente não incluem um app na oferta Abi.

### Superfícies da Fundação

| Pessoa quer | Entrada e limite | Onde conferir |
|---|---|---|
| Encontrar e abrir apps | [AbiHub](12-Hub.md) é o launcher. Priorizar biblioteca, abrir, instalar e atualizar. Conta e atividades dão suporte a essas ações. Painéis de desenvolvimento, logs e administração ficam fora da entrada. | [HubLoader](../../apps/hub/src/Hub.Core/HubLoader.cs) e [catálogo de instalação](../architecture/hub-android-products.json). O [site Abi](../../apps/abi-site/PUBLICACAO.md) distribui o Hub. O [portal técnico](../../site/) projeta registros de desenvolvimento. |
| Trabalhar com notas e dados | [Numa](13-Numa.md) usa [apps/urbe/csharp](../../apps/urbe/csharp/). A edição Conta Abi usa `com.abicruz.numa` e `urbe-account-v`. A beta local `app.urbe.csharp` e `urbe-csharp-v` permanece separada para migração voluntária sem apagar a origem. | [DEC-0078](../governance/responses/DEC-0078.md), [DEC-0079](../governance/responses/DEC-0079.md) e [prova de transição](../../tests/P11Numa/README.md). `apps/numa-dinamico` não é outro cliente. |
| Conversar com pessoas e agentes | [Mai](15-Mai.md) começa pelas conversas. Trabalho, aprovações e artefatos têm contexto. Preservar as capacidades especializadas de organização. Na #1107, limitar a implementação ao necessário para a Fundação e o Numa. | [Mensagens no Numa](../../apps/urbe/csharp/src/Urbe.Client/MainView.Messages.cs) e [DEC-0077](../governance/responses/DEC-0077.md). A pessoa pode conversar dentro do produto sem instalar a Mai. A coordenação por uma agente chamada Mai não define a interface. |

### Código e operação que precisam continuar íntegros

- **Instituição.** O ID `institution` e o [dossiê](../product-plans/institution/README.md) dão rastreabilidade à Mai. O [cliente de conversas](../../apps/institution/src/Mai.Client/MainView.cs) e a [prévia Android](../../apps/institution/src/Mai.Android/MainActivity.cs) pertencem a esse mesmo produto. A prévia não tem perfil ativo de Conta Abi. Isolar como referência histórica a navegação que abre em [Sede](../../apps/institution/src/Institution.Android/MainActivity.cs) e os APKs antigos. Preservar [servidor](../../apps/institution/src/Institution.Server/Program.cs), [worker](../../apps/institution/src/Institution.Core/Runtime/Worker.cs), armazenamento e controles do [ADR-0052](../adr/0052-instituicao-produto-e-runtime-proprio.md). O [cliente do Numa](../../apps/urbe/csharp/src/Urbe.Client/MessagesInbox.cs) verifica o catálogo e operações de conversa sob `/api/v1/commands/`. A existência dessas rotas não comprova provisionamento, serviço compartilhado em produção ou autorização para migrar conversas privadas.
- **Serviços internos.** Conta Abi identifica a pessoa. [Eco Sync](../../platform/eco-sync/) verifica o vínculo e as permissões. A [ativação pelo titular](../adr/0061-ativacao-autonoma-cofre-numa.md) não autoriza outros dados. Mensagens tem autoridade lógica própria. Manter o uso local essencial independente do Hub e dos serviços online.
- **Fora da seleção.** Atlas Forge, Ecosystem AI e Autoria matemática ficam fora da vitrine e das referências de UX. Preservar repositório, versões, [canais técnicos](../distribution/automatic-releases.json) e automações. Em particular, [a projeção do runtime](../../platform/agent-runtime/projection.py) lê `AgentRuntime.Core` e o provedor em `apps/ecosystem-ai` para o Lunet. A exclusão do app da oferta não permite apagar essa fonte nem trocar o runtime da Mai.
- **Suspensos na #1107.** [Lunet](14-Lunet.md) mantém a identidade de criação de jogos com IDE centrada em código, lojas e launcher de jogos. Preservar o histórico de `lunet2d`, a autoria pelo código e o foco original em jogos 2D e 2.5D no celular. [Fantasy](16-Fantasy.md) preserva a referência `tabletop-rpg`. [WeBook](../product-plans/webook/00-Indice.md) tem direção própria. Revisar identidade visual não reabre desenvolvimento, distribuição ou aprovação dessas frentes.

Antes de arquivar fisicamente qualquer superfície, verificar os consumidores, rotas, dados, histórico, recuperação, workflows e artefatos de distribuição. Tratar eventuais remoções em decisão separada. Os arquivos de `bin/` e `obj/` versionados sob `apps/institution` não são fonte para instalar a Mai. Não alterar IDs, assinaturas, dados ou políticas por efeito de nome.

## Sequência de leitura
- [Fundação Eco — estudos 00–11](../proposals/eco-foundation/00-Indice.md): identidade, método, auditoria, pesquisa, Hub, plataforma, composição, produtos, operação, validação e mandato. Mantido no caminho original para preservar referências; sua arquitetura técnica é candidata.
- [Hub: experiência completa](12-Hub.md)
- [Numa: integração](13-Numa.md), preservando [dossiê original](../product-plans/numa-dinamico/dossie/00-Indice.md)
- [Lunet: ecossistema de jogos](14-Lunet.md)
- [Mai: conversas, pessoas e agentes](15-Mai.md)
- [Fantasy: RPG e prova de extensibilidade](16-Fantasy.md)
- [Contratos e estados de plataforma](17-Contratos.md)
- [Transição, pesquisa complementar e provas](18-Transicao.md)
- [WeBook — fundação literária pública e multiplataforma](../product-plans/webook/00-Indice.md)
- [Protocolo canônico](../governance/protocolo-estudo-desenvolvimento.md), seção 10.

## Dossiês de produto

Os documentos abaixo aprofundam cada produto e complementam, sem substituir, esta especificação transversal:

- [Hub — dossiê de fundação](../product-plans/hub/00-Indice.md)
- [Numa — integração Eco](13-Numa.md) e [dossiê de fundação](../product-plans/numa-dinamico/dossie/00-Indice.md), incluindo [reconciliação Eco](../product-plans/numa-dinamico/dossie/11-Reconciliacao-Eco.md) e [requisitos, gates e estado Eco](../product-plans/numa-dinamico/dossie/12-Requisitos-gates-e-estado-Eco.md)
- [Lunet — dossiê de fundação](../product-plans/lunet2d/00-Indice.md)
- [Mai — dossiê de fundação](../product-plans/institution/README.md)
- [Fantasy — dossiê de fundação](../product-plans/tabletop-rpg/00-Indice.md)

O dossiê define comportamento de destino, não demonstra implementação. Tecnologias definitivas, dimensionamento, schemas públicos, desenho final da UX e provas são condicionados à auditoria/provas anteriores ao código. Não confundir documentação de direção completa para encaminhamento com auditoria integral, CI, DEVICE ou G2 técnico encerrado. A direção normativa é ADD-0038/DEC-0072, complementada por ADD-0039/DEC-0073 para WeBook; o protocolo é a única autoridade do método.
