# ADR-0065 — Rotação local dos destinatários de transporte do Numa

## Status

Aceito conforme DEC-0085 A. Implantação pendente e admissão desligada.

## Contexto

A custódia externa exigia estação persistente ou reposição periódica. Os executores hospedados são descartáveis. Os jobs de validação e de publicação já geram destinatários independentes.

## Problema

Como renovar destinatários temporários sem exportar privadas, exigir estação externa nem delegar a publicação?

## Opções

1. Gerar os dois pares de transporte sob custódias locais isoladas e ler somente dois campos públicos por HTTPS.
2. Manter a preparação inativa até existir estação externa admitida.

## Decisão

Adotar a opção 1 para Conta Abi. Cada par RSA de transporte é temporário e exclusivo da operação. Separar a privada de entrada, a privada do envelope de custódia, as privadas efêmeras de cada job e a chave permanente do APK. Revogar na suspensão, retirar a oferta no consumo e impedir mudança de destinatário durante uma emissão. A última publicação comprovada determina o próximo código.

O preparador lê apenas transfer_certificate e return_cert_sha256 por GET fixo no HTTPS da autoridade existente. Exigir TLS autenticado, JSON de até 6144 bytes sem cache, vigência curta e recusa de parâmetros e redirecionamentos. Uma leitura não autoriza despacho. Fixar os dois valores na intenção de versão antes da revisão da fonte. O componente de custódia confere novamente ambos contra seus materiais locais e recusa troca, expiração ou mistura de papéis. Não aceitar pins obtidos dinamicamente no lugar dos valores revisados no build.

O hash canônico da intenção cobre os dois campos, predecessor, versão e prazo. Preservar o SHA integrado, os checks, o vínculo ao coordenador, à execução e ao artefato exato, os recibos e os destinatários distintos dos dois jobs. Somente a aprovação do proprietário no ambiente 32218457850 sobre o digest verificado admite a promoção correspondente. Não alterar as proteções, o contrato da intenção ou o fluxo da beta local.

## Consequências

O site revela material público temporário. A confidencialidade da entrada depende da autenticidade do HTTPS na preparação e da revisão dos pins antes do envio. A verificação local posterior impede assinar com material divergente. A indisponibilidade, divergência ou revogação exige parada. Na retirada interromper a admissão, fechar a oferta, retirar a delegação e preservar o histórico. Sem credencial distribuída, permissão nova ou liberação de uma versão. A prova DEVICE permanece pendente conforme ADR-0064.

## Alternativas rejeitadas

Uma estação permanente exige custódia e acesso ainda indisponíveis. Um executor efêmero não conserva a identidade entre execuções. Ampliar a validade das privadas impediria o descarte por operação.
