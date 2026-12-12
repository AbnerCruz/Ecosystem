# Mapa de requisitos (#1107) e mapa de UX/acessibilidade do Numa

Item 17 de [`PRIORIDADES.md`](PRIORIDADES.md); fecha parcialmente R03, R19 e R20 de [`MATRIZ.md`](MATRIZ.md) e as lacunas G-07/G-08 (matriz e IDs) e G-04 (UX e acessibilidade) do dossiê [12](../../../product-plans/numa-dinamico/dossie/12-Requisitos-gates-e-estado-Eco.md). Documento apenas de leitura e síntese: nenhum código foi alterado.

Base: branch `claude/festive-keller-whkoy0`, HEAD `fc640d396`. Rótulos: **[obs]** observado por leitura/`grep` nesta rodada; **[doc]** só documentado; **[exec]** teste executado (nesta rodada só os citados em `MATRIZ.md` §0, não rerrodados aqui). Estado: `implementado` = código e teste existem e foram vistos; `parcial` = existe parte; `ausente` = nada encontrado por `grep`.

**Limite (ADD-0035 / NN-017):** nenhuma linha abaixo foi validada em aparelho físico. "Implementado" significa código mais teste automático/headless, no máximo; não é teste no aparelho, não é aceite do proprietário e não é release.

## A. Matriz de rastreabilidade: feedbacks e requisitos -> IDs estáveis

Fontes: texto da issue #1107 (lida via `gh api`, §1-§14 do corpo), mandato [10](../../../product-plans/numa-dinamico/dossie/10-Mandato-Numa-1.0.md) §3, §4.2, §5 e §7, dossiê 12. Os IDs `REQ-1107-nn` abaixo são **propostos por este documento** (o dossiê 12 não os tem, G-07); passam a ser estáveis quando esta tabela for integrada (NN-019). Não substituem os `NUM-R01..R24` (que seguem em `MATRIZ.md`); apontam para eles.

### A.1 Feedbacks e exigências do proprietário na issue #1107

