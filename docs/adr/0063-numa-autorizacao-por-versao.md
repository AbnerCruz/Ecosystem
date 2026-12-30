# ADR-0063 — Autorização única por versão do Numa Conta Abi

## Status

Aceito conforme DEC-0083-A. Nenhum efeito operacional até revisão, integração e prova dos controles.

## Contexto

DEC-0079 fixa identidade, origem e certificado. DEC-0081 reserva a distribuição pública à edição Conta Abi. DEC-0082 permite transporte CMS e escrita temporária isolada e mantém a decisão oficial de cada versão. Permanecem vigentes. A DEC-0083 substitui apenas o rito de emissão da edição Conta Abi.

## Problema

Hoje o proprietário precisa aprovar dois PRs de emissão de autor distinto e iniciar o job que outra pessoa teria de liberar. O único colaborador é o proprietário. A regra de prevenção de autoavaliação deve permanecer. Não há merge de código pendente para sanar essa incompatibilidade.

## Opções

1. Emissor técnico automático, verificações independentes e aprovação humana do proprietário sobre os bytes finais em ambiente protegido.
2. Preservar o fluxo atual bloqueado enquanto não houver os papéis independentes exigidos.

## Decisão

Alternativa A. Substituir neste canal o disparo humano previsto no ADR-0062 e a dupla revisão de PRs de emissão pelo procedimento abaixo. Não alterar a revisão de PRs de código, o integrador, a proteção de branches, o estágio, as chaves ou o consentimento de instalação.

1. Exigir uma intenção de versão única e elegível na main já integrada, com fonte, pacote, versão e código imediatamente seguinte, referência à publicação anterior, perfis, definições, verificadores e validade. Não gerar intenção por qualquer merge. Restringir o coordenador confiável ao despacho de preparação e promoção pendente. Usar o reconciliador de releases existente, sem mudar seus outros canais nem ampliar escopo. O agendador nunca é aprovador. Usar a identidade nativa real da execução automática, não uma conta criada para revisão. Negar entradas diretas de PR, fork, rerun ou proprietário no lugar do coordenador. Exigir proveniência autenticada do run pai, SHA e resultado dos checks, além da identidade técnica. Somente o identificador do bot não prova a origem.
2. Delegar de maneira explícita e revogável apenas a preparação, assinatura em custódia e validação privada desse candidato. Exigir lease vigente, controle monotônico, deduplicação e recibo imutável. Nenhuma permissão de publicação nesta etapa. Bloquear qualquer aprovação derivada de título, comentário, login ou simples existência do commit.
3. Antes de pedir a decisão, validar independentemente o mesmo APK assinado. Exigir recibos verificáveis da origem, integridade do conteúdo, assinatura, perfis, instalação limpa, atualização preservando dados, App Link e reinício offline com dois clientes. Quando necessário, autorizar um CMS de validação separado, de uso único, para executor isolado sem escrita. Nunca reutilizar resposta ou autorização de promoção. Não transferir APK claro entre jobs. Preservar a integridade e a confidencialidade dos registros. Sem bancada e proveniência de prova válidas, parar.
4. Exibir resumo imutável no GitHub antes da aprovação. Vincular fonte, identidade, canal, versão, baseline, SHA-256 do APK e dos recibos, definições admitidas, run, tentativa, ambiente e validade. Só o proprietário, ID 64279184, pode aprovar ou rejeitar o deployment dessa execução. Exigir main apenas, sem tags, bloqueio de autoavaliação e de bypass administrativo. O iniciador real deve diferir do revisor. Confirmar no GitHub a aprovação específica antes do retorno, sem inferi-la do sucesso de outro job. Revalidar os vínculos, prazo e revogações antes de cada efeito. Não aceitar mudança posterior, aprovação anterior de outro run ou reutilização após recusa.
5. Entregar apenas CMS para certificado efêmero distinto do mesmo job protegido. Reutilizar a assinatura e o recibo já validados. Apenas esse job recebe contents:write temporário no Ecosystem. Conferir novamente os bytes, reconciliar sem sobrescrever, verificar GET externo e separar a evidência de atualização pelo AbiHub. Conservar histórico incluindo rejeição e interrupção, sem dados sensíveis. Rejeição, cancelamento, revogação ou expiração antes da publicação bloqueiam efeitos novos. Após publicação, não prometer recolhimento do que foi baixado.

## Consequências

A decisão humana recai sobre o APK final antes da publicação. O proprietário delega a assinatura privada anterior ao clique e deixa de haver segundo humano no processo. Assinatura privada tem valor mesmo sem publicação. A contenção depende dos controles de fonte, custódia, executor e acesso ao candidato. Não há autorização permanente de distribuição. Manter HTTPS existente, chave na Qnax, App leitora sem ampliação, sem credencial, porta ou custo novo. Ausência de qualquer requisito mantém o canal fechado. Retirar admissão, parar novas execuções, fechar rota e reconciliar ledger e releases em caso de suspensão.

## Alternativas rejeitadas

Aprovar PR próprio, desativar proteção, usar outro login do mesmo titular ou aceitar aprovação simulada não atendem ao requisito. Um dispatch humano inicial não permite revisar os bytes ainda inexistentes. Um disparo por agenda pode ser atribuído ao próprio titular. Exigir comprovação da identidade da execução que solicita o deployment.

## Exceção pontual ao item 1

Conforme [DEC-0087](../governance/responses/DEC-0087.md), reservar definitivamente o código 2000087 interrompido. Exclusivamente para a reemissão 2.0.3, o sucessor do recibo fixado 2.0.2/2000086 é 2000088 após conciliação comprovada. As demais transições continuam unitárias. Os demais controles da decisão permanecem integrais.

A [DEC-0088](../governance/responses/DEC-0088.md) substitui o destino da exceção anterior após a interrupção de 2000088. Preservar 2000087 e 2000088 como indeterminadas. Só após conciliar ambas, admitir exclusivamente 2.0.3/2000089 sobre a 2.0.2/2000086 publicada, com a mesma identidade e aprovação final dos bytes.
