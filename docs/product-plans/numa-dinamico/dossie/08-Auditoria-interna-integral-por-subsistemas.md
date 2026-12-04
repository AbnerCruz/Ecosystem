# 08 — Auditoria do Numa em relação a si mesmo

[Índice](00-Indice.md) · Anterior: [Pesquisa](07-Estudo-de-referencias-e-alternativas.md) · Próximo: [Confronto e reconsolidação](09-Confronto-e-reconsolidacao-arquitetural.md)

## 1. Base, alcance e método

Árvore da main `beacec62cac3f2b1cfc0ca7e78b23ab04e7cd582`, retornada sem truncamento pela API do Ecosystem. 431 arquivos C# de implementação: 236 Core, 176 Client, 19 nos demais projetos; 483 arquivos C# de testes. O inventário é completo nesse recorte, mas a leitura de conteúdo foi seletiva e orientada a contratos, não uma revisão linha por linha de todos os 914 arquivos. Foram consultados os índices e direções dos planos 2.5/2.6, além dos componentes centrais. Não se executaram testes, APK ou análise dinâmica; não há alegação de cobertura total de caminhos de execução. Os arquivos legados existem; presença no repositório não prova uso no runtime atual.

## 2. Anatomia dos projetos

| Projeto | Responsabilidade |
|---|---|
| Urbe.Core | Modelos, regras, interpretação, processamento |
| Urbe.Client | UI Avalonia, autoria, coordenação e integração |
| Urbe.Android | Hosts nativos: SAF, mídia, leitura, integrações |
| Urbe.Desktop | Hosts desktop |
| Urbe.Readers.Assets | Recursos de leitores |

Core tem domínios raiz e subdiretórios Assistant, Calculus, Data, Execution, Pages, Plugins e Study. Client concentra `MainView` (classe parcial; mais de 2.100 linhas no arquivo principal, além de múltiplas parciais), `EditorOverlay`, `AssistantPanel` e parciais, estúdios, leitores e UI. O host fornece capacidades de plataforma. A separação Core/Client é existente, mas boa parte da orquestração de domínio está em MainView. Diagrama de relações (não grafo completo de assemblies):

```text
Android / Desktop (armazenamento, mídia, recursos nativos)
   ↕ contratos de plataforma
Client: Explorer, Editor, Assistente, Publicações, Leitores, Plugins
   ↕ MainView / hosts / callbacks
Core: documentos, índices, identidade, Markdown, matemática, dados,
      grafos, publicações, agentes, histórico, validação e plugins
   ↕ leitura/planejamento de gravações
Vault físico
```

## 3. Persistência, identidade e recuperação

A fonte de verdade de notas é a pasta real escolhida pelo usuário. Arquivos Markdown, JSON, código, anexos e configurações não dependem exclusivamente de banco proprietário. Estrutura ilustrativa:

```text
Vault/
  Projetos/
  Conhecimento/
  Modelos/
  Publicações/
  Personalização/
  .urbe/
    notas.json
    identity.json
    vault.json
```

`VaultReader` interpreta arquivos, versões, compatibilidade, snapshot, recuperação por journal e metadados. `VaultWriter` planeja operações, migrações, backups, journal, restauração e gravação de texto. `VaultIdentity`/`LegacyIdentity` mantêm identidades e reconhecem movimentações/renomeações externas quando possível; ambiguidade não deve inventar identidade. `NoteLibrary` guarda IDs, datas e pastas em `.urbe/notas.json`, não texto; fornece `DocumentStore`. `IUrbeVaultStorage` separa Core da plataforma, cria/grava arquivos e verifica conflitos; compare-and-write condicional usa SHA-256 no lock para uma operação quando suportado. `AndroidVaultStorage` usa SAF, locks, cache de leitura limitado e verificação de gerações; `FolderVaultStorage` serve ao filesystem convencional. `MainView.DiskMirror` recarrega mudanças externas e tenta acompanhar nota aberta. `NoteDraftStore`, `EditHistory`, `InterruptedWrites`, `ImportTransaction`, `VaultArchive`, `VaultCompatibility`, `VaultGarbageCollector` compõem proteção, histórico, import/export e manutenção. Nem todos foram lidos integralmente.

