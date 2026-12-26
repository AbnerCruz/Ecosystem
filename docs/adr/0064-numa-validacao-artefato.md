# ADR-0064 — Validação do artefato Numa Conta Abi

## Status

Aceito conforme DEC-0084-A. Substitui somente a exigência da jornada em dois Androids para promover a edição Conta Abi prevista no ADR-0063.

## Contexto

O proprietário dispensou essa condição de aceite de produto. Permanecem DEC-0079, DEC-0081, DEC-0082, DEC-0083 e a revisão oficial de código.

## Problema

A validação de um APK não demonstra persistência da pasta selecionada, atualização no aparelho nem propagação de uma edição após reinício offline. Esses resultados precisam continuar distinguíveis.

## Opções

Separar os registros de artefato e de dispositivo ou manter a promoção dependente de duas instalações.

## Decisão

Exigir intenção vigente na fonte integrada, execução técnica identificada e verificações oficiais. Manter custódia isolada, transporte CMS e validação do pacote, versão crescente, signatário, perfis, manifesto, Digital Asset Links, conteúdo e SHA-256. Vincular o relatório ao build, ao recibo da assinatura privada e ao APK anterior. Identificar o escopo DEC-0084 e marcar DEVICE/SAF/Sync offline como pendentes. Recusar mudança de escopo, bytes ou recibo.

O proprietário aprova uma vez no ambiente numa-account-promotion (32218457850), restrito a main, com autoaprovação e bypass proibidos. Só o job protegido pode publicar após conferir a aprovação e repetir a verificação do mesmo arquivo. Preservar identidade instalada e consentimento do usuário para atualização pelo AbiHub. A beta local continua manual.

## Consequências

A bancada permanece disponível para prova específica futura, sob autorização própria. A associação estática de domínio não comprova a verificação Android. Persistem riscos de instalação e sincronização em dispositivos. Manter a admissão ausente até reconciliar os hashes privados e públicos e verificar os controles operacionais. Para suspender, retirar admissão e delegação, cancelar a execução em curso e fechar a oferta. Não reutilizar intenções ou recibos de outro escopo.

## Alternativas rejeitadas

Manter a jornada como condição contraria DEC-0084. Marcar a jornada como aprovada sem execução falsificaria a evidência. Não criar APK universal, conta ou projeto externo para a bancada.
