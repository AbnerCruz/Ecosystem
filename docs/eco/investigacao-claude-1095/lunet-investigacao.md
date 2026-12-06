Modelo: Sonnet 5.5 (claude-sonnet-5-5), conforme o prompt de sistema; esforço de raciocínio: não verificável pelo agente.

# Lunet — investigação read-only (Issue #1098, missão #1095)

Base: `main` 69838fca778c9f46d09de7b7577e37d4a96384b8. Data: 05/12/2026. Nada foi editado, commitado, comentado ou compilado. Nenhum teste foi executado (só leitura e contagem estática); "testes provam" abaixo significa "o que os testes existentes declaram verificar", não resultado de execução. Rótulos: OBSERVADO (visto no código/doc), DOCUMENTADO (direção escrita), INFERÊNCIA, PROPOSTA, NÃO IDENTIFICADO (não achado no recorte).

## 0. Leitura normativa feita
AGENTS.md raiz; apps/lunet2d/AGENTS.md; docs/eco/README.md, 14, 17, 18; ADD-0038; protocolo §10 (G0–G4, 10.4 cobertura do dossiê, 10.5 reconstruibilidade); dossiê Numa 00-Indice; ROADMAP/SPEC/ADR 0007, 0010, 0014 do Lunet; relatórios em docs/audits e docs/research.

## 1. Mapa quantitativo (OBSERVADO, contagem estática)
| Projeto (src/) | .cs | linhas |
|---|---|---|
| Lunet.Framework | 120 | 20.579 |
| Lunet.Android | 85 | 23.022 |
| Lunet.Client (Avalonia) | 73 | 23.604 |
| Lunet.Core | 44 | 8.102 |
| Lunet.Ai | 37 | 6.092 |
| Lunet.Studio | 30 | 6.141 |
| Lunet.Git | 13 | 2.522 |
| Lunet.Runtime | 16 | 2.403 |
| Lunet.Editor | 17 | 2.102 |
| Lunet.Networking | 11 | 1.840 |
| Lunet.Docs / Desktop / Compiler / Host / Server | 8/7/7/2/1 | 1.063/1.054/448/149/65 |
Testes: tests/Lunet.Tests, 198 arquivos .cs, 31.090 linhas, ~1.244 atributos [Fact]/[Theory] (Theory conta 1 por método). O PR #1072 afirma "1.459 testes passaram" localmente (contagem inclui casos de Theory; não verificado). VERSION = 0.0.1-dev.1000628. ROADMAP: `tools/roadmap-status.sh` reporta 137/334 itens concluídos; Fases 0–3 quase fechadas, Fase 4 32/36, Fases 5–15 com 0 caixas marcadas, apesar de muito código das Fases 5, 7 e 8 existir.

Regra do ROADMAP (ROADMAP.md:97+): caixa [x] exige validação em aparelho quando depende de Android; por isso quase tudo implementado fica `[ ]` "feito, sem validação em aparelho". Isso diverge da diretriz vigente ADD-0035 (AGENTS raiz: sem etapa de validação no aparelho). INFERÊNCIA: o ROADMAP local subestima o que existe; usar como estado confiável exige leitura caixa a caixa.

## 2. Auditoria por subsistema

