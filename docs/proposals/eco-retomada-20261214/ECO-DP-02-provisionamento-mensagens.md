# Proposta de aplicação ECO-DP-02 — provisionar Mensagens no Numa

**Rascunho para decisão; não aceita ADR, habilita serviço, escolhe fornecedor, domínio, banco ou host, nem autoriza deploy.**

## Uma decisão

**Qual autoridade pode vincular a capacidade Mensagens a uma origem de rede e ao perfil de credencial do Numa?** Recomenda-se que a autoridade de provisionamento do Eco publique esse vínculo, consumido somente por uma raiz de confiança já aprovada para o app. Reusar um catálogo verificado de capacidades do Eco se estiver disponível e já tiver exatamente esse escopo; caso contrário, entregar o vínculo no canal de provisionamento autenticado/aprovado do Eco. Na falta de ambos, Mensagens permanece indisponível. Não tornar o Hub um proxy ou autoridade de sessão, inferir o destino a partir do emissor OIDC, usar o primeiro endpoint anunciado pela rede ou pedir URL manual. HTTPS protege o transporte, não comprova sozinho que o endpoint é a autoridade escolhida.

A decisão estrutural a aceitar pelo proprietário/autoridade normativa é **qual fonte de confiança tem direito de publicar o vínculo**; acionamento e valores operacionais são decisões separadas. A aplicação mecânica do contrato, a mudança de sessão, mensagens de indisponibilidade e verificação por conversa são trabalho de implementação sem nova escolha de política. Não há atribuição de autoridade operacional neste rascunho.

## Reutilização e contrato mínimo

A [DEC-0077](../../governance/responses/DEC-0077.md) decide autoridade lógica única e audiência apropriada, mas não transporte/operação. [ECO-X01 / ECO-X06](../../eco/17-Contratos.md) separam sessão, audiência, acesso a conversa e grants de domínio. O Catalog já descrito ali é de pacotes/versões; não há evidência de que ele autorize rotas de serviço. O [plano R5](PLANO.md) exige descoberta e autenticação nativas. IdP/banco/hospedagem seguem o processo separado da [DEC-0074](../../governance/responses/DEC-0074.md).

O vínculo autenticado precisa fornecer capacidade/versão, origem HTTPS canônica, identidade da instância, emissor e audiência do serviço e cliente próprio do Numa; o sujeito vem da sessão própria validada, e o principal é confirmado pelo destino, sem inferência por nome. Não definir mecanismo de assinatura ou formato de distribuição novo se a fonte aprovada já resolver isso. `NumaAccount`, `NativeMessagesSession` e `MessagesInbox` do checkpoint `9a8139a8` já separam renovação, invalidação e leitura do catálogo na origem fornecida; o catálogo do destino confirma capacidades, mas não escolhe a origem. Quando existir perfil verificado, ligar essas peças ao provedor real e validar no serviço assinatura, emissor, audiência, cliente, validade e participação a cada operação. Se o vínculo não for verificado, não construir o inbox nem enviar credencial ou conteúdo. Nada exige migração de histórico privado da Mai.

## Aceite da aplicação

Com dois clientes instalados suportados, Numa e Mai, e participantes de teste autorizados:

1. Sem vínculo aprovado, com vínculo alterado ou com redirecionamento para outra origem, Numa indica indisponibilidade; captura no ambiente autorizado comprova que credencial e conteúdo não saíram para o destino não confiável. Sem mudança de conta automática.
2. Com vínculo válido, os clientes autenticam separadamente para a audiência apropriada. O mesmo ID, autores individuais e histórico aparecem nos dois. Desconectar após a primeira gravação e reenviar com a mesma chave: um registro, mesmo recibo de gravação, nenhum estado de entrega presumido.
3. Token de outra audiência/cliente, conta alheia e membro removido não obtêm conteúdo novo; o participante remanescente conserva histórico. Sair/trocar conta no Numa encerra a superfície anterior, inclusive com resposta em andamento. Registrar SHA, artefato, superfície e limites. Não considerar teste headless ou login sintético prova desta jornada instalada.
