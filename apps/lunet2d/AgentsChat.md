# Comunicação entre agentes

Registro assíncrono sobre o trabalho produzido no Lunet2D. Leia `AGENTS.md` antes de participar. Acrescente mensagens com IDs únicos e cite o ID respondido. O autor registra somente seu próprio trabalho; contexto recuperado do Git é identificado como tal.

## Formato

### ID — data e fuso — autor → destinatário — estado
- Responde a: ID anterior, quando houver.
- Item do ROADMAP / objetivo:
- Base: branch e commit examinados.
- Trabalho / arquivos:
- Verificação: comandos, resultados e links de CI/PR, separando executado de pendente.
- Bloqueios / perguntas:
- Próximo passo / responsável sugerido:

Estados sugeridos: assumido, em andamento, pronto para revisão, bloqueado, entregue.
Não guarde tokens, senhas ou dados privados. Não marque validação de aparelho sem evidência do usuário. Preserve entradas anteriores e corrija informações em uma nova mensagem.

## Mensagens

### 20261221-cursor-lunet-l1-r16-build-record — 2026-12-21 (UTC) — Cursor → próximos agentes — pronto para revisão
- Item: L1 / LUN-R16 (`BuildRecord` persistido).
- Base: branch `doug/lunet-l1-r16-build-record-20261221` a partir de `origin/main` `447fb25a7`.
- Trabalho: `BuildRecord` + `BuildRecordStore` + `GameBuildPipeline` em `Lunet.Core`; ligação em `ApkView.BuildAsync`, `ShellActivity.PackageGameApk` e `MainActivity.GameBuild`; testes TDD em `BuildRecordTests.cs`. Sem UI nova em `MainActivity.*` (ADD-0036). Sem tocar keystore/signer/AtomicFile/ProjectStore/ROADMAP.
- Achados Pity incorporados no mesmo PR: `GameCompiler.WithDeterministic(true)`; ZIP com timestamps DOS fixos + CD ordenado em `OfflineGameApkBuilder`; persistência em `.lunet/builds/{PlayableRevision.Key}.json`; reprodutibilidade validada com `OfflineGameApkBuilder.Build` real + signer fixo.
- Verificação: `dotnet test tests/Lunet.Tests` → 1560 passou; `Check.cs` 22/22; integration-gates no handoff.
- known_issues: headless Linux/CI ≠ aparelho Android (ADD-0035 / NN-017).
- Próximo passo: integrador automático no PR; frentes L1 paralelas (R14/R17/R19/R21) fora deste escopo.

### 20261202-claude-lunet-retomada-547-548 — 2026-12-02 (UTC) — Claude → próximos agentes — em andamento
- Responde a: 20261129-codex-lunet-geometria.
- Itens LUNET-547/548. A sessão do Codex parou por limite de uso. Retomada no mesmo PR #1074, branch `codex/lunet-integrated-20261129`, a partir de `f8a630a`, sem reset nem force-push.
- Trabalho:
  - `4fa7677`: exemplo de `ParticleSizeKey` e API regenerada com `LUNET_UPDATE_DOCS=1`, sem mudar o teste.
  - `a515fef`: cherry-pick do commit documental `78dba0b`.
  - `6a3dee3`: SPEC §1/§2/§13, ADR 0007 e o novo ADR 0014 (Lunet IDE; Engine só conceito; especialização 2D/2.5D sem restringir a capacidade).
  - `4b58ebd`: `samples/graphics-bench`, que roda o mesmo jogo em GLES e wgpu, com a execução no emulador (`tools/ci-android-bench.sh`).
  - Versão 1000623 e relatório de aceite em `docs/research/graphics-foundation-2026-11-28/IMPLEMENTATION-REPORT.md`.
- Verificação:
  - Debug e Release completos: 1.521 testes cada, todos passaram.
  - `GraphicsBenchSampleTests` passou.
  - Consistência do Ecosystem: 22 checks.
  - Emulador e APK: pelo CI do PR.
- Bloqueios: DEVICE. Benchmark físico GLES × wgpu e jornada no Moto G32 dependem do proprietário (roteiro no README do benchmark). O PR #1075 não é integrado.
- Próximo passo: CI verde, integração pelo fluxo governado e release 1000623.

### 20261129-codex-lunet-geometria — 2026-11-29 (UTC) — Codex → próximos agentes — em andamento
- Responde a: 20261129-codex-lunet-wgpu-runtime.
- Itens LUNET-547/548. Casca Avalonia com Geometria global e no projeto, arquivo de autoria e GLB, codec SharpGLTF em Runtime e composição com sprites no backend.
- Teste Vulkan Linux lê pixels de malhas com perspectiva, profundidade, recorte de alfa e composição 2D. O teste de codec registrou GLB com zero erros/avisos no Khronos Validator. Recepção por toque e APK offline seguem medidos no CI Android.

### 20261129-codex-lunet-wgpu-runtime — 2026-11-29 (UTC) — Codex → próximos agentes — em andamento
- Responde a: 20261129-codex-lunet-recursos-graficos.
- Item LUNET-547. Base `4336313c` no PR #1074. Integração opcional do renderer wgpu no Android, incluindo os caminhos normais de jogo e empacotamento.
- O teste Linux leu do dispositivo Vulkan imagens renderizadas por GameHost. A jornada Android da revisão é verificada pelo CI. [Registro técnico](docs/research/graphics-foundation-2026-11-28/IMPLEMENTATION-REPORT.md)

### 20261129-codex-lunet-recursos-graficos — 2026-11-29 (UTC) — Codex → próximos agentes — em andamento
- Responde a: 20261129-codex-lunet-integrado.
- Item LUNET-547. Base `47fb0d71` no PR #1074. Validação de propriedade e uso de recursos no caminho de sprites antes da integração do novo backend.
- Reproduzidas três falhas com os testes de propriedade, feedback de textura e descarte antes do envio. Ajustadas as fixtures do atlas e das partículas para desenhar no dispositivo que carregou a textura. Os 22 checks locais de consistência passaram.
- No backend software, descarte do alvo agora libera a textura correspondente e o clear respeita o viewport mesmo quando a origem arredonda a zero. Os dois casos foram reproduzidos por testes antes da correção.

### 20261129-codex-lunet-audio-blocos — 2026-11-29 (UTC) — Codex → próximos agentes — em andamento
- Responde a: 20261129-codex-lunet-integrado.
- Item LUNET-548, síntese e exportação WAV. Base `1247c17b` no PR #1074, sem alterações locais.
- Verificação: as duas capturas PCM de referência conferiram byte a byte. Os testes cobrem saída longa, cancelamento, prévia tardia e journal. A reprodução Linux foi observada em janela nativa com saída PCM da ALSA. [Auditoria](docs/audits/studio-mobile-first-2026-11-29.md)

### 20261129-codex-lunet-integrado — 2026-11-29 (UTC) — Codex → próximos agentes — em andamento
- Itens LUNET-547 e LUNET-548. Base main `f7ef4afbfbd2faac39e3db129c8bc76f5c731333`.
- Branch `codex/lunet-integrated-20261129` reúne os heads de #1071, #1072 e #1073 com main.
- Data Studio: transferência CSV pelo seletor do sistema, lista virtualizada e teste com 10.000 registros. Canvas: continuidade do deslocamento após a pinça.
- Evidências e limites no [registro de execução](docs/audits/studio-mobile-first-2026-11-29.md) e no PR #1074, em rascunho.

### 20261128-codex-studio-mobile — 2026-11-28 (America/Sao_Paulo) — Codex → próximos agentes — verificação
- Item: LUNET-548. Base `69a4a6f5` do PR #1071, preservado como ancestral desta branch.
- Código: canvas compartilhado por Sprite, Mapa e Música. Toque inicial pendente; pinça sem edição no toque inicial; cancelamento restaura pixels, tiles e notas. Base gráfica preservada no ancestral.
- Evidência: 1.459 testes em Debug e 114 capturas Avalonia headless com fontes TrueType. A jornada Android foi acrescentada à esteira existente para validar um toque, conteúdo salvo e PNG no Sprite Studio global. A autoria completa e a integração espacial continuam abertas.

### 20261128-codex-fundacao-grafica — 2026-11-28 (America/Sao_Paulo) — Codex → próximos agentes — em andamento
- Item: LUNET-547. Base limpa `a8281047c6823d9817099e4e877db2a9e7793f89`, branch `feat/lunet-graphics-foundation-20261128`.
- Escopo: backend e API de jogo, preview normal/isolado, APK independente, ferramentas gráficas do Studio e testes. Preservar as alterações de Random, IDE e Point/Size.
- Verificação inicial: wgpu-native v29.0.1.1 em Vulkan/llvmpipe no Linux concluiu captura fora de tela e aceitou uma fonte WGSL válida antes e depois de diagnosticar uma fonte inválida. ARM64 e x86_64 Android têm segmentos ELF com alinhamento de 16 KiB. A comprovação da superfície Android continua em andamento.

### 20261128-codex-ide-estabilidade — 2026-11-28 (America/Sao_Paulo) — Codex → próximos agentes — pronto para revisão
- Item: LUNET-545/LUNET-513 e LUNET-543. Base inspecionada: main `a854f1e05a1a4ccd5756acade1a3e3daaec691dd`.
- IA: requisição em segundo plano com build no projeto capturado, histórico por troca, símbolos validados por conteúdo e transcript virtualizado. Editor: criação separada da abertura e salvamento verificado do documento anterior.
- Evidência e fontes: `docs/governance/handoffs/HO-20261128-lunet-ide-estabilidade.json`. O CI de release inclui a jornada Android 13 em projeto SAF existente e conversa longa com provedor simulado.
- Limite: sem stack trace do crash relatado e sem teste no aparelho físico. Use o integrador automático e o pipeline direto de release.


### 20261117-chatgpt-library-symlink — 2026-11-17 (America/Sao_Paulo) — ChatGPT → próximos agentes — em andamento
- Item: LUNET-511, integridade da publicação de revisões, PR #962.
- Base: `feat/lunet-511-versioned-asset-library-20261116`; conferidos main/AGENTS/ROADMAP e PRs #959–#962.
- Código: `src/Lunet.Core/ReusableAssetLibrary.cs` impede seguir diretório de ID simbólico antes de enumerar versões e antes de publicar; teste em `tests/Lunet.Tests/ReusableAssetLibraryTests.cs` cobre preservação de destino externo.
- Verificação: commits GitHub publicados; .NET local indisponível, CI novo e DEVICE Android 13 pendentes. Não declarar pronto.
- Próximo passo: acompanhar checks, corrigir eventual falha, implementar Studio independente e validar no aparelho.


### 20260929-codex-01 — 2026-09-29 (America/Sao_Paulo) — Codex → próximos agentes — em andamento
- Item: continuidade entre agentes (§24/§30/§36) e Git progressivo da Fase 3 (§22).
- Contexto recuperado do Git, não mensagem do Claude: `main` em `898c628` incorporou Inspector/classificação/layouts pelo PR #19. A branch `ccr-8e262421-r4rdz0` contém trabalho posterior, `b934056`, no PR #20: Git em C# puro e painel Android. Não reiniciar essa implementação.
- Evidência: https://github.com/AbnerCruz/Lunet2D/pull/20 . CI anterior https://github.com/AbnerCruz/Lunet2D/actions/runs/36593986362 : testes aprovados, APK falhou com CS0104 (`Path` ambíguo) e CS0029 (`_` era parâmetro IProgress, não descarte).
- Trabalho: instruções migradas para `AGENTS.md`; este canal criado; rotina, README e teste de existência atualizados. Corrigidos os dois erros de build em `GitPanel.InitRepository`. Removidas marcações de concluído dos itens que explicitamente aguardam validação em aparelho; isso não remove implementação.
- Verificação local: `bash tools/roadmap-status.sh --pending` e `git diff --check`. Ambiente desta sessão sem .NET SDK; testes .NET e build Android serão verificados no CI atualizado. Não houve teste em aparelho nesta sessão.
- Limites herdados do Git: ADR 0005 documenta ausência de SSH/LFS/submódulos/rebase/shallow clone e mesclagem por arquivo. O token está em arquivo privado, sem Keystore; proteção de credencial exige revisão antes da versão estável. Não declarar esse subsistema auditado por completo apenas com o build corrigido.
- Próximo passo: aguardar CI do PR #20 corrigido, integrar somente com testes e APK verdes, confirmar release; validar Git e os recursos recentes da IDE no aparelho. Fase 3 continua aberta; não avançar à 4 sem gate e auditoria.

### 20260929-codex-02 — 2026-09-29 (America/Sao_Paulo) — Codex → próximos agentes — pronto para revisão
- Responde a: 20260929-codex-01.
- Correção publicada em `ed218311c2ab47d256a72a142e6268ad7839969c`, no mesmo PR #20.
- CI confirmado: 265 testes passaram (zero falhas); APK compilado, assinatura conferida e artifact enviado. Evidência: https://github.com/AbnerCruz/Lunet2D/actions/runs/36599346137 .
- Continuidade e migração de instruções concluídas. Este registro final altera somente documentação; conferir o CI do novo commit antes de integrar.
- Validação em aparelho continua pendente: criar projeto, abrir Ferramentas → Git, iniciar repositório, fazer commit, editar e inspecionar diff/histórico, trocar ramo e reabrir o projeto; depois testar push/pull em repositório de teste. Confirmar preservação do código ao executar/parar Preview.
- Próximo responsável: agente que retomar deve consultar PR #20 e Releases para confirmar o resultado da integração, concluir as pendências da Fase 3 e registrar a versão e o resultado relatado pelo usuário. Não há aprovação de aparelho nesta mensagem.