Conflitos externos devem impedir sobrescrita, não ser ocultados. O contrato de gravação de um arquivo não equivale a transação relacional geral ou atomicidade entre várias fontes. O armazenamento por arquivos não é causa suficiente de estaticidade. Risco SQLite/SAF detalhado em 03 e 07.

## 4. Representações simultâneas e consistência

| Representação | Função |
|---|---|
| Arquivo físico | Persistência autoritativa |
| VaultSnapshot | Fotografia de leitura, arquivos/documentos e metadados |
| NoteLibrary / DocumentStore | IDs, propriedades, tags, links, conteúdo, revisão e eventos |
| MainView._contents | Dicionário caminho → texto para UI e outras integrações |
| CityNote | DTO de interface com caminho, conteúdo, título/datas opcionais |
| Editor | Buffer em edição, rascunho, seleção, histórico |
| Índices | Projeções de busca, relações e organização |

Caches e rascunhos são legítimos. O problema é uma projeção virar autoridade concorrente ou não receber a mesma invalidação. `MainView.Open` substitui `_store`/`_library`, limpa `_contents`, carrega arquivos, atualiza UI e personalização, fecha/dispose catálogo de publicações do vault anterior. `RefreshNotes` usa fingerprint de referências de strings, caminhos, anexos, store e pastas para evitar reconstruções desnecessárias; monta Explorer combinando `_contents` com metadados do `_store`; atualiza workspace. A fingerprint não é grafo de dependência semântica. `SaveEditorToMemory()` atualiza `_contents` com nota atual. `DocumentStore` possui revisões e `Changed` em upsert/remove/reset; não se conclui que toda alteração de arquivo percorra esse evento.

### 4.1 Fluxos concretos de escrita encontrados

```text
Editor → MainView.SaveNoteAsync
 → verificar vault e autoria protegida
 → recriar nota excluída externamente quando aplicável
 → SaveExistingTextFileAsync (confirmação/recuperação de erro)
 → _contents[path] = conteúdo
 → RecordSaved
 → SaveHistoryAsync
 → evento NoteSaved (nota:salva)
```

A IA `SaveNoteForAssistantAsync`/`SaveNoteBodyForAssistantAsync` chama caminho de `SaveNoteAsync` com atribuição de autoria controlada; ferramentas planejam, revisam e autorizam alterações. A criação passa por biblioteca/store conforme o host. O caminho de escrita genérico de plugin é diferente:

```text
PluginHost.WriteNoteAsync
 → Need(WriteNotes); validar caminho e vault gravável
 → SaveExistingTextFileAsync ou CreateTextFileAsync
 → _contents[path] = conteúdo
 → RefreshNotes
```

Esse trecho não chama explicitamente `RecordSaved`, `SaveHistoryAsync` e `NoteSaved` como a gravação comum. Não foi demonstrado em execução que o `_store` fique inconsistente em todo caso; podem existir mecanismos indiretos de reconciliação. É uma divergência concreta de contratos que exige rastreamento e teste de regressão, especialmente com plugins e exportação. `MainView.Graphs` e outros subsistemas também possuem rotas próprias. Não afirmar corrupção comprovada.

### 4.2 Matriz de leitura

| Consumidor | Origem observada |
|---|---|
| Explorer / Workspace | `_contents` + metadados do store + anexos e pastas |
| Publicações | `PublicationSourceCatalog` sobre DocumentStore |
| Embeds | `_contents` e arquivos/aliases/caminhos |
| IA | `IAssistantApp.Documents`, serviços especializados e fontes |
| Consulta de dados | `ReadDataSourceAsync`: notas do store, outras fontes via vault; publicações coletam mapa de fontes |
| HTML ao vivo | Buffer HTML + textos disponíveis + bytes locais |
| Grafos | IDs do store, caminhos, anexos e biblioteca |
| Flashcards | IDs do store, texto por `_contents` quando disponível, estado especializado |
| Plugins | `_contents` para leitura/listagem e host de gravação |

