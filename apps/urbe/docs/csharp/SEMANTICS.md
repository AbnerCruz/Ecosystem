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
| Exportações (HTML, curso, slides, EPUB, DOCX/ODT/PPTX, vídeo) | via `PublicationSourceCatalog.Read` |
| Editor (destaque, aviso), leitura, painel | `MarkdownSyntax`, `MarkdownTextPresenter`, `VisualSurface.SemanticReading`, `ConnectionsPanel`, `MainView.Semantics.cs` |
| Testes | `Urbe.Core.Tests/Semantics/SemanticsTests.cs`, `Urbe.Client.Tests/SemanticReferencesUiTests.cs` |
| Capturas (phone 412x860, desktop) | `docs/proposals/numa-1107-lab/semantics/` |

## Os 12 critérios de dossiê 09 §9

| # | Critério | Estado | Evidência |
|---|---|---|---|
| 1 | Identidade persistente independente de nome/valor | **Coberto** (nome, valor, caminho); provisória sem marcador | `ADeclarationIsFound…`, `ChangingTheValue…`, `RenamePropagates…`, `MoveDeleteAndRestore…` |
| 2 | Editor reconhece a referência e preserva a fonte | **Coberto** no editor Visual (bloco em edição); **não** na Fonte nem nos blocos que não estão em edição | `SemanticReferencesUiTests`, capturas |
| 3 | Inspector altera o valor na fonte autorizada | **Não coberto** (não há Inspector; alterar = editar a linha) | fatia 2 do backlog |
| 4 | Duas notas atualizam conforme política de leitura/rascunho | **Parcial**: leitura usa o texto na tela da nota aberta e o estado salvo das outras; atualizam ao salvar | `PublicationsReadTheValues…`, `ChangingTheValue…` |
| 5 | Alterar valor não apaga as referências | **Coberto** | `ChangingTheValueKeepsIdentityAndReferences` |
| 6 | Salvamento preserva bytes/semântica e autoria protegida | **Parcial**: ler nunca grava (bytes idênticos na UI); marcadores toleram selos `{ia:…}`; não há gravação nova neste código | `SemanticReferencesUiTests`, `AnchorsAreAdded…` |
| 7 | Fechar/reabrir mantém o estado | **Coberto** (reconstrução do índice a partir dos arquivos; vault reaberto na UI) | `ReopeningRebuilds…`, `SemanticReferencesUiTests` |
| 8 | Renomear mantém consumidores; colisões diagnosticadas | **Coberto no núcleo** (plano, desfazer, recusa por nome tomado/inválido); **sem comando na interface** | `RenamePropagates…`, `RenameToATaken…`, `RenameAnchors…` |
| 9 | PDF, DOCX, EPUB e HTML mostram o valor | **HTML, EPUB, DOCX testados**; ODT/PPTX/PDF usam o mesmo `catalog.Read` mas **sem teste próprio** | `ThePublicationHtml…`, `TheEpub…`, `TheDocx…` |
| 10 | IA localiza e manipula por ID mediante permissão, com diff | **Não coberto** (área de mutação é de outro agente) | — |
| 11 | Referência inexistente gera diagnóstico explícito | **Coberto** (ausente, ambígua, ciclo, valor quebrado; editor e painel) | `MissingAmbiguousAndCycle…`, UI |
| 12 | Notas comuns, e-mails, código, Markdown existente continuam | **Coberto** nos casos testados (front matter, cercas, `calculo`, e-mail, URL, `\@`); sem varredura de um vault real | `OrdinaryText…`, `ExistingMarkdownIsUntouched` |

## Lacunas conhecidas

- Marcador não é inserido automaticamente ao digitar/salvar; ancorar é `SemanticAnchors.Ensure` ou a renomeação. Falta comando de renomear na interface.
- Sem destaque nos blocos que não estão em edição, nem na Fonte; sem Inspector, tipos, objetos, funções, banco, reatividade com `calculo`.
- Valores são texto; sem tipos nem unidades. Sem qualificação `Nota.Nome`.
- Pontuação privada pode vazar para consumidores de texto fora do motor (narração de vídeo).
- Custo em Android real não medido; nenhuma validação em aparelho.