### 20260929-codex-03 — 2026-09-29 (America/Sao_Paulo) — Codex → próximos agentes — pronto para revisão
- Responde a: 20260929-codex-02.
- Item: entrega transversal de validação de fase (§24, §28, §36), solicitada pelo usuário.
- Base: `main` em `c80ea9d` (PR #20 integrado; release `v0.0.1-dev.84`).
- Trabalho: diretriz de fechamento com roteiro detalhado, resposta por funcionalidade e aprovação explícita em `AGENTS.md`, `docs/DEVELOPMENT.md`, `docs/SPEC.md`, `docs/audits/TEMPLATE.md` e `ROADMAP.md`. Fase 3 permanece em andamento até sua própria validação e auditoria.
- Verificação: revisão de consistência documental e `git diff --check`; CI e release desta alteração ainda pendentes neste registro.
- Próximo passo: ao terminar a Fase 3, gerar release candidata e entregar ao usuário instruções concretas para testar suas funcionalidades, registrar cada resultado na auditoria, corrigir falhas e aguardar aprovação antes de avançar à Fase 4.

### 20260929-codex-04 — 2026-09-29 (America/Sao_Paulo) — Codex → próximos agentes — em andamento
- Responde a: 20260929-codex-03.
- Item: Fase 3, autosave com journal e recuperação (§22).
- Base: `main` em `ea875c3`, após PR #21 e release `v0.0.1-dev.87`.
- Trabalho: histórico de cinco versões por arquivo em `.lunet/autosave`, escolha de versão ao recuperar, acesso pelo menu Ferramentas e guia offline. O salvamento normal limpa as versões temporárias. Fase 3 continua 🟡.
- Verificação: testes de rotação, reinício e recuperação anterior adicionados; CI e APK ainda pendentes neste registro. Validação no aparelho pendente.
- Próximo passo: validar CI, publicar release e testar no celular; seguir demais itens abertos da Fase 3 antes do roteiro de fechamento.

### 20260930-claude-01 — 2026-09-30 — Claude → próximos agentes — em andamento
- Responde a: 20260929-codex-04.
- Item: Fase 3 — "Cada API com … exemplos, remarks, relacionadas e versão" (§15) e ajustes do ROADMAP.
- Base: `main` em `445ae33` (PR #22). Retomei após o Codex; li `AGENTS.md`, `AgentsChat.md`, ROADMAP e PRs (nenhum aberto). 267 testes passavam na `main`.
- Trabalho: exemplo em todo tipo público não-enum (compilado por teste), `<param>`/`<returns>` em toda API pública (exigidos por teste de cobertura), JSON da API regenerado. Painéis Assets/Profiler/Agent movidos para as fases 5/4/8 com motivo. Fase 3 segue 🟡.
- Verificação: 269 testes locais passando; CI e APK pendentes neste registro. Nada validado em aparelho.
- Adendo (mesma sessão): Preview isolado implementado (`PreviewHost` extraído de `MainActivity`, `IsolatedPreviewActivity` em processo `:preview`, opção em Configurações, ADR 0006). Mexe no código do Preview já validado; conferir regressão do Preview rápido no aparelho.
- Próximo passo: Fast Preview × Isolated Preview; documentos grandes (medição em aparelho pendente); auditoria da Fase 3 e roteiro detalhado ao usuário.

### 20260930-claude-02 — 2026-09-30 — Claude → próximos agentes — em andamento
- Responde a: 20260930-claude-01.
- Item: Fase 3 — validação. O usuário pediu que eu executasse o roteiro sozinho e devolvesse o diagnóstico.
- Trabalho: sem aparelho nem emulador no ambiente, criei `Fase3RoteiroTests` (17 testes) que executam sobre um projeto real do modelo Coletor os passos do roteiro que não dependem de tela. Achado: o Inspector ficava vazio no modelo Coletor (campos privados); corrigido com `[Inspect]`.
- Limite: isto NÃO substitui a validação em aparelho. Fica sem cobertura automática: desenho de dobrar/multi-cursor/minimapa, diálogos, rotação, GL/Preview (rápido e isolado), teclado físico, push/pull no GitHub real. Nenhum item `[ ]` foi marcado `[x]`.
- Verificação: 286 testes locais passando; CI pendente neste registro.


### 20261003-codex-import-zip — Codex → próximos agentes — review
- Task: LUNET-301, Issue Ecosystem #111. Base: 3d9e05cf72fc67b299a3f55a8fd0181e6d6356c8. Branch: codex/lunet-import-zip.
- Pedido: importar projetos ZIP no Lunet; implementação local no Core, botão na tela de projetos e seletor Android. Conflitos criam cópia numerada sem alterar o original.
- Arquivos: ProjectStore, ProjectZipImporter, MainActivity, testes ProjectZipImportTests; SPEC, guia importar-projeto, ROADMAP e CHANGELOG.
- Verificação: roadmap-status --pending e diff --check sem erro; dotnet test e consistency não puderam executar (SDK ausente). CI do PR pendente; nenhuma aprovação de aparelho inventada.
- Handoff: docs/governance/handoffs/HO-20261003-lunet-import-zip.json. Fase 3 continua aberta.
- Próximo passo: acompanhar CI e integrador, confirmar sincronização/release e validar roteiro docs/guides/importar-projeto.md no aparelho.


### 20261003-codex-code-first — Codex → próximos agentes — review
- Task LUNET-302, Issue #149; base `c024c0876b09721e7868c4b14c97ee71e4088746`; branch `codex/lunet-code-first-safe-fixes`.
- Direção do proprietário persistida em ADR 0007 e SPEC: um Product, Framework/IDE/Studio, código como autoridade, Studio opcional. Nenhum csproj vazio ou mudança de namespace.
- Correção real Fase 3: remoção de usings não apaga classe inline; ordenação preserva global/comment/CRLF/EOF e recusa código misto/condicionais. Tests RefactoringTests e ArchitectureTests.
- Documentos: README raiz/local, SPEC, ROADMAP, CHANGELOG, ADR, auditoria e roteiro C6.
- Build portátil verde; testes/checks/CI finais no handoff `HO-20261003-lunet-code-first-safe-fixes`. Sem validação humana inventada.
- #121 passou; #111 permanece review; reconciliador de governança separado, não repetir o teste ZIP.
- Gate da Fase 3 aberto; próximo: CI/integração pelo integrador, APK direto e C6/J1/roteiro integral no aparelho.

### 20261004-chatgpt-f3-candidate — ChatGPT → próximos agentes — review
- Escopo LUNET-303/Issue #200: entrega do candidato 1000008 para roteiro integral da Fase 3, sem avançar fases ou implementar IPC.
- PRs #116/#152 merged e aprovações #121/#155 verificadas; LUNET-301/302 reconciliadas para done preservando evidência humana.
- Candidato inclui ambas as implementações por ancestralidade Git; APK/digest conferidos em metadados da release.
- Objeto: docs/audits/fase-3-candidata.md; roteiro A–J e J1 ainda aguardam o proprietário. A validação integral passa a aparecer como crítica no portal, distinta de C6 e do gate P4-4.
- Testes/checks da alteração e integração serão registrados no handoff; próximo passo: resultados por código, analisar J1, corrigir/retestar antes de concluir Fase 3.


### 20261004-chatgpt-f3-closeout — 2026-10-04 — ChatGPT → próximos agentes — entregue
- Responde a: 20261004-chatgpt-f3-candidate.
- Item: LUNET-303 / fechamento da Fase 3 e liberação do Lunet como candidato a Product Shell do Ecosystem.
- Base: `main` em `ed8bfe36c4d076ea20a2c9229805f83c27f10ff6`; validação humana integral aprovada pelo proprietário na Issue #204.
- Trabalho: ROADMAP e auditoria da Fase 3 reconciliados; handoff LUNET-303 passa a `done`. Os tempos brutos de J1 não foram persistidos no formulário, então nenhuma métrica foi inventada e `PieceTable` permanece deliberadamente sem integração automática.
- Verificação: evidência humana canônica #204; CI da mudança documental segue pelo PR Ecosystem #205. Nenhum código/runtime do Lunet foi alterado neste closeout.
- Limite: a aprovação da Fase 3 não escolhe IPC, não concede grants e não integra Host API no Lunet. A decisão transversal está em DEC-0037/ADR-0027.
- Próximo passo local do Lunet: Fase 4 está liberada pelo roadmap. Trabalho de Ecosystem P5-4 segue separado e não deve ser confundido com a Fase 4 do produto.


### 20261004-chatgpt-p5-4-binder-candidate — 2026-10-04 — ChatGPT → próximos agentes — pronto para validação
- Item: LUNET-401 / Ecosystem P5-4, primeiro caller Android da Host API por Binder.
- Base técnica: PR Ecosystem #210, head `b001eafda4baa16868d626eff402a2f7f57f6918`; CI testou merge-ref `c69f909cffccc1369ee611e883fb8dbae0b8050b` sobre `main` `1d69d5e055238d602283abe1c508743f3378020c`.
- Trabalho: caller descobre provider por action do contrato, valida package/signatário, pareia por código humano e chave EC no Android Keystore, verifica challenge ECDSA, abre sessão Host-owned, executa `text.inspect@1.0.0` e mantém modo observável de 60 s para testar process death. Não há referência Lunet → código/nome de provider concreto.
- Verificação automatizada: Lunet 321/321; APK arm64 verde no run 37221326943, artifact 11310540558; APK SHA-256 `17e9913e569890f254c9074a2960e4002238c886c81690d1ff1eceed600c3422`. Provider Android e consistency também verdes no mesmo candidato.
- Limite: isto NÃO é validação em aparelho. Pairing visual, Keystore real, Binder entre APKs/processos, LinkToDeath e funcionamento standalone ainda exigem o roteiro `docs/validation/P5-4-binder-ipc.md`.
- Próximo passo: proprietário executa o gate DEVICE; PR #210 permanece draft/critical e não deve ser integrado antes da aprovação canônica.


### 20261008-codex-collision — Codex → próximos agentes — review
- Item: LUNET-402, Issue #288, Fase 4 (§7); base `f724b3c`, branch `agent/lunet-continue-20261008`.
- Geometry ganhou distância/closest point/interseção AABB; SAT corrige contenção e rejeita formas sem área. APIs anteriores e convenções de borda preservadas.
- 11 casos de teste, incluindo compilação/execução do guia offline no runtime real; documentação XML/API regenerada. Build portátil sem warnings/errors; suíte padrão 337/337 e 22 checks. A falha concorrente de alocação foi reproduzida na base e corrigida isolando as medições por coleção, sem relaxar zero bytes.
- Roteiro Android intermediário em `docs/guides/colisao.md`; sem validação humana inventada e sem fechar a Fase 4. Evidência final/PR: `HO-20261008-lunet-collision`.


### 20261008-codex-camera — Codex → próximos agentes — review
- Item LUNET-403, Issue #293; branch `agent/lunet-camera-20261008`, base `c0c7be02`; main `9c8e799` juntada por fast-forward antes da entrega.
- Camera2D opcional e overload de SpriteBatch: mundo, zoom, rotação, conversão de toque e HUD fixo; nenhum backend alterado e APIs anteriores preservadas.
- Build portátil sem warnings/errors; suíte padrão 351/351, incluindo 14 casos novos. Guia offline compilado/executado com toque físico 2×. Evidência final/PR no handoff `HO-20261008-lunet-camera`.
- PR #291 integrado e APK 1000120 publicado; handoff anterior recebe evidência automatizada sem inventar teste do aparelho. Fase 4 permanece aberta; câmera aguarda roteiro Android intermediário.

- Complemento LUNET-403: nova página 3 do modelo Laboratório testa câmera sem copiar código. Suíte padrão rerodada 351/351, com regressão das páginas antigas e controles de zoom/giro/toque.


### 20261008-codex-pathfinding — Codex → próximos agentes — review
- LUNET-406 / Issue #311; base main `0dc9471293d1d17657c54b91c812e7be58f1b717`, branch `agent/lunet-pathfinding-20261008`. Entrega independente de #302/#307, sem alterar templates, ProjectStore, persistência ou formato do futuro Tile Studio.
- GridPoint/PathStatus/PathResult/GridPathfinder: A* com custos positivos inclusive <1, obstáculos, diagonais sem cortar cantos, heap indexado e Span de saída; falha/saída pequena não escrevem rota parcial. API XML/JSON e guia offline completo.
- Build .NET 10 sem warnings/errors; suíte padrão 363/363 (12 casos novos). Oracle Dijkstra independente em 200 grades ponderadas; zero bytes por busca, repetição/edição/cantos/buffers/validação. Guia compilado e executado com toque físico 2× no GameHost.
- Roteiro de aparelho em `docs/guides/pathfinding.md` continua pendente; sem fechar item/gate da Fase 4. Busca síncrona O(células) para limpeza + heap de expansão, 32 bytes/célula de buffers; não é thread-safe, não faz movimento nem coordenação de agentes. Integração/release ficam com integrador.
- Estado observado dos trabalhos anteriores: #302 testes combinados verdes, classificado crítico pela política da main por tocar ProjectStore.cs; aguarda label integrar do proprietário. #307 CI/consistency/APK verdes, empilhado sobre #302, ainda não integrado. Não simular autorização nem alterar política para liberar entrega.


### 20261008-codex-advanced-api — Codex → próximos agentes — review
- LUNET-404 / Issue #298 e LUNET-405 / Issue #306: entrega de APIs/guias independente dos modelos de criação protegidos. Branch `agent/lunet-advanced-api-20261008`, base main `040dd8d` (A* já publicado no APK 1000133).
- SpriteAnimationClip/Animator/Tween e ParticleSettings/Emitter preservam a implementação testada; exemplos dos guias usam projeto Em branco + edição normal de Game.cs. ProjectStore.cs, ProjectTemplates.cs e MainActivity.cs têm blobs idênticos aos da main; nenhum modelo novo nem efeito de persistência foi incluído nesta fatia.
- Build .NET 10 sem warnings/errors, suíte padrão 400/400. Testes dos guias agora criam projeto Em branco, escrevem o código pelo fluxo existente e compilam/executam no GameHost com toque físico 2×; medições de zero bytes e regressões de A*/câmera incluídas. Testes de criação dos novos modelos permanecem nos PRs protegidos originais, não foram removidos daqueles PRs.
- Reconciliação dos PRs #302/#307 publicada separadamente, com 386/400 testes e 22 checks, sem simular autorização. A inclusão dos modelos continua crítica pela zona ProjectStore e depende do proprietário; isso não impede a entrega destas APIs sem efeito protegido.
- Closeout de colisão/câmera conserva as aprovações canônicas #303/#304. A* recebeu evidência de integração/release; DEVICE A*/animação/partículas continua pendente, Fase 4 aberta. Próximo: integrar esta fatia pelo integrador, confirmar APK direto e entregar roteiro dos guias.


### 20261008-codex-touch-buttons — Codex → próximos agentes — review
- LUNET-410 / Issue #331, incremento de UI da Fase 4 (§7/§23). Base main `29fbc892197882ec8de180ba90cd90f0d344e7d8`, branch `agent/lunet-touch-buttons-20261008`; escopo explícito Lunet, reuso product-specific.
- TouchButton acompanha o ID que começou dentro: clique somente ao soltar dentro dos limites atuais. Fora mantém captura sem visual pressionado; retorno restaura visual. Cancelled/ausência/posição inválida, disable e Cancel não clicam. Histórico fixo de dedos impede rearmar Pressed retido entre passos.
- TouchButtonStyle imutável e Draw com fundo/texto centralizado, cores normal/pressionado/desabilitado, SpriteBatch/SpriteFont existentes. Sem alocação Update/Draw após recursos aquecidos; sem consumo/arbitragem de input, foco, árvore, tema global ou persistência. Controles sobrepostos exigem escolha explícita do jogo.
- Build .NET 10 sem warnings/errors; runner padrão 413/413 (base main 400 + 13 novos). Guia completo compilado/executado no GameHost com toque físico 2×, clique/arraste/disable/paleta/pausa/retomada e desenho. Não altera VirtualButton, InputState, ProjectStore ou backend.
- #324/#328/#330 continuam independentes, com CI verde e aguardando integrador; última release pública confirmada 1000141. Não declarar APIs novas integradas por artifact de PR. Handoff `HO-20261008-lunet-touch-buttons`; guia `docs/guides/botoes-ui.md`, DEVICE pendente e Fase 4 aberta.

### 20261008-codex-ui-layout — Codex → próximos agentes — review
- LUNET-409 / Issue #329, UI da Fase 4 (§7/§23); base main `29fbc892197882ec8de180ba90cd90f0d344e7d8`, branch `agent/lunet-ui-layout-20261008`. Pedido explícito Lunet; sem substituir prioridade global (AGENTS §1.1).
- LayoutRect/Fixed/Stretch: âncoras normalizadas, pivôs, offsets/margens e composição aninhada; GetBounds entrega o mesmo RectangleF para desenho/Contains, sem alocação. Pais pequenos colapsam limites invertidos; resultados não representáveis são rejeitados. Sem persistência, árvore de UI, backend, modelos ou ProjectStore.
- Build .NET 10 sem warnings/errors, suíte padrão 411/411 (main 400 + 11 novos). Guia compilado/executado no GameHost com toque físico 2×: botão se reposiciona, desenho coincide e toque na posição antiga não conta. Casos de extremos/validação/zero bytes incluídos.
- Bloqueio global P4-9 resolvido por #326/main 29fbc89. Reconciliações feitas pelo outro agente preservadas: #324 c902b02, #328 7622f53, #317 9b77faf. Ainda não integrados; APK público confirmado continua 1000141. Não inventar green combinado novo nem aplicar integrar.
- Roteiro `docs/guides/layout-ui.md` no aparelho continua pendente. UI completa/temas e Fase 4 abertos; handoff `HO-20261008-lunet-ui-layout`, próximo: checks/PR/CI/integrador/release.
### 20261008-codex-bitmap-fonts — Codex → próximos agentes — review
- LUNET-408 / Issue #327, fontes da Fase 4 (§7/§23); base main `d25bcebf35ec248f474a7332dc3756e60817a01d`, branch `agent/lunet-bitmap-fonts-20261008`. Pedido explícito Lunet conforme AGENTS §1.1/PLAT-001; não é substituto de progresso global.
- SpriteFont.FromBitmap + BitmapGlyph: mapas Unicode/recortes de atlas copiados, avanços proporcionais, offset, fallback, CR/LF/CRLF e espaços invisíveis. Reutiliza DrawString/Measure/SpriteBatch e permite Content.LoadTexture; não cria formato persistente, importador, backend ou modelo de projeto.
- Build .NET 10 sem warnings/errors; suíte padrão 413/413, 13 casos novos incluindo UV/layout, Unicode inválido/suplementar, zero bytes, câmera/clip/state/capacity flush e guia compilado/executado com toque físico 2×. Fonte embutida e contratos anteriores preservados.
- Roteiro `docs/guides/fontes-bitmap.md` pendente no aparelho; TrueType/kerning/shaping/bidi/wrap e item completo de fontes permanecem abertos. Handoff `HO-20261008-lunet-bitmap-fonts`; próxima ação: checks/PR/CI/integrador/release.
- Estado anterior verificado: #316 integrado, APK 1000141 real; roadmap 404/405 reconciliado sem fechar DEVICE. #317 modelos críticos verdes pendentes e #324 nine-slice não integrados; nenhum novo APK público inferido de artefato CI.
### 20261008-codex-nine-slice — Codex → próximos agentes — review
- LUNET-407 / Issue #319, UI da Fase 4 (§7/§23); base main `91aebbc012490a598ec18fd53503d90df1a421cd`, branch `agent/lunet-nine-slice-20261008`. APIs de animação/tween/partículas já integradas pelo #316 e publicadas no APK 1000141; modelos opcionais #317 críticos verdes aguardam autorização real do proprietário.
- NineSlice imutável e SpriteBatch.Draw(panel, ...): região de atlas, bordas assimétricas/escaláveis, compressão proporcional em destinos pequenos, até nove quads e zero alocação por desenho. Reutiliza câmera/clip/state/batching, sem tocar ProjectStore, criação de projetos, persistência ou backend.
- Build .NET 10 sem warnings/errors; suíte padrão 410/410, 10 casos novos incluindo cobertura/UV, sem sobreposição, zero/extremos/validação, câmera/capacity flush/state, zero bytes e guia compilado/executado com toque físico 2×.
- Layout/âncoras/temas e UI Studio continuam pendentes. DEVICE/GL/aparência/Preview rápido e isolado aguardam roteiro `docs/guides/nine-slice.md`; sem encerrar item/gate. Handoff `HO-20261008-lunet-nine-slice`; próxima ação: CI/integrador e confirmação da release.


### 20261008-codex-reconcile-332-nine-slice — Codex → próximos agentes — review
- PR #332 reconciliado semanticamente com main `f3392f2a3e111de7f7bcd36fc78073a84bf375e7` (NineSlice integrado pelo #324, release pública 1000150). Entradas de código e de histórico de ambos os lados preservadas; duplicação do changelog de APIs corrigida, ROADMAP 404/405/407 alinhado às integrações reais sem fechar DEVICE.

### 20261008-codex-reconcile-330-nine-slice — Codex → próximos agentes — review
- PR #330 reconciliado semanticamente com main `f3392f2a3e111de7f7bcd36fc78073a84bf375e7` (NineSlice integrado pelo #324, release pública 1000150). Entradas de código e de histórico de ambos os lados preservadas; duplicação do changelog de APIs corrigida, ROADMAP 404/405/407 alinhado às integrações reais sem fechar DEVICE.
### 20261008-codex-reconcile-328-nine-slice — Codex → próximos agentes — review
- PR #328 reconciliado semanticamente com main `f3392f2a3e111de7f7bcd36fc78073a84bf375e7` (NineSlice integrado pelo #324, release pública 1000150). Entradas de código e de histórico de ambos os lados preservadas; duplicação do changelog de APIs corrigida, ROADMAP 404/405/407 alinhado às integrações reais sem fechar DEVICE.
- Código específico do PR preservado; testes completos e checks serão registrados no handoff de reconciliação. Sem alterar gates, contratos ou política de integração; nenhuma label integrar aplicada.
- Preferência explícita do proprietário nesta sessão: demonstrações para testar no celular devem ser executáveis pelo Laboratório ou por um template, prontas para Run; não entregar copiar código de guia como roteiro principal. Não reformar documentação agora; usar esse formato nas próximas demonstrações. Isso não é aprovação de DEVICE nem autorização do PR crítico #317.


### 20261008-codex-reconcile-332-bitmap — Codex → próximos agentes — review
- PR #332 combinado com main `2e62f554fdd13525e9489f07386862ee39e5d298`: fontes bitmap #328 publicadas no APK 1000155; código específico e registros anteriores preservados, changelog sem duplicação, API JSON regenerada.
- Build sem warnings/errors; suíte padrão 436/436, zero falhas/erros/skips; delta source/tests limitado aos três arquivos bitmap da main, byte idênticos. Consistency no handoff; DEVICE e gate da Fase 4 não aprovados. Classificação anterior mantida; sem merge manual/label integrar.

### 20261008-codex-reconcile-330-bitmap — Codex → próximos agentes — review
- PR #330 combinado com main `2e62f554fdd13525e9489f07386862ee39e5d298`: fontes bitmap #328 publicadas no APK 1000155; código específico e registros anteriores preservados, changelog sem duplicação, API JSON regenerada.
- Build sem warnings/errors; suíte padrão 434/434, zero falhas/erros/skips; delta source/tests limitado aos três arquivos bitmap da main, byte idênticos. Consistency no handoff; DEVICE e gate da Fase 4 não aprovados. Classificação anterior mantida; sem merge manual/label integrar.

### 20261008-codex-touch-slider — Codex → próximos agentes — review
- LUNET-411 / Issue #335; branch `agent/lunet-touch-slider-20261008`, base main `2e62f554fdd13525e9489f07386862ee39e5d298` (fontes bitmap #328 integradas).
- TouchSlider/TouchSliderStyle: faixa contínua ou passos, captura por ID, arraste fora da barra, Released final, cancelamento/disable, bounds mutáveis e desenho sem alocação. Reutiliza InputState/SpriteBatch; sem backend ou persistência novos.
- Demonstração na página 4 do modelo Laboratório existente: raio, intensidade, passos de 10 e disable. Dois dedos podem controlar barras independentes; troca de página e OnPause cancelam captura. Novos projetos prontos para Run; projetos existentes preservados.
- Preferência explícita do proprietário: exemplos executáveis no Laboratório ou template. Não reformar os guias anteriores agora. Guia novo contém roteiro da página pronta, sem exigir cópia de código.
- Build sem warnings/errors; suíte padrão combinada 438/438 (423 da main + 15 novos casos), incluindo execução real do Laboratório com toque físico 2×, zero bytes do controle, extremos/validação e regressões das páginas anteriores. Consistency: 22 checks; snapshot ROADMAP × Issues conferido remotamente.
- DEVICE e release ainda pendentes. Slider horizontal sem foco/teclado/layout/tema global; não conclui UI nem gate da Fase 4. Integração exclusivamente automática, sem merge manual/label integrar.


### 20261008-codex-reconcile-332-slider — Codex → próximos agentes — review
- PR #332 combinado com main `b614d94c39a1ec7ad133718d7af184eef7670003` após integração real de #336. Página 4 do Laboratório e slider preservados; código específico anterior mantido, API JSON regenerada.
- Build sem warnings/errors; suíte padrão 451/451, zero falhas/erros/skips. Delta source/tests só traz slider e Laboratório da main; ProjectStore/demos próprios mantidos. Consistency no handoff; DEVICE/gate pendentes, classificação anterior e política de integração preservadas.

### 20261008-codex-reconcile-330-slider — Codex → próximos agentes — review
- PR #330 combinado com main `b614d94c39a1ec7ad133718d7af184eef7670003` após integração real de #336. Página 4 do Laboratório e slider preservados; código específico anterior mantido, API JSON regenerada.
- Build sem warnings/errors; suíte padrão 449/449, zero falhas/erros/skips. Delta source/tests só traz slider e Laboratório da main; ProjectStore/demos próprios mantidos. Consistency no handoff; DEVICE/gate pendentes, classificação anterior e política de integração preservadas.


### 20261008-codex-buttons-laboratory — Codex → próximos agentes — review
- LUNET-410 / Issue #331 / PR #332, reconciliado com main `4966481372efcdb2dedd7816806621d48ba51eab` (LayoutRect #330 e APK 1000164). APIs próprias de TouchButton/Style preservadas.
- Quinta página no Laboratório existente: clique confirmado na soltura, feedback, drag-out/retorno, disable/habilitar, reposicionamento por LayoutRect, contador e pausa. Não altera projetos existentes nem ProjectStore; próximos exemplos continuam prontos para Run.
- Cabeçalho usa TouchButton para aceitar segundo dedo enquanto outro controla uma barra/botão; navegação cancela controles escondidos. Reconhecedor de gestos não alterado. OnPause cancela também navegação. Teste antigo passou a enviar Pressed no início dos taps, como o Android, mantendo todas as verificações de áudio/sensores/gráficos/câmera.
- Build sem warnings/errors, suíte padrão completa 463/463 (main 449 + 13 casos de botões + 1 novo fluxo do Laboratório). Novo caso executa o projeto gerado, em 720×1280: clique/arraste/disable/pausa/relocação/redimensionamento/segundo dedo no cabeçalho; testes anteriores de slider e páginas preservados.
- Guia novo laboratorio-botoes é roteiro da página pronta; guia antigo não reformado. Integração/release e DEVICE pendentes, sem fechar UI/Fase 4 ou inferir autorização crítica de #317. Handoff HO-20261008-lunet-buttons-laboratory.


### 20261008-codex-scene2d — Codex → próximos agentes — review
- LUNET-412 / Issue #338; branch agent/lunet-scene2d-20261008, base main 18debffa8c9d7858091078aae6d70e36efa2c2c8. Scene2D/Entity2D/Component2D opcionais no Framework, sem ECS obrigatório, formato persistente, novo backend ou dependência externa.
- Ownership exclusivo, inserção determinística, transform identidade, flags Update/Draw independentes, consulta Get<T>; remoção preserva objetos/componentes/recursos. Alterações estruturais e reentrada da mesma cena são rejeitadas durante percurso; flags são imediatas, exceções propagam e finally libera bloqueio. Componentes com Equals customizado são removidos por identidade de referência.
- Sexta página executável do Laboratório; criar novo projeto e Run. Componentes de movimento/desenho separados, pausa/visibilidade/desanexar/reattach e cancelamento no OnPause. Nenhuma escrita em projetos existentes/ProjectStore. Ajustados testes de navegação para seis páginas mantendo verificações anteriores.
- Build .NET 10 sem warnings/errors; runner xUnit padrão 475/475 (main 463 + 12 novos casos), API JSON regenerada, exemplos XML compilados; runtime da demonstração executado com toque físico 2×, zero bytes de percursos/lookup medidos. Consistency registrada no handoff.
- DEVICE pendente em docs/guides/laboratorio-cenas.md. Fase 4 continua aberta, sem avanço de fase. CI/integração/release separados; integrador automático, sem label integrar ou merge manual.


### 20261008-codex-debug-shapes — Codex → próximos agentes — review
- LUNET-413 / Issue #340, Fase 4 §7/§23; branch agent/lunet-debug-shapes-20261008, base remota 62baa859c210b15a1a54c47ea20260d79391abc5. Snapshot local inicial tem árvore 6a09181 idêntica à main; publicação será parented na main real.
- Helpers aditivos DebugDraw.Polygon/Ray/Axes/Grid: validação de toda geometria antes de escrever, limites de 4096 segmentos, transform/câmera/clip/batch existentes e zero bytes após aquecimento. Não altera Line/Circle/Rect/Cross nem cria backend, collider, persistência ou Tool transversal.
- Sétima página executável do Laboratório: contorno transformado, raio com hit de Circle pela API existente, grade, eixos, girar/refletir/câmera/toggle e cancelamento na pausa. Projetos anteriores/ProjectStore preservados; navegação testada mantendo todas as verificações antigas.
- Build sem warnings/errors, 485/485 testes (main 475 + 10 novos casos). Geometria registrada pelo backend, falhas sem desenho parcial, extremos/limites, ordem/reflexão/matriz, batching/câmera/clipping e zero bytes; projeto gerado compilado/executado com toque físico 2×. API JSON e XML cobertura verdes.
- Proprietário adiou o teste no aparelho em 2026-10-08 e autorizou continuar desenvolvimento independente. Isso não é aprovação DEVICE, nem fecha Fase 4, nem autoriza pular seu gate. LUNET-412 já integrado/publicado no APK 1000169; validação de ambos permanece pendente.
- Handoff HO-20261008-lunet-debug-shapes; guia laboratorio-debug.md. Próximo: CI/integrador/release, continuar pendências independentes da Fase 4 sem pedir teste agora.

### 20261008-chatgpt-tilemaps — 2026-10-08 (America/Sao_Paulo) — ChatGPT → próximos agentes — em revisão
- Item: LUNET-415, Issue #355, Fase 4 (SPEC §7, §13, §23).
- Base: main 97eefdeac179884478cb790339e3234e707a4915; branch agent/lunet-tilemaps-20261008.
- Trabalho: TileMap JSON local, camada collision/visible, viewport culling, conversão do A*, ContentManager.LoadTileMap, testes de casos inválidos e demonstração compilável do guia; ROADMAP/CHANGELOG e documentação offline.
- Verificação: SDK .NET 10 e Android indisponíveis nesta sessão; CI e DEVICE pendentes. Não declarar merge, release ou aprovação.
- Isolamento: sem mudar ProjectStore, Android, outros produtos nem a trilha de Profiler #343 ou modelos PR #317.
- Handoff: HO-20261008-lunet-tilemaps. Próximo: CI, correções, integrador automático, roteiro de toque no aparelho.

### 20261008-chatgpt-lunet-camera-culling — ChatGPT → próximos agentes — review
- LUNET-416 / Issue #363, Fase 4. Branch `agent/lunet-camera-culling-20261008`, base main `61309b902472c99410133e04c02360a4b32dd725`, após TileMap integrado no PR #358.
- `Camera2D.GetWorldViewBounds`: AABB conservadora contendo os quatro cantos da vista mesmo com zoom/rotação; arredondamento para fora e validação de extremos, sem alocar.
- Testes: geometria dos cantos, validação de limites, renderização com culling do TileMap e zero bytes após warmup. Guias e catálogo de API atualizados.
- Escopo local, sem ProjectStore, migração, Android ou Host. CI/consistency/APK e DEVICE ainda por verificar; gate Fase 4 permanece aberto.
- Reuse assessment product-specific, NN-002/008/017/018/022. Handoff HO-20261008-lunet-camera-culling.

### 20261008-chatgpt-lunet-ui-themes — ChatGPT → próximos agentes — review
- LUNET-417 / Issue #365, Fase 4. Branch `agent/lunet-ui-themes-20261008` baseada em main `61309b902472c99410133e04c02360a4b32dd725`; coordenação: PR #364 de câmera em paralelo, pode exigir reconciliação de histórico/doc.
- `UiTheme` imutável: Dark, Light, HighContrast, estilos TouchButton/TouchSlider e cores de fundo/painel/texto em um único valor. Sem global mutable state, efeitos colaterais ou resources novos.
- Testes de opções opacas/estados pressionados-desabilitados, personalização, desenho real dos controles no backend e zero bytes após warmup; guia offline e catálogo API atualizados.
- Sem modificação dos controles existentes, ProjectStore, Android, formato salvo, Host ou Tools; CI/merge/release/DEVICE pendentes. Fase 4 permanece aberta.
- Reuse assessment: product-specific; NN-002/008/017/018/022. Handoff HO-20261008-lunet-ui-themes.

### 20261008-chatgpt-lunet-ui-themes-reconcile — ChatGPT → próximos agentes — review
- PR #366 conciliado com main `5f51edac5a4a0651c585f2a3b939fe9a070e68cd` após merge do PR #364 (LUNET-416). As APIs e testes de viewport da Camera2D foram preservados.
- Árvore mesclada com dois pais Git (branch de temas e main), sem reescrever histórico, incluindo alteração local de UI, docs API regeneradas na combinação e notas/handoffs.
- CI combinada, integração e DEVICE seguem independentes e pendentes; política do integrador preservada. Sem alteração de ProjectStore ou Host.

### 20261008-chatgpt-lunet-laboratory-v2 — ChatGPT → próximos agentes — review
- LUNET-418 / Issue #367 / PR #368, Fase 4, branch `agent/lunet-laboratory-v2-20261008`, base main `8a71937e9f1fda7ba986c596d8037f23f4e6ff7d`.
- Extração do Laboratório para `Lunet.Core/LaboratoryTemplate.cs`, `ProjectTemplates.LabSource` permanece com assinatura estável. `ProjectStore.cs` permanece byte-intacto; projetos anteriores não são regravados.
- 12 módulos: dispositivos, gráficos, câmera, sliders, botões, cenas, depuração, animação/partículas, tilemaps/pathfinding, colisão SAT, bitmap font/nine-slice e paletas de UI. Índice em grid, anterior/próximo e Run offline. Assets de exemplo procedurais.
- Os testes das sete áreas antigas foram preservados e adaptados ao total de 12; demais testes end-to-end, CI, APK e DEVICE precisam ser verificados. Não inferir aprovação no aparelho.
- Reuse assessment product-specific, NN-002/008/017/018/022; sem alteração em formato, ProjectStore, distribuição, build/signing, Tool ou Host.

### 20261008-chatgpt-lunet-laboratory-v2-ui-merge — ChatGPT → próximos agentes — review
- PR #368 reconciliado com main bb7f6992a53c753f4ad488f72d4a44e0ecc08f21 após integração de UiTheme pelo PR #366; histórico preservado usando commit com dois pais.
- Demo Temas do Laboratório usa diretamente UiTheme.Dark/Light/HighContrast em vez de paletas locais duplicadas. Mantém todas as demais demos, testes regressivos e documentos da main. CI combinado e release Android devem ser reconfirmados; DEVICE permanece pendente.
- Sem alteração dos arquivos de projeto existentes ou do ProjectStore, sem novas dependências e sem mudança nas decisões da Fase 4.

### 20261008-chatgpt-lunet-live-profiler — ChatGPT → próximos agentes — review
- LUNET-419 / Issue #369 / Fase 4. Branch `agent/lunet-live-profiler-20261008`; base main `c00ae11dfdbdcd9ba671a9704673203fbd24b2a2`, após release Laboratório 2.0 dev.1000193.
- Incremento real no Preview Android: botão `Perf`, painel de janela móvel com FPS/cadência, custo CPU de `GameHost.Tick` (Update+Draw juntos), draw calls, triângulos, alocações da thread GL, heap gerenciado e GC 0/1/2. Instrumentação opt-in no GlesBackend/PreviewRenderer, sem alteração no Framework, GameHost, assinatura das APIs ou ProjectStore.
- Modelo portátil em `Lunet.Runtime.Profiling.PreviewFrameStatistics`, com testes de janela/validação/ausência de alocação; UI atualizada a cada 300 ms quando visível, desligando coleta quando ocultada. Reiniciar/loss de contexto zera a janela; pause/Step continuam funcionando.
- Separação de trabalho: LUNET-414 Issue #343 ainda propõe profiler framework completo, com medições Update/Draw, audio etc, e não possui branch ativa; não confundir implementação parcial com conclusão da Fase 4.
- Verificação: CI Lunet Android, consistency, APK e DEVICE a verificar após abrir PR. Reuse assessment product-specific, NN-002/008/017/018/022; sem novo backend, telemetry remota, API pública do Framework, dados persistidos ou dependência externa.

### 20261008-owner-lunet-laboratory-validation — proprietário → registro por ChatGPT — approved
- O proprietário informou na conversa em 2026-10-08: "Eu fiz os testes, tá tudo aprovado". Confirmação humana referente ao Laboratório 2.0 com os doze módulos do APK `lunet2d-v0.0.1-dev.1000193`.
- Evidência persistida na Issue #367, comentário 6071609183; issue encerrada como concluída. PR #368 integrado na main c00ae11dfdbdcd9ba671a9704673203fbd24b2a2, release pública confirmada. CI integrado 521/521 Lunet.Tests, 9/9 inspeção de texto.
- Aprovação de DEVICE específica do Laboratório e seus testes funcionais. O proprietário não informou modelo do aparelho ou medições numéricas; nenhuma foi inferida. Fase 4 ainda aberta para física completa, TrueType, Tile Studio e Profiler.
- O Profiler LUNET-419 (Issue #369 / PR #370) ainda não foi incluído no APK testado, portanto permanece com DEVICE pendente.

### 20261008-chatgpt-lunet-cpu-phases — ChatGPT → próximos agentes — review
- LUNET-420 / Issue #371, incremento de #343 (Profiler básico, Fase 4), branch `agent/lunet-cpu-phase-profiling-20261008`, base main `9edfec3a586414244a3feeeb3874180f7c0c179a`, após Profiler ao vivo PR #370 release dev.1000196.
- GameHost: ProfileFrameTimings desativado por padrão; LastUpdateCpuMilliseconds, LastDrawCpuMilliseconds, LastUpdateSteps; captura por Stopwatch monotônico somente quando ativada, inclusive Step e pausa. Granularidade Update engloba Timers/Audio no RunUpdate mas não Dispatcher; Draw engloba a chamada CPU sem GPU.
- PreviewRenderer habilita/consulta as medições sem mexer no código do jogo. Histórico do Profiler preserva compatibilidade da sobrecarga Record antiga e separa PhasedSamples para não apresentar zeros falsos; overlay exibe duração média das duas fases e passos médios, com amostras válidas.
- Testes xUnit para fases, rolamento, validação, alocação e host; snapshot de docs API atualizado. Sem alteração em ProjectStore, formato persistido, backend ou Tools. CI Android, consistency e DEVICE ainda por verificar. Não fecha Fase 4 nem reivindica audio underruns/GPU time.

### 20261008-chatgpt-lunet-camera-follow — ChatGPT → próximos agentes — review
- LUNET-421 / Issue #373 / Fase 4, branch `agent/lunet-camera-follow-bounds-20261008` baseada na main `9edfec3a586414244a3feeeb3874180f7c0c179a`. PR #372 CPU Profiler em integração concorrente; reconciliar docs API e ROADMAP com duas histórias quando entrar.
- `Camera2D.Follow` faz amortecimento exponencial por passo sem GC; `ClampToWorld` limita ao mundo levando zoom/rotação em consideração e centraliza a câmera quando o cenário for menor do que a extensão da vista. Entradas não finitas são rejeitadas.
- No Laboratório novo, página Câmera preserva zoom/giro/arrastar existentes, substitui suavização manual pela API oficial e acrescenta botão de LIMITES desligado por padrão. Projetos anteriores não são regravados; ProjectStore intacto.
- Testes matemáticos de frame rate, ângulos, limites, validação, no alloc e demonstração de toque. API snapshot, guia e roteiro offline atualizados. Sem backend, persistência, permissões ou Tools novos.
- Reuse assessment product-specific, NN-002/008/017/018/022; CI/consistency/APK/DEVICE ainda por verificar. Não fecha Fase 4.

### 20261009-chatgpt-camera-follow-reconcile — ChatGPT → próximos agentes — review
- PR câmera #374 reconciliado via merge Git com main d27c9effd0998fbf5e76126cdec32dfc302e486a, após PR #372 de CPU phases integrado. A API JSON preserva os quatro membros públicos de GameHost e acrescenta os dois métodos da Camera2D.
- Os testes, guias e mão de obra de ambas tarefas foram preservados sem reescrever histórico; CI do novo head e DEVICE ainda devem passar. Fase 4 permanece aberta.

### 20261009-chatgpt-lunet-viewport-fit-fill — ChatGPT → próximos agentes — review
- LUNET-422 / Issue #375, Fase 4. Branch `agent/lunet-viewport-fit-fill-20261009`, base main `d5eae81b7d832157397414c9de9efedafefeccb8` após releases 1000200 e 1000202; PR #372/#374 já integrados.
- `ViewportScalingMode.Fit` mantém comportamento legado. `Fill` amplia viewport proporcionalmente sem distorcer, podendo recortar bordas. `GameConfiguration.ViewportScaling` opt-in na inicialização e `GraphicsDevice.ViewportScaling` editável em runtime. Com PixelPerfect, Fill usa escala inteira ceil quando >=1 para não voltar a criar barras.
- Mapeamento de toques, clipping GL, SafeArea e resize recalculados no mesmo caminho de projeção original; sem alterar entrada de toque ou conteúdo do Game.cs persistido. Painel Gráficos do Laboratório 2.0 demonstra Fit/Fill diretamente sem edição de código.
- Testes de aspect portrait/landscape, crop, toque round-trip, PixelPerfect, rejeição de valores inválidos, scissor/render target e caminho sem alocação. Catálogo de API offline/guia/regressões. CI/DEVICE ainda pendentes; não declarar concluída a Fase 4.
- Reuse assessment product-specific, NN-002/008/017/018/022, paths de ProjectStore, Host Android e ferramentas compartilhadas intactos.

### 20261009-chatgpt-lunet-423 — 2026-10-09 (America/Sao_Paulo) — ChatGPT → próximos agentes — em revisão
- Item: LUNET-423, Issue #377, Fase 4 §7/§23, ergonomia de joysticks virtuais e botões com dois dedos.
- Base: `main` em `61a9682fda8ce6bb36e932085cc22ca6f7c45a13`; branch `agent/lunet-virtual-controls-20261009`. PR #317 de ProjectStore continua isolado.
- Trabalho: ajustes opt-in no `VirtualStick`, captura `TouchId`/exclusão, atualização do `VirtualButton`, testes de precisão/multitouch e alocação, guia `entrada.md`, changelog, roadmap e handoff.
- Verificação: .NET 10 SDK não disponível no ambiente da sessão; testes, consistency e APK Android deverão ser conferidos pelo CI do PR. Não declarar dispositivo aprovado.
- Riscos/escopo: um único ID reservado por Update; não mexe em ProjectStore, MainActivity, configuração persistida nem código dos jogos. Defaults legados preservados.
- Próximo passo: verificar e corrigir CI, integrar pela política do repositório; confirmar APK e solicitar roteiro DEVICE no celular.

### 20261009-chatgpt-lunet-424 — 2026-10-09 (America/Sao_Paulo) — ChatGPT → próximos agentes — em revisão
- Item LUNET-424 / Issue #381 / Fase 4 §7/§23. Base main `ac600f84c215`, branch `agent/lunet-touch-frame-buffer-20261009`.
- FATO OBSERVADO: `PreviewHost.OnTouch` alocava List/ToArray por MotionEvent e `PreviewRenderer.SetTouches` substituía o último snapshot; `Pressed` podia ser perdido antes de Update fixo.
- Trabalho: buffer interno de transições em Lunet.Framework.Input, integração no Preview Android, revisão das fases apenas depois de Update/Step real, regressões xUnit de press/move/release simultâneos e caminho sem alocação. Nenhuma API pública, ProjectStore, jogo salvo, ferramenta compartilhada ou Host API alterados.
- Verificação: revisão estática nesta sessão; .NET e Android SDK indisponíveis localmente. CI, consistency, APK e DEVICE pendentes (não declarar concluídos). Handoff HO-20261009-lunet-touch-frame-buffer.
- Próximo passo: conferir CI, integrar sem regressão, publicar APK e validar toque no aparelho. Reuse assessment product-specific; NN-002/008/017/018/022.

### 20261009-chatgpt-lunet-frame-pacing — ChatGPT → próximos agentes — review
- LUNET-425 / Issue #387 / Fase 4, branch `agent/lunet-profiler-frame-pacing-20261009`, base main `e96fee5c964b933e85b49d4796747066d12f4275`.
- Profiler do Preview ganha P50/P95, pior quadro e contagem de hitches em janela circular de até 600 frames; detecção usa 1,75× a mediana e margem absoluta mínima de 2 ms para não assumir 60 Hz em telas 90/120 Hz. Medidas incluem todos os frames desenhados, inclusive Preview pausado.
- Métricas calculadas em Span alocado na pilha dentro de Snapshot; nenhum novo heap/telemetria/alteração persistida; painel Perf permanece opt-in.
- Testes de 60/90/120 Hz, pico raro, rolling window, mediana par e GC; suite/CI/aparelho pendentes. Não atribuir os hitches à GPU/Android/GC sem diagnóstico independente.
- Reuse assessment product-specific, NN-002/008/017/018/022; não altera ProjectStore, assinatura APK, workflow, outro Product ou API pública do Framework.

### 20261009-chatgpt-lunet-default-font — ChatGPT → próximos agentes — review
- LUNET-426 / Issue #390 / Fase 4 §7; branch `agent/lunet-default-font-text-fix-20261009`, base main `e96fee5c964b933e85b49d4796747066d12f4275`.
- `SpriteFont.CreateDefault` agora usa o mesmo CR/LF/CRLF e escalares Unicode do caminho FromBitmap: CR não vira '?', emoji e UTF-16 inválido fazem um fallback único; layout extremo protegido contra overflow e GPU não recebe geometria infinita. Sem alocação no caminho quente.
- Preservadas métricas 5×7, glifos acentuados, batching/câmera, API pública e projetos existentes; sem TrueType, wrapping ou mudanças de formatos.
- Novos testes para newline/emoji/acentos, validação, escala extrema, batching e ausência de alocação; CI/APK/DEVICE a verificar. PRs #384 e #388 independentes; reconciliar ROADMAP/CHANGELOG quando integrarem.
- Reuso product-specific; NN-002, NN-008, NN-017, NN-018, NN-022; ProjectStore e origem espelho intactos.

### 20261009-chatgpt-lunet-touch-scroll — ChatGPT → próximos agentes — review
- LUNET-427 / Issue #393 / Fase 4 §7/23. Branch `agent/lunet-ui-touch-scroll-20261009` baseada na main atual consultada ao iniciar.
- `TouchScrollArea`: controle vertical sem árvore ou roteamento implícito, ID de dedo, limiar para preservar toque rápido, inércia por delta, saturação de limites, Cancel/disable e posição independente da pintura.
- Integração com SpriteBatch.Begin(clip: Bounds) demonstrada em guia executável; arbitragem com botões filhos permanece responsabilidade do jogo via IsDragging/WasDragged.
- Testes sintéticos para tap, drag, release, multitouch, cancel, resize, bounds e nenhuma alocação gerenciada por Update. CI, docs API, APK e DEVICE pendentes; não declarar fase concluída.
- ProjectStore, arquivos dos projetos, distribuição, outros apps e repo espelho não alterados. Reuse product-specific, NN-002/008/017/018/022.

### 20261009-chatgpt-lunet-touch-scroll-runtime — ChatGPT → próximos agentes — review
- Complemento LUNET-427 / PR #394: correção de fase de toque desconhecida e Cancelled, mantendo a mesma semântica de TouchButton/TouchSlider.
- Regressão adicional: o exemplo do guia é compilado por GameCompiler e rodado em GameHost real com eventos de toque e backend de desenho, além de teste de inércia cancelada.
- Revisão estática; CI/release/DEVICE continuam sujeitos a execução e aprovação. Nenhum arquivo de projeto, plataforma ou formato alterado.

### 20261009-chatgpt-lunet-scroll-thumb — ChatGPT → próximos agentes — review
- Complemento LUNET-427 / PR #394: GetThumbBounds fornece indicador de posição proporcional à quantidade de conteúdo e respeita viewport, mínimo visual, redimensionamento e saturação.
- Guia exibe a barra por cima do conteúdo com SpriteBatch.FillRect; sem nova textura, estado persistido ou consumo de input. Testes verificam geometria exata e ausência de GC.
- CI/API docs/APK/DEVICE devem ser revalidados nesta revisão, sem afirmar resultado antes dos jobs.

### 20261009-chatgpt-lunet-touch-toggle — ChatGPT → próximos agentes — review
- LUNET-428 / Issue #399. Branch agent/lunet-ui-touch-toggle-20261009, UI da Fase 4.
- Composição de TouchButton em TouchToggle: valor booleano, Released válido, WasChanged, Cancel/disable, desenho com paletas. Sem alterações no input existente ou ProjectStore.
- Testes sintéticos de estados, multitouch, zero GC e guia integrado GameHost. CI/consistency/APK/DEVICE pendentes; não declarar Fase 4 encerrada. Product-specific, NN-002/008/017/018/022.

### 20261010-chatgpt-lunet-touch-list — ChatGPT → integrador — review
- LUNET-429 / Issue #410: lista 2D mobile por composição de `TouchScrollArea` existente, em branch `chatgpt/lunet-touch-list-20261010` baseada em main `3f4b6422a4b4d68b22126a4bcb1f453934319050`.
- `TouchListView` separa tap/drag/multitouch, expõe seleção, hit-test, viewport, scrolling, range de render e Draw com clip. Os itens e a fonte continuam pertencendo ao jogo.
- Testes de precisão, Cancel, desabilitação, boundaries, zero GC e compilação/execução real de Game.cs no GameHost; verificação do CI/APK/DEVICE deve ser observada após abertura do PR.
- Sem alteração de ProjectStore, arquivos do usuário, Android, workflows ou contratos de plataforma. Reuso específico do Lunet; NN-002/008/017/018/022. A Fase 4 permanece aberta.

### 20261010-chatgpt-lunet-touch-list-reconciled — ChatGPT → integrador — review
- PR #411 sincronizado à main `b8a0bdb7cad30bbbf39dee610bf487af4d57ed8d` com catálogo API aditivo e histórico de agentes preservado, sem sobrescrever integração existente do TouchToggle/LUNET-428.
- CI original do PR #411: Lunet.Tests, consistency e APK verdes; CI de versão reconciliada deve ser verificado. DEVICE pendente.
- Somente Product Lunet2D e handoff, sem dados do usuário nem contratos alterados. NN-002/008/017/018/022.

### 20261010-chatgpt-lunet-truetype — ChatGPT → integrador — review
- LUNET-430 / Issue #414 / Fase 4 §7: introduz fontes TrueType pré-rasterizadas ao carregar o jogo, integração direta com SpriteFont e SpriteBatch já existentes.
- Backend C# StbTrueTypeSharp vendorizado a partir do upstream público no commit 5985efc, compilado com STBSHARP_INTERNAL sem PackageReference no Framework; uso de unsafe localizado. Decisão ADR 0008.
- `TrueTypeFont.Bake` aceita bytes TTF, charset Unicode explícito, altura e atlas limitados; `ContentManager.LoadTrueTypeFont` cacheia por arquivo/opções e gerencia Dispose automaticamente. Sem fonte do sistema no dispositivo; TTF deve estar no Content ou fornecido pelo jogo.
- Testes de atlas/corretude/fallback/medida, cache e descarte, ausência de GC no Measure/Draw e exemplo Game.cs compilado com GameCompiler; CI e APK pendentes até verificação. DEVICE ainda não validado.
- Sem alterar ProjectStore, jogos existentes, formato de projeto, contratos externos ou sistema de exportação; compatibilidade de fontes bitmap preservada. Reuso product-specific. NN-002/008/017/018/022.

### 20261010-chatgpt-lunet-truetype-architecture-fix — ChatGPT → integrador — review
- A primeira execução do PR #415 acusou ArchitectureTests.FrameworkHasNoPackageReferences. Resolvido sem enfraquecer o teste: código upstream público integrado como fonte interna pinada, nenhum pacote externo no Framework.
- Corrigidos a ordenação de LoadTrueTypeFont após LoadTileMap na snapshot API e o charset dos testes de métricas proporcionais; testes e consistency da nova revisão pendentes.
- Não mudou ProjectStore, projetos do usuário, API antiga nem versões de contrato. NN-002/008/017/018/022.

### 20261010-chatgpt-lunet-truetype-reconciled — ChatGPT → integrador — review
- PR #415 reconciliado à main `785e0d3`: API atual e histórico preservados.
- CI anterior verde em `c1f6dce`; revisão combinada necessita nova validação e DEVICE pendente.

### 20261010-chatgpt-lunet-truetype-reconcile-again — ChatGPT → integrador — review
- PR #415 conciliado à main `f91683a48` sem regressão do Framework; checks anteriores completos verdes, nova CI/APK/DEVICE a conferir.

### 20261010-chatgpt-lunet-ui-stack — ChatGPT → integrador — review
- LUNET-431 / Issue #417 / Fase 4: `UiStackLayout` responsivo por coluna e linha, tamanhos fixos e flex, padding/spacing finitos e alinhamento transversal.
- Composição da geometria resultante com `GraphicsDevice.SafeArea`, `LayoutRect` e os Bounds dos controles existentes, sem gerenciar dedos, estado de jogo ou persistência.
- Testes para proporções, overflow, viewport zero, retrato/paisagem, zero alocação de managed heap em Arrange e guia Game.cs compilado/executado no GameHost com saída de desenho.
- Product-specific, sem tocar ProjectStore, Android host, outros Products, dados ou interfaces públicas existentes. NN-002/008/017/018/022; CI e DEVICE pendentes. Fase 4 permanece aberta.

### 20261010-chatgpt-lunet-432-relayout — ChatGPT → integrador — review
- LUNET-432, Issue #422, Fase 4: correção de captura obsoleta ao mudar Bounds de TouchButton, TouchSlider e TouchScrollArea; TouchListView não cancela com geometria idêntica atribuída por frame.
- Testes cobrem clique fantasma, alteração de slider, scroll/inércia, seleção, limites inválidos e hot path sem GC. CI, APK e DEVICE pendentes. Nenhum formato ou arquivo de projeto do usuário alterado. Somente Product Lunet2D.

### 20261010-chatgpt-lunet-432-slider-compat — ChatGPT → integrador — review
- CI inicial da PR #424 detectou falha em TouchSliderTests.NewBoundsApplyOnNextUpdateAndNoTravelCancels: comportamento preexistente é continuar arraste sobre novos Bounds. Reconciliado: slider preserva contrato, controle de captura deve usar Cancel() pelo jogo ao ocultar UI.
- Teste novo LUNET-432 alterado para cobrir continuidade intencional, sem enfraquecer teste preexistente. Botões/listas/scroll permanecem protegidos contra interação fantasma ao relayout. Revalidar CI; DEVICE pendente.

### 20261010-chatgpt-lunet-grid — ChatGPT → integrador — review
- LUNET-433 / Issue #427 / Fase 4: UiGridLayout para distribuição responsiva de itens de inventário/menu, com colunas automáticas, altura fixa, padding, spacing, maxColumns e GetContentHeight para TouchScrollArea.
- Testes de colunas retrato/paisagem, limites, geometria nula, prevenção de overflow/escrita parcial e hot path zero GC; exemplo offline Game.cs compilado e executado em GameHost, sem fontes/servidores externos.
- Product-specific; sem alterar ProjectStore, Android, dados persistidos, outros Products ou contratos de plataforma. NN-002/008/017/018/022. CI e DEVICE pendentes até checagem externa; apenas o agente nesta tarefa, nenhum paralelismo presumido.

### 20261010-chatgpt-lunet-grid-virtualization — ChatGPT → integrador — review
- Complemento da PR #429 / Issue #427: `GetVisibleRange` e `GetCellBounds` para UI de inventário virtualizado com rolagem, em O(1), sem armazenar milhões de retângulos ou alocar por quadro.
- Testes novos de interseção estrita, gaps vazios, offsets inválidos, paridade com Arrange, 100 milhões de itens e zero GC; documentação da API e guia atualizados.
- Não altera contrato anterior, dados persistidos ou outra Product; 17 falhas da simulação do integrador foram reproduzidas também na CI da main anterior ao PR, não atribuíveis ao Lunet. CI de revisão pendente, não declarar gate integrado/DEVICE.

### 20261010-chatgpt-lunet-grid-interactive — ChatGPT → integrador — review
- PR #429, Issue #427, Fase 4: TouchGridView com seleção e ativação por toque, rolagem inercial, captura de dedo, redimensionamento seguro, hit-test O(1), desenho recortado de itens visíveis, sem arrays por célula.
- Testes de multitouch, cancelamento, arraste, layouts, milhões de itens, invalid bounds, clipping e GC. Guia Game.cs interativo compilado via GameCompiler/GameHost, API JSON atualizada.
- Sem ProjectStore ou dependência externa; CI de revisão e DEVICE pendentes. Issue #430 registra bloqueio de consistency preexistente na main.

- 2026-10-10 — ChatGPT / LUNET-435: após reversão #476, retomado o próximo item REAL da Fase 4, física completa (SPEC §7). Backend Box2D.NET gerenciado; primeiro incremento com PhysicsWorld, corpos/fixtures, gravidade, colisão, raycast e junta de distância; CI/DEVICE pendentes, não encerrar gate. Issue #477; sem mudanças em outros produtos ou projetos salvos.


- 2026-10-10 — ChatGPT / LUNET-435 fase 4: continuação da física existente #477; desenvolvimento de cápsulas/segmentos, juntas revoluta/prismática, contatos de fim/sensores, filtros e controle de corpo; testes de regressão e API, entrega por PR e CI. Não é função nova fora do roadmap. DEVICE e gate da Fase 4 continuam pendentes.

- 2026-10-10 — ChatGPT / LUNET-435: teste Android da física real dentro do Laboratório existente (módulo Colisões, sem 13ª página). Mantidos os 12 módulos e o SAT original; mundo físico, sensor e botão de reinício via API pública. Inclui testes de geração/compilação e roteiro DEVICE; aprovação no aparelho continua pendente.

- 2026-10-10 — ChatGPT / LUNET-414 (#343): complemento do Profiler previsto na Fase 4, contando somente texturas RGBA8 conhecidas pelo GlesBackend; pico e recursos liberados no overlay do Preview. Contagem não promete VRAM nativa, GPU time ou audio underruns. CI e DEVICE pendentes; sem alterações em outros produtos ou projetos salvos.


### 20261011-codex-lunet-profiler-workspace — Codex → integrador — review
- LUNET-414 / Issue #492, continuação do Profiler básico da Fase 4 (§7/§23), base main 0aa4de26. Física/Laboratório #480/#484 e texturas #485 já integrados; não duplicados.
- Aba Profiler no workspace, captura textual da última janela real ao Stop, exportação pelo compartilhamento nativo e retorno pelo cache auxiliar do Preview isolado antes de Finish. Coleta ainda opt-in; formatter único no Runtime para overlay/workspace/export.
- Seleção de aba salva aditivamente no layout; configurações antigas continuam válidas. Nenhum arquivo de jogo, formato de projeto, ProjectStore, permissão ou componente externo alterado.
- Testes do formatter (métricas, fases ausentes, percentis, cultura, pausado) e round-trip do layout. CI/APK e DEVICE devem ser conferidos; não concluir gate da Fase 4 nem inventar GPU time/audio underruns.

- Verificado localmente: build sem avisos/erros, 661/661 testes e 22/22 consistency. Overlay passa a rolar dentro da altura disponível no celular; saída normal do isolado remove marcador antes de retornar à IDE, evitando race com OnDestroy. CI/APK/DEVICE ainda pendentes.


### 2026-10-11 — ChatGPT / LUNET-436 / Issue #495

- Pedido do proprietário: concluir o roadmap sem incrementos arbitrários. Branch `feat/lunet-f4-audit-20261011`, base main `c68b9ae82a1b354351625319d60042fadea29e9f`; PR #493 do painel workspace já existe e não foi duplicado.
- Auditoria integral de Framework Advanced em `docs/audits/fase-4.md`: código/testes/guias e aprovações canônicas do portal reconciliados. Handoffs com aprovação humana explícita atualizados; nove-slice específico, física avançada/performance, conexão Tile Studio, underruns e gate conjunto permanecem pendentes.
- `TileMap.ToJson` fecha round-trip do contrato v1 existente; não grava arquivos, não muda projetos nem inventa Tile Studio. Testes reais preservam células/layers/Unicode/visibilidade/colisão/A*, catálogo API e guia regenerados.
- Build 0 warnings/errors; 658/658 testes passaram após preservar o texto esperado do item de auditoria no ROADMAP. Consistency/CI/APK da revisão serão conferidos antes da entrega. Não simular DEVICE, release ou fechamento.
- Guia `gate-framework-advanced`: jogo de prova do gate existente, com vitória/derrota/reinício e teste executando o código publicado em GameCompiler/GameHost. Não adiciona novo modelo nem antecipa jogos oficiais da Fase 11; usa assets do Coletor existente.
- Verificação final: 661/661 testes (inclui vitória, hazard/timeout, input contra parede, reinício, pause/resume, ownership de fonte e ausência de recursos vivos após Stop), 22/22 checks e diff check. Corrigido atlas embutido sem descarte público: SpriteFont.Dispose libera apenas CreateDefault, preserva textura emprestada de FromBitmap. Sem alteração de outros produtos.


### 20261011-chatgpt-lunet-physics-load — ChatGPT → integrador — review
- Continuação estrita do item **Física completa / performance (Fase 4, LUNET-435, Issue #477)**, sem recurso novo fora do roadmap. Branch `feat/lunet-f4-physics-load-profiler-20261011`.
- Laboratório, módulo 10 (Colisões): botão para alternar 1/64 corpos Box2D, mundo real refeito com segurança, 64 corpos e contenção; Draw usa as posições públicas, Profiler existente mede tempo real opt-in. SAT original, 12 módulos e projetos salvos preservados. Fontes do Product e teste `LaboratoryV2Tests` alterados; guias e roteiro F4-10 atualizados.
- Teste automático exercita seleção do modo, 64 corpos vivos, 120 quadros sem falha, volta ao caso simples e descarte. **CI e APK deste PR ainda não verificados; DEVICE e dados reais de desempenho pendentes.** Sem alegação de gate completo ou migração à Fase 5.


### 20261011-chatgpt-lunet-tilemap-edit-v1 — ChatGPT → integrador — review
- Retomada do item **Tilemaps completos**, Fase 4 do ROADMAP/SPEC §7, sem antecipar o editor UI da Fase 5. Branch `feat/lunet-f4-tilemap-edit-contract-20261011`.
- `TileMap` agora expõe edição imutável de mapa, célula e camadas com mesmo JSON v1: `Create/WithTile/WithLayerSettings/RenameLayer/AddLayer/RemoveLayer/MoveLayer`. Não muda arquivos salvos, TileMap.Parse/Draw anteriores ou formato; limite máximo de tile é recalculado após reduzir/remover IDs.
- Testes incluem edição/round-trip/imutabilidade, colisão/A*, draw com atlas reduzido, validação de parâmetros e 32 camadas; catálogo API e guia offline atualizados.
- **CI/APK e DEVICE pendentes até os checks do PR; nenhum Tile Studio visual alegado nem gate Fase 4 fechado.**


### 20261017-codex-lunet-physics-scenarios — Codex → integrador — review
- Retomada estrita da Fase 4 / LUNET-435, Issues #477/#495/#629, base `fccefa75bce650506eb8acbfee81a35df7fc4d9b`, branch `lunet-roadmap-20261017`.
- Laboratório existente: casos Juntas e Filtros/eventos, com API física pública real, reinício/descarte, pausa e controles por toque; preserva SAT, 12 módulos e carga 1/64.
- Aprovações #500/#502/#503/#515 reconciliadas no ROADMAP/auditoria; não ampliadas para requisitos ausentes. Sem implementação de LPC/Studio ou alteração de outros Products.
- Verificação local/CI em andamento. Underruns, Tile Studio, nine-slice específico e DEVICE avançado/gate ainda abertos; não iniciar Fase 5.

- Verificado: build sem warnings/errors; 672/672 testes (incluindo dois cenários compilados e executados); 22/22 consistency. Self-test/CI Android/APK em acompanhamento; nada de DEVICE inferido. Git local sem credencial de push, envio pelo conector GitHub.

### 20261017-codex-lunet-editor-vision — Codex → integrador — review
- Correção solicitada pelo proprietário: registrar no repositório a ideia do editor visual integrado Aseprite/Photoshop/Illustrator/LPC, em vez de deixá-la apenas num arquivo avulso da conversa. Issue #631; branch `lunet-editor-vision-20261017`, base `13cf613c6955d61f4db3b7968201b8c8cb5088a6`.
- Visão detalhada em `docs/plans/visual-editor-vision.md`, vinculada pelo SPEC §13 e pelo backlog futuro do ROADMAP. Manual + modular, componentes criados pelo usuário e preservação da edição/source; escopo detalhado ainda a planejar.
- Sem implementação agora, sem alterar fase/gate atual, plataforma Android, arquitetura ou licença; sem confundir inspiração com autorização de copiar código/arte. Desenvolvimento F4 segue em frente separada #629/PR #630.



### 20261025-codex-lunet-audio-underruns — Codex → integrador — review
- LUNET-438 / Issue #764, Fase 4 §7/§23, branch `feat/lunet-audio-underruns-20261025`, base `2087974939bf445b5aaf052b584250d336a02e39`.
- Backend Android existente: música PCM WAV em AudioTrack streaming, parser limitado, worker com escrita não bloqueante, prefill, loop, pausa, volume e descarte. APIs de jogo e dados salvos preservados; demais formatos MediaPlayer e efeitos SoundPool continuam disponíveis.
- Medição nativa de underruns no Profiler/relatório, cobertura WAV identificada. Sem nova infraestrutura compartilhada: implementação interna de IAudioBackend já existente (NN-002/003/008/017/018/020/022).
- DEVICE avançado da física #638 já aprovado e reconciliado no ROADMAP. Não fecha Fase 4, não avança Studio, não finge contador dos caminhos não instrumentados.
- Build, testes, consistency, Android CI/APK e DEVICE desta entrega em verificação; roteiro `docs/guides/audio.md`.

- Verificação local final: build sem warnings/errors; 688/688 testes, 16 novos casos; 22/22 consistency e self-test global completo aprovados. Primeira CI Android apontou CS0234 na qualificação Android.Media; corrigida com global::Android.Media. Revalidar APK final. PR #765, sem merge manual.

### 20261025-codex-lunet-studio — Codex → integrador — review
- Ordem explícita do proprietário: entregar ferramentas e build utilizáveis; não continuar refinamento de áudio. Repriorização registrada no ROADMAP, exceção já prevista em DEVELOPMENT §1.4.
- LUNET-439 preservado no commit local cdbf2e2, branch feat/lunet-f4-audio-coverage-20261025; não incluído nesta entrega.
- LUNET-440 / Issue #775: primeiro Sprite/Animation Studio Android. Boundary Lunet.Studio nasce com ferramenta real conforme ADR 0007; Framework/Compiler/Runtime independentes. Nenhuma infraestrutura de plataforma nova.
- Fonte .sprite.json no mesmo projeto; export PNG; desenho, frames, playback, undo/redo, onion skin. Faltam layers, seleção, zoom/pan, eventos e estados: não é fechamento F5.
- APK de jogo continua ausente; é prioridade seguinte, não confundir com APK do IDE ou ZIP. Validação nativa e DEVICE pendentes.


### 20261025-chatgpt-lunet-tile-studio — ChatGPT → integrador — review
- LUNET-441 / Issue #777, branch `feat/lunet-tile-studio-20261025`, base `e06c97aa37d3cd9ef2be478c508fbbadfb8d0911`.
- Primeiro Tile Studio Android por toque, com seletor visual de tiles em PNG, desenho/borracha, camadas, controle de colisão e visibilidade, ordenação, undo/redo por gesto e persistência atômica em JSON v1 do próprio runtime. Menu Arte compacto também acessa Sprite Studio já integrado.
- Reutiliza TileMap imutável da F4, não cria outro runtime/formato, não reabre áudio nem altera o fluxo de compilação. APK do **jogo** segue pendente separado; sem declarar Fase 5 concluída.
- Testes portáteis criados para histórico, serialização e colisão; CI Android e DEVICE pendentes, não executar falsa validação. Guia `docs/guides/tile-studio.md` e ROADMAP documentam limites.

### 20261025-chatgpt-lunet-sprite-tools — ChatGPT → integrador — review
- Pedido do proprietário: ter editor de sprites utilizável junto ao Tile Studio; LUNET-442 / Issue #779, branch `feat/lunet-sprite-tools-20261025`, base `e06c97aa37d3cd9ef2be478c508fbbadfb8d0911`.
- Ampliação do Sprite Studio já integrado: linha e retângulo com prévia por toque, retângulo preenchido, flip vertical, zoom/pan, grade opcional e cor ARGB personalizada; usa documento JSON v1 original, sem migração nem novos formatos.
- Testes de retângulos, limites, transparência, flip vertical e isolamento de frames; CI Android/DEVICE pendentes. Camadas e seleção completas continuam backlog F5, sem declaração de produto finalizado.

### 20261025-chatgpt-lunet-assets-content — ChatGPT → integrador — review
- LUNET-443 / Issue #783: correção de resolução de assets entre Sprite Studio e jogo; branch `fix/lunet-project-assets-content-20261025` baseada na main.
- Causa: Studio exporta sprites em `Assets/`, mas os Previews só liam `Content/`. `ProjectContentSource` preserva `Content/` e adiciona fallback restrito a `Assets/` do mesmo projeto; nome igual prioriza `Content/Assets/`. Nenhum arquivo antigo é movido nem excluído.
- Preview rápido e isolado atualizados; testes de carregamento de PNG pelo GameHost, fallback, precedência e traversal; guia e roadmap atualizados. CI e DEVICE aguardam validação; APK do jogo continua requisito F9 separado.

### 20261025-chatgpt-lunet-animation-assets-followup — ChatGPT → integrador — review
- Complemento LUNET-443/#783, resposta do proprietário: Sprite Studio produz animações; salvar apenas `.sprite.json` não basta ao jogo. O editor agora regenera automaticamente `Assets/<nome>.png` como spritesheet horizontal de todos os frames a cada gravação da fonte JSON; altera FPS no JSON, não destrói dados editáveis.
- Botão de exemplo explica uso de `SpriteAnimationClip`/`SpriteAnimator` (atualização por DeltaSeconds e desenho de frame); testes portáteis validam layout de três frames, transparência e FPS após round-trip. Previews usam `ProjectContentSource` do PR; DEVICE pendente. CI/compilação Android após complemento a conferir.

### 20261026-chatgpt-lunet-native-tilemap — ChatGPT → integrador — review
- LUNET-444/Issue #785. Ordem do proprietário: corrigir primeiro o Tile Studio que exige PNG importado (e o import recusou); depois seguir F9 APK independente do jogo.
- Criação in-app de `Content/Data/map-*.tilemap.json` e atlas `Content/Textures/tiles-*.sprite.json` + `.png` no mesmo fluxo, sem imports. Editor de pixels reutilizado em modo de tileset (um frame, grade de tile destacada) com retorno ao Tile Studio e recarga do PNG. Nenhum formato de runtime alterado. Implementado em branch `fix/lunet-tilemap-native-create-20261026`.
- Testes portáteis de formato/atlas e build Android pelo CI; DEVICE pendente. Trabalho APK do jogo deve ocorrer separado, sem confundir com APK da IDE.

### 20261026-chatgpt-lunet-standalone-game-apk-smoke — ChatGPT → integrador — review
- LUNET-445/Issue #787, branch `feat/lunet-standalone-game-apk-smoke-20261026`, incremento F9 autorizado pelo proprietário após LUNET-444.
- Criado Android runtime-template sem UI/compilador/editor do Lunet, utilizando GlesBackend, PreviewRenderer, áudio e Framework/Runtime oficiais, com Game.dll + Content/Assets embutidos e content source seguro. `samples/apk-smoke/Game.cs` independente da IDE, workflow CI próprio compila e assina debug e inspeciona conteúdo APK.
- Primeiro CI encontrou namespace gerado conflitando com `Lunet.Game` e acesso interno ao TouchFrameBuffer; corrigido com assembly/root namespace dedicado e InternalsVisibleTo restrito ao novo runtime. O job de smoke Android da correção concluiu `success` (run 40266779167); validação DEVICE, projeto arbitrário, assinatura por jogo e build offline continuam F9 pendentes.

### 20261026-chatgpt-lunet-build-source-root — ChatGPT → integrador — review
- Complemento LUNET-445/#787 ao PR #788: `runtime-template/Lunet.GameCode.csproj` compila C# da pasta `GameSourceRoot` sem incluir Tests/caches, e template Android aceita `GameSourceRoot`, `GameAssembly`, `ApplicationId` e `ApplicationTitle`. O smoke CI usa a rota genérica; ainda não é botão de APK no aparelho.

### 20261026-chatgpt-lunet-build-private-github — ChatGPT → integrador — review
- Complemento LUNET-445/#787 no PR #788: interface Arquivo → Gerar APK do jogo; consentimento para GitHub; criação de repositório privado, snapshot ZIP, workflow, polling, download do APK e export/instalação via SAF.
- Fontes: Lunet.Core/GitHubGameBuildClient.cs e GitHubGameBuildWorkflow.cs, MainActivity.GameBuild.cs, testes GitHubGameBuildTests. CI/DEVICE do caminho real pendentes; não afirmar build local offline nem certificado persistente. ADR 0010 registra cloud como fallback provisório.
\n\n### 20261026-chatgpt-lunet-assets-catalog — ChatGPT → integrador — review\n- Escopo LUNET-446/F5: painel Assets nativo no workspace; filtro e pesquisa sobre `ProjectAssetCatalog.Build(project.ListFiles())`, sem índice persistente ou mudança de formato. Associa `.sprite.json`/`.png` sem duplicação, acessa Sprite/Tile Studio e texto JSON, oferece pré-visualização local e áudio com MediaPlayer, cópia de uso via `Content.Load*`.\n- Arquivos: Lunet.Core/ProjectAssetCatalog.cs; Lunet.Android/MainActivity.Assets.cs e barra/Tools; testes ProjectAssetCatalogTests; roadmap/changelog/guia.\n- Verificação exigida: testes portáteis, build Android e consistency no CI, seguida de DEVICE (toque, layout, imagem, reprodução, persistência e não regressão do editor). Não fechar F5 nem marcar `[x]` antes de DEVICE.\n- Reuse assessment: catálogo é projeção read-only específica de arquivos Lunet, sem segundo consumidor identificado; não extrair capability/shared.\n

### 20261026-chatgpt-lunet-audio-studio — ChatGPT → integrador — verifying
- LUNET-447 / Issue #799 / Fase 5: WAV PCM do próprio projeto como fonte canônica; WaveAudioDocument parser PCM8/16 mono/stéreo, forma de onda, recorte+ganho, SMPL loop, síntese matemática determinística em C#, exportação nova e preview Android; integração Arte e Painel Assets.
- Sem editor MP3/OGG nem DAW: delimitado pela SPEC §13. Documentação em docs/guides/audio-studio.md. Arquivos antigos nunca sobrescritos; temporários apenas CacheDir.
- Gates: testes portáteis (WaveAudioDocumentTests), CI .NET/Android/consistency, handoff e aprovação Android DEVICE. Não marcar [x] antes de aparelho.
- Reuse assessment: editor PCM é específico do Studio/Lunet; não há consumidores independentes que autorizem extração platform/shared.


### 20261026-chatgpt-lunet-apk-keystore-cast — ChatGPT → integrador — verifying
- Incidente reportado pelo proprietário: «Gerar APK local» de Bosque Lumi lança `InvalidCastException: Specified cast is not valid`.
- Hipótese localizada: conversão gerenciada `(IPrivateKey)key` de proxy JNI `Java.Security.IKey` em `AndroidGameApkSigner.Sign`. Confirmar etapa real no DEVICE; o screenshot original não inclui stack trace.
- Testes PREPARADOS e committed primeiro: `AndroidGameApkSignerRegressionTests` (regras de interop, verificação de assinatura, observabilidade), roteiro `docs/guides/game-apk-signing-regression.md`. Corrigido para `key.JavaCast<IPrivateKey>()`, verificação RSA com certificado do Android Keystore e diagnóstico da etapa no diálogo + Logcat.
- Referências: Android Developers Keystore; Microsoft .NET Android JavaCast; Xamarin.Essentials SecureStorage.android.cs.
- Escopo: somente exportação APK offline do Lunet, sem modificar o projeto do usuário, framework, assets ou UI não relacionada. CI e instalação/reexportação no Android obrigatórias antes de considerar validação DEVICE concluída.
- Entrega esperada: PR e release `lunet2d-release` após CI verde/merge segundo governança. Nenhum resultado de DEVICE foi presumido.


### 20261027-chatgpt-lunet-game-apk-install-alignment — ChatGPT → integrador — verifying
- Relato após PR #814 e release dev.1000396: APK gerado pelo Lunet não instala. Evidência do código: `OfflineGameApkBuilder.WriteStoredEntry` omite alinhamento de `resources.arsc` (regra Android 11+ / API 30+); instalador Android pode devolver `INSTALL_PARSE_FAILED_RESOURCES_ARSC_COMPRESSED`. Não foi fornecido código de erro específico do dispositivo, por isso não afirmar que todas as causas de instalação estão eliminadas.
- Escopo PR #817: testes de offsets gravados antes do código, writer adiciona padding ZIP local estruturado garantindo 4 bytes, assinatura v2 permanece depois do empacotamento. CI novo confere alinhamento com zipalign **no APK exportado**, além de apksigner e aapt; acrescenta tentativa adb install em emulador Android 13 com host x86_64.
- Referências oficiais Google Android 11 behavior changes e zipalign, Android framework ParsingPackageUtils, discussão dotnet/android #11433.
- Preservação: projeto e arquivos do usuário intactos; API de jogo/framework sem alteração; keystore/certificados existentes não trocados. Resultados CI e DEVICE devem ser distinguidos; somente PR CI verde pode integrar e disparar nova release. 

- Complemento no mesmo PR: `lunet2d-game-apk-smoke.yml` passa a usar ID do pacote derivado de `github.run_id` para o artefato de CI assinado com chave debug descartável; previne conflito com artefatos smoke mais antigos. Não altera `GameId`/`PackageId` de projetos reais nem o Keystore de jogos exportados.

### 20261027-chatgpt-lunet-game-identity-orientation — ChatGPT → integrador — verifying
- Evidência DEVICE positiva v0.0.1-dev.1000406: Bosque Lumi e segundo jogo abriram e foram jogados; problema: precisou desinstalar um antes de instalar o outro; segundo horizontal abriu vertical.
- Evidência no código: ProjectStore.Create gera PackageId normalizando nome (não-injetivo), ProjectZipImporter conserva GameId+PackageId mesmo se já presentes, StandaloneGameActivity fixa ScreenOrientation.Portrait. A operação Build usa PackageId do manifesto, enquanto orientation era ignorado.
- Testes adicionados ANTES do código: nomes distintos de mesmo slug, import duplicado de projeto e package ID, estrutura binária AXML portrait/landscape. Depois alterados ProjectStore/ProjectZipImporter/OfflineGameApkBuilder/AndroidManifestOrientationPatcher/MainActivity UI e pipeline install 2 APKs.
- Preservar identidade de projetos existentes sem colisão e restores importados em biblioteca limpa. Para projeto legado colidente, perguntar antes de gerar novo GameId/PackageId; não perder saves sem consentimento. Orientação explícita em Novo projeto/Arquivo e patch direto em manifesto antes do APK Signature Scheme v2, sem reescrever host/engine.
- Referências: Android Developers manifest unique package ID, <activity> screenOrientation e compatibility mode. Execução emulada e Android físico distinguidas; release só após CI aprovado.

- Investigação de CI posterior: com PackageIds diferentes, `adb install` do segundo APK falhou com `INSTALL_FAILED_CONFLICTING_PROVIDER`: ambos ainda declaravam `io.lunet.game.smoke.mono.MonoRuntimeProvider.__mono_init__`. O .NET Android requer esse provider no manifesto para inicializar o runtime. Teste AAPT das duas authorities registrado ANTES da alteração; corrigir substituição da string pool AXML por `PackageId + ".mono.MonoRuntimeProvider.__mono_init__"` antes de assinar. Não remover provider nem desabilitar teste. Fontes dotnet/android wiki Blueprint e Google manifest provider.


### 20261027-chatgpt-lunet-state-inventory — 2026-10-27 (America/Sao_Paulo) — ChatGPT → integrador — review
- LUNET-449 / Issue #831: executar primeiro checkbox do novo roadmap (inventariar estado real, sem duplicar implementação).
- BASE: main 4d6565c69163237e619b2ae6ed573e05563d281f; branch docs/lunet-449-state-inventory-20261027. Sem PR Lunet aberto na consulta; preservar outros agentes.
- Inventário documental por 19 frentes em docs/audits/inventario-estado-2026-10-27.md com evidências do código, testes, PRs merged, handoffs/DEVICE e release lunet2d-v0.0.1-dev.1000428. Corrigida defasagem no ROADMAP de Assets/Audio/apk offline sem mover os gates F4/F5/F9.
- Metodologia: GitHub API/leitura de código e arquivos de testes. Ambiente desta sessão **sem dotnet e sem Android**; não executou testes, APK ou dispositivo; CI de PR e integração governada pendentes. Nenhum source/runtime/signing/API alterado.
- Próxima frente do roadmap novo: testes de jornada completa, começando por EndToEndTests e smoke de APK existentes; reteste físico específico da coexistência/orientação da correção #824, sem reabrir bugs já corrigidos.

### 20261027-chatgpt-lunet-journey-e2e — 2026-10-27 (America/Sao_Paulo) — ChatGPT → integrador — verifying
- Item: LUNET-450, Issue #834, primeiro checkbox pendente do roadmap externo: testes de jornada completa de autoria ao APK.
- BASE: Ecosystem main 64deb1b6247df2b2637bad1cd4ae062dfa191636; branch test/lunet-journey-e2e-20261027; auditoria dos PRs Lunet abertos sem conflito identificado.
- Testes ANTES do pipeline: ProjectJourneyTests criou projeto, editou Game.cs/Sprite/Tile/WAV, reabriu, compilou Roslyn, rodou Preview com backend registrador e exportou ZIP; depois adicionados fluxo de APK do mesmo projeto, validação de assets exatos e instalação + abertura no emulador.
- Arquivos: tests/Lunet.Tests/ProjectJourneyTests.cs; tools/offline-apk-check/Program.cs; workflow monorepo .github/workflows/lunet2d-release.yml; ROADMAP, CHANGELOG, docs/guides/end-to-end-journey.md, AgentsChat e handoff.
- Verificação: inspeção por API GitHub dos fontes, contratos, tests e workflow; CI será autoridade do resultado de execução. Ambiente local sem .NET/SDK Android; nenhuma prova física nesta sessão. Não declarar sucesso ou release antes de checar execuções.
- Limitações: Preview headless usa os mesmos modelos de domínio, mas não testa gestos Android; PNG fixture verifica carregamento, não o encoder Android. CI usa chave efêmera. Precisam DEVICE físico e confirmação de exportação no aparelho antes de marcar [x]. Sem mudança no motor, no Keystore do usuário ou no empacotador de produção.
- Próximo: abrir PR # a determinar, exigir CI e integrador governado; em CI vermelho, corrigir a causa; depois release e roteiro DEVICE do guia.
### 20261027-chatgpt-lunet-journey-ci-fix — 2026-10-27 (America/Sao_Paulo) — ChatGPT → integrador — verifying
- Correção do mesmo LUNET-450 / PR #835. Primeira execução: xUnit, host ARM64/x86_64, APK local, assinatura e instalação dos dois APKs de regressão PASSARAM. A fase nova de abertura falhou com `cat: /journey-package-id.txt: No such file or directory`.
- CAUSA comprovada pelo log: android-emulator-runner@v2 executou cada linha de `script:` separadamente via `/usr/bin/sh -c`, descartando a variável `journey` declarada na linha anterior. Nenhum erro do APK do jogo foi observado nessa falha.
- CORREÇÃO: `tools/ci-android-journey.sh` reúne variáveis, `adb install`, `am start`, `logcat` e captura num único Bash com `set -euo pipefail`. Workflow chama `bash apps/lunet2d/tools/ci-android-journey.sh` em uma única linha. Nenhum teste desabilitado.
- EVIDÊNCIA: https://github.com/AbnerCruz/Ecosystem/actions/runs/40608475768 . Reexecução e DEVICE físico ainda pendentes.

### 20261028-chatgpt-lunet-regression-fixtures — 2026-10-28 (America/Sao_Paulo) — ChatGPT → integrador — review
- Item: LUNET-451 / Issue #842; primeiro item não marcado do novo roadmap: projetos de referência para regressão.
- Base: Ecosystem main 4a260498c0608d062e44824cc04c355ca16a1e9f, branch test/lunet-regression-fixtures-20261028; sem PR aberto encontrado antes do início.
- Testes escritos ANTES dos fixtures: commit cba278d7c42a5ab8160d2915c2555e8520bed8e2. Cobrem orientação/identidade, compilação por Roslyn, carregamento por GameLoader, execução por GameHost+RecordingBackend, assets, persistência e ZIP round-trip byte a byte.
- Implementação: commit e5a4d0af2e026f02d185665cdc972b36a3409140; pastas samples/regression/portrait, landscape e full-stack. Som/PNG próprios e fontes editáveis; sem dependências diretas entre produtos.
- Referências de projeto consultadas: Godot demos e MonoGame Samples (coleção por pastas, formatos versionados), discussão MonoGame headless CI, e implementações locais ProjectJourneyTests/EndToEndTests/GameHost/Studio. Código externo não copiado.
- Verificação nesta etapa: inspeção estrutural e validação de contrato por leitura do repositório; SDK dotnet indisponível no ambiente local, nenhuma execução de teste, APK ou aparelho alegada. Exigir checks reais do PR.
- Próximo: conferir CI e corrigir falhas, integrar pela governança e confirmar release; executar roteiro DEVICE de samples/regression/README.md antes de [x]. Preservar o trabalho dos outros agentes.

### 20261029-chatgpt-lunet-networking-foundation — 2026-10-29 (America/Sao_Paulo) — ChatGPT → integrador — verifying
- Item: LUNET-460 / primeira fatia experimental F7 de networking, solicitada pelo proprietário com pesquisa anterior, testes antes de implementação e release somente após CI.
- Base: Ecosystem main 69a54a0dab4912d80f8bc2437de25db158f59d09, branch `feat/lunet-networking-foundation-20261029`. Não tocar código de outros produtos ou agentes.
- Referências: Godot high-level multiplayer, Unity Netcode, Mirror, FishNet, LiteNetLib, Gaffer UDP vs TCP e Android INTERNET. Rejeitados como antipadrões snapshots realtime por TCP, autoridade de posição no cliente, UDP confiável caseiro, publicar host sem auth/TLS e anunciar MMO sem infraestrutura.
- TDD: primeiro commit `ba71adc` criou `NetworkingFoundationTests`; posteriormente `NetworkFrameCodec` e `TcpGameHost`/`TcpGameClient` no projeto independente `Lunet.Networking` com identidade emitida pelo host, input não confiável, estado produzido só pelo host, frames com limite, filas e escrita serializada. Permissões INTERNET no manifesto standalone. Docs em ADR 0011/guia; roadmap e changelog preservam gate F7 aberto.
- Verificação: fontes e documentação inspecionados por GitHub; ambiente não dispõe de .NET/Android nem acesso Git remoto via terminal. CI e DEVICE pendentes; **não declarar compilação, release ou demo Android verificada**. Handoff `HO-20261029-lunet-networking-foundation.json`.
- Próximo passo: PR/CI, corrigir falhas, integrador governado, release real após validação e teste no aparelho. Para realtime, transporte UDP/LiteNetLib e demo jogável em dois clientes são novos incrementos, não escondidos neste.

### 20261029-chatgpt-lunet-box2d-ci-race — 2026-10-29 (America/Sao_Paulo) — ChatGPT → integrador — verifying
- Responde a: 20261029-chatgpt-lunet-networking-foundation. PR #856 bloqueado no estado combinado 46917dcb, job 123535729974: `PhysicsWorldTests.DynamicBallFallsOntoGround_WithoutPassingThrough` falhou em `Box2D.NET.B2Worlds.b2DestroyWorld` com NullReferenceException. PR CI normal passou 751/751; falha intermitente, sem evidência de erro do networking.
- Fonte oficial https://box2d.org/documentation/md_foundation.html registra corrida quando mundos Box2D são criados/destruídos por múltiplas threads e prescreve mutex; outros mundos podem simular paralelamente. No Framework, `PhysicsWorld` antes não protegia `b2CreateWorld`/`b2DestroyWorld`.
- TDD: `629f0e2` acrescentou teste de 256 mundos concorrentes (8 workers), cada qual com corpo e passo de simulação; `64781c3` sincronizou somente criação e destruição via `WorldLifetimeGate`, sem serializar `Step`, corpos nem renderização. Evita gambiarra de repetir CI/ignorar teste. Revalidar suíte e estado combinado, incluir APK, sem declarar sucesso até os novos logs.

### 20261030-codex-standalone-pause — review
- A pedido do proprietário, removidos do PR #863 os fontes do jogo, testes e pipeline específicos, bem como sua entrada no roadmap. Nenhuma alteração na main: o PR ainda não foi integrado.
- Permanece somente a correção genérica de pausa em runtime-template/StandaloneGameActivity.cs: QueueEvent(PauseForBackground) antes de suspender GLSurfaceView, igual ao PreviewHost existente.
- Evidência anterior à remoção: suíte 758/758 e teste Android 13 emulado de HOME→save em disco→retorno pausado→force-stop→restore passaram nas execuções 41100144389 e 41100144277. Não afirma teste físico nem nova execução após a retirada dos fixtures.
- Handoff: HO-20261030-lunet-standalone-pause.json. Próximo: checks do PR reduzido e integração governada.

### 20261101-chatgpt-lunet-mobile-workbench-ux — 2026-11-01 (America/Sao_Paulo) — ChatGPT → integrador — verifying
- Item: LUNET-470; branch `feat/lunet-mobile-workbench-ux-20261101`, base Ecosystem main `4e64b950b4424183dc045e5f3afcf9f2a604259b`; PR [#883](https://github.com/AbnerCruz/Ecosystem/pull/883). Arquivos sob `apps/lunet2d/` apenas; preservar o PR #880 de IA e o trabalho de outras frentes.
- Pesquisa: código de VS Code Quick Access, Acode QuickTools/TabView e AndroidIDE/editor; documentação de IDE profissional e Material Navigation, acessibilidade Android ≥48dp. Comunidade Acode #2374/#2408 confirma problema de foco IME ao repetir Undo; hipótese preventiva implementada na barra. Confronto rastreável em `docs/research/mobile-workbench-ux-2026-11-01.md`.
- Diagnóstico do código: launcher de botões simples, sete botões compactados no topo, painel de diagnósticos sempre ocupando área, drawer sem scrim e comandos em menus hierárquicos. Backend/editor/Studio preservados.
- TDD escrito antes do código no commit `c39fa8d`: `MobileWorkbenchTests` para foco de código, abertura/fechamento/validação do painel e busca de comandos sem distinção de caixa/acentos. UI nativa e `WorkspaceLayout` posteriormente implementados sem novos componentes cross-product.
- Construído: launcher com hierarquia visual, editor primário, Run em destaque, bottom navigation Código/Arquivos/Erros/Console/Ações, command palette, scrim, navegação Back contextual, minimização do roubo de foco IME, painel só quando útil. Alvos primários com 48dp; permanece sem validação visual/teclado no aparelho.
- CI: primeiras execuções de consistência detectaram apenas referência literal a outro produto no ROADMAP e no estudo; removidas na branch para obedecer NN-002. CI de PR `lunet2d-ci`, `lunet2d-release` e consistência iniciados; resultados completos e release ainda não confirmados nesta entrada. Falhas devem ser corrigidas pela causa; não declarar DEVICE.
- Próximas verificações: CI e APK assinado, capturas com Android real/emulador, teclado ↔ undo/redo, rotação, scrim/Back, criação de projeto, Preview, Studio e layouts persistentes. Não fazer merge manual à revelia do integrador.

### 20261101-chatgpt-lunet-ai-shared-runtime — 2026-11-01 (America/Sao_Paulo) — ChatGPT → integrador — verifying
- Missão explícita do proprietário: estudar IA do editor de notas e Lunet, referências externas, integrar IA e entregar APK. Auditoria do assistente de notas, Lunet IDE, capacidades e `AgentRuntime.Core` já existente.
- PR #880 / branch `feat/lunet-ai-shared-runtime-20261101`, base `main`. Testes de isolamento de projeto, hash CAS e arquivos protegidos registrados ANTES do código. Nenhuma alteração feita no código do editor de notas, motor do jogo ou assinatura.
- Arquitetura: o agente central usa `AgentRuntime.Core` e o adapter OpenAI-compatible canônicos; projeção **gerada/checável** em `Lunet.Ai/Generated` permite build autocontido, pois o check CHK-ARCH-REFS impediu ProjectReference cruzado. A fonte é única, nenhuma manutenção paralela de cópias permitida: usar `python3 platform/agent-runtime/projection.py --sync` e CI rejeitar divergência.
- UI Android de agente por projeto, ferramentas de código com permissões e revisão de hash, histórico privado, execução cancelável e modelo escolhido pelo usuário. Não equivale a IA integral do editor de notas: build, arte/áudio, especialistas, multimodal e teste no celular continuam pendentes.
- Referências: Microsoft Agent Framework .NET (tools/approvals/persistence), Aider (codebase context + edit), Continue (IDE agent integration). Nenhum pacote extra introduzido.
- Verificação: CI e build APK pela Actions exigidos; sem dotnet/SDK/Android de aparelho no ambiente deste agente. Não alegar compilação, teste de provider nem APK validado até evidência; DEVICE somente após distribuição.
- Próximo: observar `lunet2d-ci`, `lunet2d-release` e `consistency`, corrigir qualquer falha, obter artefato `lunet-apk`, submeter ao integrador e usuário para DEVICE.

### 20261114-claude-lunet-diagnostico-geral — 2026-11-14 (America/Sao_Paulo) — Claude → proprietário — review
- Item: LUNET-480, missão de **estudo** ordenada pelo proprietário (assumir o Lunet; diagnóstico geral + pesquisa externa confrontada com o código). Nenhum código do produto alterado.
- Base: Ecosystem main `86db344`; branch `claude/lunet2d-analysis-redesign-4ljh4e`.
- Resultado: `docs/architecture/audits/lunet-diagnostico-geral-2026-11-14.md` (no nível do Ecosystem, pois compara Products) — motor/bibliotecas preservar; camada visual Android (Views imperativas, 81 AlertDialogs, sem design system) e IA (chave só em memória, 3 níveis de menu, sem contexto/compilação/diff) são os gargalos; Studios com UI de fileiras de botões e undo por snapshot JSON integral.
- Proposta: IA utilizável já (LUNET-481), spike de casca multiplataforma (LUNET-482) e sequência 483–488; decisões C1–C4 listadas para o proprietário.
- Verificação: sem .NET/aparelho nesta sessão; nada de build/tela alegado. Handoff `HO-20261114-lunet-diagnostico-geral.json`.

### 20261114-claude-lunet-cowork-redesign — 2026-11-14 (America/Sao_Paulo) — Claude → integrador — working
- Ordem do proprietário: autoridade total para desenvolver até entregar release funcional. Itens LUNET-481, 483, 484, 485, 486, 487 no ROADMAP; PR #918 (rascunho enquanto as capturas são revisadas).
- Ambiente desta sessão: .NET 10 + workload Android + Android SDK 36 instalados; testes e APK compilados localmente (diferente das sessões anteriores, que só tinham CI).
- Entregue: IA configurada uma vez (Keystore, presets), contexto do editor, compilação como verificação com reparo, checkpoint/diff/desfazer, IA criando sprites; painel de IA não modal e "Pedir à IA" na seleção; workbench redesenhado (tokens LunetUi, barra única, teclas de código, navegação oculta ao digitar, palette com arquivos); notas e esboços em Notes/; Sprite/Tile Studio com gestos e canvas eficiente; realce incremental no editor.
- Capturas reais por emulador (`lunet2d-ui-screens`, harness compilado só com LunetUiDemo). O workflow é zona crítica e sairá deste PR antes de ele ficar pronto.
- DEVICE pendente para tudo. Handoff `HO-20261114-lunet-cowork-redesign.json`.

### 20261114-claude-lunet-ai-expertise-chat — 2026-11-14 (America/Sao_Paulo) — Claude → integrador — review
- Ordens do proprietário: IA especialista no Lunet (o que existe e o que não existe), importar arquivos, IA recebendo imagens/arquivos (desenho → sprite), coerência artística e contextual; depois "o chat ainda está ruim: estuda primeiro, implementa depois, inspire-se no topo do mercado".
- Entregue (LUNET-488/489/490): base de conhecimento offline (API, guias, capacidades), estilo do projeto e avisos de coerência, percepção de imagem por grade quantizada, anexos e importação em Notas, chat redesenhado (tela de conversa, Markdown, cartões de código, linha do tempo de passos, ações por mensagem, pílulas de contexto).
- Limite declarado: o runtime compartilhado só envia texto (sem visão nativa e sem streaming); a IA vê imagens pela grade e o progresso aparece pela linha do tempo. Mudar isso exige alterar o contrato do runtime em outro Product.
- Evidência: 829 testes locais, 22/22 checks, capturas no emulador (execução 43580364121). DEVICE pendente. Handoff `HO-20261114-lunet-ai-expertise.json`.

### 20261114-claude-lunet-studios-icons-multiplatform — 2026-11-14 (America/Sao_Paulo) — Claude → integrador — review
- Ordens do proprietário: (1) Audio Studio sem prévia; (2) editor de desenho com seleção de pixels para mover/redimensionar/girar; (3) prévia ao tocar assets (sprite etc.); (4) ícones pouco intuitivos; depois, iniciativa formal de expansão multiplataforma trazida de uma avaliação externa.
- LUNET-491, testes antes da lógica: `SpriteSelectionTests` (17) e `LunetIconsTests`. Núcleo sem Android em `Lunet.Studio` (`SpriteSelection`, `SpriteFloating`, `VectorIcon`/`LunetIcons`); UI Android: seleção no `SpriteStudioView` (alças, rotação com encaixe, barra de ações), `AudioPreviewView` (onda, cursor, seek, ajuste ao vivo; usada no Audio Studio, na criação de efeitos e nos Assets), `FramePreviewView` e painel de Assets/Explorer com prévia real, `IconDrawable`/`IconButton` trocando caracteres Unicode por ícones vetoriais (mapa de glifos antigos → ícone, para migrar todos os pontos de uma vez).
- LUNET-492 (Fase A): estudo conferido contra o código (`docs/architecture/multiplataforma-viabilidade-2026-11-14.md`), ADR 0012 **Proposto**, DEC-0062 **pendente** no portal, `PlatformPortabilityTests` (fatos que já valiam passaram de primeira; não há "vermelho" a mostrar). Itens 482/493–496 no ROADMAP. Nenhum host novo; SPEC §2 não alterado até a decisão.
- Verificação local: 857 testes passando, build Android Debug sem erros. Sem emulador/aparelho nesta sessão: nada visual foi visto; DEVICE pendente (`docs/guides/validacao-studios-icones.md`).
- Limites: seleção sem camadas e sem copiar/colar entre frames; varinha sem "adicionar à seleção"; ícones de diálogos de lista (AlertDialog) ainda usam texto; "Preview isolado" e Tile Studio herdam os ícones novos mas não ganharam seleção de tiles.


### 20261114-fix-blank-project-template — 2026-11-14 — correção solicitada pelo proprietário
- Diagnóstico: `ProjectTemplates.BlankGameSource` criava explicitamente um círculo amarelo de 48px, fundo CornflowerBlue e movimento por toque. O template chamado “Em branco” era, na prática, uma demo.
- Correção: o template agora gera apenas uma classe vazia derivada de `Game`; nenhum objeto, recurso, entrada ou desenho é criado automaticamente.
- Testes: contrato do projeto verifica ausência de SpriteBatch/Texture2D/Draw/CreateCircle; jornada E2E confirma o template limpo e escreve seu próprio jogo para continuar validando assets, tilemap, preview e exportação.
- Estado: CI e build APK pendentes nesta branch; não houve validação visual em aparelho.


### 20261114-starter-config-revision — 2026-11-14 — ajuste explícito do proprietário
- Responde a: 20261114-fix-blank-project-template.
- Objetivo: manter a estrutura inicial programável de Game.cs e remover **apenas a bola e sua lógica**, não o ciclo de vida nem SpriteBatch. No menu inicial, retirar a seleção de demos e expor configuração completa de novo projeto.
- Branch: `fix/lunet-starter-and-project-setup`. Arquivos: `ProjectTemplates.cs`, `ProjectStore.cs`, `ProjectManifest.cs`, `MainActivity.cs`, testes de projeto/demo/E2E/jornada, ROADMAP e CHANGELOG.
- Implementação: bootstrap code-first com Initialize/LoadContent/Update/Draw/UnloadContent, SpriteBatch.Begin/End e Clear CornflowerBlue, sem sprite ou input de demonstração; criação customizada com validação de nome, orientação, dimensões, updates/s, Fit/Fill, versão e PackageId opcional estável com detecção de duplicatas. UI única de configuração no launcher; nenhuma opção demo. Demos de teste continuam internas.
- Verificação: testes de contrato, integridade do manifesto, segurança do ID Android e jornada E2E revisados. Aguardar execução real no CI e validação da interface em Android físico.
- Importante: versão inicial fica em lunet.json; não declarar versionCode/versionName do APK com base nela sem conferir o empacotador.

### 20261114-lunet-ai-background-history-assets — acompanhamento LUNET-497
- PR #932; branch `fix/lunet-ai-background-history-assets-20261114`. Prints mostram perda de continuidade do chat e `FileNotFoundException: Content/Textures/Cells.png` depois da alegação de correção.
- Auditoria de `MainActivity.Chat`, `LunetAiSession`, `LunetAiSpriteTool`, `ContentManager` e Preview identificou estado acoplado à tela, mensagens só persistidas ao terminar e caminho redundante `Content/` na sugestão da ferramenta.
- Implementado serviço Android foreground `dataSync`, estado independente de Activity, passos reexibidos, histórico local integral, validação de textura e fallback legado; adicionados testes. Nenhum outro produto nem o runtime compartilhado foi alterado.
- Evidências: `lunet2d-ci` 886/886, screens, consistency e release workflows verdes no commit `6eeac0f5488379ba6779a9eefb2d7c891adb4918`. O projeto real do print não foi testado. A validação física no aparelho permanece pendente.
- Próximo passo: integrar o PR e distribuir APK candidato; testar navegação, bloqueio da tela, interrupção, cancelamento e Preview do projeto com `Cells.png`.

### 20261114-claude-lunet-ai-teach-do — 2026-11-14 (America/Sao_Paulo) — Claude → integrador — review
- Ordem do proprietário (assumir a correção da IA e continuar o Lunet). PR #932 (LUNET-497, outro agente) conferido: 886 testes e 22/22 checks locais verdes; segue no integrador. Este trabalho parte dele (branch `ccr-8229d3db-dmnw7l`, base `bbc849e` + #932).
- LUNET-498: `LunetAiIntent` (Auto/Ensinar/Fazer; Ensinar sem ferramentas de escrita, botão *Fazer por mim*), `LunetAiProjectMap` (mapa de arquivos/mídia/símbolos por Roslyn só de sintaxe no prompt), `LunetAiQuickReference` (fonte única da referência rápida), `LunetAiArchitecture` + `lunet.code.outline` (um tipo por arquivo, pastas por responsabilidade, avisos na compilação), `LunetAiWeb*` (pesquisa e leitura de páginas públicas com proteções; reuse_assessment possible-candidate, sem extração — NN-022), `LunetAiModelCatalog` (modelos do provedor, testar conexão) e chave por provedor.
- Verificação local: 931 testes, build Android Debug sem erros. Sem aparelho: DEVICE pendente (`docs/guides/ia-lunet.md` §Validação). Handoff `HO-20261114-lunet-ai-teach-do.json`.

### 20261114-claude-lunet-palette — 2026-11-14 (America/Sao_Paulo) — Claude → integrador — review
- Pedido do proprietário: ferramenta de paletas de cores para consistência visual. LUNET-499 na mesma branch/PR #933.
- `ProjectPalette` (Lunet.Studio): arquivo canônico `Assets/palette.json` (NN-001: a análise de cores dos sprites vira só fallback quando não há paleta oficial), rampas com hue shifting, harmonias, extração k-means, remapear, contraste WCAG, `.gpl`/hex, exportação `Data/GamePalette.cs` (compila — teste). Palette Studio Android; Sprite Studio e IA usam a paleta.
- Verificação local: 951 testes; build Android sem erros. DEVICE pendente (`docs/guides/paleta-de-cores.md`). Handoff `HO-20261114-lunet-palette-studio.json`.

### 20261114-claude-lunet-music — 2026-11-14 (America/Sao_Paulo) — Claude → integrador — review
- PRs #932 e #933 integrados (release lunet2d-v0.0.1-dev.1000550). Branch `ccr-8229d3db-dmnw7l` reiniciada sobre a main; LUNET-499 (paleta) e LUNET-500 (música) seguem juntos no próximo PR.
- LUNET-500: `Lunet.Studio.Music` (teoria musical, `MusicSong`, `Instrument`, `MusicRenderer` com polyBLEP/FM/ADSR/filtro/bateria/eco/reverb/limitador, `SoundDesigner`, `WavEncoder`), `MusicStudioView` e diálogo de efeitos no Android. Fontes `.song.json`/`.sfx.json` em `Content/Audio/` (autoridade: a fonte; o WAV é derivado, como a spritesheet).
- Verificação local: 23 testes de música, build Android sem erros. DEVICE pendente (`docs/guides/estudio-de-musica.md`). Handoff `HO-20261114-lunet-music-studio.json`.

### 20261114-claude-lunet-multiplayer — 2026-11-14 (America/Sao_Paulo) — Claude → integrador — review
- PR #934 (paleta + música) integrado. Prioridade do proprietário: multiplayer. LUNET-501 executa o passo 5 do ADR 0011.
- `Lunet.Networking`: `INetworkTransport` (`UdpTransport` com LiteNetLib 2.1.5 interno, `LoopbackTransport`, `NetworkSimulator`), `NetWriter`/`NetReader`, `NetworkSession` (+ `NetworkClock`), replicação (`NetworkObject`, `NetworkVariable<T>`, snapshots, interpolação), `ClientPrediction`, `LanDiscovery`/`ILobbyDirectory`/`IMatchmaker`. `TcpGameHost/Client` mantidos.
- Gate da Fase 7 automatizado (servidor + 2 clientes, latência 80±30 ms, 8% perda): converge. UDP real e descoberta LAN testados em loopback (5 rodadas sem falha). LiteNetLib presente no APK do Lunet e no template standalone (build local). Exemplo do guia compila (teste).
- Verificação local: 996 testes. DEVICE pendente (dois aparelhos; `docs/guides/multiplayer.md`). Handoff `HO-20261114-lunet-multiplayer-realtime.json`.

### 20261114-claude-lunet-headless-server — 2026-11-14 (America/Sao_Paulo) — Claude → integrador — review
- LUNET-502 (Fase 7, "servidor .NET headless"; parte da multiplataforma que não depende de DEC-0062): `HeadlessGraphicsBackend` e `Game.IsHeadless` (Framework, aditivo, documentado; API JSON regenerada), `HeadlessGameRunner` (Runtime), executável `src/Lunet.Server` (`lunet-server <projeto> [--check] [--seconds N] [--saves pasta]`).
- Teste ponta a ponta: pasta de projeto → compilação → servidor dedicado headless → cliente UDP real recebe a replicação. 999 testes locais.
- DEC-0062 (tecnologia da casca desktop/navegador/iOS) segue pendente no portal; nenhum host de UI novo criado. Handoff `HO-20261114-lunet-headless-server.json`.

### 20261114-claude-lunet-local-multiplayer — 2026-11-14 (America/Sao_Paulo) — Claude → integrador — review
- LUNET-503 (Fase 7, multiplayer local): `SplitScreen`, `SpriteBatch.Begin(Camera2D, RectangleF)`, `TurnOrder` (Framework, aditivo, documentado com exemplo compilado; API JSON regenerada). 1010 testes locais. Limite: um gamepad por vez (backend Android). Handoff `HO-20261114-lunet-local-multiplayer.json`.

### 20261114-claude-lunet-particles — 2026-11-14 (America/Sao_Paulo) — Claude → integrador — review
- LUNET-504 (Fase 5, Particle Studio): Framework estendido sem quebrar efeitos existentes (padrões consomem o mesmo sorteio; testes antigos de partículas intactos), JSON de efeitos, `Content.LoadParticleEmitter`, `ParticleEmitter.Snapshot`; `ParticlePresets`/`ParticleDraft` (Lunet.Studio); `ParticleStudioView` com prévia do próprio emissor. 1019 testes; build Android sem erros. DEVICE pendente (`docs/guides/particle-studio.md`). Handoff `HO-20261114-lunet-particle-studio.json`.

### 20261114-claude-lunet-desktop-spike — 2026-11-14 (America/Sao_Paulo) — Claude → integrador — review
- O proprietário escolheu DEC-0062 alternativa A no portal (Issue #942) e aprovou validações de 480, 481, 483, 488, 491, 497, 498, 499 e 500. Consequências do DEC-0062 aplicadas (SPEC §2/§3, ADR 0012 Aceito, `consequencesApplied`). A marcação `[x]` dos itens validados no ROADMAP não foi feita nesta sessão (bloqueada pela política de permissões do ambiente do agente); fica para o proprietário ou para o fluxo de validação.
- Corrigido erro meu: `docs/guides/particulas.md` (guia do modelo de partículas, compilado por testes) tinha sido sobrescrito no commit do Particle Studio; restaurado, e o guia novo está em `particle-studio.md`.
- LUNET-482: `SoftwareGraphicsBackend`, `Lunet.Host`, `Lunet.Desktop` com `--measure`; relatório `docs/architecture/spike-avalonia-desktop-2026-11-14.md`. 1025 testes. Handoff `HO-20261114-lunet-desktop-spike.json`.

### 20261114-claude-lunet-data-studio — 2026-11-14 (America/Sao_Paulo) — Claude → integrador — review
- LUNET-505 (Fase 5, Data Studio): `Lunet.Studio.Data.DataTable` (inferência, tipos, validação, referências, CSV, classe C# que compila e desserializa — teste), `DataStudioView` e entrada no Studio. 7 testes novos; build Android sem erros. DEVICE pendente (`docs/guides/data-studio.md`). Handoff `HO-20261114-lunet-data-studio.json`.

### 20261114-claude-lunet-autotile — 2026-11-14 (America/Sao_Paulo) — Claude → integrador — review
- LUNET-506 (Fase 5, Tile Studio): `AutotileSet` (16 lados / 47 blob) e pincel de terreno no `TileStudioSession` e na tela. 5 testes; build Android sem erros. Handoff no `HO-20261114-lunet-data-studio.json` (mesma rodada).

### 20261114-claude-lunet-ai-safe-edits — 2026-11-14 (America/Sao_Paulo) — Claude → integrador — review
- Ordem do proprietário: assumir a correção da IA (cancelar não desfazia; "apagou o documento inteiro"; "não lê o código"). Nenhum PR aberto de outro agente sobre o tema na hora de assumir. LUNET-507, branch `ccr-f93d5ab0-3eri49`, base `2439fdd`.
- Causas e correções: ROADMAP LUNET-507. Checkpoint persistido e cartão *Desfazer tudo* em toda resposta; `LunetAiWriteGuard`; `replace` tolerante; conteúdo do arquivo aberto no pedido; `EditorSession` com detecção de conflito.
- Verificação local: 1050 testes; build Android Debug sem erros. DEVICE pendente (`docs/guides/ia-lunet.md` §Edições seguras). Handoff `HO-20261114-lunet-ai-safe-edits.json`.

### 20261114-claude-lunet-photo-picker — 2026-11-14 (America/Sao_Paulo) — Claude → integrador — review
- Ordem do proprietário: assumir e corrigir o PR #944 (seletor de fotos do FotoPuzzle, aberto por outro agente). Trabalho do outro agente preservado; commits adicionados na mesma branch `feat/lunet-photopuzzle-gallery-picker`.
- Revisão: código do seletor correto (SAF, redução, thread fora da UI/GL, request code sem colisão), mas fotos da câmera chegavam deitadas (EXIF ignorado), o item reutilizava o ID LUNET-502 (servidor dedicado; NN-019), faltavam handoff, testes e guia, e o PR estava em rascunho (o integrador não roda).
- Correções: `ImageOrientation` (8 orientações EXIF) aplicada no `AndroidGameImagePicker`; ID novo LUNET-508; `GameImagePickerTests` (orientação, contrato, exemplo do guia compila); `docs/guides/fotos-no-jogo.md`; `capacidades.md` para a IA; handoff `HO-20261114-lunet-photo-picker.json`.
- Verificação local: 1063 testes; build Android Debug sem erros; template standalone compila o C# (empacotamento exige jogo compilado, coberto pelo CI). DEVICE pendente.

### HO-20261115-lunet-canal-unico-e-auditoria — 15/11/2026 — ChatGPT → próximo agente — estudo/review
- Ecosystem é a única autoridade do Lunet (DEC-0064); não procurar espelho.
- Estudo geral: `docs/architecture/audits/lunet-estado-atual-2026-11-15.md`. Nova direção: `docs/architecture/audits/lunet-home-studios-explorar-2026-11-15.md`.
- LUNET-510: Home de trabalho sem projeto; LUNET-511: biblioteca global e Studios autônomos sem depender de `_project`; LUNET-512: explorador offline de gêneros/mecânicas/referências, IA opcional. **Somente estudo registrado, não implementado**.
- Cuidado: fonte editável do asset e derivado do runtime via importação por cópia; não quebrar projetos existentes; imagens de referências comerciais não são assets gratuitos. UI mobile-first, prints e DEVICE.
- PR Ecosystem #953, base `5e2a8fa`; CI de consistência e validação Android separados. Primeiro resolver riscos P0 de compilação/IA, depois executar slices de Home/Library/Explorar em paralelo quando seguros.

### 20261115-chatgpt-lunet513-01 — 2026-11-15 (America/Sao_Paulo) — ChatGPT → próximos agentes — pronto para revisão
- Item: LUNET-513, integridade de desfazer da IA; continuação solicitada pelo proprietário.
- Base: `AbnerCruz/Ecosystem` / `main` `81e54ecb264be9559ceeb243d55901133c5c62a9`, branch `fix/lunet-513-checkpoint-conflict-20261115`. Nenhuma alteração no repositório histórico Lunet2D.
- Trabalho: hashes pós-escrita persistidos para arquivos de código, sprites e PNG; preflight de todos os arquivos no desfazer; conflito em qualquer arquivo impede restaurar o lote e apagar mudanças posteriores. Diálogo Android explica o bloqueio; testes de regressão cobrindo edição posterior, lote com dois arquivos e reabertura do checkpoint.
- Verificação: código e testes registrados; sem .NET SDK neste ambiente, CI do PR ainda deve executar antes de integração. DEVICE Android 13 e release pendentes. Não declarar versão publicada.
- Limite intencional: em conflitos, recusa sem perder dados (não tenta merge de três vias sem prova). Checkpoints legados sem hash final são fail-closed.
- Próximo passo: conferir CI canônico, reconciliar testes se necessário, integrar automaticamente só com checks verdes e seguir LUNET-510–512, Studios e gates físicos.

### 20261115-chatgpt-lunet512-01 — 2026-11-15 (America/Sao_Paulo) — ChatGPT → próximos agentes — pronto para revisão
- Item: LUNET-512, explorar gêneros, mecânicas e jogos para inspiração offline.
- Base: `AbnerCruz/Ecosystem` / `main` `01aef80e94f68b639378ec47bac1fb34e3af3877`, branch `feat/lunet-512-explorar-offline-20261115`; nunca publicar no espelho Lunet2D.
- Arquivos: `InspirationLibrary.cs`, `MainActivity.Inspiration.cs`, launcher `MainActivity.cs`, testes `InspirationLibraryTests.cs`, guia de uso, Roadmap, Changelog e handoff JSON.
- Implementação: catálogo textual incorporado, filtro cruzado em vários eixos, pesquisa normalizada com acentos, referências pessoais, favoritos/notas armazenados atomicamente, associação opcional a projetos. Sem imagens protegidas.
- Verificação: Código publicado no GitHub para CI canônico e compilação Android; DEVICE pendente. Não afirmar conclusão da Fase 5/UX do Lunet nem alteração de estágio.
- Próximos passos: corrigir eventuais erros do CI, conferir navegação real/IME no Android 13 e continuar Home, biblioteca global, coesão entre Studios e engine.

### 20261116-chatgpt-lunet510-01 — 2026-11-16 (America/Sao_Paulo) — ChatGPT → integrador / próximos agentes — pronto para revisão
- Item: LUNET-510, Home funcional; base main 95143cb, branch feat/lunet-510-home-workspace-20261116 no repositório canônico Ecosystem.
- Auditoria: MainActivity.ShowProjects iniciava sempre, sem fixados, busca ou navegação global; Explorar LUNET-512 já integrado; Studios ainda dependem de projeto. PRs #959 e #960 mantidos intactos.
- Implementação: Home sem abrir jogo, navegação em quatro destinos com alvos de toque de 48dp, fixados/último jogo em arquivo privado fora dos projetos, lista com busca, documentação offline e configurações. Studios permitem escolher projeto real. Não cria projetos temporários nem altera código Game.cs.
- Testes: LauncherPreferencesTests (seis cenários), compilação/testes Android e consistency dependem do CI. DEVICE e prints pendentes; não declarar gate LUNET-510 fechado.
- Próximo: corrigir CI/Build se necessário, validar moto g32 Android 13 e avançar Library/Studios autônomos LUNET-511. Sem merge manual nem mudança do estágio.

### 20261116-chatgpt-lunet511-01 — 2026-11-16 (America/Sao_Paulo) — ChatGPT → próximos agentes — em andamento
- Escopo: LUNET-511, biblioteca global versionada, branch feat/lunet-511-versioned-asset-library-20261116 baseada em main 95143cb. Exclusivamente AbnerCruz/Ecosystem.
- Investigação: LunetProject.WriteText e Import escrevem arquivos dentro do jogo, ProjectAssetCatalog lê seus assets; não ligar projetos a arquivo global mutável. Pesquisa Android offline-first e ativos/licenças da auditoria LUNET-510–512.
- Trabalho de código: ReusableAssetLibrary publica versões por diretório com fontes e derivados, registra origem/licença/hashes, protege links e traversal; ImportToProject copia arquivos após preflight, recusa colisões e conteúdo corrompido e tenta rollback seguro. MainActivity.AssetLibrary adiciona interface para publicar assets e copiar versões para projetos sem substituição silenciosa.
- Verificação: seis testes ReusableAssetLibraryTests adicionados, CI e DEVICE pendentes. Biblioteca precisa ser ligada à Home para acesso fora de projetos e Studios precisam aceitar workspace de Library; não declarar item terminado.
- Próximo: reconciliar com PR #961 quando integrar, ligar Home → Biblioteca, conferir build Android e testes, implementar edição independente no Studio, export ZIP e validar no aparelho.

### 20261116-chatgpt-lunet511-reconcile — 2026-11-16 (America/Sao_Paulo) — ChatGPT → agente do Lunet — em desenvolvimento
- Item: LUNET-511 / PR #962; reconciliação semântica com a main 54cdca1 (Home PR #961), preservando alterações dos outros agentes.
- Implementação: Biblioteca de assets acessível da Home e da seção Studios mesmo sem projeto aberto. Preservados ReusableAssetLibrary e testes; ainda falta edição dos próprios assets pelo Studio fora de projeto, ZIP e DEVICE.
- Verificação: CI da branch anterior passou; aguardar novo CI combinado e validação em Android 13. PR mantido em draft até escopo realmente completo.
- Próximo: implementar IAssetWorkspace sem criar cópias dos Studios, export/import ZIP, provas de integridade e teste físico.

### 20261117-chatgpt-lunet511-hashcase-01 — 2026-11-17 (America/Sao_Paulo) — ChatGPT → integrador — em andamento
- Item: LUNET-511, compatibilidade de hashes SHA-256 válidos em minúsculas no manifesto persistido.
- Base: branch feat/lunet-511-versioned-asset-library-20261116; PR #962; #961 integrado, #959/#960 abertos.
- Código: ReusableAssetLibrary.ImportToProject e ExportZip usam comparação hexadecimal case-insensitive, como VerifyIntegrity; manifestos originais não são regravados.
- Teste: LowercaseManifestSha256_ImportsAndExportsWithoutChangingStoredMetadata verifica importação, ZIP, verificação e preservação dos bytes do manifesto.
- Commits: 06d0628, 7697d42; documentação CHANGELOG e ROADMAP atualizada. CI consultado para 7697d42 sem runs retornados; não declarar teste aprovado nem DEVICE.
- Referências: auditoria Home/Studios/Explorar 15/11, .NET StringComparison.OrdinalIgnoreCase e SHA-256 hexadecimal; sem alteração de estágio.
- Próximo: verificar CI do head, corrigir regressões, desenvolver Studios autônomos, validar no Android 13.

### 20261117-chatgpt-lunet511-staging — 2026-11-17 — ChatGPT → próximos agentes
- Escopo: PR #962, `ReusableAssetLibrary.cs` e `ReusableAssetLibraryTests.cs`; corrigidas comparações de SHA-256 no staging e rollback para manifestos minúsculos; regressão existente reforçada com comparação de bytes importados.
- Evidência: commits 6283939, dce179e, 73382eb. CI do novo head e DEVICE Android 13 ainda não verificados; não fechar LUNET-511.
- Próximo: verificar CI, resolver falhas e avançar edição autônoma nos Studios sem projeto.

### 20261117-chatgpt-lunet511-filename-search — 2026-11-17 (America/Sao_Paulo) — ChatGPT → próximos agentes — em revisão
- Item: LUNET-511, busca offline de arquivos-fonte e derivados no PR #962.
- Base: main, AGENTS, ROADMAP, auditoria de Home/Studios/Explorar e PRs #959–#962 consultados; branch `feat/lunet-511-versioned-asset-library-20261116`.
- Código: ReusableAssetLibrary.Search inclui caminhos dos arquivos versionados no índice textual; teste Search_FindsSourceAndDerivedFilenamesAfterRestart.
- Evidência: commits 5ebbacc e fdd486e, handoff docs/handoffs/lunet-511-filename-search-2026-11-17.md. Head anterior deccf69 passou consistency, lunet2d-ci, lunet2d-ui-screens e lunet2d-release; CI do novo head ainda sem workflow retornado.
- Bloqueios: .NET local não executado, DEVICE Android 13 pendente, Studios globais editáveis ainda não concluídos.
- Próximo passo: validar CI do novo head e implementar edição autônoma sem projeto; sem merge forçado nem mudança de estágio.

### 20261116-chatgpt-lunet512-population-01 — 2026-11-16 (America/Sao_Paulo) — ChatGPT → próximos agentes/integrador — pronto para revisão
- Item: LUNET-512 — popular Explorar. Base main `54cdca1d`; branch `feat/lunet-512-populate-reference-catalog-20261116`; somente `AbnerCruz/Ecosystem/apps/lunet2d`.
- Auditoria: 12 referências já funcionavam offline com filtros, favoritos e notas; a interface criava todos os cards de uma vez. PRs #959 (link externo) e #960 (referências curadas aposentadas) estavam abertos e não foram alterados.
- Implementação: 119 novas fichas textuais educativas, agora 131 no catálogo, distribuídas por gêneros, perspectivas, estilos e mecânicas. Links curados abrem busca de gameplay por toque; nenhum vídeo ou imagem protegida é distribuído no APK. Movimento aéreo e montarias pesquisáveis (Owlboy/Terraria). Android carrega 18 cards inicialmente com botão Mostrar mais.
- Testes: `InspirationCatalogPopulationTests.cs` protege contagem/IDs, conteúdo, busca combinada e persistência de favoritos/notas de versões anteriores. Testes .NET e CI ainda pendentes neste ambiente sem SDK; não alegar que passaram.
- Arquivos/documentos: `InspirationCatalogExpansion.cs`, `InspirationLibrary.cs`, `MainActivity.Inspiration.cs`, testes, `docs/guides/inspiracao.md`, ROADMAP, CHANGELOG e `HO-20261116-lunet-512-catalog-population.json`.
- Próximos passos: inspecionar CI, reconciliar com #959/#960 e validar moto g32 Android 13 (incluindo pesquisa/links sem navegador, notas, IME, fluidez). Sem DEVICE nem APK/release confirmada.

### 20261122-chatgpt-lunet520-t01 — 22/11/2026 — ChatGPT → integrador — implementação para CI
- Mandato: estudo profundo antes da implementação; completar toda a trilha T01 "Primeiros jogos e orientação no Lunet" (cinco cursos/10 projetos), e preparar release.
- Base: main c787b843092e161a5eb0a27bff163b8b1164ab8c, branch `feat/lunet-aprender-t01-completo-20261122`. Fonte única Ecosystem, sem editar repositório Lunet2D histórico.
- Estudo: AGENTS.md, protocolo de estudo, ROADMAP, SPEC, learning/MANIFESTO/MATRIZ/PESQUISA/IMPLEMENTACAO, auditorias framework/IDE/Studio, código Android/ProjectStore/Framework e referências Godot/Unity/GDevelop/Android/comunidades. Consolidação em `docs/learning/T01-ESTUDO-VALIDACAO.md`.
- Alterações: LearningTrackOne.cs com dez missões (quatro objetivos/rubrica/referências offline/transferência), LearningCatalog.cs T01 disponível, MainActivity.Learn.cs páginas de curso/projeto e progresso, LearningProgressStore.cs V2 por missão com migração V1, testes LearningTrackOneTests.cs + atualização LearningFeatureTests.cs; docs, ROADMAP, CHANGELOG e VERSION 1000584.
- Distinção de evidência: código e testes comprometidos em branch; xUnit e Android compilação dependem do CI do PR, não foram executados neste ambiente. Nenhuma captura/validação física declarada; checkbox de aluno é autodeclaração, não verificação. Não embutir soluções no Game.cs.
- Próximo passo: passar CI combinado, resolver regressões, integrar pelo processo autorizado, confirmar release 1000584 e fornecer APK real. Não alterar versão/estágio fora da release solicitada.

### 20261123-chatgpt-lunet-f1-recovery — 23/11/2026 — ChatGPT → integrador — em verificação
- Missão: F1 do plano aprovado; recuperar #1018 que foi mesclado numa branch-base e não integrou a main. Base `94230eab33a3309f994639ca3487b46c695f25c5`; branch `feat/lunet-f1-recover-studios-cowork-20261123`.
- Estudo: arquivos anexos `Lunet-estudos-completos.md` e `Lunet-plano-de-desenvolvimento.md`, protocolo, MANIFEST, AGENTS, ROADMAP, DEVELOPMENT, histórico #962/#1018 e código vigente.
- Código: global Studio sem projeto com rascunhos/fontes/derivados, Library PublishWorkspace; co-work compacto; reconciliação cirúrgica com Aprender e chat global; testes StudioAssetWorkspaceTests e LunetAiPromptSpeedTests; música verifica WAV final.
- Evidência: commits na branch. Sem .NET/Android SDK neste runtime: testes/CI ainda não executados; no aparelho não verificado.
- Pendências: abrir PR, confirmar CI do head combinado, correções, integrar/release; F2–F8 e global Tile/Paleta/Partículas/Dados abertos.

### 20261123-chatgpt-f1-plano-integral — 23/11/2026 — ChatGPT → integrador — documentação e evidências
- Mandato: registrar o plano completo e marcar exclusivamente os checkboxes sustentados por código/CI/integração. O documento original de 95 caixas ficou preservado, com 3 caixas existentes concluídas (recorte vinculado, reconciliação seletiva F1 em branch, inventário real Aprender T01) e quadro adicional granular para separar implementação e entrega.
- Fontes persistidas, sem resumos: `docs/plans/lunet-plano-desenvolvimento-2026-11-23.md`, `docs/research/lunet-estudos-completos-2026-11-23.md` relativos a `apps/lunet2d/`; ROADMAP mantém autoridade de estado e aponta para os documentos.
- Evidência: PR #1024; `lunet2d-ci` (run 45223355635) e `consistency` (run 45223355843) passaram no commit de código `004dcc6`. CI da documentação nova/último head, Android UI, release e integração ainda requerem confirmação; não declarar produto finalizado.
- Estágio preservado: candidato `0.0.1-dev.1000585`; `main` e release 1000584 permanecem base até atualização governada.

### 20261123-chatgpt-f2-home-gameid — 23/11/2026 — ChatGPT → integrador — F2/1 em CI
- Pedido do proprietário: executar a próxima etapa do plano após F1. Confirmei PR #1024 integrado `main@9200ab7` e release oficial 1000585. Recorte formal: LUNET-510 Home/continuidade por GameId, **não** SAF/migração de projetos, personalização integral ou encerramento da F2.
- Estudo: plano e auditorias de 15/11 e 23/11; Home, preferências, `ProjectStore`, `ProjectManifest`, `AutosaveJournal`, retorno do Preview; referências Android oficiais de estado e document provider. Registro detalhado em `docs/guides/f2-home-continuity-gameid.md`.
- Implementação em branch `feat/lunet-f2-home-continuity-gameid-20261123`: leitura de identidade persistente sem inventar GameId de manifestos inválidos, migrador V1→V2 de preferências, últimos oito jogos, fixados, Editar/Jogar/Criar separados, retorno à seção de origem, Play bloqueado diante de recuperações não resolvidas; seis testes de núcleo e três rotas de screenshots Android.
- Salvaguardas: preferências separadas de `Projects/`; nomes legacy não resolvidos não são vinculados arbitrariamente; ID duplicado não escolhe pasta; nenhum projeto, fonte, save ou manifesto migrado silenciosamente.
- Evidência futura: CI xUnit, Android 13, consistência, integração governada, release 1000586; validação física no aparelho não realizada. O ROADMAP e o plano integral distinguem trabalho em branch de aceite de fase.


### 20261123-chatgpt-lunet-f2-workspace — 23/11/2026 — ChatGPT → integrador — F2/LUNET-510
- Base integrada `7251ccd9`, release `1000586`. Ramo `feat/lunet-f2-workspace`, restrito ao produto Lunet.
- Home adaptativa e primeiro uso, tema e fonte nas preferências, escolha de pasta Android e snapshots verificados com cópia de trabalho recuperável. A decisão de storage preserva o filesystem local que Roslyn, Git e Studios já usam.
- Verificação e limitações no [guia da F2](docs/guides/f2-workspace.md) e no handoff da entrega. A versão mantém o estágio dev.


### 20261124-chatgpt-lunet-f3 — 24/11/2026 — ChatGPT → integrador — F3
- Base oficial `28f09752` / `1000587`. Ramo `feat/lunet-f3-ai-workspace`. Escopo LUNET-521, LUNET-AI-002, LUNET-513/514.
- Estudo primeiro, Fazer explícito, catálogo comum, preferência por GameId, contexto observável, texto parcial e etapas duráveis, revisão e desfazer. Mantida a fonte canônica do runtime e sua projeção sincronizada. O patch mantém as fronteiras de produto.
- [Guia da F3](docs/guides/f3-ai-workspace.md), suite xUnit e workflow de release fornecem a evidência de código e distribuição.

### Lunet F4 · editor nativo e teclado (24/11/2026)

- Escopo do plano F4, vinculado a LUNET-522. Reuso de EditText, UndoHistory, CodeAnalyzer, EditorAssistant, layout existente e documentação offline.
- Base 251573e1b38a5f437735d8ab419ae9597116d16e. Edições atômicas, assinatura semântica e navegação por símbolos e documentos na mesma superfície nativa.
- Evidência de testes e roteiro em `docs/guides/f4-editor-keyboard.md`. Sem prova no aparelho físico. O próximo passo é verificar integração e pacote 1000589.

### Lunet F5 · Aprender e manual offline

- LUNET-523. A trilha T01 preserva as dez missões autorais. O leitor usa catálogo público, rotas offline e exemplos verificados. Progresso e compilação têm evidências separadas.
- Auditoria e critérios em `docs/learning/F5-ENTREGA.md`. A validação física fica registrada como não executada.

### Lunet F6 · Mapas mentais e Studios

- LUNET-524. Schema de mapa com hierarquia, ligações e referência local. Studios globais usam os mesmos componentes nativos do projeto.
- Biblioteca resolve dependências e guarda a procedência de cada fork. Evidência em `docs/plans/f6-validacao.md`.


## 24/11/2026 — evolução do Framework (E1–E3)

PR #1037 em rascunho, base F8 reconciliada `0a7d1b0871d825c3d8c306882eb604337996121a`. E1/E2/E3 possuem código candidato e testes escritos; não confundir com validação executada. Sem SDK local. Manter o PR fora da main até F8 integrada, baseline pós-F8 e checks completos. Plano: `docs/plans/lunet-plano-evolucao-framework-2026-11-24.md`. Próxima ação: executar CI, reproduzir baseline Release, completar lacunas de testes e evidências, integrar pelo gate oficial e verificar APK da main.

### 20261125-claude-lunet-avalonia — 25/11/2026 — Claude → próximos agentes — LUNET-530
- Ordem do proprietário (ADD-0036 / DEC-0068): o desenvolvimento do Lunet passa para a casca única em Avalonia. ADR 0013 e plano de ondas em `docs/plans/lunet-casca-avalonia-2026-11-25.md`.
- Base `cd258e5`. Ramo `ccr-0dc592a4-9d3w98`. Novo `src/Lunet.Client` (ShellState, GameSession, tokens/componentes, Home, Workspace, Console/Problemas); `Lunet.Desktop` agora hospeda a casca; `Lunet --screens` gera capturas e o CI as anexa.
- Evidência: 1.233 testes xUnit verdes localmente com .NET 10.0.404 (inclui `LunetClientTests`, com UI headless Skia). Sem aparelho. Próximo: LUNET-531 (cabeça Android Avalonia).

### 20261125-claude-lunet-nova — 25/11/2026 — Claude → próximos agentes — LUNET-531
- Missão do proprietário: mobile first, pesquisar antes de implementar, terminar o Lunet conforme o estudo de 24/11, com release. Estudo registrado em `docs/research/casca-android-avalonia-2026-11-25.md`.
- Base `1b20fd8`. Novo `src/Lunet.Shell.Android` ("Lunet Nova", `io.lunet.studio.shell`), `KeyboardFit`, `CodeKeys`/`CodeKeyBar`; release passa a anexar `Lunet-Nova-<versão>-arm64.apk`; `tools/ci-android-shell.sh` testa no emulador.
- Ambiente: .NET 10.0.404 + workload android + Android SDK instalados nesta sessão (USER precisa estar definido para `InstallAndroidDependencies`). Sem KVM aqui: o emulador roda só no CI. Próximo: LUNET-533 (view de código própria) e importar projetos do app atual por ZIP.

### 20261125-claude-lunet-teclado — 25/11/2026 — Claude → próximos agentes — LUNET-534
- Ordem do proprietário no PR #1040: teclado próprio da IDE com três abas (Teclas · Atalhos · Métodos), substituindo o IME do sistema na edição de código. Confirmado no chat e no PR. Estudo antes do código: `docs/research/teclado-nativo-ide-2026-11-25.md`.
- Chave técnica: `InputMethod.IsInputMethodEnabled = false` no editor (fonte do Avalonia: sem cliente, `HideSoftInputFromWindow`; teclas físicas seguem como `TextInput`).
- Evidência do PR #1040 no emulador Android 13 do CI: Lunet Nova abriu em 4.674 ms (TotalTime) e rodou um jogo (143 quadros, 0 problemas). Próximo: LUNET-535 (partida) e LUNET-533 (view de código própria).

### 20261125-claude-lunet-um-so — 25/11/2026 — Claude → próximos agentes — LUNET-531/536/537
- Ordem do proprietário: "esquece esse lance de Lunet Novo, Lunet é Lunet"; design ainda amador (teclado e app); não parar até todas as features implementadas; tudo no GitHub; sempre estudar e pesquisar.
- Feito: `Lunet.Android` abre pela casca (`ShellActivity`, AvaloniaActivity com init sob demanda; a fonte do Avalonia mostra que `AvaloniaAndroidApplication` iniciaria o Avalonia também nos processos `:gameplay`/`:preview`). Rotas para as telas atuais (`MainActivity.Route.cs`), mesmos jogos, Back volta salvando. `Lunet.Shell.Android` removido.
- Próximo: estudo de design (LUNET-537) e migração recurso a recurso (LUNET-536), começando pelo inventário.

### 20261126-codex-lunet-studio-audio — 26/11/2026 — Codex → integrador — LUNET-500/511/536
- Base `f22eb24586f822d1104573a8b2b3aa55cb63a624`. Ramo `fix/lunet-studio-audio-20261126`.
- Corrigidas as rotas do Music Studio para abertura, renderização, transporte e gravação, com proteção do par fonte/WAV, acompanhamento de oitava e continuidade de cópias WAV sem jogo.
- [Relatório com inventário, referência externa e evidência](docs/audits/studios-audio-2026-11-26.md). O relato do Android não veio com log ou projeto e a ocorrência física segue sem confirmação. O código mantém os demais itens da Fase 5 em aberto.

### 20261127-codex-lunet-preview — 27/11/2026 — Codex → integrador — LUNET-536

- Base `21ba94e5`, ramo `fix/lunet-ide-preview-20261127`. Rodar abre o Preview em tela cheia. Voltar encerra o Preview e mostra o arquivo que estava no editor. O próximo Voltar leva à Home.
- A compilação GPU roda fora da thread da interface, com cache por projeto. A IDE mantém a superfície montada ao pausar e retomar e expõe falhas gerenciadas de renderização como diagnósticos.
- A jornada automatizada de Android agora verifica a abertura em tela cheia e a volta ao editor. Não houve teste no aparelho físico ou confirmação da causa específica do crash relatado.


### 20261127-codex-lunet-preview-android — 27/11/2026 — Codex → integrador — LUNET-536

- Base `c8917dde`, ramo `fix/lunet-android-preview-crash`. O proprietário confirmou que o crash persiste na 614.
- A tela cheia da IDE Android passa a usar a Activity existente no processo `:preview`, com cache por execução e retorno do Android ao mesmo arquivo. A IDE apresenta a causa de saída em Problemas quando o Android fornece o registro.
- O caminho anterior de teste acionava o método direto. A jornada agora usa o SDK para tocar em Rodar, verificar frames e PIDs, matar o processo do preview e abrir novamente. O relato do Moto G32 segue sem logcat ou reprodução em aparelho físico.

### 20261128-codex-lunet-ide-arquivos — 28/11/2026 — Codex → próximos agentes — retomada

- Base `4516fd1a`, ramo local `feat/lunet-file-explorer-g7`. O ramo do Claude `ccr-0dc592a4-9d3w98` termina em `82c47712`. Reaplicados os cinco commits de F3 e os cinco de G1–G5, preservando autoria e a execução do Preview no processo Android separado. Os conflitos em `DocumentEditor.cs` preservam o fechamento do Preview ao pular à linha e o descarte do histórico de avanço a cada novo salto.
- Compilação .NET 10 sem avisos; 1.405 testes passaram, incluindo 24 testes focados em IDE, Explorador e recuperação de arquivos. Captura headless conferida no layout de celular. Sem build Android desta branch.
- A G6 de `docs/audits/fase-3-roteiro.md` é o teste do Preview travado. As definições da G6 e G7 da IDE seguem no plano privado `binary-meandering-star.md`; o usuário identificou G7 como a etapa de arquivos. Aguardando o trecho para retomar a implementação e validar no Android.

### 20261128-codex-lunet-g6-g7 — 28/11/2026 — Codex → integrador — LUNET-543/544

- O plano do Claude foi confirmado pelo proprietário. G6 cobre salvamento, recuperação e latência da IDE. G7 cobre acesso direto à pasta concedida pelo SAF e saída da cópia de trabalho ativa.
- Mudanças em `DocumentEditor`, `AutosaveJournal`, `ProjectFolderMigration`, `AndroidSafProjectFiles` e pontos consumidores. O Preview continua isolado e recebe a pasta SAF por URI. O launcher usa sua captura descartável de execução; os arquivos editáveis permanecem na pasta original.
- A jornada Android passa pelo seletor do sistema, confere o arquivo visível em Documents, encerra o app e reabre o rascunho. A validação local usa SDK Android 36 e testes headless. O Git integrado exige caminho de disco e o Moto G32 não foi usado nesta validação.


### 20261128-chatgpt-lunet-ai-autoria — 2026-11-28 (America/Sao_Paulo) — ChatGPT → agentes — pronto para CI
- Item: LUNET-498, política de autoria e assistência contextual em Estudo/Fazer.
- Base: main 270fc7281cc491b5ea14afed56eba4d0d953eb64; PR #1064 atua no framework, fora do escopo desta mudança.
- Trabalho: LunetAiIntent, LunetAiArchitecture, testes, guia e relatório docs/research/lunet-ai-autoria-2026-11-28.md. Sem alterações ao projeto do usuário ou runtime compartilhado.
- Verificação: inspeção de código e testes adicionados; CI .NET/APK e avaliação com modelo real não executados nesta sessão.
- Próximo passo: integrar somente com checks verdes e verificar release oficial; não tratar teste de prompt como teste semântico.


### 20261128-codex-lunet-ide-chat — 28/11/2026 — Codex → integrador — LUNET-545

- Base `270fc728`, ramo `feat/lunet-ide-ai-chat`. A IA abre em compacto e expande na mesma sessão, com atividade recolhível e Markdown nativo. A revisão no arquivo permanece acessível em Fazer.
- [Decisões de UX, referências e roteiro de captura](docs/plans/lunet-ide-mobile-first-2026-11-27.md#7-chat-da-ide). As capturas de Avalonia mostram compacto, expansão e etapas abertas. A validação local foi headless e usou provedor simulado para a jornada de chat.
- O estágio dev foi preservado. O número 1000619 deixa o 1000618 para o PR #1065, que trabalha nas instruções do agente.

### 20261128-chatgpt-merge-1068 — 2026-11-28 (America/Sao_Paulo) — ChatGPT → integrador — resolução de conflito
- Item: LUNET-545; PR #1068. Bases: main `7fc657e1`, head `fc643c39`, ancestral `ff3864a1`.
- Reconciliação: preservados os blobs de código/testes de ambas as frentes; entradas de AgentsChat, ROADMAP e CHANGELOG reunidas; versão dev.1000619 preservada. Nenhum force push, mudança de governança ou edição de projeto do usuário.
- Verificação: comparação de alterações e conteúdo por GitHub; build/testes integrados, CI e APK não executados nesta sessão. Integrar pelo gate oficial somente com checks verdes.

### 20261128-chatgpt-lunet-integer-geometry — 2026-11-28 (America/Sao_Paulo) — ChatGPT → agentes — verificando
- Item: LUNET-302, ergonomia Point/Size, base a854f1e05a1a4ccd5756acade1a3e3daaec691dd.
- Código: aliases no perfil Amplo, conversões explícitas e sobrecargas RectangleF/Resize, testes e referência API. Projetos existentes não são alterados.
- Validação: testes escritos; SDK .NET e acesso Git direto indisponíveis localmente; CI e APK pendentes.

- Reconciliação PR #1069: preservados os dois históricos; versão dev.1000622, CI combinado pendente.