O Numa Dinâmico requer política explícita: leitura do estado comprometido, leitura de rascunho quando apropriada, snapshot de exportação, invalidação depois de operação e identidade do vault. Não fundir rascunho com estado durável.

## 5. Editor e autoria

| Componente | Responsabilidade |
|---|---|
| EditorOverlay | Orquestração de editor, abas, navegação, callbacks, prévias |
| VisualSurface | Edição visual |
| VisualMarkdown | Conversão/serialização entre HTML semântico e Markdown |
| MarkdownEngine | Interpretação do Markdown, fórmulas, links, frontmatter |
| MarkdownTree | Árvore dos elementos renderizados |
| MarkdownReader | Apresentação nativa e componentes |
| MarkdownSyntax | Spans sintáticos |
| SemanticEdits | Operações estruturais de edição |
| NoteMarks | Comentários, marcas de autoria, chamadas e outras marcações |
| EditorContextPanel | Estrutura e contexto/backlinks |
| PropertiesPanel | Propriedades |

Fonte trabalha com Markdown real; Visual projeta e reconstrói Markdown. `VisualMarkdown.FromHtmlUsingEditorSource` preserva frontmatter, possui verificação de round-trip e tratamento de wikilinks a partir de atributos `data-note-name` e `data-fragment`. Esse precedente é crucial: referência nova não pode virar texto comum irreversível. `MarkdownEngine` protege código e outros elementos via placeholders durante renderização; `MarkdownTree` interpreta HTML em árvore. A arquitetura não é AST semântico universal com IDs de todos os elementos; possui estruturas e átomos específicos. O futuro parser precisa preservar fonte e identidade. Risco: introduzir mais componentes especiais sem unificar os contratos multiplica regras de round-trip. Não reescrever editor sem evidência. IDE, syntax highlighting, preview, IME e limites são detalhados em 04.

## 6. Organização, índices e grafos

`WorkspaceIndex` organiza itens, recência, busca, tags, tipos e projetos por pastas; `NotesExplorer` navega arquivos/pastas. `KnowledgeIndex` consulta conteúdo, tags e relações. `Constellation`/`LinkGraph` projetam links de notas. `GraphDocument` é artefato `.grafo.json` com IDs, nós (Text, Note, File, Folder, Group, Shape), arestas rotuladas com `Relation`, direção, coordenadas, agrupamentos, strokes e undo/redo. `GraphProjection` produz grafos a partir do vault; `GraphEdits` manipula. `MainView.Graphs` resolve nós por ID de nota quando disponível, ou caminho, e possui gravação própria.

Exemplo narrativo: Claudio e Helena ligados por “irmão de”; Claudio ligado a Valdória por “nasceu em”; Helena a Reino do Norte por “governa”; Valdória ao Reino por “pertence a”. O grafo visual não prova que uma expressão `@Claudio.Irma.Nome` possa atravessar relação computável. É necessário distinguir associação editorial, aresta visual e relação de domínio tipada. Não converter todo grafo em banco nem tornar todo link relação de negócio. `EmbedFragments` resolve seções por título, sub-títulos, `^id` e faixas de linhas para leitura; publicações rejeitam offset de linha como identidade durável. `WikiLinkCompletion`, `WikiTargets`, `LinkRename` e identidades são precedentes úteis, sem equivalência completa a referências de símbolos.

## 7. Propriedades, modelos, formulários e captura

`NoteProperties` representa frontmatter; `PropertiesPanel` edita texto, lista, número, data, booleano, raw e valida entrada; `NoteTemplateEngine` gera Markdown por substituição explícita; `Forms` descreve entradas, condições e validações; `FormDraftStore` guarda rascunhos. `QuickNotes`, `VoiceCapturePolicy`, `VoiceNoteQueue` e `MainView.Transcribe` integram captura. `ProjectTags` calcula tags herdadas por projeto; não equivale a escopo de variáveis. Fluxo de modelo: `Cliente: {{nome}}`, `Telefone: {{telefone}}` → preencher Carlos, (47) 00000-0000 → nota literal. Geração estática é útil e deve coexistir com vinculação permanente opcional. O modelo não é necessariamente fonte viva depois de criar documento. Ver 05 para detalhes de placeholders e propriedades.

