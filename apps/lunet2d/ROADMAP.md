## LUNET-530 · Casca única em Avalonia (ADD-0036 / DEC-0068 / ADR 0013, 25/11/2026)

Ordem do proprietário: "assume o desenvolvimento em avalonia". Plano e ondas: [`docs/plans/lunet-casca-avalonia-2026-11-25.md`](docs/plans/lunet-casca-avalonia-2026-11-25.md). Trabalho novo de interface só em `src/Lunet.Client`; a casca de Views Android recebe apenas correções de dados/distribuição. Explorar, novos cursos, mapas mentais e novas APIs isoladas ficam congelados até o portão da Onda 2.

- [ ] **LUNET-530 · Casca `Lunet.Client` — fatia 1 (feito, sem validação em aparelho):** Home de jogos, Workspace com abas Código · Jogo · Arte · Mapa · Som · Notas, Console/Problemas como folha inferior (celular) ou coluna (≥ 840 dp), jogo embutido com pausar/passo/velocidade, Back/Esc, gravação verificada, tokens AA da família Numa com acento violeta. Desktop usa a casca; `Lunet --screens` gera capturas no CI. Testes: `LunetClientTests`. (Na fatia 1 o editor era um `TextBox` provisório; hoje é o AvaloniaEdit do LUNET-537 D1, e os Studios estão na casca.)
- [ ] **LUNET-531 · Um só Lunet com a casca Avalonia (feito, sem validação em aparelho):** ordem do proprietário de 25/11 ("esquece esse lance de Lunet Novo, Lunet é Lunet"). O app `io.lunet.studio` abre pela casca (`ShellActivity`, `AvaloniaActivity` com Avalonia iniciado sob demanda) e atualiza por cima do instalado, com a mesma chave e os mesmos jogos (`Arquivos/Projects` ou a cópia compartilhada do `settings.json`). Os recursos ainda não migrados abrem as telas atuais por rota (`MainActivity.Route`): Jogar, Studios, Aprender, Biblioteca, Explorar, Ajustes, IA, Recursos, Notas, Git, Gerar APK e Editor completo. Voltar salva e retorna à casca, que relê o que mudou. O CI instala no emulador Android 13, mede a partida e roda um jogo na casca. Falta: migrar cada recurso para a casca (LUNET-536) e as provas no aparelho.
- [ ] **LUNET-534 · Teclado próprio da IDE — Teclas · Atalhos · Métodos (feito, sem validação em aparelho):** ordem do proprietário no PR #1040. Estudo: [`docs/research/teclado-nativo-ide-2026-11-25.md`](docs/research/teclado-nativo-ide-2026-11-25.md). `LunetKeyboard` substitui o teclado do sistema no editor de código (`InputMethod.IsInputMethodEnabled = false`); `KeyboardLayout`, `MethodCatalog` (API gerada + Roslyn do jogo, recentes e mais usados). A `CodeKeyBar` virou a aba Atalhos. Teclado físico e leitor de tela respeitados; tecla 🌐 volta ao sistema. Falta: acentos, latência e repetição no aparelho; teste com TalkBack.
- [ ] **LUNET-538 · IDE G1 — Busca no jogo (feito, sem validação em aparelho):** lupa no Explorador, Ctrl+Shift+F e "Buscar no jogo…" na paleta. Diferenciar maiúsculas, palavra inteira e regex; resultados por arquivo com o trecho destacado; tocar vai à linha. Substituir em todos pede confirmação com a contagem. Busca fora da thread de UI, cancelável e com pausa de digitação; desenha até 200 linhas por vez. Testes: `IdeSearchTests`. Plano: [`docs/plans/lunet-ide-mobile-first-2026-11-27.md`](docs/plans/lunet-ide-mobile-first-2026-11-27.md).
- [ ] **LUNET-539 · IDE G2 — Ir para arquivo (feito, sem validação em aparelho):** lupa na barra do topo (tela larga) e Ctrl+P abrem o Quick Open; no telefone, que mantém 4 botões no topo, a busca do Explorador também acha arquivos pelo nome: todos os arquivos por nome, correspondência difusa, abas abertas primeiro; tocar abre onde o arquivo pertence. Os prefixos do VS Code (`>` comandos, `@` símbolos, `:` linha, `#` símbolos do jogo, `/` buscar) trocam de modo. Testes: `IdeQuickOpenTests`.
- [ ] **LUNET-540 · IDE G3 — Abas como as do VS Code (feito, sem validação em aparelho):** toque longo ou clique direito numa aba abre a barra de ações: mover para a esquerda ou a direita, fechar outras, fechar à direita, fechar todas, mostrar no Explorador (abre as pastas e rola até o arquivo) e copiar caminho. A aba aberta sempre fica à vista. Ctrl+Tab e Ctrl+PageDown/PageUp trocam de aba; Ctrl+W fecha. A ordem é salva na sessão do jogo. A aba de prévia do VS Code ficou de fora, para não sumir com abas no telefone. Testes: `IdeTabsTests`.
- [ ] **LUNET-541 · IDE G4 — Explorador completo (feito, sem validação em aparelho):** toque longo ou clique direito num item abre as ações (como o ⋮). As ações novas são "Mover para…" (lista as pastas; no lugar de arrastar, que briga com a rolagem no telefone), "Duplicar" ("Nome cópia.cs", já pronto para renomear) e "Copiar caminho". Um filtro por nome mostra as correspondências com as pastas acima delas. As abas seguem o arquivo movido. Testes: `IdeExplorerTests`.
- [ ] **LUNET-542 · IDE G5 — Navegação (feito, sem validação em aparelho):** caminho do arquivo acima do código (breadcrumbs, com alvos de toque de 48 dp): cada pasta a mostra no Explorador, e o nome do arquivo abre a estrutura (`@`). Avançar (Alt+→ e na paleta) completa o Voltar que já existia, como num navegador. Ir para linha, estrutura e problemas clicáveis já existiam. Testes: `IdeNavigationTests`.
- [ ] **LUNET-543 · IDE G6 — Salvamento e recuperação (§11):** salvamento automático em segundo plano com releitura, recuperação do diário privado e proteção de edição externa. Abertura e digitação medidas em headless; jornada Android com reinício após gravar rascunho. Criação e leitura de arquivo em segundo plano, com abertura após salvamento verificado e preservação da aba em caso de conflito. Cenário de criação em projeto SAF existente com múltiplas abas.
- [ ] **LUNET-544 · IDE G7 — Pasta direta no Android (§2/§11):** pasta concedida pelo SAF como fonte dos arquivos. Migração verifica árvore e bytes antes de trocar, preserva a origem e detecta divergências. Git integrado requer caminho de disco.
- [ ] **LUNET-546 · Aleatoriedade e geração procedural (§7/§23):** Xoshiro256** com semente automática ou explícita, estado e fluxos por jogo, distribuições, geometria e campo Philox. [Manual](docs/manual/random-e-procedural.md) e [verificação](docs/plans/lunet-random-2026-11-28.md).
- [ ] **LUNET-545 · Chat da IDE compacto e expansível:** alternar tamanho mantendo a sessão, mostrar atividade gravada com detalhes sob demanda e renderizar respostas em Markdown. Preparação em segundo plano, compilação no jogo de origem, gravação por troca com leitura do legado, índice de símbolos por conteúdo e virtualização. Regressões headless e jornada Android 13 com histórico longo, cancelamento e troca de jogo. [Decisões de UX e fontes](docs/plans/lunet-ide-mobile-first-2026-11-27.md#7-chat-da-ide).
- [ ] **LUNET-535 · Partida a frio do Lunet:** o emulador Android 13 do CI mediu 4.674 ms (Debug, sem AOT). Meta do estudo: < 1,5 s no moto g32. Avaliar Release com AOT perfilado (o JIT continua para os jogos compilados pelo Roslyn). **Em 03/12:** a Release sem AOT mediu 3.138 ms no mesmo emulador (`lunet2d-v0.0.1-dev.1000626`). O SDK do .NET para Android 36.1 recusa `RunAOTCompilation` sem trimming (erro XA1030). Trimming pode remover APIs do .NET que os jogos compilados pelo Roslyn no aparelho usam, e a falha só apareceria ao rodar o jogo. Medido no PR #1081: Release com AOT perfilado (perfil padrão), trimmer só para liberar o AOT (`TrimMode=copy` em cada assembly, sem remover API). A jornada passou, com 2.969 ms contra 3.138 ms (−5%, uma amostra, dentro do ruído do emulador) e o APK +5,7 MB (87,7 → 93,5 MB). Não compensa, revertido. O perfil padrão cobre a partida do runtime, não a do Avalonia e da casca. Próximo passo: gravar um perfil de partida do próprio Lunet (`dotnet-trace` no aparelho ou emulador) e repetir com várias amostras.
- [ ] **LUNET-536 · Migrar todos os recursos para a casca, sem faltar nada:** inventário e ordem em [`docs/plans/inventario-migracao-casca-2026-11-25.md`](docs/plans/inventario-migracao-casca-2026-11-25.md) (M1–M7, A1–A6, P1–P8). Cada recurso migrado com estudo, testes, CI e release, até a casca não precisar mais de rotas. **Em 26/11:** todos os recursos estão na casca, menos Explorar, que está congelado (ADD-0036 §4). O jogo roda na GPU dentro da aba Jogo, e o Preview isolado está em Ajustes. Falta a conferência no aparelho e, depois do portão, apagar as telas anteriores.
  - Áudio A3/A4 e catálogo A6: [diagnóstico do relato e inventário por ferramenta](docs/audits/studios-audio-2026-11-26.md). Escopo desta entrega: falhas ao abrir, ouvir e salvar música, acesso a notas graves e reabertura de WAV global. Permanecem renderização em blocos, recursos avançados do compositor e as lacunas da Fase 5.
- [ ] **LUNET-536 · Regressão da IDE e do Preview (27/11):** abrir o Preview em tela cheia, voltar ao editor antes da Home e retirar a compilação GPU da thread da interface. Validar navegação, falhas e ciclo da superfície.

- [ ] **LUNET-536 · Crash do Preview Android após 614:** tirar a superfície EGL e a execução do jogo do processo da IDE, devolver diagnóstico e controlar o retorno ao arquivo aberto. Exercitar toque em Rodar, morte do processo e nova execução no SDK.

- [ ] **LUNET-537 · Design de produto (teclado e app inteiro):** o proprietário julgou o design amador (25/11). Estudo: [`docs/research/design-produto-2026-11-25.md`](docs/research/design-produto-2026-11-25.md). Feito (sem validação em aparelho): D1, editor de código AvaloniaEdit (cores C#, números de linha, linha atual); D2, teclado com faixa de sugestões, teclas de letra e modificadoras, balão de prévia e acentos sobre a tecla; D7, vibração por gancho. D3: barra de topo com estado do jogo e um botão de painéis (≤ 3 ações); D4: abas M3 de 64 dp com pílula 56×28; D5: Home com contagem, cartões coloridos por jogo e "editado há…", destinos em ícones. D6: superfícies tonais (fundo < barras < superfície < elevada < folhas; deck < modificadoras < letras < tecla pressionada), com texto AA em todas, fiscalizadas por `Tokens_TonalSurfacesStepUpAndKeepTextAA`. Studios revistos em LUNET-548 (PR #1077). Aprender revisto: linhas sem IDs internos (LRN-…), com seta de abrir, e "Em breve" em tom terciário. Falta só a validação no aparelho.
- [ ] **LUNET-532 · Extraction Review `Ecosystem.Ui`:** NN-022 com Numa e Lunet como consumidores; extrair só com saldo positivo.
- [x] **LUNET-533 · View de código própria sobre `PieceTable` — cancelado (02/12/2026):** o `TextBox` provisório foi substituído pelo AvaloniaEdit no D1 do LUNET-537 (`CodeSurface`, documento em rope). Não há view própria a construir; a latência por tecla foi medida em `docs/plans/lunet-ide-mobile-first-2026-11-27.md` §8.

## LUNET-512 · F8 — Explorar referências e experimentos (Issue #1034)

- [ ] Preservar 131 fichas, filtros de seleção múltipla, comparação, experimentos autorais e artigos offline; vínculo por GameId com recuperação, autoria/licença e referências arquivadas; persistência da vista. Código e testes propostos na branch F8, evidências e limites em `docs/plans/f8-validacao.md`. CI integrado, emulador e distribuição ainda por confirmar.

## LUNET-525 · F7 — Launcher de jogos (Issue #1032)

- [ ] Grade Jogar por identidade persistente, preparação offline com revisão de fontes, recursos, manifesto e toolchain; cache atômico verificado; atividade gameplay em processo separado, saves por GameId e retorno à grade; diagnóstico com opção de editar. CI, integração combinada, smoke Android e release ainda não verificados. Evidências e limitações em `docs/plans/f7-validacao.md`. Não confundir com Fase 7 Networking.

## LUNET-524 · F6 — Mapas mentais e Studios

- [ ] Confirmar mapas, Studios globais, pacotes versionados e APK oficial. [Manual e operações](docs/manual/mapas-e-studios.md).
- [ ] **LUNET-548 — Autoria integrada mobile-first (feito, sem validação em aparelho):** transações de gesto, persistência e fluxos completos de edição, reuso, preview e exportação em Android e desktop. A integração espacial acompanha LUNET-547. Os Studios estão integrados ao PR #1074 com as jornadas no emulador; o teste no aparelho continua pendente (NN-017).
- [~] **LUNET-550 — Redesign estrutural dos Studios mobile:** canvas como área principal, ferramentas contextuais e inspetor recolhível. 1º incremento: na Geometria em tela curta (<760 px) o painel aberto vira uma espiada (30% da altura), e com Faces aberto o modelo mantém ≥50% da vista em 320×640 e 412×915 (teste headless; o toque na face, extrusão e 8 faces no GLB passam nas duas medidas). 2º: o painel de todos os Studios ganha três alturas (espiada, média, grande — HIG/Material) pelo botão ou arrastando o cabeçalho, sem trocar de aba ao arrastar. 3º: o nome do Studio na barra fica numa linha só em 320 px (era \"Sprit / e\"). Pesquisa em `docs/research/studios-autoria-mobile-2026-12-04.md`; capturas em `docs/audits/studios-redesign-2026-12-04/`. Não testado no aparelho. Handoff `HO-20261204-lunet-studios-redesign`.
- [x] **LUNET-549 — Latência do Workspace:** trocar aba ou painel não desanexa mais o editor; raiz e hosts persistem e só o que muda de lugar se move (≈85% do custo medido por perfil). Sonda headless: painéis de 40–51 ms para 27–42 ms. Recursos não se reconstrói ao abrir um painel nem ao voltar sem arquivos novos (abas Arte/Mapa/Som 65–78 → 48–54 ms). Sair de um jogo sem mudanças não regrava a sessão do editor, e a Home relê só o horário do jogo aberto. O Workspace é construído no primeiro uso: construtor da casca a frio 261 → 98 ms (headless). O jogo é pré-compilado em segundo plano depois de aberto: o primeiro ▶ não paga mais a carga do Roslyn (1,06 s no desktop). Não medido no aparelho. Handoff `HO-20261204-lunet-latencia-workspace`.

## LUNET-523 · F5 — Aprender e manual offline

- [ ] Confirmar a entrega F5 no CI integrado e APK oficial. Catálogo T01, recuperação por GameId, manual editorial, exemplos executáveis e evidência em [F5](docs/learning/F5-ENTREGA.md).

## LUNET-522 · F4 — editor nativo e teclado de programação

- [ ] Validar no fluxo oficial as teclas de código, edição atômica, assinatura e busca semântica e continuidade por aba. [Escopo, roteiro e limites da evidência](docs/guides/f4-editor-keyboard.md).

## F3 · IA global e co-work no projeto (LUNET-521, LUNET-AI-002, LUNET-513/514)

- [ ] **Verificar entrega F3:** modelos por jogo, catálogo paginado, Estudo/Fazer, escopo de contexto, streaming e checkpoints recuperáveis. Evidências e compatibilidade no [guia da F3](docs/guides/f3-ai-workspace.md). A distribuição é validada pelo CI. Teste com fornecedor externo depende de credencial de teste.

## LUNET-510 · F2/1 — continuidade de Home por GameId (23/11/2026)

- [x] **F2/1 · Continuidade, integrada no PR #1025 e na release 1000586:** migrar atalhos de `launcher-preferences.json` V1 por nome para V2 por `GameId` sem alterar os jogos; resolver renomeações, IDs duplicados/corrompidos e projeto ausente; últimos oito projetos, fixação independente e limpeza após exclusão. Na Home, ações separadas Editar/Jogar/Criar, Preview iniciado no launcher retorna à Home e Back do editor restaura origem. A execução Jogar recusa ignorar autosave recuperável. Testes: `LauncherContinuityTests`, `LauncherPreferencesTests` e capturas Android 13 `home`, `home-resume`, `home-missing`.
- **Base:** `main@9200ab7cdc479367c5c60d343ed189ebef6d4bc6`, release oficial `lunet2d-v0.0.1-dev.1000585`; branch `feat/lunet-f2-home-continuity-gameid-20261123`. Estudo de implementação: [F2 Home e GameId](docs/guides/f2-home-continuity-gameid.md).
- [ ] **LUNET-510 · Verificar incremento F2:** navegação adaptativa, primeiro uso, aparência persistida e revisões verificadas em pasta SAF. Validar a interface Android, as falhas de provedor, o CI combinado e a distribuição. A ausência de validação no aparelho é registrada como limitação, conforme DEC-0065.
- **Implementação e decisões:** [Área de trabalho, aparência e pasta de projetos](docs/guides/f2-workspace.md).

> **Consolidação integral aprovada (23/11/2026):** [Plano de desenvolvimento F1–F8 com checkboxes e evidências](../../docs/architecture/plans/lunet-plano-desenvolvimento-2026-11-23.md) e [estudos completos](../../docs/architecture/audits/lunet-estudos-completos-2026-11-23.md). O **ROADMAP continua sendo a autoridade do status canônico**; caixas do plano distinguem incrementos implementados de aceite final, sem fechar fases sem CI/integração/release pertinentes.

## LUNET-511 / LUNET-513 — Recuperação F1 do plano aprovado (23/11/2026)

- [ ] **LUNET-511 / Studios independentes:** recuperar seletivamente Sprite, Música e Sound Designer globais da branch histórica do #1018, sem abrir nem criar projeto. Rascunhos locais persistentes, publicação de fonte+derivados na biblioteca versionada existente e cópias independentes para um jogo. Manter leitura de versões anteriores e importação com preflight. Testar com StudioAssetWorkspaceTests e CI da main combinada. Tile, Paleta, Partículas e Dados globais permanecem F6.
- [ ] **LUNET-513 / co-work:** compositor compacto, execução por etapas reais, chat expansível, limitação de renderização e sync, sem perder buffer, permissão nem histórico do projeto. Testar prompt rápido, cancelamento, alteração concorrente e fluxo Android. Não afirmar desempenho de provedor sem medição.
- [ ] **Publicação WAV:** gerar derivado da fonte de música final antes de oferecer publicação e impedir resultado obsoleto de sobrescrever versão recente. Confirmar em regressão/CI.

Base: main 94230eab33a3309f994639ca3487b46c695f25c5; branch feat/lunet-f1-recover-studios-cowork-20261123; estudos anexados 23/11, plano F1, PR #1018 (fonte histórica). Nenhuma caixa é marcada antes de CI e integração.

## LUNET-520-UX1 — painel Aprender no editor (22/11/2026)

- [ ] **LUNET-520-UX1** — desafio acompanha o GameId no editor; aba Aprender acessível ao lado de Console/Problemas, com missão, etapas, barra, rubrica e referências offline. Ao criar/associar/retomar pelo curso, abrir painel; salvar marcações no mesmo LearningProgressStore V2, restauração após Preview e layout salvo, escolher missão se mesmo jogo foi associado a várias; ocultar aba de jogos sem vínculo e preservar erros. TDD: WorkspaceLayoutTests + LearningTrackOneTests. Implementação no PR #1023, sem DEVICE; CI/merge/release oficial pendentes.

## LUNET-520-T01 — trilha Primeiros jogos e orientação completa (22/11/2026)

- [ ] **LUNET-520-T01** — disponibilizar cinco cursos LRN-001–005 e dez missões reais com 40 objetivos, referências offline, rubrica de Preview, desafio de transferência, orientação horizontal na arena de dois controles, criação/associação de Game.cs normal, progresso declarado por missão, migração segura V1→V2 e ajuda conceitual opt-in. Branch feat/lunet-aprender-t01-completo-20261122; verificar CI combinado, merge e release 1000584 antes de fechar. Sem DEVICE/avaliação automática. Documento: docs/learning/T01-ESTUDO-VALIDACAO.md. Os 55 cursos seguintes continuam indisponíveis.

## Nova frente: Lunet Aprender e IA na área de trabalho — LUNET-520/521 (22/11/2026)

Fonte normativa e matrizes de cursos em [docs/learning/MANIFESTO.md](docs/learning/MANIFESTO.md), [MATRIZ-CURRICULAR.md](docs/learning/MATRIZ-CURRICULAR.md), [PESQUISA.md](docs/learning/PESQUISA.md) e [IMPLEMENTACAO.md](docs/learning/IMPLEMENTACAO.md). O projeto foi autorizado para implementação incremental. **As 60 entradas do catálogo não significam 60 cursos lançados.**

- [ ] **LUNET-520 — aba Aprender, primeira entrega:** mostrar 60 cursos divididos em 12 trilhas, com LRN-001-P1 disponível e os 119 outros projetos “Disponível em breve”; criar/associar projeto real, quatro objetivos de movimento, registro local de etapa declarada, progresso, retomada e ajuda contextual via projeto. Evidências de implementação na branch docs/lunet-aprender-manifesto-matriz-20261122; **aguarda CI integrado/merge e APK**. Matriz editorial completa contém 120 projetos, todos com checkbox de implementação inicialmente aberto até integração comprovada.
- [ ] **LUNET-521 — IA global e configurações na Home:** chat textual global independente de projetos, histórico privado separado, provider/chaves/permissões só na área de trabalho, apenas seletor de modelo e chat dentro do jogo. Preservar sessões por GameId. Código e regressões propostos na mesma branch; **aguarda CI integrado/merge e APK**.
- [ ] **LUNET-520-LATER — expansão da metodologia:** concluir LRN-001-P2 e, depois, os demais cursos com avaliação e catálogo versionado. Nenhuma caixa curricular [x] por escrever o plano; API e resultados devem existir. A expansão exige tarefas próprias com teste e evidência.

# Roadmap

- [ ] **LUNET-511 / integridade de publicação (PR #962):** recusar diretórios simbólicos de ID de asset antes de enumerar revisões ou publicar; regressão xUnit adicionada, CI e DEVICE pendentes.

- [ ] **LUNET-511 — proteção adicional (feito, sem validação em aparelho):** rejeição de manifestos com colisão arquivo/diretório ancestral (case-insensitive), com regressão xUnit cobrindo importação/exportação sem escrita; CI do novo head e DEVICE pendentes.
- [ ] **LUNET-511 — staging e rollback SHA-256 (código e regressão publicados; CI/DEVICE pendentes):** comparação case-insensitive durante a cópia temporária e remoção segura em rollback; teste verifica bytes importados de manifesto minúsculo.
- [ ] **LUNET-511 — compatibilidade SHA-256 minúsculo (código e teste publicados; CI/DEVICE pendentes):** importação e ZIP tratam hashes válidos sem diferenciar caixa, alinhados à verificação; regressão xUnit adicionada no PR #962.

Fonte de verdade do que existe e do que falta. A especificação completa está em [`docs/SPEC.md`](docs/SPEC.md); as seções citadas como **§N** referem-se a ela. A rotina de trabalho está em [`docs/DEVELOPMENT.md`](docs/DEVELOPMENT.md).

## Regras deste arquivo

- Uma caixa `[x]` só vale quando **implementação, testes, documentação e integração** estão completos (§24) **e** o comportamento visível ao usuário foi validado no aparelho quando depende de Android.
- Trabalho feito mas ainda não validado em aparelho fica `[ ]` com a marca **(feito, sem validação em aparelho)**.
- Trabalho parcial fica `[ ]` com o que falta escrito ao lado. Nunca marque por aproximação (§30, §31).
- Não se avança para a fase seguinte antes do gate da fase atual **e** da auditoria da fase (ver `docs/DEVELOPMENT.md`). Exceção: itens transversais listados na seção "Transversal".
- Estado do resumo por fase: `bash tools/roadmap-status.sh`.

Legenda de estado das fases: ✅ concluída (gate + auditoria) · 🟡 em andamento · ⬜ não iniciada.

## Auditoria incremental e canal único (15/11/2026)

- [ ] **LUNET-511 — Validação adicional de manifestos (código e testes propostos; CI/DEVICE pendentes):** rejeitar `Kind` fora do enum e `CreatedUtc` ausente ao ler versões locais, preservando arquivo e projetos; regressões xUnit adicionadas na branch #962.
  - Incremento PR #962: prévia de conflitos inclui arquivo ocupando pasta ancestral; teste de regressão registrado, CI/DEVICE ainda pendentes.

- [ ] **LUNET-509 — Eliminar espelho e registrar a auditoria atual (implementação documental proposta; CI/integrador pendentes):** DEC-0064/ADD-0035 determinam apenas Ecosystem para código, CI e releases. O próximo agente deve ler `../../docs/architecture/audits/lunet-estado-atual-2026-11-15.md`, verificar a main e priorizar E2E no Android, segurança de edições da IA, fluxo completo dos Studios, desempenho e multiplayer real; não fechar gates sem DEVICE. Não mexer na maturidade alfa/beta/dev/estável por iniciativa própria.

- [ ] **LUNET-512 / ampliação de conteúdo (PR em revisão, sem DEVICE):** 131 referências de jogos curadas embutidas e pesquisáveis com 119 fichas novas e mais mecânicas; cada ficha traz observação específica de estudo e link opcional de pesquisa de gameplay (nunca vídeo no APK). Explorar limita renderização inicial a 18 cartões e permite carregar mais. Testes em `InspirationCatalogPopulationTests.cs`; validar CI, integridade de notas/favoritos e fluidez em Android 13 antes de concluir.

## Nova direção de UX e criação independente — solicitação do proprietário em 15/11/2026

Estudo e critérios propostos em `../../docs/architecture/audits/lunet-home-studios-explorar-2026-11-15.md`. Nenhuma função abaixo foi implementada nem validada no aparelho: devem ser realizadas por incrementos com TDD, prints do Android e gates do produto.

- [ ] **LUNET-510 — Home como área de trabalho (incremento funcional em PR; CI/DEVICE pendentes):** abrir sem projeto, projetos recentes/fixados, novo projeto completo, navegação mobile-first para Studios, Explorar, Biblioteca, documentação e configurações globais (temas, fonte, IA, preferências). Back, acessibilidade, persistência e continuidade de IA/editor. Sem menu sobrecarregado. Incremento LUNET-510: Home sem projeto com Início/Projetos/Studios/Explorar, fixados e último jogo persistidos fora dos projetos, busca local, documentação offline e acesso a configurações; Studios ainda exigem escolher projeto (a biblioteca global pertence a LUNET-511). Testes LauncherPreferencesTests, guia docs/guides/home-workspace.md; faltam validação Android física e preferências globais avançadas.
- [ ] **LUNET-511 — Studios autônomos e biblioteca de assets multi-projeto (biblioteca versionada em desenvolvimento, CI/DEVICE pendentes):** Studio abre sem `_project`, salva na Library local versionada; dentro do jogo é o mesmo Studio com contexto do projeto. Importação segura por cópia da fonte e derivados para um ou vários projetos, licença/proveniência, conflitos explícitos e export ZIP/APK intactos. Não criar dependência global silenciosa entre jogos. Verificação de integridade SHA-256 por versão acessível na UI (PR #962; teste xUnit incluído, CI/DEVICE pendentes). Busca offline por título, tipo, autor, licença, atribuição e tags combinadas com interface Android e regressão xUnit (CI/DEVICE pendentes). Código inicial em ReusableAssetLibrary e MainActivity.AssetLibrary: publicar versões imutáveis de assets com origem/licença/hashes, importar cópias verificadas sem sobrescrever arquivos e manter versões anteriores; testes ReusableAssetLibraryTests, incluindo rejeição de metadados nulos e SHA-256 não hexadecimal sem tocar no destino (CI/DEVICE a validar). Entrada para a Biblioteca pela Home e Studios implementada; edição Studio sem projeto, ZIP da biblioteca disponível no núcleo e via SAF Android, com verificação SHA-256 dos bytes efetivamente compactados e teste do conteúdo exportado; edição Studio independente, integração completa e DEVICE ainda pendentes; não declarar LUNET-511 completo.
  - Importação: preflight também recusa arquivo ancestral no destino, alinhando execução à prévia de conflitos; regressão xUnit adicionada (CI/DEVICE pendentes).
  - Prévia de conflitos de importação: a UI lista caminhos já ocupados antes de pedir confirmação; o núcleo repete a verificação no momento da cópia para evitar sobrescritas concorrentes. Teste xUnit adicionado; CI/DEVICE pendentes.
  - Exportação ZIP via SAF: tratar seletor ausente/bloqueado sem crash e limpar estado pendente (commit 39cb0a8; validação DEVICE Android 13 pendente).
  - Busca offline agora ignora diferenças de caixa, acentos e Unicode decomposto em título, autor, licença, atribuição e tags (teste xUnit adicionado; CI/DEVICE pendentes).
- [ ] **LUNET-512 — Explorar gêneros, mecânicas e jogos de referência offline (primeira entrega funcional, CI/DEVICE pendentes):** catálogo curado local, busca por título, gênero, mecânica, perspectiva, estética e outros filtros combináveis; fichas educativas, favoritos e notas, vínculos opcionais a projetos. IA/online opcionais, sem misturar com o futuro catálogo de jogos publicados no Lunet e sem embutir screenshots não licenciadas. Implementação proposta: catálogo curado e pessoal em `InspirationLibrary`, busca por múltiplos filtros/acentos, favoritos, notas e associação a projeto, CRUD e tela Android acessível do launcher (`MainActivity.Inspiration.cs`), com testes `InspirationLibraryTests` e guia `docs/guides/inspiracao.md`. Integrações externas/mídia licenciada seguem fora desta entrega; não fechar gate até DEVICE.
  - Regressão de integridade (16/11): referências curadas retiradas de versões futuras não podem invalidar o JSON do usuário nem perder notas/favoritos após salvar. Implementação e teste no PR de preservação; CI e DEVICE ainda necessários, sem fechar o gate.

- [ ] **LUNET-511 — Tags no formulário Android (código/teste propostos; CI/DEVICE pendentes):** publicação permite informar tags separadas por vírgula, persistidas por versão e pesquisáveis offline. Regressão cobre reinício e busca por múltiplos termos; Studios sem projeto seguem pendentes.

## Proteção da integridade dos projetos (15/11/2026)

- [ ] **LUNET-513 — Desfazer IA sem destruir edições posteriores (código proposto, CI/DEVICE pendentes):** registrar hash dos bytes após cada escrita bem-sucedida (incluindo sprites), persistir no checkpoint, fazer preflight de **todos** os caminhos antes de desfazer e bloquear a operação inteira quando algum arquivo foi editado depois ou veio de checkpoint legado sem estado final confiável. Não fazer merge automático de mudanças conflitantes; avisar a pessoa sem perder arquivos. Regressões de edição manual, arquivos criados e reinício em `LunetAiCoworkTests`; completar validação Android 13, conflitos com edição concorrente e recuperação dirigida na UI.

## Prioridade de execução — ordem do proprietário em 25/10/2026

O proprietário solicitou explicitamente framework, editores, UI e build APK utilizáveis,
aceitando limitações pré-beta e rejeitando refinamento repetido de recursos já funcionais.
O escopo das fases permanece integral; a execução deixa de ser uma fila serial entre
F4, F5 e F9. Esta ordem é a exceção explícita prevista em DEVELOPMENT §1.4.
Priorizar o fluxo **criar projeto → produzir assets → animar → executar → gerar APK**.
Pendências de validação continuam abertas, mas não impedem ferramentas independentes.
A conexão UI do Tile Studio pertence à entrega F5; não bloqueia seu próprio início.
Não ampliar instrumentação de áudio enquanto esses fluxos estiverem ausentes.

### Ordem do proprietário em 14/11/2026 — IA como colega de trabalho e redesenho da experiência

- [ ] **LUNET-508 — Seletor de fotos dentro dos jogos (implementado, testes verdes, DEVICE pendente):** solicitação de 14/11/2026 para o FotoPuzzle com imagens escolhidas durante a partida (PR #944; o ID LUNET-502 usado no início do PR já pertencia ao servidor dedicado). Contrato portátil `IGameImagePicker`/`PickedGameImage` em `Lunet.Content`; Android pelo seletor de documentos (SAF), sem permissão de armazenamento nem URI exposta ao jogo; redução para no máximo 1024 px por lado fora das threads de UI e GL; orientação EXIF aplicada (`ImageOrientation`, fotos da câmera chegam em pé). Preview rápido e APK standalone registram o serviço; Preview isolado e `lunet-server` não. Guia `docs/guides/fotos-no-jogo.md` (exemplo compilado por teste); testes `GameImagePickerTests`. Projeto FotoPuzzle entregue à parte como ZIP. DEVICE: guia §Validação (moto g32, Android 13).


Diagnóstico: `docs/architecture/audits/lunet-diagnostico-geral-2026-11-14.md` (nível do Ecosystem). O proprietário deu autorização total para desenvolver até uma release funcional. A camada visual é refeita sobre os módulos existentes; Framework, Compiler, serviços do Editor e Build ficam preservados.

- [ ] **LUNET-501 — Multiplayer realtime:** ver Fase 7 (mesmo item, aqui por ser prioridade do proprietário).
- [ ] **LUNET-500 — Audio Studio compõe músicas e desenha efeitos complexos (implementado, testes verdes, DEVICE pendente):** pedido do proprietário de 14/11/2026 ("o estúdio de áudio podia permitir criar músicas e sons mais complexos"). **Music Studio:** músicas com até 16 faixas, padrões e arranjo, grade de passos por escala (ou pistas de bateria), notas com duração, instrumentos sintetizados (osciladores com polyBLEP, FM, segundo oscilador desafinado, ADSR, filtro ressonante com envelope, vibrato, deslize) com 12 predefinições incluindo bateria sintetizada, mixer (volume, pan, eco, reverb, mudo, solo), swing, tom e escala (11 escalas), geradores de melodia, acordes, arpejo, baixo e batidas a partir de sequências de acordes, transposição por grau, exportação WAV estéreo com loop sem emenda. **Efeitos:** desenho paramétrico (deslize, salto de tom, vibrato, duty, punch, filtros, repetição, bit crush) com 9 categorias geradoras e variações. Fontes editáveis `*.song.json`/`*.sfx.json` ao lado do WAV em `Content/Audio/`; a IA conhece os formatos. Núcleo puro C# em `Lunet.Studio.Music` (`MusicStudioTests`). DEVICE: `docs/guides/estudio-de-musica.md`.
- [ ] **LUNET-499 — Paleta de cores do jogo (implementado, testes verdes, DEVICE pendente):** pedido do proprietário de 14/11/2026 ("ferramenta de paletas de cores para manter a consistência visual do jogo"). `ProjectPalette` (Lunet.Studio, sem API de plataforma) com um arquivo canônico por projeto, `Assets/palette.json`; Palette Studio no Android (Studio → Paleta de cores); Sprite Studio usa a paleta do projeto; a IA trata o arquivo como paleta oficial (`lunet.project.style`) e usa `GamePalette.<Nome>` quando exportado. Testes `ProjectPaletteTests`. DEVICE: `docs/guides/paleta-de-cores.md`.
- [ ] **LUNET-507 — IA que edita trechos, sempre pode ser desfeita e lê o código (implementado, testes verdes, DEVICE pendente):** pedido do proprietário de 14/11/2026 ("cancelei, o trabalho não foi desfeito e não tem como recuperar"; "ela apagou o meu documento inteiro"; "não está lendo o código"). Causas encontradas: o cartão *Desfazer tudo* nunca era desenhado na conversa e o checkpoint só existia em memória; `lunet.files.write` aceitava regravar um arquivo inteiro com o trecho lido por `excerpt` (que devolve o hash do arquivo todo) ou com "// ... resto do código"; `replace` exigia espaços idênticos e empurrava a IA para o `write`; o pedido levava só o nome do arquivo aberto e o prompt desestimulava leituras; o editor gravava por cima de mudanças feitas em disco. Correções: (1) checkpoint persistido em disco a cada arquivo, ligado à resposta (`LunetAiTurn.RunId`), com cartão de mudanças e *Desfazer tudo* (com confirmação) em toda resposta — inclusive cancelada, com falha, interrompida ou depois de reiniciar o app; (2) `LunetAiWriteGuard` recusa regravações que apagam a maior parte do arquivo, esvaziam o arquivo ou contêm marcadores de código omitido; (3) `replace` tolerante a recuo/CRLF/prefixos de linha, com mensagens de linha para ambiguidade e erro; leituras numeradas; trechos até 400 linhas; (4) o pedido leva o conteúdo real do arquivo aberto (numerado, com sha256) e o prompt exige ler antes de falar do código e editar só trechos; (5) `EditorSession` detecta mudança em disco: recarrega sem perder nada quando não há edição local e pergunta qual versão manter quando há. Testes `LunetAiEditSafetyTests`. DEVICE: `docs/guides/ia-lunet.md` §Edições seguras.
- [ ] **LUNET-498 — IA que entende o pedido, é rápida e organiza o código (implementado, testes verdes, DEVICE pendente):** pedido do proprietário de 14/11/2026 ("pedi só para explicar e ela saiu fazendo"; "demora muito"; "tudo em um único arquivo"; "pesquisar código de referência como o editor de notas"; "configuração da IA ruim"). (1) **Ensinar × Fazer:** modos Auto/Ensinar/Fazer no chat (`LunetAiIntent`); no Auto, perguntas ("como faço…?", "me explica", "o que é…") recebem diagnóstico contextual e ajuda progressiva, com código quando solicitado, **sem ferramentas de escrita**; pedidos ("crie…", "faz pra mim") são implementados. (2) **Rapidez:** cada pedido já leva o mapa do projeto (pastas, mídia, classes, campos, propriedades e métodos com linhas, por Roslyn só de sintaxe — `LunetAiProjectMap`) e a referência rápida da API (`LunetAiQuickReference`, fonte única também do painel da IDE), evitando rodadas de listar/ler/pesquisar; instrução de pedir ferramentas em paralelo e compilar uma vez; modo Ensinar limitado a 12 passos. (3) **Arquitetura:** recomendações de um tipo por arquivo e pastas por responsabilidade (Scenes/Entities/Components/Systems/UI/Data/Util), reaproveitar classes existentes; `lunet.code.outline`; a compilação da IA devolve avisos de arquivo grande ou com várias classes (`LunetAiArchitecture`). (4) **Pesquisa na internet:** `lunet.web.search`/`lunet.web.fetch` locais ao Lunet (busca sem chave, só endereços públicos, DNS verificado, limites de tamanho/tempo, bloqueio de segredos e de cópia do código do projeto). (5) **Configuração:** chave por provedor, lista real de modelos do provedor (`/models`), *Testar conexão*, pesquisa na internet ligável e modo inicial do chat. Testes `LunetAiIntentTests`. DEVICE: `docs/guides/ia-lunet.md` §Ensinar e fazer.
- [ ] **LUNET-497 — Histórico e execução persistente da IA (implementado, CI verde, DEVICE pendente):** pedido do proprietário de 14/11/2026, PR #932. Chat conserva mensagens desde o envio, reabre tarefa em execução e permite navegar, minimizar e bloquear tela com serviço Android foreground; a IA verifica PNGs e corrige o caminho Content.LoadTexture do gerador. Compatibilidade para projetos antigos com prefixo Content/. Testes Android CI concluídos; falta validação em moto g32 e execução do jogo original do proprietário. Force-stop interrompe a tarefa, mas não apaga o histórico.
- [ ] **LUNET-491 — Studios com seleção de pixels, prévias de áudio e de assets, ícones vetoriais (feito, sem validação em aparelho):** pedido do proprietário em 14/11/2026. (1) **Sprite Studio:** seleção por retângulo, laço e varinha (tolerância ajustável) com contorno; mover, redimensionar (cantos proporcionais, bordas esticando, em pixels inteiros), girar (livre com encaixe em 15° e 90° exato), espelhar, duplicar/carimbar e apagar; camada flutuante que só grava ao aplicar, com desfazer/cancelar (`SpriteSelection`, `SpriteFloating`; 17 testes). (2) **Áudio:** `AudioPreviewView` com onda, cursor de reprodução, toque na onda para ouvir dali, tempo, repetir e ajuste ao vivo; também na criação de efeitos e no Audio Studio (ouve-se o que será salvo). (3) **Assets:** painel com prévia real — sprite animado sobre fundo xadrez, imagem nítida, onda com reprodução, fonte, dados — e prévia ao tocar arquivos no Explorer. (4) **Ícones:** catálogo vetorial de 70+ ícones de contorno (`LunetIcons`/`VectorIcon`, independentes de plataforma) substitui os caracteres Unicode em barras, navegação, Studios, Explorer, chat e Preview; dica ao segurar; ícone de tipo de arquivo. Roteiro DEVICE: `docs/guides/validacao-studios-icones.md`. Não substitui validação visual no aparelho (NN-017).
- [ ] **LUNET-492 — Expansão multiplataforma, Fase A: fundação (estudo e fiscalização feitos; contratos pendentes; ver ADR 0012 Proposto e DEC-0062):** estudo `docs/architecture/multiplataforma-viabilidade-2026-11-14.md` confrontando a avaliação do proprietário com o código; `PlatformPortabilityTests` comprova que as 10 bibliotecas portáteis são `net10.0` sem APIs de plataforma e que só `Lunet.Android` tem TFM de plataforma. **Falta:** revisar contratos de plataforma (entrada, armazenamento, segredos, build, área de transferência, ciclo de vida) **somente quando o segundo host os exigir** (NN-022). Nenhum host novo foi criado.
- [ ] **LUNET-482 — Spike da casca compartilhada (Avalonia), desktop primeiro (autorizado: DEC-0062 alternativa A, 14/11/2026):** **Executado em 14/11/2026:** `SoftwareGraphicsBackend` (rasterizador CPU com semântica GL), `Lunet.Host.WorkspaceSession`, `src/Lunet.Desktop` (Avalonia 12.1.3) que abre, edita, compila e roda jogos com prévia, e modo `--measure` com números reproduzíveis; relatório `docs/architecture/spike-avalonia-desktop-2026-11-14.md`. Falta medir num desktop com tela real e comparar com o Android no mesmo aparelho. relatório mensurável (partida, rolagem, latência de toque, Preview GL embutido) contra o Android nativo; sem migração de UI.
- [ ] **LUNET-493 — Fase B: host Desktop (Windows/Linux/macOS)** — criar, editar, compilar, executar e exportar um jogo completo. Depende de DEC-0062 e do spike.
- [ ] **LUNET-494 — Fase C: host Navegador (WebAssembly, WebGL 2)** — desenvolver e executar um projeto pelo navegador; compilação compatível a validar.
- [ ] **LUNET-495 — Fase D: host iOS (Metal, build remoto com AOT)** — um jogo real em iPhone/iPad; não promete C# dinâmico local antes de o spike resolver a restrição.
- [ ] **LUNET-496 — Fase E: unificação** — mesmos contratos e formatos de projeto em todos os hosts.
- [ ] **LUNET-481 — IA configurada uma vez e que verifica o que faz (feito, sem validação em aparelho):** presets de provedores (OpenRouter, Anthropic, OpenAI, Gemini, DeepSeek, Groq, compatível); preferências persistidas e chave cifrada no Android Keystore (SPEC §16); contexto automático (arquivo, cursor, seleção, erros, console); ferramenta `lunet.build.compile` e verificação que só aceita a tarefa quando o projeto compila; checkpoint com diff e reverter. Testes `LunetAiCoworkTests`.
- [ ] **LUNET-484 — IA no fluxo do editor (feito, sem validação em aparelho):** ✦ IA na barra superior e "Pedir à IA" na seleção de texto; painel não modal (folha inferior no celular, painel lateral ≥ 840dp); atalhos de pedido; transcrição com código copiável/inserível; cartão de mudanças (compilado/não verificado, +/− por arquivo, diff, Manter/Desfazer tudo).
- [ ] **LUNET-483 — Workbench redesenhado (feito, sem validação em aparelho):** tokens visuais únicos (`LunetUi`), uma barra superior, barra de teclas de código acima do teclado sem roubar foco, navegação inferior Código/Arquivos/Studio/Erros/Console oculta ao digitar, palette que busca ações e arquivos, capturas reais por emulador em `lunet2d-ui-screens`.
- [ ] **LUNET-485 — Notas e esboços no projeto (feito, sem validação em aparelho):** `Notes/` com Markdown (autosave, leitura formatada, IA a partir da nota) e esboços à mão livre em PNG; `ProjectNotes` testado; notas nunca compiladas.
- [ ] **LUNET-490 — Chat de IA no nível do mercado (feito, sem validação em aparelho):** pedido do proprietário ("estuda primeiro, implementa depois; inspire-se no topo do mercado"). Estudo: Claude/ChatGPT mobile (conversa em tela própria, resposta em largura total, composer agrupado com +), agentes de código (linha do tempo visível do que o agente faz, exploração agrupada e expansível, parar a qualquer momento), guias de UX de chat (ações por mensagem, Markdown, blocos de código). Entregue: conversa em tela cheia no celular e painel lateral em telas largas; respostas como documento com Markdown (`ChatMarkdown`: títulos, listas, citações, tabelas, links para arquivos e documentação) e cartões de código com realce C#, Copiar e Inserir; linha do tempo ao vivo de passos (`LunetAiStep`: leu, buscou, estudou docs, olhou imagem, desenhou, editou, compilou) que vira "Explorou N itens · editou M arquivos" expansível; ações Copiar/Refazer/Editar; pílulas de contexto removíveis; estado vazio com sugestões do projeto; erros com "Tentar de novo". Sem streaming de texto (o runtime não oferece): o progresso real aparece pela linha do tempo. Testes `LunetAiChatTests`.
- [ ] **LUNET-488 — IA especialista no Lunet e coerente com o projeto (feito, sem validação em aparelho):** ordem do proprietário de 14/11/2026. `lunet.docs.search`/`lunet.docs.read` sobre a API do Framework (134 tipos), os 46 guias offline e `lunet:capacidades` (o que existe e o que ainda não existe, para nunca prometer recurso inexistente); `lunet.project.style` (paleta, tamanho predominante, sprites, classes, APIs usadas, orientação, notas de estilo); prompt com regras de coerência artística e contextual; `lunet.assets.sprite` avisa cores fora da paleta e tamanho fora do padrão. Testes `LunetAiExpertiseTests`.
- [ ] **LUNET-489 — IA com imagens e arquivos; importação em Notas (feito, sem validação em aparelho):** 📎 anexa imagens/arquivos (do aparelho ou das Notas) à conversa; `lunet.image.inspect` converte qualquer imagem (desenho à mão, foto, PNG) em grade de pixels com fundo removido e legenda, opcionalmente na paleta do projeto, para a IA redesenhar como sprite; Notas ganham importação (⇩, até 64 MB por arquivo), visualizador de imagem com "✦ Virar sprite". Limite declarado: o runtime compartilhado só envia texto ao modelo; visão nativa exige mudança no contrato do runtime (outro Product). Testes `LunetAiExpertiseTests` e `ProjectNotesTests`.
- [ ] **LUNET-487 — IA que cria arte (feito, sem validação em aparelho):** ferramenta `lunet.assets.sprite` gera pixel art a partir de linhas de caracteres + paleta, gravando a fonte `.sprite.json` (editável no Sprite Studio) e a spritesheet PNG (`PngWriter` em C# puro, lida pelo decodificador do Framework); checkpoint byte a byte para texto e binário, restrito à pasta do projeto. Testes `LunetAiAssetsTests`.
- [ ] **LUNET-486 — Sprite Studio com gestos e canvas profissional (feito, sem validação em aparelho):** canvas por bitmap (um desenho escalado por quadro), pinça/pan, toque com 2 dedos desfaz e com 3 refaz, segundo dedo cancela o traço, barra única de ferramentas, pincel 1–5px, seletor HSV/hex com opacidade, paleta com recentes e cores do sprite, timeline com miniaturas e menu de frame (duplicar/mover/excluir), undo binário por frame (≥100 passos no maior sprite, 32 MB), gravação com debounce. Camadas ainda ausentes.

- [ ] **LUNET-470 — Workbench mobile-first, ergonomia e nova navegação (§§9–13; implementação proposta, CI/DEVICE pendentes):** pesquisa de código externo, UX profissional, Material/Android e relatos comunitários confrontada com a Activity real em `docs/research/mobile-workbench-ux-2026-11-01.md`. Implementado em branch: launcher de projetos com hierarquia visual, editor em foco por padrão, dock de Problemas/Console sob demanda, barra inferior Código/Arquivos/Erros/Console/Ações, palette filtrável por texto sem distinção de acentos, drawer com scrim, Back contextual, controles ≥48dp e toolbar que não captura foco IME. TDD de transições/layout e comandos. **Não fechar** sem CI de testes xUnit/Android APK, screenshots em aparelho, teste teclado↔desfazer/refazer, TalkBack/acessibilidade, retrato/paisagem e regressão de Run/Stop, Studio e layouts persistidos. **Pendências deliberadas:** rail/tablet responsivo, ergonomia detalhada dos Studios e pesquisa DEVICE real, a serem consolidadas por itens independentes. Não alterar Framework/outros produtos nem confundir UI implementada com release pronta.

- [ ] **LUNET-451 — Projetos de referência para regressão (Issue #842, implementação em revisão):** amostras versionadas portrait, landscape e full-stack em `samples/regression/`; teste xUnit compila e executa pelo Framework/Preview headless, verifica arte/áudio/tilemap/física/UI/save e round-trip ZIP. Acompanhamento por PR/CI; validação física e APKs instalados pendentes. Não marcar conclusão sem evidência.

- [ ] **LUNET-450 — Testes de jornada ponta a ponta (Issue #834, automação em verificação):** projeto real → edição C# + Sprite/Tile/Audio → Preview headless → exportação ZIP → compilação do projeto editado → APK offline → assinatura/alinhamento/instalação → abertura em emulador Android 13 e confirmação do log do jogo. Suíte `ProjectJourneyTests`, `offline-apk-check`, CI e evidências em `docs/guides/end-to-end-journey.md`. A validação da interface, do fluxo de exportação **no celular** e de DEVICE físico permanece pendente; não fechar F4/F5/F9.

- [~] **LUNET-440 — Sprite e animação utilizáveis (Issue #775):** tela Android com desenho, frames, playback, persistência fonte e exportação de spritesheet. Primeiro incremento; não equivale aos Studios completos.
- [~] **LUNET-442 — Sprite Studio ferramentas de desenho (Issue #779):** linha, retângulo, preenchimento, espelhamento vertical, cor ARGB, grade e zoom/pan por toque; CI .NET/Android aprovado, DEVICE pendente. Sem declarar layers, seleção e estados concluídos.
- [ ] **LUNET-443 — Sprite/assets disponíveis no código (Issue #783, feito, sem validação em aparelho):** Preview rápido e isolado devem aceitar `Content.LoadTexture("Assets/arquivo.png")`; salvar a animação no Sprite Studio deve persistir o `.sprite.json` (frames/FPS) e atualizar automaticamente a spritesheet `.png` em `Assets/`, preservando ordem, transparência e uso do SpriteAnimator, mantendo `Content/` prioritário e sem migrar arquivos. Testes portáteis e CI obrigatórios; DEVICE pendente.
- [ ] **LUNET-444 — Tilemap 100% criado dentro do Lunet (Issue #785, feito, sem validação em aparelho):** criar tilemap sem PNG importado, gerar atlas editável `.sprite.json` + `.png` em `Content/Textures`, abrir edição de pixels via Tile Studio, recarregar textura, preservar contrato TileMap JSON v1. CI/DEVICE pendentes.
- [ ] **LUNET-445 — F9 prova técnica APK do jogo (Issue #787, prévia CI):** template Android sem IDE com Game.dll e Content/Assets empacotados, compilador GameCode parametrizado por `GameSourceRoot` para jogos reais; compilação ARM64, checagem de assinatura, ID distinto e artifact no workflow `lunet2d-game-apk-smoke`. Agora inclui UI Arquivo → Gerar APK, snapshot ZIP privado no GitHub, build Actions, download de artifact e exportação/instalação SAF. CI e DEVICE do fluxo completo pendentes; offline, assinatura persistente e AAB ainda faltam.
- [ ] APK do **jogo** (fluxo completo F9 ainda aberto): template standalone e fallback cloud via LUNET-445/#787, **packager local offline integrado pelo PR #804**, correção de assinatura #814, alinhamento #817 e identidades/orientação #824. O usuário já conseguiu abrir dois jogos na versão anterior; falta validar no Android físico que os APKs da release #1000428 coexistem sem desinstalação, com orientação correta, saves e atualização. Não confundir packager local com Android SDK integral.
- [~] **LUNET-441 — Primeiro Tile Studio (Issue #777):** editor Android por toque, tileset PNG, camadas, colisão, desfazer/refazer e JSON v1 conectado ao runtime; CI/DEVICE pendentes. Autotiling, propriedades, brushes avançados e zoom continuam F5.
- [x] **LUNET-446 — Painel Assets (integrado PR #795, DEVICE aprovado na Issue #800):** workspace com acesso Assets, catálogo de `Content/` e `Assets/`, busca/filtros, preview de PNG/tileset, reprodução WAV/OGG/MP3 via MediaPlayer, código de uso copiável e atalhos Sprite/Tile Studios/JSON. Não cria segundo índice persistente nem modifica binários. Testes de catálogo, CI e validação DEVICE registrados em `HO-20261026-lunet-assets-panel`; isso não encerra F5.\n- [x] **LUNET-447 — Primeiro Audio Studio WAV PCM (PR #801 integrado; DEVICE aprovado na Issue #806):** editor nativo de waveform, recorte, volume, marcadores SMPL de loop, pré-escuta, cópia WAV em Content/Audio sem substituir o original, importação SAF e criação interna de efeitos sonoros. Edição inicial limitada a PCM WAV 8/16 bits mono/estéreo; MP3/OGG seguem reprodução apenas; sem DAW, filtros avançados ou edição multitrack. Evidências em `HO-20261026-lunet-audio-studio`; não conclui o Audio Studio integral de F5.
- [ ] Em seguida: Assets/Tile/Audio/UI Studios e demais editores de F5, com melhoria contínua da navegação. Física, áudio, A* e todo o restante do roadmap permanecem requisitos.

- [ ] **LUNET-AI-001 — IA especializada no IDE com núcleo único (PR #880, feito, CI/DEVICE pendentes):** painel Android para conversa por projeto; provider OpenAI-compatible; ferramentas `lunet.files.list/read/write` com grants por Context, SHA-256 para impedir sobreposição de edição concorrente, escopo de arquivos do projeto e histórico local privado. O código canônico das políticas do agente permanece centralizado, com projeção verificável em `platform/agent-runtime/projection.py` para builds do Lunet autocontidos (NN-002/NN-023). Sem dependência do Framework nem do Runtime de jogos. Testes unitários, CI Android, provider real e DEVICE precisam de evidências; a evolução para produção de sprite, áudio, tilemap, agentes múltiplos, verificação de build e UI de diff requer itens próprios. Guia: `docs/guides/ia-lunet.md`.

- [ ] **Projeto inicial e launcher — ajuste solicitado (implementado, CI/DEVICE pendentes):** `Game.cs` possui estrutura pronta de `Initialize`/`LoadContent`/`Update`/`Draw`/`UnloadContent` e `SpriteBatch` sem bolinha ou lógica de demo. Launcher oferece apenas Novo jogo configurável (nome, orientação, resolução virtual, updates/s, Fit/Fill, versão e ID Android opcional), além de abrir/importar projetos existentes. Parâmetros aplicados ao manifesto e à configuração inicial do runtime. Templates de regressão continuam internos, não no launcher. Validar UI em retrato/paisagem e confirmar configuração e Run/Preview no aparelho.

## Estado atual

| Fase | Estado |
| --- | --- |
| 0 Foundation | ✅ concluída (auditoria em `docs/audits/fase-0.md`) |
| 1 Vertical Slice | ✅ concluída (auditoria em `docs/audits/fase-1.md`) |
| 2 Framework Core | ✅ concluída e aprovada (auditoria em `docs/audits/fase-2.md`) |
| 3 IDE | ✅ concluída e aprovada (LUNET-303 / Issue #204; auditoria em `docs/audits/fase-3.md`) |
| 4 Framework Advanced | 🟡 em andamento |
| 5 Lunet Studio | 🟡 em andamento por ordem explícita do proprietário |
| 6–15 | ⬜ |

---

## Fase 0 — Foundation (§28)

Gate: GitHub Actions gera APK instalável. **Atingido** (validado em aparelho, v0.0.1-dev.8).

- [x] Repositório, projetos `Lunet.Framework/Core/Compiler/Runtime/Editor/Android`, `tests/`.
- [x] Regras de dependência verificadas por teste (`ArchitectureTests`).
- [x] README, ROADMAP, CHANGELOG, `docs/adr/`, `VERSION`.
- [x] CI: restore, build, testes, validação de arquitetura, APK, checksums, release de desenvolvimento (§25).
- [x] Assinatura estável das builds de desenvolvimento (ADR 0004), verificada no CI, para que uma release atualize a anterior.
- [x] Android shell e primeiro APK instalável (validado em aparelho).
- [x] Arquivo de solução (`Lunet.slnx`) na raiz.
- [x] `LICENSE.md` proprietária provisória (uso proprietário, sem redistribuição, modificação ou exploração comercial por terceiros sem autorização; código exibido no app é só para estudo). Revisável no futuro.
- [x] `release-notes.json` publicado junto de cada release (§24, §25) (verificado na v0.0.1-dev.22).
- [x] Estrutura de pastas do §26 existente onde há conteúdo (`src/`, `tests/`, `docs/`, `tools/`, `.github/workflows/`). As pastas `samples/`, `templates/`, `runtime-template/`, `native/` e `site/` serão criadas junto da primeira entrega que as usa: `samples/` e `templates/` na Fase 11 (jogos oficiais e modelos como arquivos), `runtime-template/` na Fase 9, `native/` se a Fase 14 exigir Oboe, `site/` na Fase 12.
- [x] Auditoria de fechamento da Fase 0 registrada em `docs/audits/fase-0.md`.

## Fase 1 — Vertical Slice (§27, §33)

Gate: no telefone é possível criar projeto, escrever C#, apertar Run e mover sprite com toque. **Atingido** (validado em aparelho).

- [x] Criar projeto, persistir como pasta comum com `lunet.json` (§5).
- [x] Editar C# com salvamento atômico.
- [x] Roslyn no Android, com referências em memória e diagnósticos com arquivo/linha/coluna (ADR 0002).
- [x] Framework mínimo: `Game`, `GameTime`, `SpriteBatch`, `Texture2D`, toque.
- [x] Renderer OpenGL ES 3.x, sprite e toque.
- [x] Preview com Run, Stop, Restart, Pause, Step (§10).
- [x] Fluxo completo criar → editar → Run → mover sprite.
- [x] Explorer (painel lateral com árvore, pastas recolhíveis, novo arquivo/pasta, renomear, excluir) — validado em aparelho (pastas).
- [x] Recuperação após crash: working buffer a cada pausa na digitação, descarte ao salvar, oferta de recuperação ao abrir o projeto (§22). No aparelho, fechar o app pelos recentes já salva o texto (salvamento ao pausar); a recuperação de um encerramento sem pausa é coberta por testes automáticos. Snapshot do projeto inteiro: Fase 13.
- [x] Exportar ZIP: menu ⋯ do editor e toque longo na lista de projetos — validado em aparelho na v0.0.1-dev.63 (a barra do editor cortava o ⋯; corrigido).
- [x] Workspace mínimo do §33: Explorer, Editor, Preview, Problems/Console (Documentation: hoje só a referência rápida; painel de documentação completo na Fase 3, opção "Tutorial" na criação de projeto na Fase 11 — itens movidos para lá).
- [x] Auditoria de fechamento da Fase 1 registrada em `docs/audits/fase-1.md`.

## Fase 2 — Framework Core (§7)

Gate: pequeno jogo 2D completo somente com código. **Atingido** pelo Demo "Coletor de moedas" (validado em aparelho).

Core
- [x] `Game`, `GameTime`, `GameConfiguration`, `GameLog`.
- [x] Loop de passo fixo, interpolação, proteção contra spiral-of-death, pause/resume.
- [x] `GameServices` (registro de serviços do jogo; o host registra os padrão).
- [x] `Dispatcher` (executar trabalho na thread do jogo).
- [x] Lifecycle completo do Android: app em segundo plano pausa jogo e áudio; o contexto GL é preservado ao pausar (`PreserveEGLContextOnPause`) (validado em aparelho na v0.0.1-dev.53); se o driver perder o contexto, o jogo reinicia (recriar texturas sem reiniciar fica para a Fase 13).
- [x] Suporte a refresh rate superior a 60 Hz: atualização fixa independente da taxa (testada de 30 a 144 Hz) e pedido do modo de maior taxa no Preview (validado em aparelho na v0.0.1-dev.53).
- [x] Timers e object pools (§7 complementares).

Matemática
- [x] `RectangleF`, `Circle`, `Color`, `MathEx`, `RandomSource`.
- [x] `Transform2D`, `Ray2D`, `Geometry` (distância, interseções de segmentos, polígonos, SAT).

Graphics
- [ ] **LUNET-547 · Fundação gráfica espacial (§7):** geometria e comandos gráficos gerais no mesmo projeto C#, preservando a ergonomia e a compatibilidade 2D. Validar o backend no Android e no APK independente antes de habilitá-lo por padrão. Estado 02/12: implementado, opcional por `graphicsBackend: "wgpu"`, validado em emulador e Linux Vulkan; benchmark `samples/graphics-bench` pronto para o aparelho. O GLES continua padrão até a comparação física. Relatório: `docs/research/graphics-foundation-2026-11-28/IMPLEMENTATION-REPORT.md`.
- [x] `GraphicsDevice`, `Texture2D`, `SpriteBatch`, `SpriteSheet`, resolução virtual com letterbox, filtro Point/Linear, fonte bitmap embutida.
- [x] `Sprite` (textura/região, origem, cor, escala, rotação; `SpriteBatch.Draw(sprite, posição)`; `Sprite.FromAtlas`).
- [x] `RenderTarget2D` (FBO no OpenGL ES; testado com backend em memória) (validado em aparelho na v0.0.1-dev.53).
- [x] `Shader` (fragmento GLSL ES com uniforms) e `Material` (validado em aparelho na v0.0.1-dev.53).
- [x] `BlendState` (Alpha, Additive, Opaque, Multiply, Premultiplied), `SamplerState` e `Viewport` como tipos públicos (validado em aparelho na v0.0.1-dev.53).
- [x] Clipping (`Begin(clip:)`), pixel perfect (`PixelPerfect`), densidade (`Density`) e área segura (`SafeArea`, recorte de câmera) (validado em aparelho na v0.0.1-dev.53).
- [x] Texture atlas em runtime (`Content.LoadAtlas`, regiões com pivô, `SpriteBatch.Draw(atlas, região, ...)`); o formato JSON fica como contrato para o Atlas Studio (Fase 5).
- [x] Debug drawing (`Line`, `Rect`, `FillRect`, `Circle`, `Cross`) (validado em aparelho na v0.0.1-dev.53).
- [x] Sem alocação por quadro no caminho quente do framework (Tick, SpriteBatch, DrawString, gestos, timers, controles virtuais), verificado por teste de alocação; a medição em aparelho fica com o Profiler (Fase 4).

Input
- [x] Toque (`TouchPoint`), Tap, LongPress, Drag, Swipe, teclado, acelerômetro.
- [x] `TouchCollection` e `Pointer` como tipos públicos.
- [x] DoubleTap, Pinch, Rotate (testados com toques sintéticos; multitoque real só valida em aparelho — validado em aparelho na v0.0.1-dev.53).
- [x] `VirtualStick` e `VirtualButton` (validados no Laboratório, v0.0.1-dev.53).
- [x] Gamepad (botões, sticks, gatilhos, D-pad; `IsButtonDown/Pressed`) (validado em aparelho na v0.0.1-dev.53).
- [x] Giroscópio (`Input.Gyroscope`) (validado em aparelho na v0.0.1-dev.53).
- [x] Haptics (`Haptics.Vibrate`, permissão VIBRATE) (validado em aparelho na v0.0.1-dev.53).

Áudio
- [x] `SoundEffect`, `SoundInstance` (volume, pan, pitch, loop) com SoundPool.
- [x] `Music` em streaming (`Content.LoadMusic`, `Audio.PlayMusic/StopMusic`, MediaPlayer no Android) (validado em aparelho na v0.0.1-dev.53).
- [x] `AudioBus` (Master/Sfx/Music e barramentos próprios, mute) (validado em aparelho na v0.0.1-dev.53).
- [x] Fade de efeitos (`FadeTo`) e de música (validado em aparelho na v0.0.1-dev.53).

Conteúdo e armazenamento
- [x] Decodificador PNG, `ContentManager` com cache, importação de PNG.
- [x] Salvamento JSON com gravação atômica.
- [x] Carregar dados JSON (`Content.LoadJson<T>`) via `ContentManager` (lógica portátil, testada); fontes e mapas entram com Fonts/Tilemaps na Fase 4.
- [x] Localization (`SetLanguage`, reserva, formatação; lógica portátil testada). Conferência do idioma do aparelho: Fase 13.

Auditoria
- [x] Auditoria de fechamento da Fase 2 registrada em `docs/audits/fase-2.md` (aprovada pelo usuário com a v0.0.1-dev.53).

Itens movidos para outras fases, com motivo: baixa latência com Oboe/AAudio → Fase 14 (só se a medição de desempenho exigir); contador de audio underruns → Fase 4 (Profiler); recriar texturas quando o contexto GL é perdido e conferir o idioma do aparelho na `Localization` → Fase 13.

## Fase 3 — Lunet IDE (§9, §11, §12, §15)

Gate: experiência de IDE real. **Atingido e aprovado** em **LUNET-303**, Issue #200, candidato `lunet2d-v0.0.1-dev.1000008`. A validação humana integral foi aprovada pelo proprietário no portal pela Issue #204; registro canônico no handoff `HO-20261004-lunet-f3-candidate`.

- [ ] **LUNET-302 — Interoperabilidade Point/Size (incremento 28/11):** aliases no perfil Amplo, conversões explícitas, RectangleF/Resize, testes Roslyn e smoke APK. CI pendente; não alterar projetos existentes. [Estudo e guia](docs/guides/integer-geometry.md).
- [x] LUNET-302 — Framework/IDE/Studio code-first (ADR 0007) e correções rápidas sem perda de código: PR #152 integrado, CI verde e C6 aprovado no portal pela Issue #155. Issue #149 encerrada; handoff `HO-20261003-lunet-code-first-safe-fixes`.
- [x] LUNET-301 — Importar projeto ZIP (§5, §22): PR #116 integrado, CI verde e roteiro Android aprovado no portal pela Issue #121; sem sobrescrever projetos. Issue #111 encerrada; handoff `HO-20261003-lunet-import-zip`.

Editor de código (§9)
- [x] Realce, números de linha, desfazer/refazer, indentação, autocompletar, definição, referências, dica, localizar/substituir e diagnósticos ao vivo.
- [x] Multi-cursor / multi-seleção (`MultiCursor`: próxima ocorrência, todas, cursor acima/abaixo, digitação replicada).
- [x] Code folding por regiões Roslyn.
- [x] Atalhos de teclado; teclado físico continua opcional no roteiro.
- [x] Minimap opcional.
- [x] Documentos grandes / virtualização: J1 pertenceu ao gate integral aprovado. Os tempos brutos não foram persistidos no formulário do portal e nenhuma falha bloqueante foi registrada; portanto não há evidência para substituir o editor atual apenas por antecipação.
- [x] Estrutura de texto eficiente: `PieceTable` permanece pronta/testada e deliberadamente não integrada enquanto medição/uso real não demonstrar necessidade; eventual ativação será mudança própria, não dívida escondida.

Roslyn (§9)
- [x] Renomear símbolo.
- [x] Formatação de código.
- [x] Quick fixes e code actions.
- [x] Compilação incremental (reaproveitar compilação entre Runs).
- [x] Inspeção de símbolos.

IDE mobile (§11)
- [x] Explorer (ver Fase 1).
- [x] Painéis: Preview, Inspector, Console, Problems, Search, Documentation e Explorer. Assets → Fase 5, Profiler → Fase 4 e Agent → Fase 8 foram transferidos formalmente.
- [x] Reorganizar, redimensionar, esconder painéis; salvar layouts persistentes.
- [x] Landscape prioritário, portrait utilizável; evitar seleção acidental nos controles.
- [x] Busca no projeto inteiro.
- [x] Console e Problems com logs exportáveis (§23).
- [x] Settings.

Inspector (§12)
- [x] Inspector padrão por reflexão; atributos Range, ReadOnly, Hidden, Multiline, Color, File, Asset, Group, Tooltip.
- [x] `Inspector<T>` customizado.
- [x] Inspecionar variáveis do jogo em execução (fluxo principal §29).

Documentação (§15)
- [x] Documentação offline gerada de XML docs, Markdown e metadata da API, dentro do app, como painel Documentation do workspace (§33).
- [x] Cada API com descrição, assinatura, parâmetros, retorno, exemplos, remarks, relacionadas e versão de introdução.
- [x] Integração com o editor: "Explain in Documentation".
- Documentação apontando para trechos dos jogos oficiais foi transferida para a Fase 11, onde os jogos passam a existir; não é pendência do gate da Fase 3.

Preview e hot reload (§10)
- [x] Classificação de mudanças: hot reload possível × restart required.
- [x] Fast Preview × Isolated Preview (ADR 0006).

Git, autosave e recovery (§22)
- [x] Autosave com journal e recuperação.
- [x] Git progressivo: status, diff, commit, history, branches, revert, push, pull. A integração Git local/real é automatizada; H7–H8 com GitHub permaneceram opcionais no roteiro de aparelho e não são requisito para o gate offline-first.

Auditoria
- [x] LUNET-303 — Auditoria de fechamento da Fase 3 registrada em `docs/audits/fase-3.md`; candidato/roteiro A–J/J1 em `docs/audits/fase-3-candidata.md`; validação humana aprovada no portal pela Issue #204. Issue #200; handoff `HO-20261004-lunet-f3-candidate`.

## Fase 4 — Framework Advanced (§7)

Gate: jogos 2D substanciais apenas com APIs oficiais.

Integração transversal autorizada pelo Ecosystem (não altera o gate de Framework Advanced):
- [x] **LUNET-401 — Adapter opcional da Host API do Ecosystem via Android Binder** (P5-4 / DEC-0037-A): integrado e validado. Pareamento, `text.inspect`, revogação/rotação e lifecycle/process-death foram aprovados no gate P5-4 pela Issue #225; Lunet permanece funcional sem provider. O estado idle `0 sessões IPC abertas agora` é esperado e não invalida o pareamento.

- [x] **LUNET-402 — Camada simples de colisão** (§7): consultas e separação SAT integradas pelo PR #291; Issue #288 encerrada, roteiro aprovado pelo proprietário no portal (Issue #303), registro no handoff `HO-20261008-lunet-collision`. Física completa permanece no item separado abaixo.
- [ ] Física completa (`PhysicsWorld`, `RigidBody2D`, `Collider2D`, `Fixture2D`, `Joint2D`, `Contact`, `Raycast`) sobre backend maduro (Box2D ou equivalente) sem expor tipos internos; ADR da escolha.
- [~] **LUNET-435 — Física Box2D gerenciada (incremento do item acima, Issue #477):** world/step, corpo, círculo/caixa, material/sensor, impulso, junta de distância, eventos de início, raycast closest; ADR 0009 e testes. PR #478 integrado e APK 1000309 publicado; expansão integrada pelo PR #480. Demo Box2D integrada pelo PR #484 e aprovada no aparelho pela Issue #488; carga 1/64 corpos integrada pelo PR #499 e aprovada no aparelho pela Issue #503 (sem números brutos de performance anexados); cenários de juntas/filtros/contatos avançados integrados pelo PR #630 e DEVICE aprovado pela Issue #638 (22/10/2026); auditoria técnica em `docs/audits/fase-4.md`; não concluir gate da Fase 4.
- [x] **LUNET-403 — `Camera2D`** (§7): posição, zoom, rotação e toque/mundo integrados pelo PR #295; Issue #293 encerrada, APK 1000126 publicado e roteiro aprovado pelo proprietário no portal (Issue #304), registro no handoff `HO-20261008-lunet-camera`.
- [x] **LUNET-404 — Animação de sprites e tweening** (§7, §23): Issue #298; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #458, #475. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [x] **LUNET-405 — Partículas** (§7, §23): Issue #306; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #449. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [x] **LUNET-415 — Tilemaps em camadas, colisão e A** (§7, §23): Issue #355; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #445. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [x] **LUNET-416 — Camera2D viewport de mundo para tilemap culling** (§7, §23): Issue #363; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #455. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [ ] Tilemaps completos: runtime v1/camadas/colisão/culling/A* aprovados (#445/#455); round-trip `ToJson` e contrato documentado (#495). **Ponte de edição C# v1 integrada:** operações imutáveis de criação/células/camadas/ordem com validação e testes (sem reescrever projetos), compatibilidade aprovada pela Issue #515; isso não comprova uma UI Studio ainda inexistente. Conexão UI efetiva permanece ausente e é entregue em Fase 5, por repriorização explícita de 25/10; não bloqueia o início do Studio.
- [x] Fontes personalizadas (bitmap e TrueType): APIs bitmap/TTF integradas, suíte/API/guia e DEVICE aprovados nas Issues #457, #442 e #431; limitações de shaping descritas no guia.
- [x] **LUNET-430 — Fontes TrueType offline** (§7, §23): Issue #414; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #431. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [x] **LUNET-426 — Correção da fonte bitmap embutida** (§7, §23): Issue #390; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #442. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [x] **LUNET-408 — Fontes bitmap personalizadas** (§7, §23): Issue #327; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #457. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [ ] UI (layout, âncoras, nine-slice, temas).
- [x] **LUNET-433 — Grade responsiva para inventários e menus** (§7, §23): Issue #427; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #474. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [x] **LUNET-432 — Toque seguro após relayout mobile** (§7, §23): Issue #422; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #432. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [x] **LUNET-431 — UI responsiva por pilhas de tamanho fixo/flexível** (§7, §23): Issue #417; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #434. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [x] **LUNET-429 — Lista de seleção mobile com renderização virtualizada** (§7, §23): Issue #410; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #433. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [x] **LUNET-427 — Scroll vertical para UI mobile** (§7, §23): Issue #393; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #438. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [x] **LUNET-428 — Alternância on/off por toque** (§7, §23): Issue #399; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #437. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [x] **LUNET-417 — Temas imutáveis para UI** (§7, §23): Issue #365; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #443. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [x] **LUNET-410 — Botões de UI por toque e estilos de cores** (§7, §23): Issue #331; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #456. Evidências por código/testes/guia em `docs/audits/fase-4.md`.

- [x] **LUNET-409 — Layout de UI por âncoras e margens** (§7, §23): Issue #329; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #447. Evidências por código/testes/guia em `docs/audits/fase-4.md`.

- [x] **LUNET-411 — Slider por toque e demonstração no Laboratório** (§7, §23): Issue #335; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #444. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [~] **LUNET-407 — Nine-slice** (§7, §23): painéis/botões com cantos preservados, recorte de atlas e bordas escaláveis; Issue #319. Incremento de UI, sem concluir layout/âncoras/temas; Integrado pelo PR #324 e publicado no APK 1000150; roteiro Android pendente.
- [x] **LUNET-406 — Pathfinding A** (§7, §23): Issue #311; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #448. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [x] **LUNET-412 — Scene2D opcional e API entidade/componente** (§7, §23): Issue #338; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #446. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [x] **LUNET-413 — Debug APIs e helpers** (§7, §23): Issue #340; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #452. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [x] **LUNET-425 — Diagnóstico de engasgos no Profiler** (§7, §23): Issue #387; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #440. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [~] **LUNET-438 — Música WAV PCM em streaming e underruns reais** (§7/§23, Issue #764): implementado no backend Android existente; PCM mono/estéreo 8/16 bits via AudioTrack, mantendo demais formatos no MediaPlayer. Medição cobre apenas essa saída; SoundPool e formatos comprimidos continuam sem contador. Testes portáteis aprovados; CI/APK/DEVICE pendentes, sem fechar Profiler ou Fase 4.
- [ ] Profiler básico do framework (FPS, frame time, update/render time, draw calls, triângulos, memória, GC, audio underruns) (§23), com o painel Profiler no workspace (movido da Fase 3). Cobertura parcial em LUNET-438: AudioTrack mede música WAV PCM; SoundPool/MediaPlayer não expõem contadores de underruns; não substituir por falhas de Play, estimativas ou zero. Aba workspace integrada pelo PR #493.
- [~] **LUNET-414 — painel Profiler no workspace (continuação, Issue #492):** última captura opt-in do Preview rápido/isolado preservada após Stop, relatório compartilhável e aba redimensionável com layout salvo; reutiliza métricas reais já existentes. Build .NET 10 e 661/661 testes locais, 22/22 checks; PR #493 integrado e DEVICE aprovado pela Issue #502; áudio underruns continua sem medição.
- [~] **LUNET-414 — armazenamento de texturas no Profiler** (Issue #343): contador real de recursos de textura RGBA8 conhecidos, incluindo render targets uma vez, pico, tamanho e lifetime; exibido no Preview como estimativa, sem fingir medir VRAM total, tempo GPU ou underruns. Texturas integradas pelo PR #485 e DEVICE aprovado pela Issue #487; aba workspace integrada pelo PR #493, sem medição de underruns.
- [x] **LUNET-419 — Profiler de Preview Android ao vivo** (§7, §23): Issue #369; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #450. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [x] **LUNET-418 — Laboratório 2.0, central de validação offline** (§7, §23): Issue #367 encerrada após aprovação humana explícita em 2026-10-08; PR #368 integrado, APK `lunet2d-v0.0.1-dev.1000193` publicado, 521/521 Lunet.Tests + 9/9 inspeção textual aprovados e **12 módulos aceitos no aparelho pelo proprietário** (registro Issue #367, comentário 6071609183). Nenhum projeto existente alterado. Testes do Lab não concluem física completa, TrueType, Tile Studio nem Profiler 419.
- [x] **LUNET-420 — Profiler CPU por fases (Update/Draw)** (§7, §23): Issue #371; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #453. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [x] **LUNET-421 — Seguimento suave e limites do mundo na Camera2D** (§7, §23): Issue #373; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #454. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [x] **LUNET-422 — Viewport Fit/Fill e mapeamento de toque** (§7, §23): Issue #375; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #436. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [x] **LUNET-423 — Controles virtuais precisos e captura multitouch** (§7, §23): Issue #377; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #435. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [x] **LUNET-424 — Buffer de transições touch no Preview Android** (§7, §23): Issue #381; implementação integrada e coberta pela suíte; DEVICE aprovado pelo proprietário nas Issues #439. Evidências por código/testes/guia em `docs/audits/fase-4.md`.
- [~] **LUNET-436 — Auditoria de fechamento da Fase 4 registrada em `docs/audits/fase-4.md`** (§7, §23, §28, Issue #495): matriz código/testes/documentação/DEVICE, reconciliação das aprovações existentes, round-trip do formato TileMap v1, descarte do atlas da fonte embutida e jogo reproduzível de validação conjunta (`gate-framework-advanced`). Round-trip/jogo conjunto aprovados pela Issue #500; isso não resolve requisitos ausentes nem aprova o gate integral da fase.

## Fase 5 — Lunet Studio (§13)

Gate: a maior parte dos assets/dados necessários pode ser produzida dentro do Lunet, com fonte inspecionável e editável fora do Studio (§13). As ferramentas usam o `Lunet.Editor.SDK` (criado na Fase 6 ou antes, ver ADR).

- [ ] Painel Assets no workspace: lista os arquivos de `Content/` com prévia e uso (movido da Fase 3).
- [ ] Sprite Studio: pixel art, layers, frames, timeline, onion skin, paletas, lápis, borracha, balde, conta-gotas, linhas, formas, seleção, laço, transformar, flip, rotate, simetria, grade, zoom, spritesheet, preview de animação, importar/exportar PNG, transparência, toque e stylus. LUNET-440 integrado parcialmente; LUNET-442/#779 adiciona linha, retângulos, flip vertical, cor ARGB, zoom/pan e grade, LUNET-491 acrescenta seleção/laço/varinha, mover, redimensionar, girar, espelhar e duplicar; ainda sem layers, simetria, timeline com eventos ou validação em DEVICE.
- [ ] Tile Studio: tilesets, edição de mapas, layers, camada de colisão, propriedades, autotiling, brushes, preview. **LUNET-441 / #777 em revisão:** edição por toque, escolha visual de tileset, pintura/borracha, camadas, visibilidade/colisão e desfazer/refazer usando TileMap JSON v1; ainda faltam zoom/pan, brushes múltiplos, autotiling, propriedades, preview do jogo e validação Android. LUNET-506 acrescenta autotile: pincel de terreno com 16 tiles (lados) ou 47 tiles (blob com cantos), que ajusta a célula e as 8 vizinhas num único passo de desfazer.
- [ ] Animation Studio: clips, timeline, frames, eventos, playback, animação de sprites, estados.
- [ ] Atlas Studio: criação de atlas, packing, preview, metadata; inclui o pipeline de conteúdo com cache de assets processados em disco e invalidação (movido da Fase 2: só faz sentido com uma etapa de processamento real).
- [ ] UI Studio: layouts, âncoras, margens, tamanhos, nine-slice, fontes, temas/skins, preview.
- [ ] Physics Studio: colliders, polígonos, círculos, triggers, joints, camadas de colisão, debug view.
- [ ] Particle Studio: emissor, preview, vida, velocidade, cores, tamanho, curvas, burst. LUNET-504 entrega o Studio (10 predefinições, prévia ao vivo com o mesmo emissor do jogo, toque = burst, arrastar = mover, fundo alternável) e amplia o Framework de forma compatível: cone de direção, formas de nascimento (ponto, círculo, retângulo, linha), resistência do ar, variação de vida/tamanho, rotação e giro, gradiente de cor, sugestão aditiva, `ParticleSettings.ToJson/FromJson`, `Content.LoadParticles`/`LoadParticleEmitter` e `ParticleEmitter.Snapshot`; faltam curvas editáveis de tamanho e DEVICE.
- [ ] Audio Studio: waveform, trim, loop points, volume, preview, preparação de assets. LUNET-447 entrega a edição WAV; LUNET-500 acrescenta composição multifaixa e desenho de efeitos; falta validação em DEVICE.
- [ ] Palette Studio: criar, extrair, salvar/reusar, substituir cores. LUNET-499 entrega criar (vazia, inicial ou extraída das artes), rampas de tons com deslocamento de matiz, harmonias, editar/renomear/reordenar, importar/exportar `.gpl`/hex, exportar `Data/GamePalette.cs`, contraste WCAG e, no Sprite Studio, cores do projeto primeiro, "ajustar o sprite à paleta" e "adicionar cores à paleta"; falta substituir uma cor em todos os assets de uma vez e validação em DEVICE.
- [ ] Data Studio: JSON estruturado, tabelas, schemas, dados de jogo, validação. LUNET-505 entrega tabelas de dados (`Content/Data/*.json` + `.schema.json`) com tipos (texto, inteiro, número, sim/não, opções, referência, JSON), chave única, obrigatórios, mínimo/máximo, validação com destaque, linhas e colunas editáveis, ordenar, CSV e classe C# gerada para `Content.LoadJson<List<T>>`; falta DEVICE.
- [ ] Auditoria de fechamento da Fase 5 registrada em `docs/audits/`.

## Fase 6 — Plugins (§14)

Gate: plugin criado no Lunet adiciona painel e inspector sem modificar o app.

- [ ] `Lunet.Editor.SDK` (API pública compartilhada por ferramentas oficiais e plugins).
- [ ] `Lunet.PluginHost`: formato `*.lunetplugin` (`plugin.json`, `Plugin.dll`, `assets/`, `docs/`), carregamento, recarga.
- [ ] Permissões declarativas: `workspace.read`, `workspace.write`, `network`, `build`, `editor`, `assets`, `agent.tools`; consentimento explícito do usuário.
- [ ] Extensões: painéis, comandos, menus, inspectors, importers, exporters, templates, code actions, build steps, documentação, agent tools, asset tools, studio tools.
- [ ] Criar e compilar plugin em C# dentro do próprio Lunet.
- [ ] Isolamento de falhas: plugin com erro não derruba o app (§13).
- [ ] Fluxo de aceitação "Plugin" (§29).
- [ ] Auditoria de fechamento da Fase 6 registrada em `docs/audits/`.

## Fase 7 — Networking (§8)

Gate: dois clientes jogam demonstração realtime com latência simulada.

- [ ] **LUNET-460 — primeiro corte TCP/LAN (branch `feat/lunet-networking-foundation-20261029`, CI/DEVICE pendentes):** testes criados antes do código; `TcpGameHost`/`TcpGameClient` no projeto `Lunet.Networking`, frames limitados, dois peers, autoridade host e permissão Android standalone. Não é transporte UDP realtime, não satisfaz `INetworkTransport`, autenticação, lobby, dois celulares, nem o gate da Fase 7. Referências, riscos e próximo passo em `docs/guides/networking-foundation.md` e ADR 0011.

- [ ] **LUNET-501 — Multiplayer realtime (implementado, testes verdes incluindo o cenário do gate, DEVICE pendente):** prioridade do proprietário de 14/11/2026 ("multiplayer é mais urgente"). `INetworkTransport` com `UdpTransport` (LiteNetLib 2.1.5 interno, sem tipos expostos; chave de conexão por jogo), `LoopbackTransport` (vários jogadores no mesmo processo/aparelho e testes) e `NetworkSimulator` (latência, jitter, perda, duplicação, banda, preservando as garantias de cada `DeliveryMode`); `NetWriter`/`NetReader`/`INetSerializable`; `NetworkSession` (host com jogador, servidor dedicado ou cliente; handshake com GameId e versão; lista de jogadores; mensagens tipadas; limite de mensagens por cliente; expulsão por dados inválidos); `NetworkClock`; `NetworkReplication`/`NetworkObject`/`NetworkVariable<T>` (spawn/despawn confiáveis, snapshots completos sequenciados, quem entra depois recebe tudo, interpolação); `ClientPrediction` (predição e reconciliação); `LanDiscovery` + `ILobbyDirectory`/`IMatchmaker`. O gate é automatizado em `NetworkingRealtimeTests.Gate_TwoClientsPlayRealtimeDemo_UnderSimulatedLatencyJitterAndLoss` (servidor + 2 clientes, 80 ms ± 30, 8% de perda); falta validar com dois aparelhos reais (NN-017). Guia `docs/guides/multiplayer.md`.
- [ ] `Lunet.Networking`: `INetworkTransport`, transports substituíveis (LiteNetLib interno, sem vazar tipos). LUNET-501 entrega; DEVICE pendente.
- [ ] Serialização, `NetworkClock`, conexões, sessões, mensagens, RPC. LUNET-501 entrega todos (RPC = mensagens tipadas registradas); DEVICE pendente.
- [ ] `NetworkIdentity`, `NetworkObject`, `NetworkVariable`. LUNET-501 entrega (identidade = `NetworkId` + dono); DEVICE pendente.
- [ ] Snapshots, replicação, interpolação, predição, reconciliação. LUNET-501 entrega; delta compression e lag compensation ainda não; DEVICE pendente.
- [ ] Abstrações de lobby e matchmaking; diagnósticos. LUNET-501 entrega `ILobbyDirectory`, `IMatchmaker`, `LanDiscovery` e `TransportStatistics`; sem diretório online nem overlay visual.
- [ ] Client-hosted, dedicated server e backend-integrated; servidor .NET headless; projetos `Shared/`, `Client/`, `Server/`. LUNET-502 entrega client-hosted e dedicado (`NetworkSession.Host(..., dedicated: true)`), `HeadlessGraphicsBackend`, `Game.IsHeadless`, `HeadlessGameRunner` e o executável `lunet-server` (Windows/Linux/macOS: compila a pasta do projeto e roda sem tela; teste ponta a ponta com cliente UDP real). Falta: backend-integrated, separação `Shared/Client/Server` em template e binário publicado na release.
- [ ] Network Simulator: latência, jitter, perda, duplicação, limite de banda. LUNET-501 entrega (`NetworkSimulator`, presets); falta painel no Preview.
- [ ] Testes de rede (serialização, reconexão, perda de pacotes). LUNET-501: serialização, perda, duplicação, ordem, banda, handshake, flood, UDP real e descoberta LAN; reconexão automática ainda não.
- [ ] Multiplayer local no mesmo aparelho, tela compartilhada, split-screen, hot-seat, turnos, entradas e câmeras independentes. LUNET-503 entrega `SplitScreen` (1–4 regiões, toques por jogador), `SpriteBatch.Begin(camera, região)` (câmera por jogador com recorte), `TurnOrder` (hot-seat, eliminação, rodadas) e `LoopbackNetwork` para lógica em rede no mesmo processo; faltam vários gamepads simultâneos (backend Android) e DEVICE.
- [ ] Conectividade próxima: LAN Wi-Fi, descoberta segura, Wi-Fi Direct e Bluetooth opcional com fallback e permissões adequadas por Android.
- [ ] Jogo assíncrono, estado persistido e troca de turnos com segurança de versões/conflitos, sem exigir conexão contínua. LUNET-503: `TurnOrder` com `Version` (jogada sobre versão antiga é recusada) e JSON validado para salvar/enviar; falta o transporte assíncrono (troca do estado entre aparelhos) e DEVICE.
- [ ] Coop/PvP online, modo híbrido local+remoto e cross-platform: contratos de transportes e interoperabilidade validados em Android e demais plataformas suportadas.
- [ ] Servidor persistente, escalabilidade e documentação de arquiteturas MMO/zonas/shards; benchmark real, limites e custos explícitos (não anunciar milhares sem prova).
- [ ] Auditoria de fechamento da Fase 7 registrada em `docs/audits/`.

## Fase 8 — Agentic Workspace (§16)

Gate: modelo configurado altera código, compila, detecta erro, corrige e executa. IA é opcional; nada depende dela.

- [ ] Painel Agent no workspace (movido da Fase 3).
- [ ] Adaptar Model Gateway, Provider Adapters e Capability Discovery do Agent Runtime compartilhado do Ecosystem; nenhum sistema de providers paralelo no Lunet.
- [ ] Tool API interna própria (mesmas operações usadas por humano e plugin) e depois bridge MCP.
- [ ] Ferramentas tipadas: Project, Code, Compiler, Runtime, Testing, Assets, Documentation, Build, Versioning/checkpoints.
- [ ] Context Engine por relevância (árvore, símbolos, referências, diagnósticos, arquivos relacionados, logs, histórico, docs, diffs, memória do projeto).
- [ ] Integrar Agent Runtime compartilhado do Ecosystem com capabilities Lunet de código, build, execução, inspeção e testes; sem loop, memória ou orquestração próprios.
- [ ] Permissões, observabilidade e custo.
- [ ] Chaves de API no Android Keystore; nunca no projeto, Git ou APK exportado.
- [ ] Edits com checkpoint → mudanças → diff → verificação → aceitar/reverter; modos Ask, Edit, Agent.
- [ ] Fluxo de aceitação "Agent" (§29); testes com saídas ruins de LLM e agente descontrolado.
- [ ] Auditoria de fechamento da Fase 8 registrada em `docs/audits/`.

## Fase 9 — APK Build (§18, §19)

- [ ] Correção de múltiplos jogos e orientação (PR #824, feito, validação Android físico pendente): novos `PackageId` únicos mesmo com slugs colidentes; importar cópias em uma mesma biblioteca separa identidade sem alterar restauração sem conflito; legados com colisão solicitam autorização antes de bifurcar; novo projeto e arquivo de projeto configuram portrait/landscape; `AndroidManifest.xml` binário recebe a orientação de cada projeto antes da assinatura. CI verifica dois APKs instaláveis no mesmo emulador Android 13 e AXML; o proprietário valida ambos rodando simultaneamente no telefone.

- [ ] Falha de instalação do APK gerado no Lunet: `resources.arsc` STORED com alinhamento obrigatório em 4 bytes; teste unitário de offsets, `zipalign -c`, `apksigner`, `aapt`, `adb install` no Android 13 emulado; repetir no Bosque Lumi no celular real (DEVICE pendente). PR #817. Não confundir assinatura válida com pacote instalável.

- [ ] LUNET-448 / regressão na geração local: corrigir conversão `IKey` → `IPrivateKey` usando JavaCast JNI, checar assinatura RSA com certificado do jogo, fornecer etapa/stack trace no erro; CI deve verificar APK e DEVICE deve gerar/instalar/atualizar Bosque Lumi em modo offline. PR #814; não marcar concluído só com testes de fonte ou CI.

Gate obrigatório: desligar internet, criar projeto, programar, buildar APK, instalar e jogar. Se etapa local for inviável, implementar fallback via GitHub build e **registrar ADR**; não fingir.

- [ ] Experimento inicial de viabilidade: Game.dll + Content + runtime template → APK (AAPT2, alinhamento, assinatura, arm64) — smoke #787, packager offline #804 e correções #814/#817/#824 já integrados; execução de jogos em DEVICE relatada pelo proprietário, porém a aceitação da revisão com dois pacotes coexistentes e orientação ainda depende de teste físico. ADR 0010 documenta o fallback cloud histórico e precisa registrar sua superação parcial (§32 risco 4).
- [ ] `runtime-template/` e `Lunet.Build`.
- [ ] Empacotamento, recursos, AAPT2, alinhamento (zipalign) e assinatura.
- [ ] Assinatura de desenvolvimento automática; assinatura de release com chave do usuário (gerar, importar, proteger, verificar, backup, aviso de perda). Nunca usar chave do Lunet nos jogos.
- [ ] Build & Install e exportar APK: fluxo GitHub opt-in pela interface e exportação do APK implementados no PR #788; assinatura de debug efêmera, offline, AAB e validação DEVICE ainda pendentes.
- [ ] Fluxo de aceitação principal (§29) completo, offline.
- [ ] Auditoria de fechamento da Fase 9 registrada em `docs/audits/`.

## Fase 10 — Cloud Build (§18)

Gate: gerar AAB usando apenas telefone + GitHub.

- [ ] Integração com GitHub (opcional, sem conta obrigatória).
- [ ] Geração de workflow no projeto do usuário; build oficial .NET Android; APK e AAB; logs; dependências nativas e APIs Android avançadas.
- [ ] Auditoria de fechamento da Fase 10 registrada em `docs/audits/`.

## Fase 11 — Tutorial Games (§15)

Gate: cada jogo compila, roda, está documentado e ensina efetivamente seu nível.

- [ ] Opção "Tutorial" na criação de projeto (§33), abrindo os três jogos oficiais.
- [ ] Tutorial 1 — Platformer (iniciante): estrutura, C# aplicado, Update/Draw, sprites, toque, movimento, colisão, câmera, animações, áudio, UI, checkpoints, save.
- [ ] Tutorial 2 — Top-down Action Roguelite (intermediário): tilemap, inimigos, IA, A*, armas, projéteis, partículas, pools, geração de salas, inventário, upgrades, HUD, serialização, assets, profiling.
- [ ] Tutorial 3 — Online Co-op Action RPG/Survival (avançado): cliente, servidor, shared code, lobby, conexão, replicação, snapshots, interpolação, predição, reconciliação, network variables, combate, inimigos, reconexão, diagnósticos, simulação de rede.
- [ ] Documentação apontando para arquivos e trechos dos três jogos.
- [ ] Fluxo de aceitação "Multiplayer" (§29).
- [ ] Auditoria de fechamento da Fase 11 registrada em `docs/audits/`.

## Fase 12 — Updates / Monetization Infrastructure (§19, §20, §21, §25)

Sem paywall real obrigatório.

- [ ] Settings → Updates com canais Stable, Beta e Development: consultar GitHub Releases, mostrar versão, patchnotes, tamanho, data e canal; Check → Download → Verify → pedir instalação.
- [ ] SDK de content updates (manifest, hashes, substituição atômica, rollback); binário novo só por novo APK/AAB; nunca baixar código remoto para contornar Android/Play.
- [ ] `Lunet.Entitlements` e `IEntitlementProvider`; provider de desenvolvimento habilita tudo; arquitetura para PlayBilling, DirectSubscription e Enterprise; recursos pagos consultam entitlements centralizados; assinatura expirada nunca bloqueia acesso, edição ou exportação dos projetos.
- [ ] Metadata da futura loja no `lunet.json`: GameId, PackageId, DeveloperId, Version, Title, Description, Icon, Screenshots, Tags, AgeMetadata, BuildHash, Signature, ReleaseChannel; publicação por adapters (APK, GitHub Release, AAB). A loja em si **não** é implementada.
- [ ] Landing page estática em `site/` para GitHub Pages (sem atrasar o app).
- [ ] Auditoria de fechamento da Fase 12 registrada em `docs/audits/`.

## Fase 13 — Hardening (§30)

- [ ] Process death, pouca memória, rotação, projeto corrompido, arquivos enormes, muitos assets.
- [ ] Plugins que falham e plugins malformados; falhas do compilador.
- [ ] Saídas ruins de LLM e agente descontrolado; erros de assinatura e de atualização; falhas de rede.
- [ ] Testes de ciclo de vida do Android e smoke tests em CI onde possível.
- [ ] Snapshot do projeto inteiro para recuperação (§22).
- [ ] Recriar texturas, alvos de desenho e shaders quando o contexto GL é perdido, sem reiniciar o jogo.
- [ ] `Localization.UseDeviceLanguage` conferido em aparelhos com idiomas diferentes.
- [ ] Auditoria de fechamento da Fase 13 registrada em `docs/audits/`.

## Fase 14 — Beta

- [ ] Documentação completa e tutoriais completos.
- [ ] Revisão de API pública (nada vazando detalhes internos).
- [ ] Revisão de desempenho (§23), latência de áudio (avaliar Oboe/AAudio se a medição exigir) e testes de migração de projetos.
- [ ] Releases beta no canal Beta.
- [ ] Auditoria de fechamento da Fase 14 registrada em `docs/audits/`.

## Fase 15 — 1.0

Somente quando os acceptance flows funcionarem no aparelho.

- [ ] Fluxo principal (§29) completo, offline.
- [ ] Fluxo Agent, Plugin e Multiplayer (§29).
- [ ] Auditoria final contra o spec inteiro (§1–§36) registrada em `docs/audits/`.

---

## Transversal (valem em qualquer fase)

Princípios (§2), checados em toda auditoria de fase:
- [ ] Offline first: editor, projetos, docs, Roslyn, compilador, Preview, framework, plugins locais, profiler, build local funcionam sem internet.
- [ ] Nenhuma conta obrigatória; nenhuma telemetria obrigatória.
- [ ] Projetos são arquivos normais; usuário mantém propriedade.
- [ ] APIs públicas sem detalhes internos; sem dependências circulares (testado).
- [ ] Ferramentas oficiais usam as mesmas APIs dos plugins.

Qualidade (§30):
- [x] **LUNET-449 — Inventário de estado real (Issue #831):** auditoria de 19 frentes em `docs/audits/inventario-estado-2026-10-27.md`; PR #832 integrado à `main` (merge `db537b1`) após CI do Lunet e consistency verdes. Auditado o estado documental, sem afirmar DEVICE desta tarefa nem fechar gates de F4/F5/F9.
- [ ] Testes de: unidade, integração, compilador, sistema de projetos, framework, serialização, rede, plugins, build, smoke e ciclo de vida Android.
- [ ] Sem TODO crítico escondido, mock passado como feature, botão sem comportamento, exceção ignorada, API sem documentação, código morto.

Observabilidade (§23):
- [ ] Profiler: FPS, frame time, update/render time, draw calls, triângulos, memória, GC, memória de assets, audio underruns.
- [ ] Monitorar memória, Roslyn, responsividade do editor, carga de assets e latência de build.
- [ ] Erros de build, Roslyn, runtime, plugin e agente aparecem nos painéis certos; logs exportáveis.

Entrega (§24, §25):
- [x] Ao terminar cada fase, entregar roteiro detalhado de validação da release ao usuário, registrar resultados na auditoria e aguardar aceite explícito antes de marcá-la ✅ ou iniciar a próxima fase (§24, §28, §36; pedido do usuário em 2026-09-29). Diretriz documentada; aplica-se às próximas fases, sem alterar retroativamente as auditorias 0–2.
- [x] Continuidade entre agentes: migrar `CLAUDE.md` para `AGENTS.md`, criar `AgentsChat.md` e retomar o PR #20 corrigindo o build Android (§24, §30, §36; pedido do usuário em 2026-09-29).
- [x] CHANGELOG com Added/Changed/Fixed/Performance/Deprecated/Removed/Security.
- [x] SemVer com `VERSION`.
- [x] Cada alteração na `main` com CI verde gera development release com APK, checksums e notas.
- [x] `release-notes.json` (ver Fase 0).
- [ ] ADR para toda decisão arquitetural relevante (existentes: 0001–0003).

## Riscos técnicos (§32)

1. Roslyn no Android — **validado** (v0.0.1-dev.8).
2. Runtime/Preview executando jogo compilado — **validado**.
3. Renderer 2D funcional e performático — funcional **validado**; desempenho ainda sem medição.
4. Estratégia de geração de APK do jogo — **viabilidade comprovada com execução de jogos reais no aparelho**, compilação/empacotamento local em #804, correções #814/#817/#824; gate integral F9 e DEVICE específico da correção de coexistência/orientação continuam abertos.

## Aceitação final (§29)

- [ ] Principal: instalar → offline → criar projeto → C# → autocompletar → docs offline → criar/editar sprite → Run → jogar no Preview → inspecionar variáveis → corrigir → áudio → física → gerar APK → instalar o jogo → abrir → jogar → compartilhar.
- [ ] Agent.
- [ ] Plugin.
- [ ] Multiplayer.

## Evolução code-first — backlog classificado (§37)

Registro de escopo futuro; não autoriza avanço além do gate atual.

| Capacidade | Destino | Condição / evidência futura |
| --- | --- | --- |
| LUNET-437 — Editor visual modular: Aseprite + Photoshop + Illustrator + LPC; desenho manual e montagem por peças criadas/reutilizadas pelo usuário | Evolução futura do Lunet Studio (SPEC §13), Issue #631; [visão registrada](docs/plans/visual-editor-vision.md) | Registro para não esquecer; sem implementação agora. Decompor requisitos e aceites antes de planejar; não altera fase/gate atual nem amplia automaticamente o gate da Fase 5. |
| Debugger: breakpoints, watches, call stack, step in/out/over | Evolução da IDE após gate da Fase 3 | ADR de protocolo/backend; sessão real no Android |
| Frame debugger, grafo de dependências de assets, profiler avançado | Evolução das Fases 4/5 | Métricas reais e fontes de assets documentadas |
| Package manifest, SemVer, dependencies, lockfile, restore, pacotes locais | Extensão futura do planejamento de dependências, antes da 1.0 | ADR de formato/restore; offline, resolução determinística; registry posterior |
| Playtest Agent | Evolução da Fase 8 | Runtime compartilhado; compilar, executar, observar, reproduzir e verificar correções |
| Release Cockpit: id, versão, ícones, orientação, permissões, assinatura, APK/AAB, metadados, screenshots, notas | Evolução das Fases 9/10/12 | Mesmo projeto, assinatura/empacotamento verificados |
| Game services: achievements, leaderboards, saves, contas, analytics, crashes, remote config, monetização | Pós-1.0 | Adapters substituíveis e opcionais; sem fornecedor obrigatório |
| Replay determinístico, time-travel debugging, visual diff, Game Doctor, test matrix | Pós-1.0 | Captura/reprodução verificáveis; sem promessa de determinismo universal |
| Remote Device Preview local | Investigação pós-1.0 | Pareamento autorizado, transporte e segurança por ADR; sem implementação agora |

Scene Studio e shader tooling são expansões futuras do Lunet Studio, sem criar cenas obrigatórias.
## IA especializada — runtime único e integração segura (LUNET-AI-002)

- [x] Contratos do runtime/provedor canônicos e projeção byte a byte verificável; sem copiar implementações de outros apps.
- [x] Ferramentas de busca textual, leitura por trechos grandes e substituição exata com SHA256, em adição a listar/ler/gravar.
- [x] Testes criados antes do código para pesquisa, limites, edição sem ambiguidades, CAS e endpoint HTTPS.
- [x] Redação da chave do provider nos eventos do agente; chave somente em memória e host HTTPS validado.
- [x] Separação entre runtime compartilhado, adaptador do Lunet e runtime dos jogos; governança documentada em `platform/agent-runtime/ARCHITECTURE.md`.
- [ ] Teste de conexão real a cada provider, em aparelho Android e com projeto de teste, inclusive falhas e cancelamento.
- [ ] Preview de diff por arquivo, backups e restauração de alterações do agente sem depender de `git` externo.
- [ ] Compilação, diagnóstico Roslyn e execução de testes invocáveis pelo agente com verificação independente.
- [ ] Ferramentas nativas versionadas para Sprite Studio, Audio Studio, Tile Studio, cenas e assets.
- [ ] Memória contextual indexada, orçamento de tokens real e custo de API medido por provider; não confundir histórico simples com memória semântica.
- [ ] Agentes especialistas, planejamento em camadas, revisão independente e recuperação persistente entre runs.
- [ ] Verificação de uso generalizado do runtime em outros produtos **somente com autorização explícita dos respectivos proprietários**; o editor de notas está fora do escopo de edição.

- LUNET-511 (17/11, PR #962, validação pendente): preflight de importação também detecta colisões case-insensitive em arquivos e diretórios, com testes para ambos; CI e DEVICE ainda necessários.

- [ ] **LUNET-511 / busca por arquivos da Library (PR #962, CI/DEVICE pendentes):** pesquisa local indexa também caminhos e nomes dos arquivos-fonte/derivados, com regressão xUnit após reinício. Não representa conclusão dos Studios independentes.
