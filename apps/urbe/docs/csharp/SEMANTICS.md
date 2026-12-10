# Variáveis e referências semânticas (fatia 1)

Estado: implementação da proposta [ADR-0056](../../../../docs/adr/0056-variaveis-e-referencias-semanticas-no-numa.md) (Proposto; G2 dispensado, não aprovado). Missão #1107. **Nada foi validado em aparelho** (ADD-0035): tudo abaixo é teste automatizado ou captura headless.

## Uso

```md
@PersonagemA = Claudio ^sym-aaaa1111      (numa nota; o marcador é a identidade)
@PersonagemA chegou às muralhas.           (em qualquer outra)
```

Leitura e exportação mostram `Claudio chegou às muralhas.` A declaração sai da página. Referência sem declaração, ambígua ou em ciclo fica como escrita, com diagnóstico. `\@x` é um arroba literal. Regras completas: ADR-0056.

## Onde está

| Peça | Arquivo |
|---|---|
| Sintaxe (declaração, uso, escapes, regiões protegidas) | `Urbe.Core/Semantics/SemanticSyntax.cs` |
| Índice, identidade, escopo, valores, ciclos, diagnósticos | `Semantics/SemanticIndex.cs`, `SemanticIndexCache.cs` |
| Leitura/exportação, valor como texto | `Semantics/SemanticText.cs`, decodificação em `MarkdownEngine.Render` |
| Marcadores, renomeação (plano + desfazer) | `Semantics/SemanticEdits.cs` |
| Gravação do plano e do marcador pelo caminho verificado (`NoteMutationService`) | `Semantics/SemanticMutations.cs` |
| Exportações (HTML, curso, slides, EPUB, DOCX/ODT/PPTX, vídeo) | via `PublicationSourceCatalog.Read` |
| Editor (destaque, aviso), Fonte, leitura, painel, comandos | `MarkdownSyntax` (`Spans`, `SemanticSpans`), `MarkdownTextPresenter`, `VisualSurface.SemanticReading`, `ConnectionsPanel`, `MainView.Semantics.cs`, comandos `semantic.rename` e `semantic.rename.undo` |
| Grafo reativo (declaração → consumidores, invalidação seletiva, ciclos) e Inspetor | `Semantics/SemanticGraph.cs`, `Semantics/SemanticInspector.cs`, `Urbe.Client/SemanticInspectorPanel.cs` (comando “Inspetor semântico (@Nome)”, painel ao lado do editor como Conexões) |
| Atualização seletiva (consumo de `SemanticGraph.Between`) | `Semantics/SemanticChangeFeed.cs` (Core), `MainView.Semantics.cs` (`RefreshSemanticDependents`, `SemanticRefreshes`, `SemanticsInvalidated`), `VisualSurface.RefreshSemanticReading` |
| Ponte com `calculo` (Numa Dinâmico): bloco lê `@Nome` numérico, dependência no grafo, diagnósticos, linha do Inspetor | `Semantics/SemanticCalc.cs` (varredura dos blocos, número canônico, substituição), `SemanticIndex.CalcBlocksOf`/`CalcDiagnostics`, `SemanticGraph` (`SemanticConsumer.CalcBlockId`, `SemanticInvalidation.Blocks`), `SemanticInspector` (`CalcConsumers`), `SemanticText.Render`, `Calculator.Line` (erro de `@` não resolvido), `SemanticInspectorPanel` (seção “Blocos de cálculo”) |
| Testes | `Urbe.Core.Tests/Semantics/SemanticCalcTests.cs`, `Urbe.Client.Tests/SemanticCalcUiTests.cs`, `Urbe.Core.Tests/Semantics/SemanticChangeFeedTests.cs`, `Urbe.Client.Tests/SemanticChangeUiTests.cs`, `Urbe.Core.Tests/Semantics/SemanticGraphTests.cs`, `SemanticInspectorTests.cs`, `Urbe.Client.Tests/SemanticInspectorUiTests.cs`, `Urbe.Core.Tests/Semantics/SemanticsTests.cs`, `Urbe.Core.Tests/Semantics/SemanticMutationTests.cs`, `Urbe.Client.Tests/SemanticReferencesUiTests.cs`, `SemanticRenameUiTests.cs` |
| Capturas (phone 412x860, desktop) | `docs/proposals/numa-1107-lab/semantics/` |

## Os 12 critérios de dossiê 09 §9