## 8. Matemática, dados e IDE

`MathRenderer`, `MathCatalog`, `MathEditing`, `MathMacros`, `MathMathMl`, `MathOmml`, `SvgMathCanvas` tratam representação e autoria matemática. `Calculator`, `MathEvaluator`, `MathExpr`, `MathParser`, `MathFunctions`, `MathSymbolic`, `MathUnits` tratam avaliação, operações simbólicas, unidades. `FunctionPlot` gera gráficos de funções. `DataReaders`, `DataTable`, `DataQuery`, `DataBlock`, `DataChart` tratam tabelas, pipelines e gráficos. `NoteProgress` vincula propriedades e tarefas. Cada motor tem contexto e especialização legítima. `PluginScript` e `LivePreview` têm runtime/contextos próprios. Não há ambiente de valores comum identificado. Integrar entradas/saídas, erros, tipos, fontes e dependências, sem fundir motores nem eliminar matemática simbólica. `MainView.Data` prepara fontes para publicações. Limites de fonte e consulta em 01; IDE e sandbox em 04.

## 9. Publicações e exportações

Planos 2.5/2.6 substituem Editor de Páginas por Publicações e estabelecem autoria baseada em notas reais, ligação direta/bidirecional, composição e produção multiformato. Isso é direção documentada, não prova de aceite integral. `PublicationProject`/codec descrevem composição, posicionamentos, estilos, consultas, fontes e exportação. `PublicationSourceCatalog` aceita ID persistente e fragmento, consulta DocumentStore sob demanda e escuta alterações; não guarda cópia de texto no manifesto. Ausência/ambiguidade falha explicitamente. `MainView.Publications` possui rascunhos de layout por (store, id), grava pelo host, troca catálogo ao trocar vault; consultas de seleção identificam novas fontes e removidas para revisão. `PublicationPrivacy`, `PublicationReview`, `EditorialNotes`, `PublicationOutputCheck`, `PublicationAssets`, `PublicationPackage`, `PublicationSlides`, `PublicationCourse` dão suporte especializado.

```text
Nota A ─┐
Nota B ─┼─ Publicação (referências e layout) ─ PDF / DOCX / EPUB / HTML / PPTX / ODT
Nota C ─┘
```

`PublicationProject.Export` encadeia renderização Markdown, containers, gráficos de funções, cálculo, dados, quiz e progresso. `PublicationOffice` (base Office) interpreta RichNodes e trata cálculo, dados, progresso, quiz, plot e outros nós; `PublicationEpub` possui caminho próprio. `PublicationDocx`, `PublicationOdt`, `PublicationPptx`, `PublicationPdf` e outros exportadores não são prova de paridade. Há checks de revisão da fonte em caminhos Office. Precisa ampliar snapshot para dependências transitivas. Não basta alterar HTML. O legado `PageModel`, `PageRenderer`, `CompositionModel`, `PageToPublication` e migração continuam no repositório; não reativar sistemas antigos só para obter UI dinâmica sem verificar precedência. O princípio de composição por referência é um dos precedentes mais úteis para o Numa Dinâmico.

## 10. Vídeo, motion graphics, áudio e produção

`VideoProject`/`VideoComposition` possuem cenas, resolução, FPS, câmera, transições, elementos, componentes reutilizáveis e áudio; cena referencia posicionamento da publicação. `VideoTimeline.Build` lê roteiro da nota, `Evaluate(t)` calcula estados no instante (posição, transformação, opacidade, efeitos e camadas). `VideoFrameRenderer`, `VideoExport`, `VideoCode`, `VideoProcedural`, `VideoComponents`, `VideoLayouts`, `VideoThemes`, `VideoInspection`, `VideoEditing`, `VideoBudget`, `VideoEncoding`, `VideoTimelineStrip`, `PublicationVideoPanel` e `MainView.Video` implementam/organizam funções especializadas; não se auditou cada operação. Estado no quadro é projeção da descrição persistida. `SceneKeys`/`ChangedSince` detectam mudanças desde o último MP4; a exportação registra estado e fontes. O protótipo da conversa ilustrava círculo em X = 35+50t, opacidade min(1,0,25+0,4t), tempo 0–5 s, inicial 2 s, mostrando estado derivado a cada instante. Não é animação real do APK.

