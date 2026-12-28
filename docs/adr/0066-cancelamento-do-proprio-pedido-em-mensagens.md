# ADR-0066 — Cancelamento do próprio pedido em Mensagens

## Status

Proposto

## Contexto

O plano S2 R5 prevê cancelamento. O Numa já identifica a execução pela mensagem de origem. A Instituição controla fila, execução, concessões e recibos. A edição em produção permanece sem acesso ao piloto.

## Problema

Como permitir que a pessoa interrompa o próprio pedido sem dar ao chat controle sobre outras execuções da organização? Uma resposta perdida, uma conclusão concorrente ou a retirada da concessão podem ocorrer durante o toque.

## Opções

1. Restringir o comando existente ao pedido original no perfil isolado.
2. Aceitar o comando administrativo geral no cliente.
3. Continuar dependendo de um operador para interromper todo pedido.

## Decisão

Propõe-se a primeira opção, desligada por padrão. O servidor isolado só anuncia a mutação quando iniciado com o worker, entregas e a opção adicional. O catálogo exige `executions.cancel` com `auth=grant`. O campo opcional `can_cancel` em `executions.list` apenas controla a oferta da ação no cliente. A pessoa confirma na conversa e pode desistir antes do envio.

O comando recebe somente o ID da execução. A chave de idempotência `numa-stop:<mensagem>:<execução>` identifica o mesmo efeito em novas tentativas. A transação reconfere identidade, revisão da política, participação dos dois lados, agente, organização, autoria da mensagem, execução vinculada ao perfil vigente e concessões diretas de leitura e cancelamento. A verificação precede inclusive a devolução do recibo. Uma concessão que exija aprovação não habilita a ação. O recibo inclui o ID confirmado. Só uma execução ativa pode mudar para cancelada.

## Consequências

Após perda da resposta, o cliente consulta o estado autorizado. Não repete a mutação automaticamente. O cancelamento impede novos efeitos do pedido, preservando o histórico, os efeitos já realizados e a contabilização. Uma chamada externa já iniciada pode terminar. A edição local e a cópia no cofre continuam sujeitas aos controles existentes.

A proposta não libera o proxy, o worker, concessões ou modelo algum. Uma habilitação futura precisa revisar em conjunto a autoridade e o isolamento da instância. A mesma concessão em uma API geral poderia alcançar outras execuções da organização. Manter essa API inacessível ao participante.

## Alternativas rejeitadas

A segunda opção concederia alcance excessivo. A terceira preserva o recurso administrativo, mas deixa a pessoa dependente de intervenção externa.

## Referências

- [S2 R5](../proposals/eco-retomada-20261214/PLANO.md), ECO-1107, P32/P33.
- [ECO-X06](../eco/17-Contratos.md), [DEC-0077](../governance/responses/DEC-0077.md), NN-011 e NN-016.
