# Molduras elementais da Forja

[Projeto A](README.md) · [Ilustração](ilustracao.md) · [Medições](registro.md)

A moldura nasce de uma haste fina de metal envelhecido que se abre em ramos. A curva muda de largura até acabar em uma ponta. Algumas pontas saem da carta e reaparecem adiante. Os espaços vazios prolongam o gesto. Na v20, a diferença entre os elementos deve continuar reconhecível mesmo que se retire a cor.

![Recorte técnico da base com os quatro elementos identificados](detalhe.svg)

## Desenho dos elementos

| Elemento | Silhueta e ritmo | Cores de referência, da sombra à luz | Sinal de desvio |
| --- | --- | --- | --- |
| Terra | Um ramo se bifurca em hastes finas. Folhas angulosas alternam direção. A nervura acompanha a dobra da folha. | `#65512B` · `#A1AC49` · `#F4EEA9` | Folhas iguais espaçadas como uma cerca ou galhos maciços. |
| Fogo | Línguas de comprimentos diferentes apontam no mesmo fluxo. A chama se abre em duas ou três pontas, com pequenas brasas separadas. | `#9C270D` · `#F45116` · `#FFDE81` | Uma faixa laranja contínua, ou curvas sem ponta que lembram uma onda. |
| Água | Uma crista retorna sobre um espaço vazio. A linha de espuma acompanha a virada. Gotas de tamanhos diferentes escapam da curva. | `#175575` · `#3CB5C8` · `#C4FBFF` | A gota vira uma gema, a onda se fecha num disco ou a espuma forma uma barra branca. |
| Ar | O traço abre uma espiral longa e volta por fora. Uma pena leve acompanha o arco, com pequenas incisões oblíquas e vãos de larguras diferentes. | `#73618F` · `#B8A3D9` · `#FFF7E9` | Espiral compacta demais ou pluma que se confunde com a espuma da Água. |

O ouro comum vai de `#734124` a `#FFF1C8` e une as cores na mudança de direção. Os SVGs guardam todos os pontos dos gradientes, os reflexos e a sombra. A tabela mostra apenas três amostras por elemento.

## Montagem

A ordem canônica é **Terra, Fogo, Água, Ar**. Ordene a seleção antes de escolher a matriz. A ordem dos cliques não muda o resultado.

- **Um elemento** ocupa os dois lados, com variação entre o motivo principal e suas formas menores.
- **Dois elementos** dividem a carta. O primeiro ocupa a esquerda e o segundo a direita, incluindo os respectivos trechos do topo e da base.
- **Três elementos** dividem um dos lados. Se Terra e Fogo estiverem presentes, Terra fica na lateral esquerda e Fogo nas curvas horizontais esquerdas. Caso contrário, Ar fica na lateral direita e Água nas curvas horizontais direitas. O terceiro elemento ocupa o lado oposto por inteiro.
- **Quatro elementos** aplicam as duas divisões ao mesmo tempo. Terra e Ar sobem pelas laterais. Fogo e Água percorrem topo e base, à esquerda e à direita respectivamente.

Aplique a matriz uma vez no quadro de **1024 × 1536**. Preserve a proporção de 2:3, com escala uniforme da carta inteira. As formas usam reflexão, rotação e deslocamento. Não estique o eixo curto para compensar um recorte. O canto superior esquerdo tem uma curva mais baixa para acomodar as estrelas.

Na ordem de pintura do editor, a moldura entra depois da arte, do vidro, dos ornamentos e das estrelas, antes dos atributos, do nome e do texto. Em um visualizador com várias cartas, carregue cada SVG como imagem independente para isolar os identificadores internos dos gradientes.

## Matrizes vetoriais

Cada link abre a camada transparente de uma combinação da v20. O centro está vazio de propósito. Para uma carta completa, use o editor.

| Elementos | Matrizes |
| --- | --- |
| Um | [Terra](molduras/terra.svg) · [Fogo](molduras/fogo.svg) · [Água](molduras/agua.svg) · [Ar](molduras/ar.svg) |
| Dois com Terra | [Terra e Fogo](molduras/terra-fogo.svg) · [Terra e Água](molduras/terra-agua.svg) · [Terra e Ar](molduras/terra-ar.svg) |
| Outros pares | [Fogo e Água](molduras/fogo-agua.svg) · [Fogo e Ar](molduras/fogo-ar.svg) · [Água e Ar](molduras/agua-ar.svg) |
| Três | [Terra, Fogo e Água](molduras/terra-fogo-agua.svg) · [Terra, Fogo e Ar](molduras/terra-fogo-ar.svg) · [Terra, Água e Ar](molduras/terra-agua-ar.svg) · [Fogo, Água e Ar](molduras/fogo-agua-ar.svg) |
| Quatro | [Terra, Fogo, Água e Ar](molduras/terra-fogo-agua-ar.svg) |

A raridade pode alterar as estrelas e o adorno do painel. Ela não multiplica as matrizes elementais. O [acervo v11](https://github.com/AbnerCruz/zkbooks/tree/0a0a8a8fd48ab4e11bbac7587a05aa680afc6174/TCG/Forja-v11) continua disponível para consulta histórica.