| # | Critério | Estado | Evidência |
|---|---|---|---|
| 1 | Identidade persistente independente de nome/valor | **Coberto** (nome, valor, caminho); provisória sem marcador | `ADeclarationIsFound…`, `ChangingTheValue…`, `RenamePropagates…`, `MoveDeleteAndRestore…` |
| 2 | Editor reconhece a referência e preserva a fonte | **Coberto** no editor Visual (bloco em edição) e na Fonte de texto inteiro (só `@Nome`, o resto fica texto puro); **não** nos blocos que não estão em edição nem na Fonte por blocos (nota longa) | `SemanticReferencesUiTests`, `SemanticReferences_AreDrawnInTheFonteView…`, capturas |
| 3 | Inspector altera o valor na fonte autorizada | **Parcial**: Inspetor semântico **somente leitura** (identidade `{noteId}/{marcador}`, valor atual, nota declarante, dependências, consumidores por nota/bloco/linha, diagnósticos ausente/ambígua/ciclo); **não altera** o valor (alterar = editar a linha da declaração; nenhum caminho de escrita novo) | `SemanticInspectorTests`, `SemanticInspector_*` (UI) |
| 4 | Duas notas atualizam conforme política de leitura/rascunho | **Parcial**: leitura usa o texto na tela da nota aberta e o estado salvo das outras; atualizam ao salvar | `PublicationsReadTheValues…`, `ChangingTheValue…` |
| 5 | Alterar valor não apaga as referências | **Coberto** | `ChangingTheValueKeepsIdentityAndReferences` |
| 6 | Salvamento preserva bytes/semântica e autoria protegida | **Parcial**: ler nunca grava (bytes idênticos na UI); marcador e renomeação só gravam pelo `NoteMutationService` (revisão esperada, histórico, autoria protegida); notas com selo de IA não são alteradas pelo marcador nem pela renomeação (recusa, nada gravado) | `SemanticAnchor_IsAddedAfterTheEditorSaves…`, `AnchoringAdds…`, `AnchoringSkips…` |
| 7 | Fechar/reabrir mantém o estado | **Coberto** (reconstrução do índice a partir dos arquivos; vault reaberto na UI) | `ReopeningRebuilds…`, `SemanticReferencesUiTests` |
| 8 | Renomear mantém consumidores; colisões diagnosticadas | **Coberto**: plano, desfazer, recusa por nome tomado/inválido; comando “Renomear referência @Nome” (Comandos) grava todas as notas pelo caminho verificado, com recusa prévia de nota alterada e reversão se uma gravação falhar; “Desfazer renomeação de referência” | `RenamePropagates…`, `RenameToATaken…`, `RenameAnchors…`, `RenameWritesEveryNote…`, `AFailureMidway…`, `SemanticRename_…` |
| 9 | PDF, DOCX, EPUB e HTML mostram o valor | **Coberto**: HTML, EPUB, DOCX, ODT, PPTX e PDF com teste próprio (valor mostrado, `@Fantasma` como escrito) | `ThePublicationHtml…`, `TheEpub…`, `TheDocx…`, `TheOdt…`, `ThePptx…`, `Pdf_ShowsTheValue…` |
| 10 | IA localiza e manipula por ID mediante permissão, com diff | **Não coberto** (área de mutação é de outro agente) | — |
| 11 | Referência inexistente gera diagnóstico explícito | **Coberto** (ausente, ambígua, ciclo, valor quebrado; editor e painel) | `MissingAmbiguousAndCycle…`, UI |
| 12 | Notas comuns, e-mails, código, Markdown existente continuam | **Coberto** nos casos testados (front matter, cercas, `calculo`, e-mail, URL, `\@`); sem varredura de um vault real | `OrdinaryText…`, `ExistingMarkdownIsUntouched` |

## Ponte `calculo` ↔ `@Nome` (Numa Dinâmico)

```md
@Preco = 12,5 ^sym-pppp0001      (numa nota)
```

Em outra nota (ou na mesma), o bloco lê o número:

```calculo
total = @Preco * 4
```