`MainView.Podcast` cria roteiro como nota e usa capacidades de fala; `MainView.Transcribe` processa áudio com cancelamento e trechos; `LongAudio` auxilia; `MainView.Infographic` usa Markdown como fonte para PNG. `PlatformAudio`, `PlatformVideo` e hosts de plataforma são fronteiras. Vídeo é dinâmico por relógio, não precisa do mesmo recálculo de variável textual. Integração futura: binding de valores para roteiro, rótulos, parâmetros e fontes; marcar exportações desatualizadas, preservar artefato produzido. Não regenerar MP4, TTS ou transcrição automaticamente a cada tecla. Esta auditoria não resolve crashes ou valida TTS/dispositivos.

## 11. Leitura, estudo e educação

`ReaderSessions`, `ReaderSessionCatalog`, `ReadingStateFile` guardam continuidade e estado local; `SourceAnnotations`, `PdfSourceReference`, `PartSourceReference`, `ReaderRegion` e `SourceContext` ligam trechos/regiões a fontes e revisões SHA-256. `MainView.Reading` verifica revisão antes de inserir citações e indica fontes alteradas/ausentes. Leitores: PDF, EPUB, quadrinhos, apresentações, Office/texto, OCR e mídia; `ContentViewers`, `FilePreviewPanel`, `PinnedPanel`, `StudyBrowserPanel`, `MainView.Study` e split ligam leitura e autoria, sem obrigar transformar fonte original em nota.

`StudySession`, `StudyMap`, `Flashcards`, `FlashcardLibrary`, `QuizBlock`, `Podcast` organizam sessões, cartões, testes e produção. `MainView.Flashcards` usa IDs de nota e chaves com vault, persiste estado de estudo. Uma fonte pode ser comum, mas revisão, resposta e progresso são pessoais. Preservar essa separação. Referências a fontes externas e revisões são precedentes para referências históricas. Conectar métricas autorizadas e conteúdos, sem expor respostas privadas ou sobrescrever documentos externos.

## 12. Agentes, IA e memória

`AssistantAgent` e `AssistantPanel` estruturam mensagens, ferramentas, contexto, status, resultados, streaming, aprovações, recuperação e UI. `AssistantTools` declara `AiTool` com acesso, schema, preview e run; `IAssistantHost`/`IAssistantApp` fornece operações. `AiAuthoredWrite` planeja e comita autoria; `AiChange`, `AiSeen`, revisões, preview, histórico e marcas de autoria são precedentes de transação e proveniência. Agentes especializados usam `AssistantDocumentTools`, `AssistantEvidenceTools`, `AssistantDataTools`, `AssistantCalcTools`, `AssistantFormTools`, `AssistantGraphTools`, `AssistantPublicationTools`, `AssistantVideoTools`, `AssistantStudyTools`, `AssistantImageTools`, `AssistantWebTools`, `AssistantPluginTools`, delegação, modelos, providers, orçamento e planos. `AssistantStore`, `AssistantRunJournal`, `ConversationResume`, `ConversationFreshness`, `AssistantMemoryEngine`, `MemoryGraph` e `UserAgentsFile` tratam persistência/contexto/memória. `MemoryGraph` projeta memórias e conflitos em grafo, não fonte universal de verdade. O código oferece contratos; não se verificou que todo provedor/ferramenta esteja funcional no APK.

Fluxo: solicitação/contexto → modelo → ferramenta → permissões/aprovação → operação no host → resultado/registro. IA herda a fragmentação entre nota, CSV, grafo, memória e plugin. Futuro: ferramentas semânticas para resolver/listar símbolos, inspecionar tipo, buscar ocorrências e dependentes, editar valor por ID com revisão, criar entidade/registro, consultar e apresentar diff. Não usar IA para reconciliar manualmente estados ou como autoridade sobre dados. Não expor memória privada, anexos privados, segredos ou dados corporativos a expressões por padrão.

