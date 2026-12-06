# 09 — Mensagens Eco e composição em Fantasy

**Natureza:** requisito e teste documental de produto, subordinado a MANIFEST, ADD-0038, `docs/eco/17-Contratos.md` e à direção aprovada pelo proprietário em [#1095, comentário 7445443416](https://github.com/AbnerCruz/Ecosystem/issues/1095#issuecomment-7445443416). Este texto esclarece a fronteira Fantasy; não decide arquitetura transversal, runtime, transporte, serviço ou migração.

## Mapa de autoridade

| Conceito | Autoridade | Fantasy é responsável por | Não pertence a Fantasy |
|---|---|---|---|
| Identidade da conta / sessão | Identity em 17-Contratos | Membership da campanha e papéis atribuídos após autenticação | Provedor de identidade, conta global, autorização universal |
| Conversa e entrega de mensagem | Autoridade única de Mensagens Eco (direção aprovada; consolidação canônica pela coordenação) | Referências de domínio de campanha/sessão; restrições de projeção por destinatário | Identidade/histórico da conversa, estado de entrega, armazenamento de continuidade entre Products |
| Identidade de agente / missão / estado de trabalho | Contrato comum de agente/Mai/Job conforme consolidação em 17 | Papel do agente no domínio, contexto permitido, capabilities tipadas autorizadas | Identidade global de principal agente, estado da missão, execução/runtime de Job |
| Campanha, regras, turnos, dados, efeitos, resolução | Domínio Fantasy | Autoridade integral, revisões, sequência de eventos e audiência de segredos | Qualquer mensagem, modelo ou agente externo tornar-se autoridade de regras |
| Custo e uso de modelos em Fantasy | Política Fantasy e contrato de provedor/contabilização | Uso pay-as-you-go transparente e limites opcionais escolhidos pelo usuário | Teto financeiro obrigatório por padrão, uso gratuito implícito, credenciais de provedor |
| Direitos/proveniência de recurso | Semântica compartilhada de ResourceRef/Grant em 17; metadados de origem do conteúdo do domínio Fantasy | Preservar proveniência, revisão de origem, direitos/atribuição declarados em derivação/export | Definir segundo contrato ResourceRef/Grant ou afirmar direito que a fonte não concedeu |

O contrato comum de Mensagens/agentes está em consolidação nos documentos centrais. O produto exige autoridade única e consome por capability descoberta e autorizada. Até existir capability utilizável, a ausência é explícita (`unavailable`); o produto solo local continua.

## Comportamento exigido

1. Uma pessoa pode abrir Fantasy com identidade Eco e uma sessão autorizada sem instalar/abrir Mai ou criar uma organização. Identidade não é permissão: membership, audiência, capability, grant e consentimento de custo são verificações separadas.
2. O contexto da conversa é selecionado ou autorizado previamente por política. Participante solicitante, campanha, revisão atual do ruleset e operação pedida são explícitos. O grant é conferido novamente na execução e revogação vale para acesso futuro.
3. O motor Fantasy recebe somente a projeção de domínio permitida para seu papel autorizado. Agentes jogadores veem a mesma audiência de seu assento. A projeção `GmOnly` estritamente local/manual exige conversa/histórico autorizado e grant de domínio aplicável, mas não divulgação ou consentimento de provedor. Antes de qualquer despacho externo de `GmOnly`, conversa/histórico, grant de domínio e consentimento/política para o destino/provedor são verificações distintas; nenhuma implica as outras. Quando aplicável, participantes afetados recebem aviso antes do processamento externo. Sem autorização explícita para esse destino, o conteúdo não é despachado. O resultado do despacho é registrado depois: recibo de envio quando confirmado, ou estado de falha/indisponibilidade quando não confirmado; recibo não é pré-condição para o ato que ele documenta. Agente Eco/Mai não herda autoridade de Mestre por participar da conversa, nem grant de campanha autoriza encaminhamento a provedor, export, trace, log, notificação ou outro terceiro.
4. Mensagens não são eventos do jogo. Resultado de dado, decisão de regra, alteração de HP, revelação, mutação de campanha ou artefato salvo só é informado após validação e persistência pelo motor Fantasy. Falha de entrega não desfaz nem repete ação de jogo; mensagem aceita não prova que a ação ocorreu.
5. Um histórico entre Products tem um dono e estado canônico de entrega/sync. Fantasy anexa referência estável autorizada, sem copiar e alterar transcrição independente. Continuidade Numa/Lunet/Fantasy preserva referências e escopo concedido sem ampliar grants.
6. Criação/jogo solo e saves locais seguem disponíveis offline e standalone. Indisponibilidade de Mensagens, Hub, Mai, conta, provedor ou sessão remota não remove autoridade local de regras nem bloqueia jogo manual. Multiplayer compartilhado pode exigir autoridade remota conforme a decisão aberta DP-FAN-01.
7. Uso de modelo informa modelo/provedor e custo ou `unknown` quando disponível, conforme pay-as-you-go. Nenhum teto de gasto obrigatório é presumido. Limites opcionais são escolhas explícitas do usuário; autenticação não significa autoridade de gasto ilimitada.
8. Restrições e proveniência acompanham cada conteúdo na importação, derivação, exportação e publicação segundo Resource comum de 17. Projeto Lunet autorizado só pode ser usado no escopo do grant/licença; adaptação não transfere titularidade nem permite redistribuição pública. Direito/classificação desconhecidos bloqueiam export público ou processamento externo até serem esclarecidos.

## Verificações documentais de composição

| Cenário | Evidência esperada |
|---|---|
| Jogador pede por Mensagens um encontro novo em campanha autorizada | Fantasy acessa somente o contexto concedido da campanha/regras; valida ruleset; persiste artefato real de encontro; resposta referencia artefato/revisão. Nenhum artefato é alegado em caso de falha. |
| Mestre pede a agente Eco compartilhado auditoria de ruleset derivado de Lunet | Grant explícito do projeto/recurso e capability permitida; preserva revisão de origem e restrições comuns de proveniência/classificação; nenhuma informação de campanha é encaminhada a provedor, export, trace ou terceiro só por grant de campanha; divulgação de modelo/custo segue política Fantasy. |
| Continuação em Fantasy de conversa autorizada no Numa ou Lunet | Mesma autoridade de conversa e referência do histórico; usuário autoriza contexto de campanha Fantasy separadamente; revogação bloqueia acesso futuro; sem transcrição divergente ou grant silencioso de conta à campanha. |
| Mensagens ou provedor indisponível durante sessão solo | Usuário continua regras, dados, campanha e saves locais manualmente; indisponibilidade explícita; nenhum resultado de agente fabricado ou ação local perdida. |
| Mestre usa projeção `GmOnly` local/manual sem provedor | Autorização de conversa/histórico e grant de domínio aplicável são validados; nenhuma autorização de provedor é solicitada ou presumida; não há despacho externo nem recibo de envio. |
| Mestre autoriza despacho externo de projeção `GmOnly` | Destino e provedor são verificados antes do despacho; somente após confirmação se registra recibo de envio, associado à operação; falha/timeout permanece distinto de envio confirmado e não fabrica recibo. |
| Convite para campanha Fantasy interrompido | Após indisponibilidade, a intenção pode ser retomada sem aceitar ou conceder acesso automaticamente; convite expirado/revogado requer nova emissão pelo domínio Fantasy, e role/membership só surge na aceitação autorizada. |
| Hub exibe estado de sincronização Fantasy | Consulta a projeção datada `Sync.status(scope, revision)` do Fantasy e apresenta timestamp/pendências/conflitos; status antigo ou fonte indisponível aparece desconhecido/última verificação, nunca como ACK ou sucesso inferido. |
| Mensagem duplicada, atrasada ou falha acompanha jogada remota | Entrega e resolução do jogo permanecem máquinas de estado separadas; um `intentId` resolve uma vez; retry da mensagem não duplica rolagem/efeito. |

Estes cenários testam composição genérica, não rotas codificadas. São aceites documentais; testes de app, serviços externos, sessões de UX e validação em aparelho são evidência futura e não são alegados aqui.
