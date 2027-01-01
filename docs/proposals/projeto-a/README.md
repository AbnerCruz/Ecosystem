# Projeto A · Forja de cartas

**Para gerar uma ilustração agora, use [prompt.md](prompt.md) com a ficha da personagem.** Esse arquivo reúne a direção de pintura, o enquadramento vertical e os critérios de acabamento em um pedido que funciona sem acesso ao repositório.

O **Projeto A** é o nome provisório da coleção visual. A [Forja](https://forja.abicruz.com.br/) é o editor de cartas de personagem. A mesma pintura precisa funcionar como cena de fantasia quando aberta e como um gesto legível quando a carta é vista no celular.

## Por onde começar

| Quero… | Arquivo | Resultado |
| --- | --- | --- |
| Gerar uma pintura com outra IA | [Pedido para copiar](prompt.md) | Uma imagem vertical limpa, sem texto ou moldura |
| Definir o estilo de uma série | [Direção de arte](ilustracao.md) | Critérios para rosto, corpo, gesto, materiais, luz, magia e ambiente |
| Conferir a posição do rosto e das mãos | [Gabarito vertical](enquadramento.svg) | Áreas livres da carta e início do vidro em escala real |
| Corrigir uma imagem que saiu do estilo | [Revisão com exemplos](revisao.md) | Diagnóstico e pedidos de ajuste que preservam a identidade |
| Montar a carta com uma imagem pronta | [Leitura e montagem](ilustracao.md#leitura-da-carta) | Importação, ajuste do corte e inspeção na prévia |
| Conferir o desenho dos ramos | [15 matrizes elementais](molduras.md#matrizes-vetoriais) | Camadas SVG para Terra, Fogo, Água, Ar e suas combinações |
| Entender a origem das decisões | [Registro e medições](registro.md) | Histórico, critérios, versões e limites dos testes |

## O que enviar ao gerador

Se a IA puder ler arquivos, envie **o pedido e a ficha**. Se aceitar só uma mensagem, preencha o bloco de [prompt.md](prompt.md) e cole o texto completo. Se também aceitar imagens, use uma referência autorizada de acabamento e indique qual característica ela deve orientar. Recorte a interface antes de enviar uma carta como exemplo de pintura.

Se quiser reproduzir a composição da carta, importe a pintura pronta no editor. O editor aplica estrelas, coração, escudo, texto, vidro e filigrana. Usar uma matriz de moldura como referência da figura pode fazer a IA desenhar uma segunda borda.

## O que permanece entre as cartas

A silhueta e a expressão são desenhadas. A luz, a pressão dos dedos, o peso e a resposta de cada material dão credibilidade à cena. Em miniatura, a figura e o ponto de ação continuam visíveis quando se cobre a metade de baixo. Os ramos variam com os elementos e chegam aos quatro lados.

![Recorte técnico da moldura, com Terra e Ar nas laterais e Fogo e Água na base](detalhe.svg)

*As legendas e o fundo deste detalhe pertencem ao guia técnico.*

## Precedência e escopo

- **[Acervo TCG da v11](https://github.com/AbnerCruz/zkbooks/tree/0a0a8a8fd48ab4e11bbac7587a05aa680afc6174/TCG)** · Base artística aprovada para pintura, emblemas, iluminação, hierarquia e separador. A pintura quadrada e as coordenadas daquele fluxo são históricas.
- **v19 e v20** · O desenho dos ramos da v19 foi aprovado. A v20 preservou a estrutura e reforçou as características individuais dos elementos. As matrizes desta pasta registram essa execução.
- **Forja v21** · O editor recebe pintura vertical e aceita anexos Markdown. Para uma nova ilustração feita por outra IA, prevalecem o pedido autônomo e o [gabarito desta pasta](enquadramento.svg). O texto incorporado ao HTML é uma versão anterior do pedido.
- **Ficha de cada encomenda** · Define identidade, objetos, poderes e restrições. A direção artística orienta como representá-los. Os exemplos de revisão não acrescentam fatos à ficha.

[Registro inicial](https://github.com/AbnerCruz/Ecosystem/issues/1344) · [Revisão de ilustração](https://github.com/AbnerCruz/Ecosystem/issues/1346)

O escopo é a criação visual. Fichas e imagens experimentais ficam fora deste diretório, assim como regras e balanceamento. O [mapa do Abi](../../eco/README.md) e o [protocolo de desenvolvimento](../../governance/protocolo-estudo-desenvolvimento.md) continuam regendo os produtos. O Projeto A permanece uma proposta independente, sem mudança no catálogo, na Conta Abi, no Abihub, no Fantasy ou no Atlas Forge.
