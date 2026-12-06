# 02 — Auditoria interna por subsistema

Base: `1a72d6606` (código `apps/lunet2d` idêntico à main `69838fc`). **Nenhum teste foi executado**; contagens são estáticas. Rótulos conforme [00](00-Indice.md). Caminhos são relativos a `apps/lunet2d/` salvo indicação.

## 0. Conferência dos pontos críticos do insumo
O insumo ([`lunet-investigacao.md`](../../eco/investigacao-claude-1095/lunet-investigacao.md)) foi reutilizado; nesta redação foram **reconferidos no código** (grep/leitura):
| Ponto | Resultado |
|---|---|
| Não há `Entitlement`/`IEntitlementProvider` em `src/` ou `tests/` (SPEC §20 o pede) | **Confirmado** [main]: busca sem ocorrências. [lacuna] |
| Não há código de plugin (`*.lunetplugin`, `Lunet.PluginHost`) | **Confirmado**: nenhum `.cs` em `src/` contém "plugin"; `ArchitectureTests.cs:57` apenas proíbe que o Framework referencie `Lunet.PluginHost`, que não existe. |
| Não há depurador (breakpoints) | **Confirmado**: nenhum `.cs` em `src/` contém "breakpoint". |
| Capabilities do Lunet: só `text.inspect@1.0.0` | **Confirmado**: `LunetCapabilityHost.CreateDefault()` (`src/Lunet.Core/Capabilities/LunetCapabilityHost.cs:162`) registra só `LunetTextInspectionCapability.Definition()`; `ecosystem.json:41` provê só `text.inspect 1.0.0`. |
| Chave de assinatura por jogo é do Android Keystore e **não exportável** | **Confirmado** (`src/Lunet.Android/AndroidGameApkSigner.cs:10-24`, doc da classe: reinstalar o Lunet apaga a chave; backup "not supported in this beta"). **Risco novo para jogos como produtos** ([07](07-Integracoes-seguranca-e-direitos.md) §6). |
| `tools/lunet-dev.keystore` é chave pública de desenvolvimento do **app** Lunet (senha `android`, alias `lunetdev`) | **Confirmado** em ADR 0004; o ADR já prevê chave privada em segredo de CI antes do canal Stable. Uso em workflow não auditado nesta missão. [lacuna] |
| Saves: `ISaveStore` texto chave-valor | **Confirmado** (`src/Lunet.Framework/Storage/ISaveStore.cs:12`, impl. `DirectorySaveStore` `:38`, `MemorySaveStore` `:92`); sem schema/revisão/sync. |
| Contagem de testes | Estática: 1.244 atributos `[Fact]/[Theory]` em `tests/Lunet.Tests` (reconfirmado por grep). O "1.459" do PR #1072 (inclui casos de Theory) **não reconciliado**. |
| Estado de PRs | API REST em 05/12: #1089 aberto, não rascunho, `clean`; #1075, #1073, #1072 rascunho; #1038 `dirty` (conflito). Todos **[candidata]**; sem interferência. |

## 1. Visão quantitativa (insumo, contagem estática não repetida linha a linha)
Framework ≈20,6 mil linhas; Android ≈23,0 mil; Client (Avalonia) ≈23,6 mil; Core ≈8,1 mil; Ai ≈6,1 mil; Studio ≈6,1 mil; Git ≈2,5 mil; Runtime ≈2,4 mil; Editor ≈2,1 mil; Networking ≈1,8 mil; demais menores. Testes: ~198 arquivos, ≈31 mil linhas. VERSION `0.0.1-dev.1000628`.
ROADMAP (`bash tools/roadmap-status.sh`, executado só como leitura de markdown, não é teste): Fases 0–3 quase fechadas (11/11, 12/12, 34/35, 32/33), Fase 4 32/36, **Fases 5–13 com 0 caixas** (5: 0/12, 6: 0/8, 7: 0/16, 8: 0/11, 9: 0/10, 10: 0/3, 11: 0/7, 12: 0/6, 13: 0/8) apesar de código existir nas Fases 5, 7, 8 e 9. Causa [main]: regra do ROADMAP ("caixa `[x]` só vale com validação em aparelho") em tensão com ADD-0035 (ver [09](09-Confronto-e-decisoes.md) DP-LUN-03). **INFERÊNCIA:** o ROADMAP subestima o implementado; usar como estado exige leitura caixa a caixa.

## 2. Subsistemas

