# Numa Dinâmico — dossiê de estudos

**Data:** 27/11/2026. **Estado:** consolidação de discussões e auditorias; não é ordem de implementação nem especificação aprovada. **Repositório:** AbnerCruz/Ecosystem, `apps/urbe`. A auditoria mais recente inventariou a árvore `beacec62cac3f2b1cfc0ca7e78b23ab04e7cd582` da main. Esse hash é o da árvore retornada pela API, não uma comprovação do hash do commit (corrige a nomenclatura usada na conversa). As inspeções anteriores foram realizadas na main em momentos diferentes.

## Sequência de leitura

| Relatório | Tema | Continuidade |
|---|---|---|
| [01](01-Numa-versus-Excel.md) | Numa × Excel: dados, cálculo e produtividade | Estabelece a capacidade computacional atual e as lacunas tabulares. |
| [02](02-Numa-empresarial.md) | Uso empresarial e adaptabilidade | Aplica essas capacidades a operações reais; revela requisitos de dados, segurança e personalização. |
| [03](03-Banco-de-dados-e-Inspector.md) | Persistência estruturada, entidades e Inspector | Distingue banco, índices, propriedades, relações e ferramentas de inspeção. |
| [04](04-IDE-e-execucao.md) | Editor de código, IDE, HTML e execução isolada | Mostra os limites da programação convencional no Numa e suas conexões com o restante do produto. |
| [05](05-Autoria-semantica-e-linguagem.md) | Variáveis, referências, objetos, tipos, funções e documentos | Formaliza a intenção original do proprietário sem confundi-la com uma nova linguagem geral. |
| [06](06-Numa-dinamico-e-interativo.md) | Dinamismo, reatividade, interatividade e visão de produto | Diferencia os comportamentos necessários e os que devem permanecer estáticos. |
| [07](07-Estudo-de-referencias-e-alternativas.md) | Pesquisa externa e alternativas técnicas | Confronta referências maduras, riscos, motores e opções de persistência. |
| [08](08-Auditoria-interna-integral-por-subsistemas.md) | Anatomia e relações internas do Numa atual | Mapeia subsistemas, dados, caminhos de gravação, projeções, integrações e tensões com a proposta. |
| [09](09-Confronto-e-reconsolidacao-arquitetural.md) | Síntese do confronto, decisões e validação | Integra os relatórios anteriores em uma direção de evolução verificável, com dependências e gates. |

## Como interpretar

- **OBSERVADO:** implementação, contrato ou comportamento explícito encontrado no código consultado. Não equivale a teste executado.
- **DOCUMENTADO:** direção registrada no roadmap ou em um plano; não equivale a implementação.
- **NÃO IDENTIFICADO:** capacidade não encontrada no recorte auditado; não prova inexistência absoluta em toda versão ou branch.
- **PROPOSTA:** sugestão arquitetural, sintaxe ou experiência ilustrativa; não implica aprovação.
- **RISCO:** hipótese fundamentada que exige teste antes de ser tratada como falha reproduzida.
- **VALIDAÇÃO:** prova ainda necessária ou teste a executar.

A sequência registra todo o conteúdo técnico substantivo discutido: argumentos, exemplos, matrizes, avaliações qualitativas, referências, limites e mudanças de posição. Os widgets interativos e ilustrações da conversa são representados por Markdown, dados, fórmulas, código ou diagramas textuais; não são screenshots nem aplicativos executáveis. Não se trata de transcrição literal das mensagens. A auditoria inventariou 431 arquivos C# de implementação e 483 de testes, mas inspecionou seletivamente os contratos centrais, não cada linha. Nenhum código do Numa foi alterado, compilado ou executado nesta consolidação. As fontes internas apontam para main e podem evoluir; fixe o commit correspondente antes de iniciar trabalho de implementação.

## Intenção original do proprietário

O Numa deve deixar de depender predominantemente de uma concepção estática de documento. A informação pode ser dinâmica e interativa em qualquer atividade, inclusive escrita de histórias, sem exigir que o usuário entre num modo de programação. Exemplo dado: `@PersonagemA = Claudio`; no editor, `@PersonagemA é branco de olhos azuis`; na leitura e nos exports, `Claudio é branco de olhos azuis`. Um Inspector inspirado em game engines facilita criação, localização e manipulação; o banco de dados aumenta a capacidade de estruturar e relacionar informações. A expressão “linguagem de programação” foi empregada entre muitas aspas, como analogia a lógicas e declarações reutilizáveis, não como mandato de criar um compilador ou linguagem Turing-completa. O estudo deve ser crítico, sem validação automática, e confrontar o Numa consigo mesmo antes de propor mudanças.

## Invariante transversal

Preservar a liberdade de escrever texto comum, os arquivos reais, a identidade das fontes e a separação entre conteúdo, projeções e operações. Dinamismo é opcional; a infraestrutura deve ser capaz de manter referências, dependências e interatividade sem exigir que toda informação seja viva, sem misturar estados privados, e sem efeitos colaterais implícitos. A arquitetura precisa garantir consistência sem depender da IA.


## Atualização de direção de produto

**Leia também [10 — Mandato Numa Dinâmico 1.0](10-Mandato-Numa-1.0.md).** Este documento prevalece sobre as recomendações de escopo e arquitetura anteriores onde houver conflito. Os estudos permanecem como evidência e leitura obrigatória.
