# 08 — Desempenho, plataforma, operação e limites

## 1. Plataformas
| Alvo | Estado | Fonte |
|---|---|---|
| Android arm64 (`io.lunet.studio`), API mínima 29 | **[main]** `Lunet.Android.csproj:9` (`SupportedOSPlatformVersion 29`, `android-arm64`; build de emulador `android-x64`) | csproj |
| Desktop (Windows/Linux/macOS) via `Lunet.Desktop` | **[main]** cabeça existente (≈1,0 mil linhas), ADR 0012 (expansão multiplataforma) e `docs/architecture/multiplataforma-viabilidade-2026-11-14.md`; produto "Android primeiro" | ADR 0012 |
| iOS | não previsto; fora de escopo | — |
| Jogo publicado | APK arm64 (offline builder); AAB **[lacuna]** | `OfflineGameApkBuilder` |
| Web/WebView | proibido para a casca (ADD-0036); n/a | — |
Rede: nenhuma obrigatória no domínio essencial; Lunet Hub exige rede só para loja/aquisição/sync/colaboração.

## 2. Orçamentos e metas (mantidos do ROADMAP; **não** medidos nesta missão)
| Métrica | Meta documentada | Estado |
|---|---|---|
| Partida a frio do Lunet | < 1,5 s em moto g32 (LUNET-535) | emulador API 33: 4.674 ms Debug, 3.138 ms Release sem AOT (ROADMAP); AOT perfilado testado no PR #1081: −5%, +5,7 MB, descartado; próximo passo: perfil de partida próprio |
| Latência de digitação/abertura de arquivo | medida em headless (`lunet-ide-mobile-first-2026-11-27.md` §8) | **[teste-declarado]**; aparelho **[não testado]** |
| Frame time / FPS do jogo no Preview | Profiler (`PerformanceView`) e `GraphicsBenchSampleTests`/`ci-android-bench.sh` | emulador; **[não testado]** em aparelho físico |
| Alocação no loop | `GameLoopAllocationTests` [teste-declarado] | A |
| Tamanho do APK do Lunet | ~87,7 MB (Release, insumo do ROADMAP) | relevante para H1 |
| Instalação/atualização de jogo (Launcher) | **[lacuna]** metas; propor orçamentos de download retomável e uso de armazenamento | — |
| Catálogo (busca, paginação) | **[lacuna]**; SLO só quando a infraestrutura Eco existir (T2/T3, 18) | — |
Padrões já adotados: busca fora da UI e cancelável, virtualização, limites explícitos explicados (ADD-0033: "não pôr limitadores na experiência para contornar um problema"), preview isolado em processo separado.

## 3. Limites reais e riscos de plataforma
- **GPU Android:** variedade de drivers (Godot atribui instabilidade à variedade de drivers GPU — [03](03-Pesquisa-externa-e-comunidades.md) §2.1, baixa-média). O Lunet usa wgpu/Vulkan e GLES, com **Preview isolado** (crash isolado, LUNET-536).
- **Instalação de APK pelo usuário:** requer "instalar apps desconhecidos" e consentimento do sistema por sessão; Android restringe instaladores de terceiros; **H3** (sem prova).
- **Armazenamento:** projetos no armazenamento privado do app perdem-se na desinstalação; SAF/pasta direta mitiga (LUNET-544, **[candidata]**/aberto); backup ZIP é a rede de segurança (ADR 0004 já exigiu export antes de reinstalar).
- **Chave por jogo no Keystore:** reinstalação apaga (§0 de 02).
- **Teclado customizado:** acentos, IME, TalkBack sem validação em aparelho.
- **.NET no Android:** Roslyn no aparelho; AOT depende de trimming que pode quebrar APIs usadas por jogos compilados em runtime (ROADMAP LUNET-535).
- **Tamanho de projeto em ZIP:** 256 MiB / 10.000 entradas (limite explicado, `ProjectZipImporter`).

## 4. Operação
- **Observabilidade do produto:** logs exportáveis (`LogExport`), Console/Problemas/Profiler **como ferramentas do criador**; **não** há requisito de painel de logs de desenvolvimento no Hub (ADD-0038). Telemetria obrigatória é proibida (SPEC §2).
- **CI e releases [main]:** `lunet2d-ci.yml` (testes Debug/Release, capturas headless, `random-windows`), `lunet2d-ui-screens.yml`, `lunet2d-game-apk-smoke.yml`, `lunet2d-release.yml` (APK arm64, `apksigner`/`zipalign`/`aapt`). Release por app (ADD-0034), versão em `apps/lunet2d/VERSION`; **estágio é do proprietário**.
- **Operação da loja (futura, infraestrutura Eco):** moderação, retirada, resposta a abuso/DMCA, rotação de chaves, backup do catálogo, restore. SLO/quotas/capacidade ainda dependem de provas T2/T3 (18). Qnax é o primeiro ambiente pretendido, **não** dependência conceitual; nada de instalar na Qnax por este dossiê.
- **Suporte ao criador:** avisos de perda de chave, de licença, de espaço, de build falho com diagnóstico acionável.

## 5. Limites desta auditoria
Nenhuma medição, teste, execução em aparelho ou CI foi realizada nesta missão; todos os números acima são do ROADMAP/insumo ou leitura estática. Reproduzir antes do G2 ([11](11-Testes-e-evidencias.md) §3).