### 2.1 Framework (runtime de jogo) — src/Lunet.Framework
Existe (OBSERVADO): `Game` (Game.cs:30), loop de timestep fixo, Graphics (SpriteBatch, Camera2D/3D, Mesh3D, RenderPipeline, Shader, Compute, TileMap, TrueType/BitmapFont, ParticleEmitter, NineSlice, RenderTarget2D), Input (toque, gestos, gamepad, controles virtuais), Audio (mixer, buses), `Physics/PhysicsWorld.cs:414` sobre Box2D.NET 3.1.654 (Lunet.Framework.csproj:9), Scenes/Scene2D.cs:20, UI de toque (Button/Slider/Toggle/Grid/List/ScrollArea, layouts), Pathfinding, Storage/ISaveStore, Multiplayer/SplitScreen+TurnOrder, Content (PngDecoder, Localization, StaticModel, SpatialComposition), Inspection (atributos), RandomSource/RandomField (Xoshiro256**, Philox).
Testes provam (nomes/contagem): FrameworkTests 20, FrameworkExtrasTests 21, CameraTests 19, GraphicsStateTests 18, TileMapTests 13, ParticleTests 12, Touch*/UiLayout* ~80, CollisionTests 10, PathfindingTests 10, LunetRandomTests 10 (job extra `random-windows` compara vetores RNG no Windows, lunet2d-ci.yml), GameLoopAllocationTests, ArchitectureTests 14. Testes de arquitetura: Framework não depende de nada Lunet (ArchitectureTests.cs:25), Core não depende de Compiler/Runtime/Android (:28), Runtime só de Framework (:34), Editor só de Compiler (:44), sem ciclos (:76), pacote de física revisado (:64).
Só especificado/pendente: ROADMAP Fase 4 abertos: física completa com ADR da escolha de backend (ROADMAP ~l.300–352; ADR 0009 existe), Tilemaps "completos", UI (layout/âncoras/nine-slice/temas) e Profiler (Fase 4, 4 itens `[ ]`); Interoperabilidade Point/Size (LUNET-302) com CI pendente.
Contradição com 14-Lunet: 14 diz "Framework utilizável sem IDE" — compatível (framework independente, ADR 0007 + teste de arquitetura). Mas 14 diz "foco 2D/2.5D mobile-first, sem proibir outras capacidades": compatível com ADR 0014 (SPEC §2 "2D only" substituído), porém SPEC.md ainda tem a seção de produto "2D" e o nome do app é Lunet2D/lunet2d (ecosystem.json: "Ambiente de criação de jogos 2D").

