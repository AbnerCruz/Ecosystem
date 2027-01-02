# Atualizações de aplicativos pelo Abihub

## Antes de acionar qualquer publicação

1. Consulte a `main` de AbnerCruz/Ecosystem e os PRs abertos. Identifique o produto, a edição Android, o pacote, o certificado, a versão, o código e a última entrega que pode ser baixada. Preserve os trabalhos em curso. Uma reivindicação de autoria ou uma aprovação registrada em uma conversa não substitui a prova exigida pelo canal.
2. Confira a [política por produto](automatic-releases.json), o [perfil de distribuição](current.profile.json), o [registro Android](../architecture/hub-android-products.json), as [decisões](../governance/decisions.json) e [ecosystem.json](../../ecosystem.json) na mesma revisão. Consulte o [índice publicado](https://abicruz.com.br/abi/control/current/index.json), sua validade e o último resultado na Qnax. Se esses documentos mudarem, coordene a renovação das cinco medições com o operador antes do vencimento. Uma revisão parcial pode afetar outros produtos.
3. Localize a rota na tabela abaixo. Se não houver acesso operacional, deixe a verificação pendente e identifique a permissão exata que falta. Não cole segredos, logs de sessão, perfis privados ou APKs em Issues, handoffs ou artefatos de CI.
4. Registre em handoff a origem, o canal, o último código consumido, o último código publicado, os testes e a próxima ação segura. Atualize as instruções quando mudar o processo.

| Destino | Procedimento |
| --- | --- |
| Numa Conta Abi | Usar a [automação própria](../../tools/numa-automatic/README.md). A integração oficial de uma mudança elegível dispara o fluxo. O GitHub ainda compila e testa. A Qnax decide, assina e publica. No canal direto, `manual` desativa o publicador legado. Não disparar o fluxo da beta para atualizar a edição Conta. |
| Abihub instalado pelo site | Conferir o [piloto](../../apps/hub/docs/empacotamento-piloto.md) e a [publicação do site](../../apps/abi-site/PUBLICACAO.md). Usar o código do piloto, a mesma identidade e o alvo `PackageUnsignedHubPilot`. Comparar o [APK servido](https://abicruz.com.br/Abihub.apk) com o recibo e o histórico antes de reservar outro código. A entrega manual do 12 sucedeu o 10. Preservar a exceção histórica sem atribuir testes que não ocorreram. |
| Primeira Mai com Conta Abi | Conferir a [edição Conta](../../apps/institution/CONTA-ABI.md), a [identidade aprovada na DEC-0089](../governance/responses/DEC-0089.md) e o [roteiro da primeira edição](../../tools/mai-distribution/REVIEW.md). A prévia local tem outra identidade. Conferir a recuperação independente, o perfil da Conta, os App Links e a sessão real de Mensagens. Se houver respostas da Mai, demonstrar a inferência com o modelo real. |
| Outra edição Android | Determinar se já tem canal privado inscrito. Para uma atualização, retomar o diário do produto. Para a primeira entrega, usar os critérios de entrada abaixo. Um produto no inventário não está automaticamente autorizado a assinar. |

## Como retomar sem duplicar uma entrega

- **Antes da assinatura**, confirme que a origem ainda é a revisão integrada, que os testes exigidos terminaram e que não há outra reserva ou publicação concorrente. Confira a autorização para a edição e o estágio. Preserve custo adicional zero.
- **Depois de um início sem resposta**, procure a reserva original, o recibo e o código consumido no Eco-Deploy. Não force uma nova tentativa de assinatura para resolver um timeout. A falta de registro local não prova que o código está livre.
- **Depois de trocar os arquivos**, se o histórico divergir do site ou do catálogo, compare os bytes servidos com a custódia e o recibo anterior. Concilie a entrega antes de mover o histórico ou iniciar outra publicação. Preserve a última versão verificada.
- **Ao incluir a Mai**, respeite o [registro do titular pelo portal](../adr/0007-resposta-a-decisoes-pelo-portal.md). Com autorização para os bytes da primeira versão, confira por HTTPS o catálogo, o APK e o mesmo catálogo. Registre a observação no verificador em revisão própria antes da inscrição coordenada no perfil, na política, na identidade e no piloto. Uma revisão do próprio verificador segue a regra de [mudanças extremamente críticas](../governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md). Reconfira o índice e o download pelo novo piloto.

## Como verificar uma entrega

A integração de código, o processamento da fila e a disponibilidade do aplicativo são etapas distintas. A publicação se completa quando uma leitura independente por HTTPS confirma o índice, o catálogo e os bytes do APK, com pacote, certificado, versão, código e tamanho esperados. O registro privado da entrega conserva o resultado. Uma execução de CI bem-sucedida, sozinha, não atesta a publicação.

O controlador do Eco-Deploy confere o inventário da Qnax a cada 15 minutos. Para cada produto inscrito, retoma o pedido em andamento antes de examinar novas integrações. Se uma assinatura ficar sem recibo, o pedido aguarda a confirmação da operação original. O controlador não assina outra cópia para resolver a incerteza.

## Rotas verificadas em 2 de janeiro de 2027

| Produto | Canal e situação |
| --- | --- |
| Numa | Canal privado existente. O catálogo e o download da geração 2 correspondem à versão 2.0.3, código 2000089. A fila própria continua responsável por este produto. |
| Abihub | O site distribui o instalador. O histórico do piloto deve ser reconciliado antes de automatizar seu sucessor. |
| Mai | A [identidade da edição Conta](../architecture/mai-account-candidate/README.md) recebeu a aprovação A. Faltam as verificações de custódia e dos serviços, a primeira entrega verificada e a inscrição no piloto. |
| Lunet2D | A chave pública de desenvolvimento não qualifica o aplicativo para o canal privado. |
| Ecosystem AI | A prévia Android e a distribuição para desktop são distintas. A prévia ainda não tem canal privado. |
| Atlas Forge, Math Authoring e Tabletop RPG | A distribuição atual é de pacotes web ou bibliotecas. |

Na conferência inicial, o controlador reconheceu os oito produtos e não encontrou inscrições novas. A leitura dos canais existentes preservou o Numa e o histórico das versões anteriores. O funcionamento em aparelho não foi verificado nessa operação.

### Última verificação do piloto 12

Em 02/01/2027 a [sonda pública de Android 13](https://github.com/AbnerCruz/Ecosystem/actions/runs/53284466067) baixou o instalador de `https://abicruz.com.br/Abihub.apk` e validou os 5.968.326 bytes, a assinatura e o pacote `io.ecosystem.hub.pilot`, versão `0.0.1-alpha.1`, código 12. A instalação limpa e duas aberturas passaram no emulador API 33. O SHA-256 do APK foi `846104c189b68296055e364ffaaf3011fe3ad763820e6f0fea13b05b157a866b`. O registro da troca manual foi conferido separadamente na Qnax. O diário automático ainda apontava para o 10.

Antes de preparar o sucessor, confira o código servido e o diário novamente. A sonda não testou a atualização do 10 com sessão ativa nem o aparelho físico. O histórico da exceção não permite assinar o 12 novamente.

## Entrada de um novo produto

1. Registrar a decisão autenticada para o pacote e o certificado privado exclusivos. Comprovar a recuperação da chave e verificar a primeira geração por leitura independente.
2. Vincular a inscrição no instalador assinado, o canal no perfil e a política em [automatic-releases.json](automatic-releases.json). Confirmar que a fila anterior está ociosa. A regra de publicação do canal evita envios simultâneos pelos [publicadores legados](direct-releases.md).
3. Provisionar o ambiente isolado de compilação, a custódia, as duas verificações, a entrega e a confirmação. A autorização do servidor deve vincular as medições e o custo adicional zero. A mera presença de uma pasta de código não concede acesso a esses serviços.
4. Confirmar o histórico, o cursor e o próximo código elegível antes da primeira atualização. A partir daí, as atualizações dentro da identidade e do estágio aprovados seguem sem confirmação por versão. Falhas de autorização ou divergências de origem bloqueiam o envio.

O GitHub conserva a origem e os testes de integração. O publicador do canal privado permanece na Qnax. O Numa ainda usa as tarefas de compilação e verificação do GitHub. A automação dos demais aplicativos depende do provisionamento individual descrito acima.