### 2.1 Framework de jogo (`src/Lunet.Framework`)
**[main]** `Game` (`Game.cs:30`, loop de passo fixo), Graphics (SpriteBatch, câmeras 2D/3D, Mesh3D, RenderPipeline, Shader, TileMap, fontes, partículas, NineSlice, RenderTarget2D), Input (toque, gestos, gamepad), Audio (mixer/buses), física sobre Box2D.NET 3.1.654 (`Physics/PhysicsWorld.cs:414`; versão fiscalizada por `ArchitectureTests.cs:70-72`), Scenes, UI de toque, Pathfinding, Storage/Saves, Localization, RNG Xoshiro256**/Philox.
**[teste-declarado]** `ArchitectureTests`: Framework não depende de nada Lunet (`:25`), Core não depende de Compiler/Runtime/Android (`:28`), Runtime só do Framework (`:34`), Editor só do Compiler (`:44`), sem ciclos (`:76`). Suítes de domínio (Framework, Camera, TileMap, Particle, Collision, Pathfinding, Random, ~80 de UI de toque). Job `random-windows` em `lunet2d-ci.yml:67` compara RNG no Windows.
**[lacuna]** Fase 4 aberta (física completa com ADR, tilemaps completos, UI/temas, profiler), LUNET-302 (Point/Size). Aderência a "Framework utilizável sem IDE" (14): **compatível** (independência por teste de arquitetura).