### 2.2 Runtime / engine gráfico — src/Lunet.Runtime, tools/wgpu-runtime
Existe: `WgpuGraphicsBackend` (Runtime/Graphics/WgpuGraphicsBackend.cs:10; partial, implementa Spatial/Compute/Programmable/AdvancedTarget), `WgpuCompute`, `WgpuPrograms`, `StaticGltfReader/Writer` (SharpGLTF.Core 1.0.7), `SoftwareGraphicsBackend`, `HeadlessGameRunner`, `GameLoader`, Profiling, Inspection (`ObjectInspector`). Biblioteca nativa em C: tools/wgpu-runtime (frame.c, sprites.c, meshes.c, compute.c, program.c, glsl.c, surface.c, build-android.sh, verify-linux.sh, Verify.cs). Android também tem backend GLES (Lunet.Android/Gles) e `IsolatedGpuPreview` (processo separado).
Testes provam: GpuPreviewTests, GraphicsStateTests, SortedBatchTests, PreviewFrameStatisticsTests, GraphicsBenchSampleTests, DesktopHostTests, HeadlessServerTests; GameHostProfilingTests; jornada Android no CI (tools/ci-android-*.sh; lunet2d-game-apk-smoke.yml).
Pendente/especificado: LUNET-535 partida a frio 3.138–4.674 ms no emulador (meta <1,5 s no moto g32; AOT descartado no PR #1081 com −5% e +5,7 MB, ROADMAP LUNET-535); crash do Preview Android (LUNET-536) aberto; nada medido em aparelho.
Contradições: nenhuma direta com 14. NÃO IDENTIFICADO: execução de jogo em desktop como produto (há Lunet.Desktop 1.054 linhas, que hospeda a casca; ADR 0012 "expansão multiplataforma" existe).

### 2.3 Compilação, runtime de usuário e "Engine"
Compilação Roslyn em processo: `GameCompiler` (Compiler/GameCompiler.cs:9), `ChangeClassifier` (hot reload), `LoadedAssembliesReferenceProvider`. Testes: GameCompilerOptimizationTests, ChangeClassifierTests, CompositionTests, ContextTests. ADR 0014 (aceito, 29/11/2026): "Lunet IDE" é o produto; "Lunet Engine" só conceito, sem artefato. 14-Lunet: "Não existe Lunet Engine separado" — consistente. Divergência de nome: ADR 0014 e todo o código chamam o produto de "Lunet IDE"/Lunet2D; 14-Lunet cria "Lunet Hub" (biblioteca, lojas, launcher, conta) que NÃO existe no código (ver 2.10). ADD-0038 prevalece (decisão do proprietário), então ADR 0014 e SPEC precisam ser reconciliados na fase de código, não agora.

### 2.4 Editor de código / IDE — src/Lunet.Editor, src/Lunet.Client, src/Lunet.Core
Existe: `PieceTable` (Editor/PieceTable.cs:10), UndoHistory, MultiCursor, FindReplace, CodeAnalyzer (estrutura, navegação, refatoração, via Roslyn), CodeFormatter, SyntaxHighlighter + HighlightDelta, IndentationService, EditorAssistant, Shortcuts. Casca única Avalonia: `LunetShell` (Client/LunetShell.cs:18), `WorkspaceView`, `ExplorerView`, `DocumentEditor` (AvaloniaEdit 12.0.0), `CommandPaletteView`, `SearchView`, `InspectorView`, `GitView` (Lunet.Git, C# puro, ADR 0005), `PerformanceView`, `ApkView`, `AiPanelView`, `DocsView`. Teclado próprio (KeyboardLayout, MethodCatalog, CodeKeys, KeyboardFit). Sessão e proteção: `EditorSession` (Core/EditorSession.cs:7), AutosaveJournal, AtomicFile, ProjectFolderSync/Migration, SAF (AndroidSafProjectFiles).
Testes provam: EditorTests 25, EditorKeyboardTests 15, EditorToolsTests 14, RefactoringTests 12, CodeFormatterTests, HighlightDeltaTests, Ide{Explorer,Layout,Navigation,Persistence,QuickOpen,SafetyNet,Search,Tabs}Tests, EditorSessionWriteTests, RecoveryAndExplorerTests 14, BackSequenceTests, AccessibilityAuditTests, LunetClientTests 41, DirectProjectFolderTests, GitTests 9 + GitRemoteTests. ROADMAP LUNET-538..542 (busca, Quick Open, abas, Explorer, navegação) "feito, sem validação em aparelho".
Pendente/especificado: LUNET-543 salvamento/recuperação (G6) e 544 pasta direta SAF (G7) sem "feito"; LUNET-534 teclado: acentos, latência, TalkBack no aparelho; Fase 3 "IDE" 32/33. Debug interativo (breakpoints), testes/profiling integrados no sentido de 14-Lunet (§Superfícies: "diagnóstico/debug, testes/profiling"): NÃO IDENTIFICADO como depurador; há Console/Problemas, Profiler (PerformanceView) e execução de testes do projeto do usuário não identificada.
Contradições com 14: 14 lista "Source↔Visual preserva semântica" — suportado por ADR 0007/SPEC §13 ("Política Visual ↔ Source"), testado parcialmente por Studios (formato aberto). "Projetos em pasta comum" — OBSERVADO (SAF + pastas reais). "Abrir projeto … histórico e conflitos" (LUN-E01): Git próprio existe (Lunet.Git 2.522 linhas, ProjectFolderSnapshot); conflitos multiusuário não identificados.

### 2.5 Studios — src/Lunet.Studio (domínio, 6.141 linhas) + Client/Views + Android Views
Existem (domínio + view): Sprite (SpriteDocument/Layers/Selection/History), Tile (TileStudioSession, Autotile, TiledJson), Animation (TimelineEditor), Atlas (AtlasPacking), Composition (CompositionEditor), Geometry (GeometryDocument/Editor/Preview, exporta .geo e GLB), Interface/UI (InterfacePreviewSession), Modules (ModularSprite), Physics (PhysicsPreviewSession), Particles (ParticlePresets), Shaders (ShaderPreview), Music (MusicSong, MusicRenderer, MusicBlockMixer, SoundDesigner), WAV (WaveAudioDocument), Paleta (ProjectPalette, .gpl), Vector icons. Bibliotecas globais: `StudioAssetWorkspace` (Core), `ReusableAssetLibrary` (Core; versionamento SHA-256, licença/proveniência, prévia de conflitos).
Testes provam: ReusableAssetLibraryTests 26, LunetClientSpriteTests 26, MusicStudioTests 20, SpriteSelectionTests 17, ProjectPaletteTests 14, ParticleStudioTests 9, SpriteStudioTests 7, WaveAudioDocumentTests 7, StudioJourneyTests 8 (jornadas headless), StudioSheetDetentTests, GeometryStudioTests, PhysicsStudioJourney..., StudioLeaveSavesTests (perda de dados corrigida, auditoria 26/11 E-13), StudioUnreadableFileTests; `--screens` gera 114 capturas headless (PR #1072).
Pendente: Fase 5 (ROADMAP ~l.404–420) com 0/12 marcadas e todas "sem DEVICE"; Palette: falta substituir cor; Tile: faltavam zoom/pan, brushes múltiplos, propriedades (texto antigo, possivelmente superado: ROADMAP descreve "LUNET-441 em revisão"); Painel Assets. Redesign estrutural mobile em curso (#1089).
Contradição com 14: 14 diz "Studio acelera sem esconder lógica" — alinhado a ADR 0007 (código é autoridade). A SPEC §13 chama de "Lunet Studio" a suíte; 14-Lunet usa "Studio" como parte da IDE e "ferramentas visuais de arte, geometria, animação, shader, UI, dados e áudio" — cobertura existente: todas exceto nada identificado como "debug visual" integrado.

### 2.6 Data Studio — Studio/Data/DataTable.cs (481 l.), Client/Views/DataView.cs (431), Android/DataStudioView.cs (270), DataStudioTests (11 testes, 205 l.), ContentDataTests 11
Existe (OBSERVADO): tabelas `Content/Data/*.json` + `.schema.json`; `DataTable.Parse/Validate/Set/AddRow/DuplicateRow/MoveRow/SortBy/AddColumn/ReplaceColumn/ImportCsv/ToCsv/ToCSharp` (DataTable.cs:57–449); tipos texto, inteiro, número, bool, opções, referência, JSON; chave única, obrigatórios, min/max, validação entre tabelas (`Validate(otherTables)` :306). PR #1073 (aberto, rascunho, base em branch empilhada) adiciona ação explícita "Copiar classe C#" para Data Studio global/de projeto com tratamento de chaves com escape e colisão de identificador.
Testes provam: domínio de tabela (11 testes), compilação da classe gerada via compilador Lunet (declarado no PR #1073), jornada headless do Studio global.
Pendente: ROADMAP Data Studio `[ ]` "falta DEVICE"; SPEC §13 só diz "Structured JSON editing, tables, schemas, game data e validation" (uma linha). Relacionamento entre tabelas só por referência/validação; não identificado: migração de schema, import de planilha além de CSV, versionamento de schema. Contradição com 14: 14 cita "dados" como ferramenta visual; consistente. Ponte com Numa (Numa Dinâmico tem banco/Inspector — dossiê 03) não identificada; só especulação (INFERÊNCIA: candidato a Extraction Review NN-022, sem segundo consumidor ainda).

### 2.7 Build/export Android e distribuição — Core/OfflineGameApkBuilder.cs (438 l.), Android/AndroidGameApkSigner.cs (77 l., classe :13), runtime-template/, GitHubGameBuildClient.cs (191), GitHubGameBuildWorkflow.cs, lunet2d-release.yml
Existe: empacotador offline de APK que parte de template (`OfflineGameApkBuilder.Build`, :37; patcher de AXML/string pool `AndroidStringPoolPatcher` :332; `ValidPackage` :129), orientação via `AndroidManifestOrientationPatcher`, assinatura com chave por jogo no Android Keystore (`AndroidGameApkSigner`, `AndroidKeystoreVault`), `runtime-template/StandaloneGameActivity.cs` (176 l.) + `PackagedContentSource`; fallback opcional por GitHub Actions do usuário (ADR 0010, token do usuário). Servidor dedicado headless `lunet-server` (Lunet.Server/Program.cs). CI release publica APK arm64 do próprio Lunet (`lunet2d-release.yml`); lunet-dev.keystore em tools/ (OBSERVADO que o arquivo existe; AGENTS raiz proíbe chave de teste em publicação; não avaliei seu uso).
Testes provam: AndroidGameApkSignerRegressionTests, GameApkOrientationTests, GitHubGameBuildTests, offline-apk-check (tools/), job `apk` com emulador Android 13 (ci-android-journey.sh) e smoke `lunet2d-game-apk-smoke.yml`; auditoria 26/11 registra falha do job apk (E-09) corrigida.
Pendente: Fase 9 `[ ]` 0/10: gate "offline: criar, programar, buildar, instalar e jogar" não provado em aparelho; AAB, assinatura de release com chave do usuário (gerar/importar/backup), checagem de `zipalign`/`apksigner` só em CI; ADR 0010 "decisão provisória" ainda não registra superação (ROADMAP Fase 9 admite). Fase 10 (Cloud Build/AAB) 0/3.
Contradições com 14: LUN-E04 "build verificável e publicação controlada" + Build(project revision, toolchain, target, diagnostics, artifact hash, provenance): hoje não há registro de proveniência/hash de build no domínio (NÃO IDENTIFICADO; SPEC §21 pede BuildHash/Signature como metadata). LUN-E06 "Mai … toolchain remota/executor" — toolchain remota não é decisão tomada (14 proíbe decidir sem provas).

### 2.8 Rede, IA, plugins (relevantes ao Eco)
Rede: Lunet.Networking (INetworkTransport; UdpTransport/Loopback/NetworkSimulator em Transport/; LiteNetLib interno; TcpGameSessions; Replication; Discovery LAN). Testes: NetworkingRealtimeTests 20, HeadlessServerTests. Fase 7 0/16 por falta de DEVICE; sem diretório online/matchmaking real.
IA: Lunet.Ai (37 arquivos): co-work, diff/undo com hash, Stream, Keystore, modelos por jogo, `AiRunCoordinator` em Android. Testes: LunetAiIntentTests 24, LunetAiCoworkTests 13, LunetAiExpertiseTests 10, LunetAiEditSafetyTests 9, GlobalAiTests, AiCoworkShellTests. AGENTS raiz §1.3 (ADR-0033) exige IA unificada; lunet2d-ci roda `platform/agent-runtime/projection.py`. ROADMAP Fase 8 ("adaptar Agent Runtime compartilhado … sem sistema paralelo") 0/11 e "LUNET-AI-002" 5/13. INFERÊNCIA: LUN-E06 (Mai opera Lunet por capabilities) depende de `Core/Capabilities/LunetCapabilityHost.cs` e de `EcosystemHostClient` (Android, IPC com Hub; EcosystemIpcProtocol); só `text.inspect@1.0.0` está declarado em ecosystem.json — nenhuma capability de build/projeto/asset.
Plugins: NÃO IDENTIFICADO — `grep plugin` em src/**/*.cs retorna 0 arquivos; Fase 6 0/8. SPEC §14 descreve Plugin SDK, `Lunet.PluginHost`, `.lunetplugin`, permissões. Nada existe.

### 2.9 Testes e CI
200 arquivos; CI `.github/workflows/lunet2d-ci.yml`: projeção Agent Runtime/TextInspection, `dotnet test` Debug e Release, capturas headless Avalonia, job Windows para RNG. Outros: lunet2d-ui-screens.yml, lunet2d-game-apk-smoke.yml, lunet2d-release.yml. Jornada Android no emulador API 33 (tools/ci-android-journey.sh, ci-android-shell.sh, ci-android-bench.sh). Lacunas: nenhuma prova em aparelho físico (declarado em todo o ROADMAP; Fase 14 beta 0/5); nenhum teste de segurança de loja/launcher porque não existe.

### 2.10 O que 14-Lunet exige e NÃO existe (OBSERVADO por busca)
Busca por entitlement/marketplace/asset store/game store/storefront em src/ e docs retornou só SPEC §21 e ROADMAP. Itens sem código: Lunet Hub como app (biblioteca de projeto/jogo sob conta), Asset Store, Game Store, Launcher de jogador (lunet2d F7 "Launcher de jogos" = grade local "Jogar", ROADMAP LUNET-525, [ ], doc plans/f7-validacao.md — é launcher local de jogos do próprio criador, não de jogador sem IDE), Entitlement, Listing, moderação, saves sincronizados, conta Eco (todo `Identity` de 17-Contratos), histórico/colaboração (members, revision) em Project. SPEC §21 diz literalmente "Não implemente a loja agora. Apenas prepare metadata (GameId, PackageId, DeveloperId, Version…, BuildHash, Signature, ReleaseChannel)" — contradição de cronologia com 14 (lojas são alvo) ; ADD-0038 prevalece, SPEC precisa ser revisada quando G2 da fatia permitir.
Parcialmente existente e reaproveitável (INFERÊNCIA): `ReusableAssetLibrary` (hash, licença, proveniência, dependências por manifesto, rollback, prévia de conflitos) ≈ embrião de LUN-E03 local; `LauncherPreferences`/`LauncherProjectCatalog` (GameId persistente) ≈ LUN-E01 local; `LearningCatalog` (60 cursos catalogados, 1 disponível) ; `InspirationLibrary` (131 fichas, Explorar, congelado); `PlayableRevision`, `GameId` por jogo.

## 3. Comparação com 14-Lunet.md (superfícies e aceites)
| Item 14-Lunet | Estado no código (OBSERVADO) | Lacuna |
|---|---|---|
| Lunet Hub (biblioteca, lojas, launcher, conta) | não existe; Home da casca lista projetos locais | todo |
| IDE code-first, pasta comum, Explorer, abas | existe (2.4), sem DEVICE | colaboração/conflitos |
| Compilação, diagnóstico, execução/preview | existe (Roslyn, Preview GPU isolado) | debugger, testes de usuário, profiler integrado parcial |
| IA | existe (Lunet.Ai) | integração Agent Runtime compartilhado (Fase 8) |
| Ferramentas visuais | existem todas as listadas | DEVICE; Fase 5 sem caixas |
| Asset Store | só biblioteca local versionada | catálogo, aquisição, entitlement, moderação |
| Game Store / Launcher | só grade "Jogar" local | catálogo, download verificado, saves |
| LUN-E01..E08 | E01/E02 parciais locais; E03 parcial local; E04 APK local sem proveniência; E05–E08 inexistentes | G2 por fatia |
Contradições textuais: (a) "Lunet Hub" (14, ADD-0038) × "Lunet IDE" único produto (ADR 0014) e "Lunet2D" (ecosystem.json, pasta); (b) SPEC §21 "não implemente a loja" × 14; (c) SPEC/ADR 0014 mantêm "especialização 2D/2.5D", 14 "2D/2.5D mobile-first, sem proibir outras capacidades" (consistente); (d) apps/lunet2d/AGENTS.md ainda manda "pare na validação do aparelho" (itens 6–7) e ROADMAP exige DEVICE para [x], contra ADD-0035; (e) apps/lunet2d/AGENTS.md cita "Fases do SPEC" como ordem de trabalho enquanto a diretriz Eco manda fatias por gate G2. Nenhuma foi corrigida (read-only).

## 4. PRs abertos de outros agentes (registro; não interferi)
| PR | Estado em 05/12 | O que muda |
|---|---|---|
| #1089 "Lunet Studios: redesign estrutural mobile (LUNET-550)" | aberto, não rascunho, base main, mergeable clean, 17 arquivos (+452/−14), criado 04/12 | StudioKit.cs (+81): geometria em tela curta (<760 px): painel aberto vira "espiada" de 30% da altura; Faces mantém modelo ≥50%; StudioSheet reaplica altura ao redimensionar; 6 views de Studio (1 linha cada); ShellScreens.cs (+10); testes StudioSheetDetentTests (+87) e StudioJourneyTests; docs/research/studios-autoria-mobile-2026-12-04.md (+145); capturas antes/depois; handoff HO-20261204-lunet-studios-redesign.json; ROADMAP +1. Declara pendentes: pesquisa de referências, demais Studios, jornada API 33. Não provado em aparelho. |
| #1075 "[NÃO INTEGRAR] APK experimental ARM64 — snapshot 7962db4" | rascunho, base branch codex/lunet-integrated-20261129, 1 arquivo (+69): `.github/workflows/lunet-experimental-arm64-20261129.yml` | workflow separado compila SHA imutável 7962db40…, versionCode 1000622, verifica pacote/ABI/alinhamento/assinatura/SHA-256; sem código de produto. Provavelmente obsoleto (#1074 já foi integrado; main está em .628). |
| #1073 "LUNET-548 · C# gerado no Data Studio" | rascunho, base feat/lunet-studio-mobile-first-20261128 (empilhado em #1072), 5 arquivos (+119/−9) | "Copiar classe C#" no Data Studio global/projeto (src/Lunet.Studio, Client, 2 testes, manual offline). |
| #1072 "LUNET-548 · Gestos de autoria no Studio mobile-first" | rascunho, base feat/lunet-graphics-foundation-20261128, 14 arquivos (+522/−46) | canvas compartilhado: toque inicial antes de editar, cancela conteúdo transitório ao pinçar; Sprite/Mapa/Música; ci-android-shell.sh; handoff HO-20261128-lunet-studio-mobile-first. #1071 e #1074 (bases) constam merged. INFERÊNCIA: #1072/#1073 podem estar obsoletos frente a #1074/#1077; precisam verificação semântica antes de qualquer decisão (não fiz). |
| #1038 "fix(lunet): publicar E1–E3 como dev.1000593" | aberto, não rascunho, label `precisa-reconciliar`, mergeable=false (dirty); 4 arquivos (+8/−3): VERSION, VERSION_CODE, CHANGELOG, AgentsChat | recua versão para 1000593 enquanto main está em 1000628; já classificado obsoleto na auditoria 26/11 (conclusao-integral H0). Não merge-ável como está. |

## 5. Pesquisa externa (breve; LIMITES)
Limite: WebFetch falhou por rede (hosts docs.godotengine.org, defold.com, docs.unity3d.com, bevyengine.org, wiki.gdevelop.io não resolveram na sessão; precisariam ser liberados). Só WebSearch funcionou; abaixo está o que os trechos retornados dizem, sem abrir as páginas. Fontes primárias a ler integralmente na etapa E2.
- Godot, editor Android: [artigo oficial do beta Play Store](https://godotengine.org/article/android_godot_editor_play_store_beta_release/): editor de GDScript completo com indentação, realce, autocompletar e documentação; [docs "Using the Android editor"](https://docs.godotengine.org/en/stable/tutorials/editor/using_the_android_editor.html): teclado/mouse Bluetooth recomendados; versões antigas sem C# e sem editor externo, UX não otimizada para telefone; [atualização mobile abr/2026](https://godotengine.org/article/godot-mobile-update-apr-2026/): ~49% dos devs miram mobile, instabilidade ligada à variedade de drivers GPU Android. Relevância: Lunet resolve o mesmo problema de ergonomia com teclado próprio (LUNET-534).
- Defold: [Defold Product Overview](https://defold.com/product) (via busca): grátis, Lua, exporta Android/iOS; editor só desktop (Windows/Linux/macOS); licença derivada da Apache 2.0 que proíbe vender o motor; jogos sem royalties. Relevância: Lunet é editor-no-aparelho, diferencial.
- GDevelop: [gdevelop.io/features](https://gdevelop.io/features) (via busca): open source, no-code por eventos, 130+ comportamentos/extensões, loja interna de assets/templates/extensões usada direto no editor; Android com publicação limitada no plano gratuito. Relevância: referência de Asset Store integrada ao editor.
- Unity: [Asset Store Submission Guidelines](https://assetstore.unity.com/publishing/submission-guidelines) (via busca): EULA padrão, sem licença customizada salvo Verified Solution; dependências UPM declaradas; revisão ≥5 dias úteis; motivos de rejeição no portal. Relevância: LUN-E08 (draft/submitted/rejected/published/withdrawn) e "direito de uso ≠ redistribuição". Unity Hub não foi coberto pelos resultados (lacuna).
- Bevy: [Bevy's Sixth Birthday](https://bevy.org/news/bevys-sixth-birthday/), [Bevy 0.19](https://bevy.org/news/bevy-0-19/), [bevy_editor_prototypes](https://bevyengine.github.io/bevy_editor_prototypes): sem editor oficial; editor em construção sobre Bevy UI + BSN; filosofia "editor não substitui Rust"; ausência de editor citada como resistência de adoção por equipes com artistas ([post](https://rinoxide.substack.com/p/bevys-fifth-birthday-the-editor), [discussão](https://github.com/bevyengine/bevy_editor_prototypes/discussions/1)). Relevância: valida o par "código autoridade + editor que acelera" de ADR 0007; confiança média (posts de blog; resumo de busca).
- Launchers/lojas: apenas as referências já citadas em 14-Lunet (JetBrains Toolbox, Steamworks) — não abertas por mim.
Comunidades (E3): evidência obtida = os links Bevy acima e feedback citado no artigo Godot; não houve acesso a Reddit/Discord/fóruns; "aprovam/rejeitam/desejam" do Lunet em particular NÃO foi levantado. Confiança baixa a média.

## 6. Índice proposto do dossiê Lunet (padrão Numa; 00–10 + anexos)
Local sugerido: `docs/product-plans/lunet/dossie/` (PROPOSTA; não decidi). Abrir com 00-Indice (rótulos OBSERVADO/DOCUMENTADO/NÃO IDENTIFICADO/PROPOSTA/RISCO/VALIDAÇÃO, base de commit fixada, precedência: ADD-0038 > ADR 0014/0007 > SPEC).
- 00 Índice, precedência e intenção do proprietário (Lunet Hub, IDE code-first, lojas, launcher, sem Engine separado, DEC-0072).
- 01 Identidade e visão do produto concluído (criador × jogador; mobile-first; 2D/2.5D sem proibir).
- 02 Auditoria interna integral por subsistemas (este arquivo ampliado: framework, runtime/wgpu, compilador, IDE, Studios, Data Studio, build/APK, rede, IA, Git, docs/aprender, CI), com commit fixado e matriz DOCUMENTADO×OBSERVADO×TESTADO.
- 03 Pesquisa externa: engines/IDEs (Godot, Defold, GDevelop, Unity, Bevy, MonoGame), lojas/launchers (Toolbox, Steamworks, Asset Store), com fontes primárias lidas e licenças.
- 04 Comunidades: aprovam/rejeitam/desejam (editores mobile, code-first, lojas de assets, moderação) com URLs e confiança.
- 05 UX, acessibilidade e jornadas (criador no celular, jogador sem IDE; teclado próprio; TalkBack; Studios mobile-first).
- 06 Domínio e estados (Project, Asset, Entitlement, Build, Listing, InstalledGame, Save; ciclo draft→published→withdrawn) reconciliado com 17-Contratos.
- 07 Arquitetura e fronteiras: Framework/Runtime/IDE/Studios/Hub; Source↔Visual; Hub não-dependência (NN-003/023); casca Avalonia (ADR 0013); relação com Engine conceitual (ADR 0014).
- 08 Dados, portabilidade, migração e recuperação (pasta SAF, GameId, bibliotecas versionadas, saves, backup/export, compatibilidade de projetos existentes).
- 09 Build, assinatura, distribuição e proveniência (APK offline, chave por jogo, AAB, GitHub fallback, hash/atestado, Launcher; ADR 0010 superação).
- 10 Integrações Eco: conta Eco, sync, Mai (LUN-E06), Fantasy (LUN-E07), Numa (Data Studio ↔ banco), capabilities/grants.
- 11 Segurança e privacidade (código de terceiros, assets, execução de jogos baixados, moderação, chaves).
- 12 Confronto crítico e decisões (incl. decisões rejeitadas: Engine separado, plugins imediatos).
- 13 Especificação: matriz de requisitos com ID (LUN-Rxx) ← LUN-E01..E08, fonte, falhas, aceite, método de prova, estado.
- 14 Testes, evidências e provas pendentes (DEVICE explicitamente separado; G1/G2).
- 15 Roadmap e mandato Lunet 1.0 (fatias, gates G0–G4, dependências, concorrência de PRs).
- Anexo: teste de reconstruibilidade (§10.5) e registro de lacunas.

## 7. Lacunas e hipóteses
1. Hub × IDE × Launcher: separação em binários é "decisão técnica futura" (14); hipótese H1: um único APK `io.lunet.studio` com modos criador/jogador versus apps separados. Sem prova.
2. Conta Eco/entitlements/sync dependem de plataforma ainda sem código (17-Contratos; T2 pendente). Hipótese H2: Lunet local continua standalone (NN-003/023) e a loja só opera online.
3. Distribuição de jogos no Android (instalação por PackageInstaller vs. execução dentro do launcher/sandbox): decisão aberta; hipótese H3 exige prova (18-Transicao cita PackageInstaller).
4. Moderação/direitos de assets/jogos e modelo comercial: 14 proíbe decidir sem provas.
5. Quanto do ROADMAP "sem DEVICE" realmente funciona: nenhuma execução minha; precisa baseline (rodar `dotnet test`, jornada Android no CI).
6. Contagem de testes (~1.244 atributos vs 1.459 citado) não reconciliada.
7. Comunidade específica do Lunet e de editores mobile não pesquisada (rede restrita); fontes primárias de Godot/Defold/Unity/Bevy/GDevelop precisam ser lidas inteiras.
8. Uso e proteção de `tools/lunet-dev.keystore` não auditado; AGENTS raiz proíbe publicação com chave de teste.
9. Obsolescência de #1072, #1073, #1075, #1038 não verificada contra o conteúdo atual da main (só metadados).
10. Execução de testes do projeto do usuário e debugger de código: ausência não comprovada em todos os branches.

## 8. FATO × INFERÊNCIA
FATO (observado hoje na main ou nos metadados lidos): a estrutura e contagens da §1; os projetos e caminhos citados existem; ArchitectureTests fixam as dependências indicadas; não há código com "plugin" nem entidades de loja/entitlement em src/; SPEC §21 diz "Não implemente a loja agora"; ADR 0014 aceita e proíbe artefato "Engine"; ROADMAP: 137/334, Fase 5+ sem caixa marcada; estado dos 5 PRs (campos da API de 05/12); 14-Lunet descreve Lunet Hub, Asset Store, Game Store, Launcher.
INFERÊNCIA: que o ROADMAP subestima o implementado; que #1072/#1073/#1075/#1038 estejam obsoletos; que ReusableAssetLibrary/LauncherPreferences sejam embriões reaproveitáveis; que o Data Studio possa ser candidato a Extraction Review com o Numa; que a Fase 8 seja o ponto de integração com o Agent Runtime e LUN-E06.
NÃO VERIFICADO: qualquer comportamento em execução, testes verdes, pontos de DEVICE, performance, conteúdo completo das fontes externas.
