# ADR-0062 — Retorno protegido do Numa Conta Abi

## Status

Aceito no limite da DEC-0082 A. Preserva DEC-0079 e DEC-0081.

## Contexto

O transporte operado manualmente exigia manutenção na máquina de assinatura por versão. Dar escrita à instalação leitora ou exportar a chave ampliaria sua autoridade.

## Problema

Como entregar somente os bytes aprovados ao publicador sem login recorrente no servidor, segredo persistente no executor ou APK claro entre jobs?

## Opções

1. Retorno cifrado no HTTPS existente diretamente ao job protegido, com validade e autorização por versão.
2. Preservar a transferência manual em cada emissão.

## Decisão

Usar o HTTPS existente para uma resposta CMS efêmera vinculada ao destinatário do job protegido. A autoridade de emissão permanece separada. Uma revisão independente do head e das provas da versão precede a promoção explícita na main. A leitura inicial não escreve. O mesmo job protegido recebe, valida e publica com token temporário apenas no Ecosystem. Sem artefato claro intermediário.

## Consequências

A permissão de escrita também alcança outros conteúdos do repositório. Restringir a definição e as ferramentas por digest, o ambiente à main e o disparo ao proprietário. Na falta de proteção, franquia, evidência, revisão, autorização ou correspondência dos bytes, interromper. Não há promoção por integração de código. O canal local permanece manual. Retirar a admissão do workflow e a rota impede novos pedidos, sem apagar histórico. O procedimento está em tools/numa-return/README.md.

## Alternativas rejeitadas

Manter a transferência manual repete a intervenção operacional. Escrita pela App leitora, nova porta ou credencial permanente no executor extrapolam a autorização.
