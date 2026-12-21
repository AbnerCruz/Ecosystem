# O que é o Urbe — direção do cliente C#

> **Atualização do proprietário — 01/11/2026:** os requisitos atuais de consolidação são os do [plano Numa 2.5](../../../../docs/product-plans/urbe/Numa_Consolidacao_2.5.md), incluindo editor confiável como bloqueador de prontidão e **Publicações no lugar do Editor de Páginas**. O plano prevalece sobre descrições antigas deste arquivo quando conflitarem; IDs UC e evidências históricas são preservados. O novo estúdio referencia notas reais do vault e usa as operações canônicas de edição, sem cópia autoral em seus metadados. A seção 17 do plano registra a execução em andamento; nenhum CST se fecha por referência a uma implementação histórica.

> **Autoridade:** DEC-0051 / [ADD-0028](../../../../docs/governance/addenda/ADD-0028-urbe-sem-simulacao-visual.md) e [ADR-0034](../../../../docs/adr/0034-urbe-sem-simulacao-visual.md) (ordem do proprietário, 2026-10-22), sobre DEC-0043 / [ADD-0020](../../../../docs/governance/addenda/ADD-0020-urbe-e-a-1-8-4-nativo-sem-web.md) e [ADR-0032](../../../../docs/adr/0032-urbe-ui-nativa-sem-webview.md). Escopo e estado dos itens: [`ROADMAP.md`](ROADMAP.md). Este documento descreve o produto; não registra andamento.

## 1. O Urbe são as suas notas

O Urbe guarda **as suas notas em Markdown numa pasta real** do aparelho. Cada nota é um arquivo `.md` comum, que qualquer outro programa abre.

**A tela do Urbe passa a ser a Área de trabalho** (DEC-0053, [ADD-0030](../../../../docs/governance/addenda/ADD-0030-urbe-area-de-trabalho.md)). Cada projeto (uma pasta do topo) é uma caixa de vidro com borda colorida e um catálogo em grid das suas notas e arquivos, e o Explorer vira uma barra lateral em árvore. Até a primeira fatia, o Explorer ocupa a tela. Ele mostra as pastas, as notas e os outros arquivos do vault. O resto abre por cima:

| Peça | O que faz |
|---|---|
| Explorer | Árvore de pastas e arquivos; busca; seleção múltipla; mover, agrupar, renomear, duplicar e mandar para a lixeira |
| Editor | Visual e Fonte, barra de Markdown, propriedades, estatísticas, sugestão de `[[link]]`, abas, versões anteriores |
| Busca e paleta | Abrir nota pelo nome ou texto; todos os comandos do Urbe |
| Assistente | Agentes de IA que pesquisam, escrevem e organizam o vault |
| Páginas | Sites, páginas e livros feitos a partir das notas |
| Configurações | Personalização, plugins, backups, importação, exportação, tutorial |

Na abertura, o app volta direto para a última nota que estava aberta.

**A simulação visual saiu do produto** (DEC-0051). O mundo procedural, a cidade (notas como casas, pastas como bairros, links como ruas) e a vida (moradores, fauna, clima) eram a interface da 1.8.4-beta e da beta 2.0 até a beta.14. Na prática, ficaram pesados e limitados por espaço. O estado com a simulação está congelado no ramo `urbe-simulacao-congelada`, até o proprietário decidir como substituí-la. Nenhuma parte dela volta sem nova ordem dele.

**No lugar da simulação, conexões calmas** (DEC-0052, [ADD-0029](../../../../docs/governance/addenda/ADD-0029-urbe-conexoes-no-lugar-da-simulacao.md)). Não é o grafo de forças do Obsidian, mas um céu à noite:

- cada nota fica sempre no mesmo lugar;
- pontos de luz suaves, com a cor da pasta;
- quase nada se move;
- tocar numa nota mostra as suas ligações.

Primeiro vem o painel **Conexões** da nota aberta, depois a **constelação** do vault, como uma tela para passear. Nunca a base do app.

**A 1.8.4 deixou de ser referência** (DEC-0059, [ADD-0033](../../../../docs/governance/addenda/ADD-0033-urbe-sem-paridade-com-a-1-8-4-e-sem-limitadores.md), 29/10/2026). O Urbe amadureceu e segue o que é melhor para quem usa: nada é mantido igual à 1.8.4 por ser legado, e os oráculos dela são testes de regressão que mudam com as melhorias. A leitura de vaults antigos continua, porque são dados da pessoa. A experiência não ganha limitadores para contornar problemas; um limite inevitável fica no máximo possível e é explicado. (Antes: referência de essência, não de defeitos, DEC-0045/ADD-0022.)

**Dados.** Id, datas e pastas das notas ficam em `.urbe/notas.json`. Os arquivos da cidade num vault antigo (`.urbe/mapa.json`, `.urbe/mundo.json`) são lidos uma vez e nunca apagados nem reescritos.

## 2. Tecnologia

C# Avalonia em **Android, Windows e Web**, sem WebView, HTML ou CSS como camada de interface (ADR-0032 e ADR-0058).
Android continua primeiro. DEC-0075-B adicionou o head Web em Avalonia.Browser; ele não é Blazor nem PWA e começa com
vault privado à origem em OPFS. iOS e macOS assinado aguardam conta Apple autorizada.

O domínio fica em `Urbe.Core`: vault, notas, Markdown, editor visual, páginas e livros, matemática, assistente. A interface
fica em `Urbe.Client` (Avalonia), com os heads `Urbe.Android`, `Urbe.Desktop` e `Urbe.Browser`. A casca Blazor antiga
continua retirada (UC-34).

A experiência de usuário segue [`UX.md`](UX.md) (ADD-0026) e o desempenho vem primeiro (ADD-0024).

## 3. Para onde o Urbe vai (direção do proprietário)

Nas palavras do proprietário, o Urbe não deve ser só "um editor de texto como o antigo", mas **"um criador e produtor de artefatos que funciona em cima de todo o sistema de edição de texto"**. O **editor Visual** é a peça central dessa produção.

Na prática, os artefatos são o que o `Urbe.Core` já sabe produzir a partir das notas: **páginas, sites e livros** (blocos, layout livre, modelos, temas), **composições** prontas para imprimir e **documentos com matemática**. Cada melhoria entra como item próprio do roadmap.

Decisões de 13/10/2026 (DEC-0045):

- recursos novos de escrita (comentários, tags estilizadas, blocos aninhados) se expressam como **sintaxe Markdown** no próprio arquivo;
- **composições passam a ser páginas**, sob o editor de páginas;
- modelos de nota e componentes reutilizáveis são **um conceito só**.

**Grafos como artefatos visuais (UC-88, ADR-0040, 24/10/2026).** Além da escrita linear, o Urbe incorpora um editor espacial livre: cartões de texto, arquivos e pastas do vault, relações autorais e `![[grafo]]` navegável. Projeções automáticas da hierarquia e vínculos e grafos observáveis de agentes são etapas posteriores. A ferramenta não substitui a Constelação (UC-72) nem reintroduz a simulação congelada; ver [GRAPHS.md](GRAPHS.md).\n\nA ideia de "Urbe como sistema operacional" (cada pasta como um ambiente de trabalho) é **exploração**, a ser provada pelo uso.