- **Coberto:** uma linha de ` ```calculo ` pode escrever `@Nome`; vale a declaração **numérica** (`12`, `-3,5`, `1.000,50`, `1,000.50`; um separador isolado é decimal, vários iguais são milhar). Valor que é outra referência (`@B = @A`) é seguido. Na leitura e em todas as exportações que passam por `SemanticText` (HTML, EPUB, DOCX, ODT, PPTX, PDF, curso, slides) a linha mostra o número no lugar de `@Nome` e o resultado calculado; **o texto da nota continua com `@Nome`** (nenhum caminho de escrita novo; testes comparam os bytes).
- **Grafo:** cada `@Nome` resolvido num bloco é uma aresta declaração → bloco (`SemanticConsumer.CalcBlockId`, id `{nota}#calculo:{linha da cerca}`). Mudar o valor de `@A` invalida o bloco e a nota (`SemanticInvalidation.Blocks`/`Notes`); nome que surge ou some alcança os blocos que o escreveram; mudança que não toca declaração não toca bloco. A leitura da nota aberta é redesenhada pelo mesmo caminho de antes (`RefreshSemanticReading`).
- **Diagnósticos (nunca exceção, nunca zero):** ausente, ambíguo, valor em ciclo (“ciclo @A → @B → @A”) e valor não numérico (`CalcNotNumeric`: texto, `%`, unidade, expoente). Aparecem no Inspetor (aviso com a linha) e em `DiagnosticsOf`; a linha do bloco mostra o erro “@Nome: sem valor numérico” e as outras linhas continuam calculando.
- **Inspetor:** nova seção somente leitura “Blocos de cálculo · N” (nota, bloco n, linha, trecho) separada dos consumidores de texto; nomes usados só em bloco entram na lista de nomes da nota (marcados com problema quando o valor não é número).
- **Não coberto:** unidade/percentual/data como valor (só número puro); a linha do bloco aparece com o número no lugar de `@Nome` (não há exibição “@Nome = 12,5” lado a lado); um `@Nome` não resolvido numa linha de **atribuição** (`x = @F + 1`) deixa `x` indefinido e linhas seguintes que o usam podem simplificar simbolicamente em vez de errar; `@Nome` não é gravado pelo cálculo (o bloco não declara variável semântica nem escreve valor); o bloco não tem identidade durável (o id usa a linha); sem edição do valor pelo Inspetor; blocos de nota em edição/Fonte continuam mostrando o texto como escrito; o assistente (`AssistantCalcTools`) e o `PublicationReview` sobre texto bruto não resolvem `@`; sem validação em aparelho (testes headless e capturas `docs/proposals/numa-1107-lab/semantics/native-semantic-calc-*`). O ADR-0056 (Proposto) ainda diz “não há ponte”; reconciliar quando o ADR for revisado.

## Lacunas conhecidas

- Marcador: inserido após o salvamento do editor (`Editor.Saved`), pelo caminho verificado, nunca ao ler. Não é inserido enquanto um bloco da nota está sendo escrito (nem com alterações não salvas); fica provisório até o próximo salvamento. Nota com selo de IA `{ia:…}` não recebe marcador (fica provisório). A gravação do marcador pode se fundir à versão do editor na janela de 5 s do histórico. Notas alteradas por outros caminhos (plugin, Assistente, sync, importação) não são ancoradas automaticamente.
- Renomear: plano feito sobre o texto salvo (o editor salva antes); nota com selo de IA ou alterada fora do app recusa o plano inteiro. O desfazer só vale enquanto nenhuma das notas mudou depois. Não há atalho de teclado nem item no menu da nota (só Comandos); o seletor lista todas as declarações do vault.
- Fonte por blocos (nota longa) usa o desenho do Visual e não foi alterada; o destaque na Fonte vale para a caixa de texto inteiro. Sem destaque nos blocos que não estão em edição; sem tipos, objetos, funções, banco; reatividade com `calculo` só leitura (seção acima).
- Valores são texto (só o bloco `calculo` os lê como número); sem tipos nem unidades. Sem qualificação `Nota.Nome`.
- Pontuação privada pode vazar para consumidores de texto fora do motor (narração de vídeo).
- Custo em Android real não medido; nenhuma validação em aparelho (testes headless).
- Inspetor: somente leitura, sem editar valor; a invalidação (`SemanticGraph.Between`) é conservadora (nomes que surgem/somem alcançam todos os usos do nome). Ela é consumida a cada `NotesChanged`: só a leitura, o painel Conexões e o Inspetor **da nota aberta, e só se visíveis**, são redesenhados quando essa nota é declaradora ou dependente de uma declaração que mudou (nota sem relação não é tocada; edição que não muda declaração não toca nada; nenhum caminho de escrita novo). Não há ainda atualização das outras abas/notas abertas em segundo plano nem do destaque no editor em modo de escrita (o texto na tela continua valendo para a nota aberta); sem seleção por cursor (escolhe-se o nome no painel); sem validação em aparelho.
