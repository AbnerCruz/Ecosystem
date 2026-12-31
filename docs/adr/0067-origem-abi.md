# ADR-0067 — Origem de distribuição do Numa Conta Abi

## Status

Proposto. O proprietário determinou em 31/12/2026 a distribuição exclusiva na VPS antes da assinatura do 2000089. Esta implementação permanece em revisão. A decisão sobre o destino não aprova uma instalação, o uso da chave ou os bytes finais.

## Contexto

O procedimento de [autorização por versão](0063-numa-autorizacao-por-versao.md) fazia a publicação pelo job protegido. Isso exigia permissão de escrita no repositório e uma release no GitHub. O piloto já instalado ainda lê esse canal. A revisão da promoção tem de mudar antes da nova intenção. Os recibos de 2000087 e 2000088 continuam preservados conforme a [DEC-0088](../governance/responses/DEC-0088.md).

## Problema

O job anterior tornava os bytes públicos no GitHub. A operação precisa manter o controle de aprovação do titular e comprovar o download de uma geração servida exclusivamente pela Abi.

## Opções

1. Fazer a publicação na VPS depois de o job protegido atestar os bytes e a aprovação.
2. Manter a cópia no GitHub e adicionar um espelho.
3. Transferir a chave para o executor.

## Decisão

Implementar a primeira opção. Os demais canais permanecem sujeitos às suas próprias revisões.

O GitHub armazena código, executa a preparação e registra a decisão humana. Os dois jobs com acesso de leitura conferem os mesmos bytes em diretórios temporários isolados. O transporte do build permanece cifrado para a custódia. Não se envia um APK assinado como artefato do GitHub. Não criar tag, release ou espelho para as novas versões.

Preservar [ADR-0064](0064-numa-validacao-artefato.md) e [ADR-0065](0065-numa-rotacao-local.md) quanto à identidade, às duas verificações, ao consentimento, à separação de destinatários e ao escopo das provas. A intenção passa a informar também a geração anterior do catálogo. A primeira geração exige a importação dos exatos bytes já publicados da 2.0.2, sem nova assinatura. A exceção de versão restringe o próximo avanço a 2.0.3/2000089. A autorização fixa o destino HTTPS e as gerações. Rejeitar qualquer divergência, concorrência de tag ou release e aprovação de outra execução.

O job protegido autentica a decisão do titular e atesta o recibo do APK. Seu sucesso deixa o candidato privado. Somente o publicador segregado na VPS pode atuar mediante decisão válida para a mesma tentativa, após o controlador revalidar os dois jobs, os dois destinatários, a prova e a autorização vinculada ao digest. A troca atômica do catálogo seleciona os bytes conferidos em custódia. A testemunha lê por HTTPS o índice, o catálogo, o APK, o catálogo e o índice novamente. Confere a identidade Android e verifica se a autorização permaneceu vigente. Preservar o recibo local e o estado pendente se a confirmação falhar. Reconciliar sem repetir a assinatura.

## Consequências

O promotor e o controlador precisam de hashes novos e concordantes. Antes de emitir, exigir a revisão da migração, a projeção com validade limitada, a leitura verificada da 2.0.2 no destino, o ensaio do piloto compatível e a rotação dos destinatários com a admissão por último. Qualquer falha mantém a admissão fechada. A aprovação final no ambiente protegido permanece exclusiva do titular. Não flexibilizar a proteção de branches ou ambientes. Não alterar o estágio do produto nem publicar o canal beta.

A edição previamente distribuída e seus registros permanecem preservados. A recepção no AbiHub e a experiência em aparelho continuam a exigir evidências próprias.

## Alternativas rejeitadas

O espelho de APK no GitHub contraria a decisão do proprietário. Levar a chave ao executor ou conceder escrita a um job não atende à separação da custódia. Copiar arquivos avulsos para a raiz estática quebraria o recibo do site existente.