| ID | Exigência (issue #1107) | Estado | Prova (arquivo/teste verificado por `grep`) | Lacuna |
|---|---|---|---|---|
| REQ-1107-01 | §5: Numa funciona sem conexão e sem IA para o essencial | implementado (headless) | `apps/urbe/csharp/tests/Urbe.Client.Tests/OfflineCoreTests.cs` (rede observada = zero); `ArchitectureTests.cs` (Core sem referências de UI/outros produtos); R18 | Estados reais de conectividade no aparelho não testados |
| REQ-1107-02 | §5: Editor de documentos | implementado (headless) | `Urbe.Client.Tests/EditorTests.cs`, `EditorFuzzUiTests.cs`, `EditorFlowUiTests.cs`; S01 | Aparelho |
| REQ-1107-03 | §5: Variáveis e referências (exemplo `@PersonagemA`, dossiê 10 §3) | parcial | `Urbe.Core/Semantics/SemanticSyntax.cs`, `SemanticIndex.cs`, `SemanticInspector.cs`; `Urbe.Core.Tests/Semantics/SemanticsTests.cs` (declaração `@PersonagemA = Claudio`), `Urbe.Client.Tests/SemanticInspectorUiTests.cs`, `SemanticReferencesUiTests.cs`, `SemanticRenameUiTests.cs`; capturas em `docs/proposals/numa-1107-lab/semantics/` | Escopo entre notas e exportação não auditados item a item; linhas S03/S06 de `MATRIZ.md` dizem "ausente" e **estão desatualizadas** frente a estes arquivos (aviso ao responsável; não editadas aqui) |
| REQ-1107-04 | §5: Bancos de dados integrados | parcial (análogo) | `Urbe.Core/Data/DataQuery.cs` (consulta somente leitura), `Urbe.Client.Tests/DataBlockUiTests.cs`, `TypedDataViewUiTests.cs`; S05/R12 | Sem banco criado pelo usuário, esquema, integridade |
| REQ-1107-05 | §5: Inspetores contextuais | parcial | `Urbe.Client/SemanticInspectorPanel.cs`, `PropertiesPanel.cs`, `EditorContextPanel.cs`, `ConnectionsPanel.cs`; testes `SemanticInspectorUiTests`, `PropertiesUiTests`, `ConnectionsUiTests` | Inspetor de tipos/objetos/banco ausente (S04/S05) |
| REQ-1107-06 | §5: Arquivos, pastas e projetos | implementado (headless) | `Urbe.Client.Tests/WorkspaceUiTests.cs`, `ExplorerUiTests.cs`, `FolderMoveUiTests.cs`, `FolderRenameUiTests.cs`, `FolderDeleteUiTests.cs`; S07 | Android SAF em aparelho (R22) |
| REQ-1107-07 | §5: Pesquisa, leitura e estudo | implementado (headless) | `Urbe.Core.Tests/LegacySearchOracleTests.cs`; `Urbe.Client.Tests/StudyJourneyUiTests.cs`, `FlashcardsUiTests.cs`, `StudySessionUiTests.cs`, `PdfSelectionUiTests.cs`; S08 | Aparelho; desempenho percebido |
| REQ-1107-08 | §5: Organização do conhecimento | implementado (headless) | `KnowledgeIndex` / `Urbe.Client/ConstellationView.cs`, `GraphCanvasView.cs`; `Urbe.Client.Tests/ConnectionsUiTests.cs`, `GraphEditUiTests.cs`, `MemoryGraphUiTests.cs` | Aparelho |
| REQ-1107-09 | §5: Importação e exportação | implementado (headless) | `Urbe.Client.Tests/ExportUiTests.cs`, `ExportFidelityTests.cs`, `ImportStorageTests.cs`; `Urbe.Core.Tests/PublicationEpubTests.cs`, `PublicationOfficeTests.cs`; S09 | Aparelho |
| REQ-1107-10 | §5: Extensibilidade | parcial | `Urbe.Client/PluginHost.cs`, `NativePlugins.cs`; `Urbe.Core.Tests/VaultPluginTests.cs`; `Urbe.Client.Tests/NativePluginsUiTests.cs`; S10 | Mutação de plugin não passa pelas invariantes do editor (item 4 de PRIORIDADES) |
| REQ-1107-11 | §5: Histórico e recuperação | implementado (headless) | `Urbe.Client.Tests/HistoryUiTests.cs`, `StorageFailureUiTests.cs`, `RestoreAllUiTests.cs`; `Urbe.Core.Tests/VaultArchiveTests.cs`; S12/R23 | Aparelho |
| REQ-1107-12 | §5: Sincronização (Prova A) | implementado (loopback, servidor de desenvolvimento) | `Urbe.Core.Tests/Sync/SyncEngineTests.cs`, `AssetSyncEngineTests.cs`; `Urbe.Client.Tests/NoteSyncUiTests.cs`; `tests/eco-sync-numa`; R05/R08 | Identidade real, TLS, aparelho real; Prova A real pendente |
| REQ-1107-13 | §5/§6: Integração com a Mai; sem IA concorrente (Prova B) | parcial (modelo simulado) | `Urbe.Core/Mai/MaiContract.cs`; `Urbe.Core.Tests/Mai/MaiContractTests.cs`; `Urbe.Client.Tests/MaiUiTests.cs`; `tests/eco-sync-mai-numa` | IA real não provada; manifesto de projeto ausente (R17, item 15) |
| REQ-1107-14 | §5: Multiplataforma (Android, iOS, Windows, Linux, macOS, Web) | parcial | `docs/proposals/numa-1107-lab/platforms/README.md`; heads `Urbe.Android`, `Urbe.Desktop` | iOS e Web sem projeto (DEC-0075); sem aparelho; sem assinatura |
| REQ-1107-15 | §5: Sem interface universal imposta; mobile com o mesmo rigor | parcial | `Urbe.Client.Tests/TouchTargetsUiTests.cs`, `RadialNavUiTests.cs`, `KeyboardFitTests.cs`, `AndroidBackAndPatchnotesUiTests.cs`; `KeyboardFocusPolicy.cs` | Ergonomia/gesto reais só em aparelho |
| REQ-1107-16 | §5: Preservar dados; migração validada e recuperável | implementado (fixture sintética) | `Urbe.Core.Tests/Beta70VaultCompatibilityTests.cs`, `VaultCompatibilityTests.cs`; `Urbe.Client.Tests/Beta70VaultUiTests.cs`; R11 | Cofre real de usuário não usado |
| REQ-1107-17 | §6: Infraestrutura de IA via Mai, ferramentas, permissões, aprovações, custos, retomada | parcial | `Urbe.Client.Tests/ApprovalDiffUiTests.cs`, `AssistantUiTests.cs`, `RunRecoveryDelegationUiTests.cs`; `Urbe.Core.Tests/Review/`; S16 | Capabilities versionadas (R14-R16) ausentes |
| REQ-1107-18 | §7: Hub operacional (conta, dispositivos, biblioteca) | ausente (no Numa; por desenho NN-003) | `ArchitectureTests`/R18: Numa sem referência ao Hub; laboratório de identidade em `docs/proposals/numa-1107-lab/` conforme `CONCLUSAO-ESTADO.md` | Depende de DEC-0074 |
| REQ-1107-19 | §9: Hierarquia visual, tipografia, espaçamento, coerência de componentes | parcial | `Urbe.Client/UrbeTokens.cs`, `UrbeTheme.cs`; `Urbe.Client.Tests/UxFoundationUiTests.cs`, `DesignTokensRatchetTests.cs` (valores à mão só podem diminuir) | Avaliação visual crítica de cada jornada: não feita aqui; telas escritas à mão ainda existem (catraca) |
| REQ-1107-20 | §9: Acessibilidade | parcial | ver seção B.3 | Ver G-04 e B.4 |
| REQ-1107-21 | §9: Screenshots reais e testes funcionais | parcial | capturas em `docs/proposals/numa-1107-lab/screens/`, `semantics/`; `ChatLookCaptureTests.cs`, `PopupLookCaptureTests.cs`, `PublicationStudioLookTests.cs` | Capturas são de renderização headless Avalonia, não de aparelho |
| REQ-1107-22 | §10 Prova C: falhas, duplicação, conflitos, revogação, acesso indevido | parcial (laboratório) | `docs/proposals/numa-1107-lab/Program.cs` / `observed.txt` (R21/R23/R24); `tests/eco-sync-numa` | Sem IdP real; revogação/permissão no Numa abertos (item 5) |
| REQ-1107-23 | §10 Prova D: segundo consumidor dos contratos | parcial | `Ecosystem.Sync.MiniClient` (referenciado em `platform/eco-sync/tests/Ecosystem.Sync.Tests/ServerTests.cs` e `CONCLUSAO-ESTADO.md`) | Falta provar identidade e IA pelo mesmo contrato |
| REQ-1107-24 | §10 Prova E: distribuição por plataforma com evidências separadas | parcial | `platforms/README.md` | Assinatura, estágio e publicação são do proprietário |
| REQ-1107-25 | §12/§13: governança, registro, sem aprovação inventada | parcial | `CONCLUSAO-ESTADO.md`; handoffs `HO-20261210-eco-1107-checkpoint-*` | PR/integração dependem do integrador oficial |

### A.2 Requisitos do mandato 10 §5 (domínios) sem ID próprio no dossiê

Os 17 domínios de 10 §5 recebem IDs `REQ-M10-5.nn` na ordem da tabela do mandato. Estado resumido por domínio, apontando para as linhas S01..S18 de `MATRIZ.md` (fonte de evidência, não duplicada aqui):

| ID | Domínio (10 §5) | Estado | Referência |
|---|---|---|---|
| REQ-M10-5.01 | Modelo de informação | parcial | S03/S04; R02, R04, R06 |
| REQ-M10-5.02 | Linguagem e expressões | parcial | S02; `Urbe.Core/Calculus`, `Semantics/SemanticCalc.cs`; `CalculatorTests` |
| REQ-M10-5.03 | Runtime dinâmico | parcial | S02 (sem grafo global de invalidação) |
| REQ-M10-5.04 | Banco de dados | ausente (análogo parcial) | S05, R12 |
| REQ-M10-5.05 | Vault e armazenamento | implementado (headless) | S07, S12, R11 |
| REQ-M10-5.06 | Inspector e Explorer | parcial | S06, S07; REQ-1107-05 |
| REQ-M10-5.07 | Editor e autoria | implementado (headless) | S01 |
| REQ-M10-5.08 | Formulários e interfaces | parcial | S02 (`Forms.cs`, `FormRulesTests`) |
| REQ-M10-5.09 | Dados e matemática | implementado (headless) | S02, S08 |
| REQ-M10-5.10 | Conhecimento | implementado (headless) | S08 |
| REQ-M10-5.11 | Publicações | parcial | S09, R13 |
| REQ-M10-5.12 | Audiovisual | implementado (headless) | S17 |
| REQ-M10-5.13 | Leitura e estudo | implementado (headless) | S08 |
| REQ-M10-5.14 | IA e agentes | implementado (modelo simulado na ponte Mai) | S15, S16 |
| REQ-M10-5.15 | Extensibilidade | parcial | S10 |
| REQ-M10-5.16 | Experiência e plataforma | parcial | S18; seção B |
| REQ-M10-5.17 | Operação | parcial | `tests/consistency/Check.cs`; `CONCLUSAO-ESTADO.md` |

### A.3 Entregáveis de entendimento 10 §4.2 (cobertura deste diretório)

| Entregável (10 §4.2) | Estado | Onde |
|---|---|---|
| Inventário de capacidades com fonte e estado | parcial | `MATRIZ.md` §2 (S01..S18) |
| Mapa de subsistemas, contratos, autoridades | parcial | dossiê 08; `DATA-CATALOG.md` / `VAULT-CONTRACT.md` (não editados aqui) |
| Mapa de UX integral | **parcial (este arquivo, seção B)**; não é o mapa integral exigido | B |
| Matriz de feedbacks, problemas e requisitos | **parcial (este arquivo, seção A)**: cobre #1107 e 10 §5; não cobre feedbacks históricos em conversas não fornecidas (10 §4.1) | A |
| Catálogo de formatos/esquemas | existe fora deste diretório | `apps/urbe/docs/csharp/FORMATS-MATRIX-20261116.md` |
| Plano executável com checkboxes | parcial | `PRIORIDADES.md` |

## B. Mapa de UX e acessibilidade (Urbe.Client)

### B.1 Telas e fluxos (leitura de `apps/urbe/csharp/src/Urbe.Client`, [obs])

Direção de UX normativa: `apps/urbe/docs/csharp/UX.md`. A casca é um `MainView` parcial (`MainView.*.cs`) hospedando painéis. Não há aqui um diagrama de navegação completo; a tabela lista o que existe e o teste de interface headless correspondente quando encontrado.

| Tela / fluxo | Arquivo(s) | Teste headless que a exercita |
|---|---|---|
| Primeira execução e tutorial | `FirstRunView.cs`, `MainView.FirstRun.cs`, `TutorialPanel.cs` | `TutorialUiTests` |
| Área de trabalho (projetos em grade) | `WorkspaceView.cs`, `MainView.Area.cs`, `MainView.Workspace.cs` | `WorkspaceUiTests`, `WorkspaceTagsUiTests` |
| Explorer (árvore de notas) | `NotesExplorer.cs`, `ExplorerState.cs`, `QuickOpen.cs` | `ExplorerUiTests`, `ExplorerBackUiTests`, `ExplorerSortUiTests`, `NotesTreeUiTests` |
| Editor (Visual/Fonte), busca, abas, divisão | `EditorOverlay.cs`, `EditorFindBar.cs`, `EditorPopups.cs`, `SplitPane.cs`, `MainView.Split.cs` | `EditorRedesignUiTests`, `EditorFindUiTests`, `EditorTabsUiTests`, `SplitUiTests` |
| Leitura e visualizadores (PDF, EPUB, PPTX, quadrinhos, mídia) | `PdfStudyView.cs`, `EpubStudyView.cs`, `PptxReaderView.cs`, `ComicReaderView.cs`, `MediaStudyView.cs`, `ContentViewers.cs` | `ReaderFormatsUiTests`, `PptxReaderUiTests`, `ContentViewerUiTests` |
| Inspetor semântico e referências | `SemanticInspectorPanel.cs`, `MainView.Semantics.cs` | `SemanticInspectorUiTests`, `SemanticReferencesUiTests` |
| Conexões e constelação | `ConnectionsPanel.cs`, `ConstellationView.cs`, `MainView.Constellation.cs` | `ConnectionsUiTests`, `BrokenLinksUiTests` |
| Propriedades / contexto | `PropertiesPanel.cs`, `EditorContextPanel.cs` | `PropertiesUiTests` |
| Assistente (chat, aprovações, atividade) | `AssistantPanel*.cs`, `MainView.Assistant.cs` | `AssistantUiTests`, `ApprovalDiffUiTests`, `AssistantCancelUiTests` |
| Estudo (flashcards, sessões, navegador) | `FlashcardsPanel.cs`, `StudyBrowserPanel.cs`, `MainView.Study*.cs` | `StudyJourneyUiTests`, `FlashcardsUiTests` |
| Páginas e estúdio de publicação | `PagesPanel.cs`, `PublicationStudioView.cs`, `MainView.Publications.cs` | `PagesUiTests`, `PublicationStudioUiTests` |
| Personalização | `CustomizePanel*.cs`, `UrbeAppearance.cs` | `HeadlessUiTests.Customize` |
| Sincronização e Mai (diálogos) | `UrbeDialogs.Sync.cs`, `UrbeDialogs.Mai.cs`, `MainView.NoteSync.cs`, `MainView.Mai.cs` | `NoteSyncUiTests`, `MaiUiTests`; capturas em `docs/proposals/numa-1107-lab/screens/` |
| Recuperação: histórico, lixeira, restauração, falhas de armazenamento | `MainView.History.cs`, `StorageProblems.cs`, `MainView.StorageFailures.cs` | `HistoryUiTests`, `RestoreAllUiTests`, `StorageFailureUiTests` |
| Navegação Android (menu radial, voltar, teclado do celular) | `MainView.AndroidBack.cs`, `KeyboardFocusPolicy.cs` | `RadialNavUiTests`, `AndroidBackAndPatchnotesUiTests`, `KeyboardFitTests` |

Pontos de navegação sem tela localizada neste mapa: gestos além dos testados por `TouchIntentUiTests`, estados vazios de cada painel e erros de cada fluxo (10 §4.2 pede; não levantados item a item).

### B.2 Teclado, foco, toque e movimento ([obs])

- Política de foco: `KeyboardFocusPolicy.cs` (Android só abre o teclado ao tocar; desktop foca ao abrir), testada por `KeyboardFocusPolicyTests`.
- Alvos de toque: `TouchTargetsUiTests` (todo botão das telas principais com no mínimo 40 px no telefone) e `TouchTargetsSettingsUiTests` (Personalização e Páginas).
- Atalhos: `MainView.Shortcuts.cs`, `ShortcutProblemsUiTests`.
- Teclado e foco no Inspetor semântico e na Tabela de dados: `InspectorTableKeyboardFocusUiTests` (2 testes, janela de PC e de telefone, teclas enviadas à janela): Tab alcança todo controle acionável uma vez e na ordem de leitura, Shift+Tab volta, Enter e Espaço ativam, Esc fecha (no Inspetor e na tabela) e devolve o foco ao campo de texto da nota, o foco entra no painel ao abrir e nunca fica em "nada" depois de escolher nome/consumidor, adicionar, editar (Enter e Tab), recusar, excluir linha, escolher ou criar tabela; na célula, o primeiro Esc desfaz a edição. Cada guarda provada por mutação. Só headless; **não** é teste com leitor de tela nem no aparelho. Outros painéis seguem sem teste de ordem de foco.
- Movimento reduzido: `UrbeAppearance.ReduceMotion` (animações "reduzidas") existe; **não** há teste que prove que todo movimento respeita a opção [obs: busca por `ReduceMotion` achou só a definição].

### B.3 Semântica de acessibilidade e contraste que existem

| Item | Evidência | Escopo real |
|---|---|---|
| Nomes acessíveis (`AutomationProperties`) | 201 ocorrências em 58 arquivos de `src/Urbe.Client` [obs, contagem por `grep`] | Cobertura por tela não medida além do teste abaixo |
| Todo botão visível tem nome para leitor de tela | `Urbe.Client.Tests/AccessibleNamesUiTests.cs` (`Accessibility_EveryButtonHasAName`) | Área de trabalho, Explorer, editor, 4 seções de Personalização e Assistente; **não** cobre botões de outros painéis, nem controles que não são `Button`. Inspetor semântico e Tabela de dados têm teste próprio (`InspectorTableKeyboardFocusUiTests`): painel, todo `Button`/`TextBox`/`ComboBox`/`ListBox` visível com `AutomationProperties.Name` explícito, inclusive as células da grade ("Item, linha 1"); recusa da tabela é região viva assertiva (só nome; não há teste de leitor de tela) |
| Região viva para avisos | `Ui/UrbeToast.cs:73` (`AutomationLiveSetting.Polite`) | Só o aviso transitório |
| Contraste WCAG AA (4,5:1) dos temas prontos | `Urbe.Core.Tests/ThemeContrastTests.cs` (texto, texto2, texto3, destaque, perigo, sucesso, aviso sobre 4 superfícies, por tema) | Só os temas prontos; temas e cores personalizados pelo usuário não são verificados [obs] |
| Alvos de toque | seção B.2 | Telefone, headless |
| Tokens de design | `UrbeTokens.cs`, `UxFoundationUiTests`, `DesignTokensRatchetTests` | Coerência de valores, não acessibilidade |

### B.4 Lacunas G-01..G-09 (texto do dossiê 12, nada inventado)

Origem: `docs/product-plans/numa-dinamico/dossie/12-Requisitos-gates-e-estado-Eco.md` §5 (linhas 158-166 e tabela de cobertura §3). Coluna "Ligação" diz o que este arquivo adiciona; nenhuma lacuna é declarada fechada.

| ID | Lacuna (12 §5) | Ligação com este mapa |
|---|---|---|
| G-01 | jornadas do produto concluído por perfil (escritor, estudante, operação, desenvolvedor) | B.1 lista telas, não jornadas por perfil: **aberta** |
| G-02 | auditoria integral atualizada de código/CI/contratos | `MATRIZ.md` é auditoria parcial dirigida a NUM-R; **aberta** |
| G-03 | escuta das comunidades (aprovam/rejeitam/desejam) | não tratada aqui: **aberta** |
| G-04 | mapa de UX e acessibilidade (10:61) | **parcial**: seção B é um primeiro levantamento do que existe no código; não é o mapa de arquitetura de informação, estados vazios, erros e teclado/gestos que 10 §4.2 exige; sem avaliação no aparelho nem com tecnologia assistiva real |
| G-05 | direitos/licenças e proveniência (E/17) | fora do escopo deste arquivo: **aberta** |
| G-06 | medições de desempenho/plataforma | só benchmarks opt-in locais (`StartupPerfTests`, `VaultScaleBenchUiTests`); **aberta** |
| G-07 | IDs para requisitos de produto de 10 §3/§5 | **parcial**: IDs propostos em A.1 e A.2 (`REQ-1107-nn`, `REQ-M10-5.nn`); pendente de integração e de IDs para 10 §3 além do exemplo mínimo (REQ-1107-03) |
| G-08 | matriz feedbacks/problemas -> requisitos (10:63) | **parcial**: A.1 cobre a issue #1107; não há matriz de feedbacks históricos de conversas, relatórios de falha ou releases; sem "decisão de tratamento" nem "destino na nova versão" por linha |
| G-09 | reconstruibilidade independente (§10.5) | não tratada aqui: **aberta** (ver `CONCLUSAO-ESTADO.md`) |

### B.5 Lacunas de acessibilidade observadas (não listadas em G-01..G-09)

Observações próprias, rotuladas [obs] ou [inferência]; não são decisões.

1. Sem teste de que o texto respeita escala de fonte do sistema ou tamanho de texto maior [obs: `grep` por `FontScale` não achou teste].
2. Sem teste de movimento reduzido [obs]. Ordem de foco/tabulação: **coberta só** no Inspetor semântico e na Tabela de dados (headless, B.2); demais telas e painéis seguem sem teste.
3. Teste de nomes acessíveis (`AccessibleNamesUiTests`) só varre `Button`; campos de texto, listas, sliders e canvas (grafo, constelação) não são verificados nas demais telas [obs]; campos e listas do Inspetor e da Tabela de dados são verificados em `InspectorTableKeyboardFocusUiTests`. Se tecnologia assistiva consegue percorrer o grafo é desconhecido [inferência].
4. Contraste só vale para temas prontos; não há verificação de contraste para o tema personalizado do usuário nem para capturas em tema claro de cada tela [obs].
5. Nenhuma verificação com leitor de tela real (TalkBack, Narrador, VoiceOver) existe no repositório [obs]. Não validado no aparelho.

## C. Limites desta rodada

- Só leitura e `grep`; não rodei as suítes. Estados "implementado" herdam o que `MATRIZ.md` registra como executado; linhas novas desta tabela baseiam-se na existência dos arquivos de teste, não em execução.
- Os IDs `REQ-*` são propostas; falta o proprietário/integrador aceitá-los.
- Divergência anotada: `MATRIZ.md` S03/S06 afirmam ausência de `@PersonagemA`/Inspector, mas `SemanticsTests.cs` e `SemanticInspectorUiTests.cs` os contêm; correção cabe a quem edita essas linhas.
- Nada foi validado em aparelho (ADD-0035).
