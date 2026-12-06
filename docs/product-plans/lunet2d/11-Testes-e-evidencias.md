# 11 — Testes e evidências

**Nenhum teste, build, CI ou execução foi realizado nesta missão.** Esta seção separa o que os testes existentes **declaram** do que falta provar, e define a estratégia de prova por nível (A–D).

## 1. Inventário de testes declarados [teste-declarado]
`tests/Lunet.Tests` (≈198 arquivos, ≈31 mil linhas, 1.244 atributos `[Fact]/[Theory]` por contagem estática; um `[Theory]` conta 1). Por tema (nomes e contagens do insumo, parcialmente reconferidos):
| Tema | Suítes (declaradas) | Requisitos relacionados |
|---|---|---|
| Arquitetura/boundary | `ArchitectureTests` (14) | R36, R37 |
| Framework/jogo | Framework, Camera, TileMap, Particle, Collision, Pathfinding, Random, UI de toque (~80), GameLoopAllocation | R04, R07, R42 |
| Compilação/execução | GameCompiler*, ChangeClassifier, Composition, Context, GpuPreview, DesktopHost, HeadlessServer, GameHostProfiling | R04, R07, R08, R29 |
| IDE | Editor*, Ide*, EditorSession*, RecoveryAndExplorer, AccessibilityAudit, LunetClient (41), DirectProjectFolder, Git*, | R01, R03, R38 |
| Studios/dados | Studio*, ReusableAssetLibrary (26), Music (20), Sprite*, ProjectPalette, DataStudio (11), ContentData | R09, R10 |
| Build/APK | AndroidGameApkSignerRegression, GameApkOrientation, OfflineApkZipAlignment, GitHubGameBuild, `tools/offline-apk-check` | R16, R17 (parcial), R18 |
| Capabilities/Host | LunetCapabilityHost, LunetHostApiConformance, DesktopHost, ConnectionsView (cliente) | R28 (base) |
| Launcher local | LauncherContinuity, LauncherPreferences | R01, R22 (embrião) |
| IA | LunetAiIntent (24), Cowork (13), Expertise (10), EditSafety (9), LunetAiCapabilities | R28–R31 (base de edição segura) |
| Rede | NetworkingRealtime (20), HeadlessServer | fora de LUN-E (jogo multiplayer) |
CI declarado (`lunet2d-ci.yml`, `lunet2d-ui-screens.yml`, `lunet2d-game-apk-smoke.yml`, `lunet2d-release.yml`): testes Debug/Release, capturas headless, RNG no Windows, jornada em emulador Android 13/API 33 (nível A/B, **não aparelho**). "CI não é DEVICE" (NN-017, ADD-0035).

## 2. Ausências verificadas (sem teste porque sem código)
Entitlement, Listing, Release, Ledger, BuildRecord, ICatalogClient, Launcher de jogador, moderação, sync de saves com schema, debugger, runner de testes de usuário, plugins, capabilities de projeto/build/assets, exportação/backup de chave de jogo, notices de terceiros. Cada um vira requisito em [10](10-Especificacao-de-requisitos.md).

## 3. Baseline impedido (a executar antes do G2 de qualquer fatia)
Impedimento: **sem .NET SDK 10 nesta missão** (não instalar). Passos futuros:
1. `dotnet run tests/consistency/Check.cs` (AGENTS §5).
2. `dotnet test --project apps/lunet2d/tests/Lunet.Tests` (Debug e Release), registrando contagem real (reconciliar 1.244 × 1.459).
3. `bash apps/lunet2d/tools/roadmap-status.sh` e reconciliar caixa a caixa com o código (C3).
4. Jornada Android no emulador do CI (`ci-android-journey.sh`) e `lunet2d-game-apk-smoke.yml`.
5. Medições: partida a frio, digitação, frame time (LUNET-535) — como baseline, não gate.
6. Auditoria de uso de `tools/lunet-dev.keystore` nos workflows.
Resultado do baseline entra como evidência **de estudo**; experimento novo é separado e não disfarça produção (protocolo §10.3 G2).

## 4. Estratégia de prova por requisito (níveis)
| Nível | O que prova | Exemplos de instrumentos |
|---|---|---|
| A | regra e fluxo headless/roteirizado | xUnit com fakes (catálogo, instalador, signer, rede); Avalonia headless; teste de arquitetura |
| B | processo/servidor real | dois processos (Host Lunet ↔ Mai de teste); servidor de catálogo local; emulador Android no CI; teste standalone com Hub desligado |
| C | IA real ou uso real | agente real gerando e compilando um jogo pequeno via capabilities; uso real de projeto existente |
| D | humano/aparelho | **não alegado**; registrar `known_issues` (teclado/TalkBack/GPU/instalação real) |

### 4.1 Provas críticas propostas (experimento isolado, quando autorizado; não produção)
- **PX1 Standalone:** executar UJ-C1 e UJ-C7 com rede/Hub/conta desabilitados (R35).
- **PX2 Instalação (H3):** em emulador, instalar APK de jogo por `PackageInstaller` com falhas injetadas (hash, espaço, cancelamento) (R23).
- **PX3 Chave:** exportar/restaurar chave de jogo e provar update assinado compatível (R17).
- **PX4 Ledger:** build com N assets gera ledger/notices exatos e bloqueia pendência (R14, R15).
- **PX5 Capability para Mai:** Host em processo + agente de teste: descobrir, recusar sem grant, compilar com cancelamento (R28, R29, R31).
- **PX6 Catálogo:** máquina de estados e submissão com servidor fake (R33).
- **PX7 Saves:** schema/migração/sync com conflito (R27).

## 5. Evidência exigida por fatia (G3)
Para cada fatia integrada: testes novos (A/B) verdes no CI, regressão do baseline, handoff com `base_commit`, `reuse_assessment` e `known_issues` (o que não foi testado no aparelho), atualização do ROADMAP, release do app se o código mudou (ADD-0034). Resultado de IA/UX registra capturas (checklist de design §9). **Não** apresentar CI/headless/emulador como teste no aparelho.

## 6. Conferência de reconstruibilidade (protocolo §10.5)
Um revisor independente da autoria deve, só com as fontes canônicas citadas em [00](00-Indice.md), responder: (1) o que é o Lunet Hub e seus dois públicos; (2) como o criador gera um jogo offline e quem guarda a chave; (3) como um asset entra num jogo com direitos; (4) como um jogador instala, atualiza e preserva saves; (5) como Mai opera o Lunet sem dependência direta; (6) quais regras são do Hub do Eco e quais do Lunet Hub; (7) falhas e aceites de cada LUN-E; (8) o que depende de decisão do proprietário. **Não houve revisor independente nesta missão: bloqueio declarado**; a revisão fica para antes do G2 e deve registrar lacunas materiais (ex.: ver §5 de [03](03-Pesquisa-externa-e-comunidades.md)).
