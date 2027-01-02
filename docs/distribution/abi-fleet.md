# Atualizações de aplicativos pelo Abihub

## Como verificar uma entrega

A integração de código, o processamento da fila e a disponibilidade do aplicativo são etapas distintas. A publicação se completa quando uma leitura independente por HTTPS confirma o índice, o catálogo e os bytes do APK, com pacote, certificado, versão, código e tamanho esperados. O registro privado da entrega conserva o resultado. Uma execução de CI bem-sucedida, sozinha, não atesta a publicação.

O controlador do Eco-Deploy confere o inventário da Qnax a cada 15 minutos. Para cada produto inscrito, retoma o pedido em andamento antes de examinar novas integrações. Se uma assinatura ficar sem recibo, o pedido aguarda a confirmação da operação original. O controlador não assina outra cópia para resolver a incerteza.

## Rotas verificadas em 2 de janeiro de 2027

| Produto | Canal e situação |
| --- | --- |
| Numa | Canal privado existente. O catálogo e o download da geração 2 correspondem à versão 2.0.3, código 2000089. A fila própria continua responsável por este produto. |
| Abihub | O site distribui o instalador. O histórico do piloto deve ser reconciliado antes de automatizar seu sucessor. |
| Mai | A edição com Conta Abi aguarda a inscrição da identidade privada, a primeira entrega verificada e o suporte do instalador. |
| Lunet2D | A chave pública de desenvolvimento não qualifica o aplicativo para o canal privado. |
| Ecosystem AI | A prévia Android e a distribuição para desktop são distintas. A prévia ainda não tem canal privado. |
| Atlas Forge, Math Authoring e Tabletop RPG | A distribuição atual é de pacotes web ou bibliotecas. |

Na conferência inicial, o controlador reconheceu os oito produtos e não encontrou inscrições novas. A leitura dos canais existentes preservou o Numa e o histórico das versões anteriores. O funcionamento em aparelho não foi verificado nessa operação.

## Entrada de um novo produto

1. Registrar a decisão autenticada para o pacote e o certificado privado exclusivos. Comprovar a recuperação da chave e verificar a primeira geração por leitura independente.
2. Vincular a inscrição no instalador assinado, o canal no perfil e a política em [automatic-releases.json](automatic-releases.json). Confirmar que a fila anterior está ociosa. A regra de publicação do canal evita envios simultâneos pelos [publicadores legados](direct-releases.md).
3. Provisionar o ambiente isolado de compilação, a custódia, as duas verificações, a entrega e a confirmação. A autorização do servidor deve vincular as medições e o custo adicional zero. A mera presença de uma pasta de código não concede acesso a esses serviços.
4. Confirmar o histórico, o cursor e o próximo código elegível antes da primeira atualização. A partir daí, as atualizações dentro da identidade e do estágio aprovados seguem sem confirmação por versão. Falhas de autorização ou divergências de origem bloqueiam o envio.

O GitHub conserva a origem e os testes de integração. O publicador do canal privado permanece na Qnax. O Numa ainda usa as tarefas de compilação e verificação do GitHub. A automação dos demais aplicativos depende do provisionamento individual descrito acima.