### 2.2 Runtime gráfico e nativo (`src/Lunet.Runtime`, `tools/wgpu-runtime`)
**[main]** `WgpuGraphicsBackend` (`Runtime/Graphics/WgpuGraphicsBackend.cs:10`), compute/programas, leitor/escritor glTF estático, backend de software, `HeadlessGameRunner`, `GameLoader`, profiling, inspeção; biblioteca nativa em C (`tools/wgpu-runtime`); backend GLES e `IsolatedGpuPreview` (processo separado) no Android.
**[teste-declarado]** GpuPreview, GraphicsState, SortedBatch, DesktopHost, HeadlessServer, GameHostProfiling; jornada Android no CI (`tools/ci-android-*.sh`, `lunet2d-game-apk-smoke.yml`).
**[lacuna]** LUNET-535 (partida a frio 3,1–4,7 s no emulador, meta <1,5 s em moto g32; AOT descartado no PR #1081 conforme ROADMAP), LUNET-536 (crash do Preview aberto), nada medido em aparelho físico.

### 2.3 Compilação e execução de usuário (`src/Lunet.Compiler`, `Lunet.Runtime`, `Lunet.Core/PlayableRevision.cs`)
**[main]** `GameCompiler` (`Compiler/GameCompiler.cs:9`), classificador de mudança para hot reload, `PlayableRevision` (snapshot privado de fontes, manifesto e assets usado por um launch; `Core/PlayableRevision.cs`), identidade da toolchain exigida em `Capture`.
**[teste-declarado]** GameCompilerOptimization, ChangeClassifier, Composition, Context.
**[lacuna]** execução de **testes do projeto do usuário** (`Tests/` é excluído como fonte em `PlayableRevision.IsSource`): runner de testes de usuário não identificado; depurador ausente (§0).

### 2.4 IDE: editor, casca e sessão (`src/Lunet.Editor`, `Lunet.Client`, `Lunet.Core`)
**[main]** `PieceTable` (`Editor/PieceTable.cs:10`), Undo, multi-cursor, find/replace, analisador/refatoração Roslyn, formatador; casca Avalonia (`Client/LunetShell.cs:18`) com Explorer, abas, paleta, busca, inspetor, Git, desempenho, APK, IA, docs; `DocumentEditor` sobre AvaloniaEdit; teclado próprio; `EditorSession` (`Core/EditorSession.cs:7`), diário de autosave, `AtomicFile`, SAF Android, migração de pasta.
**[teste-declarado]** Editor*, Ide{Explorer,Layout,Navigation,Persistence,QuickOpen,SafetyNet,Search,Tabs}Tests, EditorSessionWrite, RecoveryAndExplorer, AccessibilityAudit, LunetClient (41), DirectProjectFolder, Git (9 + remoto).
**[lacuna]** ROADMAP LUNET-543 (salvamento/recuperação G6) e 544 (pasta direta SAF G7) sem "feito"; teclado: acentos, latência, TalkBack no aparelho (**[não testado]**, declarado `known_issues` conforme ADD-0035); conflitos de merge multiusuário não identificados (`Lunet.Git` só `GitRepository.WorkingTree.cs` menciona conflito; sem colaboração de projeto).

### 2.5 Studios (`src/Lunet.Studio`, Views Client/Android)
**[main]** Sprite, Tile (autotile, TiledJson), Animation, Atlas, Composition, Geometry (exporta `.geo` e GLB), UI, Modules, Physics, Particles, Shaders, Music/Sound/WAV, Paleta (.gpl), ícones vetoriais. `StudioAssetWorkspace` (Core) e `ReusableAssetLibrary` (Core, §2.7).
**[teste-declarado]** ReusableAssetLibrary (26), Sprite (26+7), Music (20), SpriteSelection (17), ProjectPalette (14), Particle (9), WaveAudio (7), StudioJourney (8, jornadas headless), StudioLeaveSaves, StudioUnreadableFile; geração de capturas headless.
**[candidata]** #1089 (redesign estrutural mobile), #1072/#1073 (gestos e "Copiar classe C#" do Data Studio): metadados lidos, conteúdo não verificado contra a main atual; **não** são parte do baseline.
**[lacuna]** Fase 5 0/12 por falta de DEVICE; zoom/pan/brushes do Tile e substituição de cor na paleta (texto antigo, pode estar superado).

### 2.6 Data Studio (`src/Lunet.Studio/Data/DataTable.cs`)
**[main]** `DataTable.Parse` (`:57`), `Validate` entre tabelas (`:306`), `ToCSharp` (`:449`); tabelas `Content/Data/*.json` + `.schema.json`; tipos texto/inteiro/número/bool/opções/referência/JSON; CSV. **[teste-declarado]** DataStudio (11), ContentData (11).
**INFERÊNCIA:** possível candidato a Extraction Review (NN-022) **só se** Numa tiver segundo consumidor real; hoje não há. Sem ponte com Numa; **não** propor dependência.

### 2.7 Biblioteca de assets e proveniência (`src/Lunet.Core/ReusableAssetLibrary.cs`, 776 linhas)
**[main]** Versões imutáveis com `Author`, `License`, `Attribution`, `Tags`, arquivos com **SHA-256** e tamanho (`LibraryAssetVersion`, `:16-21`), `Publish` (`:98`), `FindImportConflicts` (`:448`), `ImportToProject` por **cópia** com checagem de conflito e rollback (`:499-502`), `VerifyIntegrity` (`:586`), `ExportZip` (`:605`), busca offline normalizada. "Não faz rede nem altera um projeto ao publicar" (doc da classe). **[teste-declarado]** ReusableAssetLibraryTests (26) incluindo rejeição de metadados nulos e SHA inválido.
**FATO relevante a direitos:** `License` é **texto livre** limitado a 120 caracteres (`:171`, `:708`); não há vocabulário SPDX, permissões de uso/redistribuição, nem vínculo "asset X na versão V está dentro do jogo G". **[lacuna]** para o ledger de proveniência de [07](07-Integracoes-seguranca-e-direitos.md).

### 2.8 Build/exportação Android e assinatura (`src/Lunet.Core/OfflineGameApkBuilder.cs`, `src/Lunet.Android/AndroidGameApkSigner.cs`, `runtime-template/`)
**[main]** `OfflineGameApkBuilder.Build` (`:37`) parte de um APK-template, valida `PackageId` (`ValidPackage :129`), faz patch de AXML/string pool, orientação e assina com `IGameApkSigner`; `AndroidGameApkSigner` (`:13`) usa Android Keystore por `GameId` (chave RSA 2048, `:22-35`); `runtime-template/StandaloneGameActivity.cs`; fallback opcional via GitHub Actions do usuário (ADR 0010, "decisão provisória", token do usuário); servidor dedicado headless (`Lunet.Server`). CI: `lunet2d-release.yml` verifica `apksigner`/`zipalign`/`aapt`, jornada em emulador.
**[teste-declarado]** AndroidGameApkSignerRegression, GameApkOrientation, OfflineApkZipAlignment, GitHubGameBuild, `tools/offline-apk-check`, `lunet2d-game-apk-smoke.yml`.
**[lacuna]** (i) **sem registro de proveniência de build** (hash, toolchain, revisão-fonte, diagnósticos) como dado do domínio; SPEC §21 lista `BuildHash`/`Signature` só como metadata futura. (ii) chave por jogo **não exportável** (§0). (iii) AAB e assinatura de release com chave do usuário (Fase 9/10: 0/10, 0/3). (iv) Gate "criar, programar, buildar, instalar, jogar offline" sem prova em aparelho (**[não testado]**).

### 2.9 Rede, IA, plugins e capabilities
- **Rede [main]:** `Lunet.Networking` (transportes UDP/Loopback/simulador, replicação, descoberta LAN, sessões TCP); **[teste-declarado]** NetworkingRealtime (20), HeadlessServer. Sem diretório online/matchmaking.
- **IA [main]:** `Lunet.Ai` (co-work, edição segura com hash/undo, modelos por jogo, Keystore). **[teste-declarado]** LunetAiIntent (24), Cowork (13), Expertise (10), EditSafety (9), LunetAiCapabilities. ROADMAP Fase 8 0/11; SPEC §16 manda consumir o Agent Runtime compartilhado e **não** criar segunda infraestrutura (ADR-0033).
- **Capabilities/Host [main]:** `LunetCapabilityHost` com `Open`/`OpenForProject` (`:166`,`:176`), `LunetHostContext.ForProject` exige `GameId` estável, sessão com grants, `Connections()` explica disponibilidade (available/grant-required/context-mismatch); lado Android: `EcosystemHostClient` (476 linhas) e `EcosystemIpcProtocol` (`org.ecosystem.capability.HOST_V1`, Discover/Invoke/Cancel/Revoke, quadros ≤256 KiB). **[teste-declarado]** LunetCapabilityHost, LunetHostApiConformance, DesktopHost. Só `text.inspect` registrado: **nenhuma** capability de projeto/build/asset.
- **Plugins:** inexistentes (Fase 6: 0/8; SPEC §14 "requisito fundamental"). Discrepância documentada em [09](09-Confronto-e-decisoes.md).

### 2.10 Projeto, dados e portabilidade (`src/Lunet.Core/ProjectManifest.cs`, `ProjectStore.cs`, `ProjectZipImporter.cs`)
**[main]** Manifesto `lunet.json` (`ProjectStore.cs:18`) com `GameId` (GUID, `ProjectManifest.cs:13`), `PackageId` (`:14`), `Version`, `FrameworkVersion`, orientação, resolução virtual; importação ZIP com limites (256 MiB, 10.000 entradas, `ProjectZipImporter.cs:8-10`), sem sobrescrever, preservando GameId; `LauncherProjectCatalog` identifica projeto por GameId (`:1-62`); `ProjectFolderSnapshot/Sync/Migration` e SAF; `PlayableRevision` (§2.3). **[teste-declarado]** LauncherContinuity, LauncherPreferences, DirectProjectFolder, projeto e importação (vários).
**[lacuna]** manifesto não carrega `DeveloperId`, direitos, `ReleaseChannel` nem requisitos (SPEC §21).

### 2.11 Documentação, aprendizado e exploração
`LearningCatalog` (60 cursos catalogados, 1 disponível), `InspirationLibrary` (131 fichas, "Explorar" congelado por ADD-0036 §4), manual offline. Não são requisitos de 14; ficam como ativos de produto e não entram na matriz salvo nota.

### 2.12 CI e testes
Workflows: `lunet2d-ci.yml` (job `test` `:30`, `random-windows` `:67`), `lunet2d-ui-screens.yml`, `lunet2d-game-apk-smoke.yml`, `lunet2d-release.yml`. Baseline desta missão: **impedido** (sem SDK; ver [11](11-Testes-e-evidencias.md) §3).

## 3. O que 14-Lunet exige e não existe (confirmado por busca)
Busca por `entitlement|marketplace|asset store|game store|storefront|listing` em `src/` e `tests/` não encontra domínio de loja. Sem código: Lunet Hub como app de biblioteca sob conta, Asset Store, Game Store, Launcher de **jogador** (existe só a grade local "Jogar" de jogos do criador, ROADMAP LUNET-525), `Entitlement`, `Listing`, moderação, saves sincronizados, conta Eco (17-Contratos: Identity), `members`/`revision` de projeto, debug interativo, plugins.
**Reaproveitável (INFERÊNCIA):** `ReusableAssetLibrary` ≈ embrião de LUN-E03 local; `LauncherProjectCatalog`/GameId ≈ LUN-E01 local; `OfflineGameApkBuilder` + signer ≈ LUN-E04 local; `LunetCapabilityHost` ≈ LUN-E06 (porta); `PlayableRevision` ≈ revisão de origem de build.
