# Registro de direção visual · Projeto A

[Projeto A](README.md) · [Ilustração](ilustracao.md) · [Molduras](molduras.md) · [Tarefa 1344](https://github.com/AbnerCruz/Ecosystem/issues/1344)

## Revisão do guia de pintura · [FORJA-2](https://github.com/AbnerCruz/Ecosystem/issues/1346)

O [primeiro registro](https://github.com/AbnerCruz/Ecosystem/tree/39074cb67dc6b09f11d879a1d0711d53df2af6a6/docs/proposals/projeto-a) tinha critérios de pintura fora do trecho copiável. O pedido vertical permitia uma ação até y = 1024 e o foco principal até cerca de y = 860. Ambos os limites invadiam o vidro. A navegação principal do Abi também não apontava para a pasta.

A entrada da proposta agora leva ao [pedido independente](prompt.md), à [direção de arte](ilustracao.md), ao [gabarito vertical](enquadramento.svg) e à [revisão](revisao.md). Em uma leitura de teste, outra IA recebeu apenas o pedido e dados de uma ficha. Conseguiu propor ações distintas para as mãos e indicou dúvidas sobre o corte de adereços e o gesto secundário. O pedido passou a explicitar os dois casos. Esse teste avalia a interpretação do texto. A aprovação de uma pintura exige inspeção visual.

### Como conferir o vidro da v21

No HTML v21, importe uma imagem de 1024 × 1536 a 100% e posição 50/50. Confira no SVG composto que a imagem ocupa x = 0, y = 0, largura 1024 e altura 1536. Renderize sobre transparência um retângulo branco com a máscara `m` e o gradiente `fade`. Em outra superfície, renderize o grupo `painel` isolado com suas definições. Compare o canal alfa dos dois resultados por pixel. Para repetir a medição, percorra todas as colunas de cada linha. O centro sozinho pode diferir por uma unidade de alfa.

| Linha da carta | Cobertura do painel em Chromium 138 |
| ---: | --- |
| 759 | 0% |
| 760 | Primeiros pixels com alfa 1 de 255 |
| 800 | Cerca de 12% |
| 847 | Cerca de 50% no centro |
| 860 | Cerca de 61% |
| 899 | Cerca de 83% |
| 929 | Cerca de 96% |
| 993 até o fim | 100% em todas as colunas |

A diferença máxima entre os dois canais alfa foi zero em 1.572.864 pixels. A última linha com alguma transparência foi 992. A cópia da pintura dentro do painel tem desfoque com desvio de 13 unidades e opacidade 0,23 antes dos demais efeitos. Essa cópia explica por que restam volumes de cor mesmo sob cobertura total da pintura nítida.

O alvo de y = 720 deixa margem de 40 unidades antes do vidro. Ele aproxima o alcance do gesto na janela quadrada da v11, em que 65% de 1110 equivale a cerca de 722. Trata-se de uma recomendação artística para o recorte final. Zoom, deslocamento e proporções diferentes mudam o que fica visível. A máscara foi medida em navegador. Os números podem variar ligeiramente com a rasterização.

HTML de referência v21 · SHA-256 `df0bf05042e66a774789e3457819e0df89c802ece52ee5f11e925ab386009b21`. A publicação destes documentos no Abi não atualiza por si só o texto embutido em versões externas do editor.

## Mandato e origem · FORJA-1

Em 31/12/2026 o proprietário aprovou o desenho das molduras da v19, solicitou reforçar em cerca de 50% a característica individual de cada elemento e autorizou o registro sob o nome temporário **Projeto A**. A v20 é a execução dessa mudança localizada. O aceite anterior refere-se à v19.

A finalidade desta entrega é preservar uma direção artística reproduzível. O editor HTML já existia fora do monorepositório. A [base documental da Abi](https://github.com/AbnerCruz/Ecosystem/tree/8f19a60fec45991f98033a1bf298c1d20b48a19e/docs) não tinha uma pasta para este projeto. A [v11](https://github.com/AbnerCruz/zkbooks/tree/0a0a8a8fd48ab4e11bbac7587a05aa680afc6174/TCG) fornece a referência anterior. A entrega cobre o registro visual inicial. A fundação de um produto, sua arquitetura, o sistema de jogo e a integração ao ecossistema permanecem sem definição neste escopo.

## Escolhas e critérios

| ID | Origem e comportamento | Falha a evitar e método de revisão | Evidência |
| --- | --- | --- | --- |
| VIS-01 | A v11 define a pintura digital de fantasia, a hierarquia e os emblemas. A composição atual usa arte vertical integral. | Uma imagem com moldura embutida duplicaria a composição. Gere a pintura limpa e verifique o foco no corte vertical. | [Prompt](prompt.md) e revisão da prévia. |
| VIS-02 | O vidro acompanha a cor da cena e conserva um vestígio da imagem. | Um painel colorido pela afinidade pode romper a continuidade. Compare a transição em cenas claras e escuras, com o mesmo enquadramento antes e depois. | Na comparação dos SVGs, arte e painel foram preservados. |
| VIS-03 | A v19 distribui ramos em cerca de 70% do perímetro, inclusive no topo. | Esticar fragmentos achata as curvas. Repetir peças isoladas cria emendas. Compare a matriz inteira em 2:3 e a seleção em ordem inversa. | As 15 seleções preservaram o contorno. |
| VIS-04 | O reforço da v20 atua sobre folhas, chamas, cristas e plumas. | Engrossar todas as hastes fecharia os vazios. Meça os motivos isolados e confira a leitura da carta completa. | Valores por elemento abaixo. |
| VIS-05 | Estrelas, coração, escudo, nome, linha de elementos e texto têm áreas próprias. | Verifique colisões, principalmente com cinco estrelas, quatro elementos e três linhas de texto. Compare o resultado com e sem alcunha. | 510 casos sem interseção acima dos limiares. |

## Como interpretar os 50%

A medida é a área visível dos motivos isolados, ponderada pela opacidade. Ela serve para comparar o mesmo desenho entre versões. Não representa um aumento de 50% na largura, no perímetro ou na percepção de cada observador.

No tamanho nativo, renderize em células transparentes de 288 × 160, com origem local deslocada em (30, 20), as formas `vein(i)`, `echo(i, true, false)`, `echo(i, false, true)` e `i === 3 ? breeze() : bud(i, i === 2)`. Os índices de 0 a 3 seguem a ordem Terra, Fogo, Água e Ar. Para Fogo, inclua também `blaze()`. Exclua a haste comum e a sombra. Em cada célula, some os canais alfa e divida por 255, arredondando para o inteiro mais próximo. Some as células do elemento e compare com a mesma amostra da v19.

| Elemento | Área v19 em pixels equivalentes | Área v20 | Variação |
| --- | ---: | ---: | ---: |
| Terra | 9.711 | 14.657 | +50,9% |
| Fogo | 15.753 | 23.862 | +51,5% |
| Água | 11.386 | 17.268 | +51,7% |
| Ar | 11.177 | 16.802 | +50,3% |

As matrizes preservam a geometria de saída. A medição de motivos isolados usa as funções internas dos dois HTMLs de origem. Para conferir os resultados em outra ferramenta, use os mesmos arredondamentos e considere diferenças na suavização de bordas.

## Conferência da entrega original da v20

- **Perímetro.** Renderize apenas a moldura sem a cópia sombreada, em 1024 × 1536. Para cada pixel com alfa de pelo menos 48 em 255, marque a posição correspondente na borda mais próxima. Conte cada posição de cada borda uma vez e divida por 5120. As 15 combinações deram 71,8%, com avanço máximo de 120 unidades. A opacidade de 0,85 pertence ao grupo principal e já está aplicada no SVG.
- **Regressão.** Em Chromium isolado, compare 15 seleções × 5 raridades × 3 cenários de texto por versão. Nos 225 pares de SVGs a única mudança foi a moldura. O traçado do separador permaneceu igual ao da v11 nas 150 cartas com bloco de texto.
- **Colisões.** Compare duas renderizações isoladas em escala nativa, uma com moldura, outra com estrelas, emblemas e textos. Conte interseção quando os canais alfa superarem 38 e 60, respectivamente. O teste cobriu 15 seleções × 2 estados da alcunha × 17 amostras tipográficas com cinco estrelas.
- **Editor.** A verificação em navegador incluiu prévia, enquadramento, exportação SVG e PNG de 2048 × 3072, atualização de miniatura da v19 sem regravar os dados salvos e seleção cumulativa de estrelas nas larguras de 320, 360 e 1280 px. São testes de navegador, sem prova em aparelho físico.
- **Revisão visual.** Em cena muito clara, a pluma do Ar perde algum contraste. Em cartas com quatro elementos, preservar a folga entre as pontas laterais e o texto. Na próxima revisão, testar primeiro uma sombra local sobre o fundo claro e manter a espessura global.

## Referências de implementação

A decisão de conservar uma matriz vetorial única por seleção responde ao achatamento visto em versões intermediárias. A [especificação de coordenadas SVG](https://www.w3.org/TR/SVG/latest/coords.html#PreserveAspectRatioAttribute), o [cálculo da transformação no usvg](https://github.com/linebender/resvg/blob/v0.45.1/crates/usvg/src/tree/geom.rs) e a [discussão prática sobre distorção de SVG](https://stackoverflow.com/questions/12464101/svg-stretching-an-image) orientam a comparação entre escala uniforme e eixos independentes. Use `viewBox="0 0 1024 1536"` e `preserveAspectRatio="xMidYMid meet"`. Ajuste o recorte da pintura separadamente.

| Editor de origem | SHA-256 do HTML ensaiado |
| --- | --- |
| v19 | `e8016d44cb2bde13f4140f44a3e37da702881227066888f701333fc988aa2497` |
| v20 | `d9006d20ed3ee7ad6e2e0be7866913ef600918a7732353107cf9dbecc64ca847` |

As matrizes documentam a camada de moldura da v20. Esta pasta não contém o código do editor, os dados de usuários ou as imagens de teste. Antes de transformar a proposta em produto Abi, delimitar a missão e seguir as etapas do [protocolo de estudo e desenvolvimento](../../governance/protocolo-estudo-desenvolvimento.md).