## 13. Plugins, personalização e UI

`VaultPlugin`/`PluginScript`, `PluginHost`, `NativePlugins`, `VaultPluginAdapter` e plugins nativos permitem painéis, ações, comandos, eventos, expressões e estado. Permissões de ler/escrever notas e eventos; host limita caminhos. `Customization`, `CustomizePanel`, `EditorLayout`, `UrbeTheme`, `UrbeTokens`, `TagStyles` tratam personalização. Configuração é também arquivo. Plugins possuem estado privado; `estoque` do plugin, uma propriedade da nota e coluna CSV não são necessariamente a mesma coisa. Vinculação explícita e permissões são obrigatórias. A divergência de gravação observada na seção 4 é crítica para futura reatividade. Não abolir isolamento nem tornar todo estado global. Preservar temas, atalhos, abertura, navegação, backups e UX mobile. Leitores e views nativas podem exigir tratamento específico de lifecycle.

## 14. Relação com consolidações anteriores

2.5 e 2.6 estabelecem base/dados, estabilidade, editor móvel, autoria e aprovações IA, vault, propriedades e navegação, templates/formulários/captura, publicações/grafos/matemática, agentes/pesquisa/imagens, memória/colaboração, desempenho, UX e releases. Revisão 2.6 acrescenta consumo/leitura/estudo sem duplicar editor. Regras preservadas: notas como fonte, composição por referência, IA nativa transversal, sem duplicar sistemas, testes/gates e controle de autoria. Uma reconsolidação deve confrontar cada checklist e decisões, não apagar pendências antigas nem tratar roadmap como capacidade entregue.

## 15. Síntese interna (antes de decidir o futuro)

O Numa é centrado em documentos, com serviços especializados e integração parcial. O problema não é ausência absoluta de dinamismo: cálculos, progresso, publicações, vídeo, plugins e estudo já possuem comportamentos dinâmicos próprios. O problema é a falta de contratos comuns para identificar informação, resolver referências, ler/escrever e propagar dependências entre sistemas. Não se demonstrou necessidade de reescrever todo o produto. A seção 4 revela risco de representação divergente; 5 e 9 revelam risco de perda e inconsistência em projeções; 6–13 mostram especializações legítimas que não devem ser esmagadas por um único interpretador. O confronto e a ordem de reconsolidação estão no relatório 09.

## 16. Referências internas

- [Consolidação 2.5](https://github.com/AbnerCruz/Ecosystem/blob/main/docs/product-plans/urbe/Numa_Consolidacao_2.5.md), [2.6](https://github.com/AbnerCruz/Ecosystem/blob/main/docs/product-plans/urbe/Numa_Consolidacao_2.6.md).
- [Core](https://github.com/AbnerCruz/Ecosystem/tree/main/apps/urbe/csharp/src/Urbe.Core), [Client](https://github.com/AbnerCruz/Ecosystem/tree/main/apps/urbe/csharp/src/Urbe.Client), [Android](https://github.com/AbnerCruz/Ecosystem/tree/main/apps/urbe/csharp/src/Urbe.Android), [Testes](https://github.com/AbnerCruz/Ecosystem/tree/main/apps/urbe/csharp/tests).
- [MainView](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Client/MainView.cs), [PluginHost](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Client/PluginHost.cs), [DocumentModel](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/DocumentModel.cs), [NoteLibrary](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/NoteLibrary.cs), [VaultReader](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/VaultReader.cs), [VaultWriter](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/VaultWriter.cs).
- [PublicationSources](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/PublicationSources.cs), [PublicationOffice](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/PublicationOffice.cs), [GraphDocument](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/GraphDocument.cs), [VideoTimeline](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/VideoTimeline.cs), [VideoProject](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/VideoProject.cs), [AssistantTools](https://github.com/AbnerCruz/Ecosystem/blob/main/apps/urbe/csharp/src/Urbe.Core/Assistant/AssistantTools.cs).
