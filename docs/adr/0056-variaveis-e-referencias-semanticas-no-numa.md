# ADR-0056 — Variáveis e referências semânticas em `.md` no Numa (`@Nome = valor`, `@Nome`)

## Status

Proposto. Implementação sob a missão #1107, em que o proprietário dispensou o G2 como pré-requisito; **o G2 não foi aprovado** e este ADR não o substitui. Muda sintaxe de escrita, identidade de dados e leitura/exportação de um Product (NN-011), por isso fica Proposto. **Nenhuma decisão DP-NUM-* do proprietário é respondida aqui**; as hipóteses de trabalho estão declaradas e marcadas como tais.

## Contexto

O mandato do Numa 1.0 ([10 §3](../product-plans/numa-dinamico/dossie/10-Mandato-Numa-1.0.md)) exige como prova: declarar `@PersonagemA = Claudio`, usar `@PersonagemA` no editor, ver `Claudio` na leitura e na exportação, manter a vinculação e reutilizá-la em outras notas. O dossiê [05](../product-plans/numa-dinamico/dossie/05-Autoria-semantica-e-linguagem.md) e o [09 §7 e §9](../product-plans/numa-dinamico/dossie/09-Confronto-e-reconsolidacao-arquitetural.md) fixam as invariantes (identidade separada de nome e valor; não substituir texto globalmente; diagnóstico em vez de vazio; Markdown puro continua válido). O backlog da auditoria NUM-R04 ([PRIORIDADES #1](../proposals/numa-1107-lab/audit-num-r/PRIORIDADES.md)) a coloca no caminho crítico. AGENTS §1.2/ADD-0033: recurso novo de escrita é sintaxe `.md`; nada da simulação visual volta; `.urbe/mapa.json` e `.urbe/mundo.json` não são tocados.

## Problema

Dar a uma informação nomeada uma identidade durável, referenciável de qualquer nota, resolvida só na leitura e na saída, sem metadados frágeis, sem segunda fonte de verdade (NN-001), sem quebrar nota alguma existente e sem blocos ` ```calculo `/formulários mudarem de comportamento.

## Opções

1. **Substituição de texto** (`Replace("@PersonagemA", "Claudio")`) na leitura. Rejeitada pelo dossiê 05 §8: colide com e-mails, URLs, código, escapes; perde identidade.
2. **ID opaco no texto do consumidor** (`@[sym-ab12]`). Preciso, mas ilegível e não portável; um editor externo ou a Fonte mostra lixo.
3. **Nome legível no consumidor; identidade na declaração, por marcador de bloco** (`@Nome = valor ^sym-xxxx`), com renomeação transacional dos consumidores. Reusa o marcador `^id` que o Numa já entende (`EmbedFragments`).
4. Banco/arquivo estruturado para variáveis (dossiê 05 §5). Fora desta fatia: variável simples vive no Markdown.

## Decisão

Proposta: opção 3. **Hipóteses de trabalho (não são decisões do proprietário):** H1 o escopo de uma declaração é a nota e, quando o nome é único, o vault; H2 valores são texto; H3 a declaração sai da página na leitura/exportação; H4 a autoridade da identidade é a nota (DP-NUM-03 continua aberta, ver abaixo).

### Sintaxe

- **Declaração:** uma linha, até 3 espaços de recuo, `@Nome = valor`. Nome: letra (qualquer alfabeto) ou `_`, depois letras, dígitos ou `_`; comparação ordinal, sensível a maiúsculas. `=` seguido de `=` não é declaração. Valor: o resto da linha, sem espaços nas pontas; entre aspas (`"…"`, com `\"` e `\\`) preserva espaços. O valor pode conter outras referências (`@Saudacao = Olá, @Nome`). Fecho opcional: marcador `^sym-xxxxxxxx` e selos `{ia:"…"}`, nessa ordem.
- **Uso:** `@Nome` no texto. Não é uso: depois de letra, dígito, `_`, `@`, `\` ou `/` (e-mail, `medium.com/@x`); dentro de front matter, cercas e código em linha, `%%comentário%%`, fórmulas, destino de link, endereços, tags HTML e `[[wikilinks]]`. `\@Nome` é um arroba literal (a leitura mostra `@Nome`).
- **Reservadas (não resolvem, texto fica como escrito, diagnóstico informativo):** `@Nome.Campo` (objetos) e `@Nome(…)` (funções), para que a gramática futura não mude silenciosamente o sentido de notas existentes.

### Identidade (NN-001, NN-019)

Um único lugar guarda a identidade: o **marcador `^sym-…` da linha de declaração, dentro da nota**. `SymbolId = "{noteId}/{marcador}"`, onde `noteId` é o id de documento do Numa (já estável por `DocumentStore`/`.urbe/notas.json`; não é caminho nem nome). É distinto do nome (muda na renomeação), do valor (muda no Inspector futuro) e do caminho (mover não muda). Declaração sem marcador tem identidade **provisória** `"{noteId}/~{Nome}"`, e o índice avisa; a renomeação a ancora. O índice é projeção reconstruível dos arquivos; nada novo é persistido. Mapeamento futuro para `ResourceRef` ([Eco 17](../eco/17-Contratos.md)): provider `numa`, tipo `semantic-symbol`, ID opaco = `SymbolId`, modalidade viva; revisão = revisão da nota. Isto é um candidato, não esquema publicado.

### Escopo e resolução

1. Declaração na própria nota vence (sombreamento); duas na mesma nota é ambiguidade.
2. Senão, a única declaração do nome no vault; mais de uma é **ambígua** (nunca se escolhe).
3. Nenhuma: **ausente**. Pasta não é escopo de projeto (dossiê 05 §6): projeto continua indefinido e não entra.
4. Valor resolve no escopo da nota que declara; referência dentro de valor segue as mesmas regras; **ciclo** é diagnosticado em todas as declarações envolvidas e as referências dependentes ficam como escritas.

### Mover, copiar, renomear, excluir, restaurar

- **Mover/renomear nota:** o `noteId` não muda, logo a identidade e os consumidores continuam.
- **Copiar nota:** a cópia tem outro `noteId`; internamente sombreia; para as outras notas o nome vira **ambíguo** (diagnóstico), nunca resolve para a cópia por acaso.
- **Excluir nota:** consumidores passam a **ausentes** (diagnóstico; texto como escrito). **Restaurar** devolve o mesmo `noteId` e tudo volta a resolver.
- **Renomear a variável:** plano puro (`SemanticRename.Plan`) com as edições por nota (antes/depois) reescrevendo a declaração e só os usos que resolvem para ela; recusa nome inválido, igual ou já declarado. Não toca o valor nem o marcador; ancora a declaração provisória. O plano tem `Inverse()` (desfazer) e `StillApplies` (nada mudou nesse meio tempo). **Quem grava é o caminho verificado de escrita**: `SemanticMutations` aplica o plano pelo `NoteMutationService` (revisão esperada por nota, recusa prévia do plano inteiro, reversão se uma gravação falhar); este ADR não cria caminho de escrita novo.
- **Alterar o valor** é editar a linha da declaração; referências não mudam.

### Diagnósticos

`Missing`, `Ambiguous`, `Cycle`, `BrokenValue` (valor depende de algo inválido), `DuplicateDeclaration`, `DuplicateAnchor`, `EmptyValue`, `Reserved`, `Unanchored` (info). Aparecem no painel Conexões ("Referências · n") e como sublinhado de aviso no bloco em edição. Leitura e exportação nunca trocam por vazio ou zero: o texto fica como escrito.

### Leitura e exportação

Leitura e exportação trocam a referência pelo valor e **retiram a linha de declaração** (H3). O valor entra como texto: a pontuação é codificada em pontuação privada que `MarkdownEngine.Render` só decodifica depois de interpretar a nota (e `& < >` voltam escapados), de modo que `**`, `#`, `[]`, `$` e HTML dentro de um valor nunca viram marcação. Toda exportação já lê a nota por `PublicationSourceCatalog.Read` (HTML, curso, slides, EPUB, DOCX/ODT/PPTX, revisão, vídeo): a resolução ocorre ali, sobre os valores do estado do `DocumentStore` naquele instante, e a fonte permanece intacta. Ao exportar uma parte de uma nota (fragmento), os nomes são buscados no escopo da nota inteira.

### Compatibilidade

Texto sem `@` não é lido. Blocos ` ```calculo `, `dados`, formulário, `{{campo}}` do `NoteTemplateEngine` e `$propriedade` do `NoteProgress` ficam intactos (estão em cercas ou têm outra sintaxe); a ponte entre blocos ` ```calculo ` e `@Nome` entrou depois, somente leitura (`e3064e698`; ver `SEMANTICS.md`): o bloco lê declarações numéricas e a dependência fica no grafo, sem declarar nem escrever variável semântica. Um `@algo` solto (por exemplo uma conta de rede social) passa a ter diagnóstico de ausente; o remédio é `\@algo`; a leitura e a exportação o mostram igual a antes.

## Consequências

- Boa: usuário escreve `@PersonagemA chegou…` em qualquer nota, vê `Claudio` na leitura e nas exportações; a fonte é `.md` legível; nenhum arquivo novo.
- Custo: o índice relê notas com `@`; `PublicationSourceCatalog` constrói um índice por revisão do store (só notas alteradas são varridas).
- Limite honesto: o marcador é inserido depois que o editor salva (nunca ao ler), pelo `NoteMutationService`; enquanto um bloco da nota está sendo escrito, ou em nota com selo de IA, a identidade fica provisória até o próximo salvamento ou até a renomeação.
- Pontuação privada (U+E221..U+E27E) pode aparecer em consumidores de texto que não passam pelo motor (por exemplo a narração da linha do tempo de vídeo) quando um valor tem pontuação.

## Alternativas rejeitadas

Opções 1, 2 e 4 acima; chaves duplas `{{ }}` (já são placeholders de modelo); `$nome` (já é propriedade de progresso).

## Decisões em aberto para o proprietário (não respondidas)

- **DP-NUM-03**: autoridade da identidade; aqui o marcador na nota + `noteId` local, compatível com `.urbe/notas.json`; um ID de recurso Eco substituiria o `noteId` sem mudar a sintaxe.
- Escopo: visibilidade no vault por padrão (H1) versus privado por padrão; definição de projeto; qualificação `Nota.Nome` para resolver ambiguidade.
- Tipos, objetos e campos, derivados, funções, banco (níveis 2–5 do dossiê 05): fora.
- Exibir ou ocultar a declaração na leitura (H3).

## Referências

NN-001, NN-002 (nenhuma ligação com Lunet2D), NN-005, NN-009, NN-011, NN-017/ADD-0035 (nada validado em aparelho), NN-019; AGENTS §1.2, ADD-0028, ADD-0033; dossiê 05, 09 §7 e §9, 10 §3; [Eco 17](../eco/17-Contratos.md); `apps/urbe/docs/csharp/SEMANTICS.md`.
