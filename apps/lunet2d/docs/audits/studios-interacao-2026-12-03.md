# Auditoria dos Studios de interação (03/12/2026)

Registro da reformulação de interação dos Studios na branch `claude/lunet-studios-interacao` (PR [#1077](https://github.com/AbnerCruz/Ecosystem/pull/1077)), a partir da main `f7ef4afb`. Base de comparação: estado anterior ao PR.

Fontes desta auditoria: commits da branch (`git log origin/main..HEAD`), seus corpos, os testes citados e os registros já existentes em [`studio-mobile-first-2026-11-29.md`](studio-mobile-first-2026-11-29.md) e no handoff `HO-20261202-lunet-547-548-retomada`. Nada aqui foi testado no aparelho.

## Escopo e critério

- Os campos "Antes" seguem o que os commits declaram mudar. Quando o commit não descreve o estado anterior, o texto diz "não descrito nos commits".

- O ponto central é o viewport: a área de trabalho é a vista (cena, tela, linha do tempo ou prévia), e os painéis flutuam ou recolhem sobre ela. O JSON deixa de ser metade da tela e vira um modo.
- O formato dos arquivos não muda em nenhum Studio.
- Cada Studio abaixo registra: o antes e o depois, a jornada de autoria que o cobre, o que foi inspecionado em capturas headless e os problemas conhecidos.

## Resumo por Studio

| Studio | Antes | Depois | Jornada que cobre | Capturas headless registradas | Pendências |
|---|---|---|---|---|---|
| Física | O JSON ocupava metade da tela (`c132d03`) | Viewport ocupa a tela; toque seleciona, arraste move, pinça e roda dão zoom; ícones criam corpos e formas; inspetor recolhível; JSON é modo | `PhysicsStudioJourneyTests.TapSelects_DragMoves_ToolsAdd_InspectorEdits_UndoRestores_AndItReopens` | Captura da Física a 412 dp (contraste do JSON no editor escuro, `fef7d7a`) | Sem DEVICE; captura de viewport após a reformulação não registrada no commit |
| Composição | Prévia Vulkan sem câmera ao abrir (tela preta) | Viewport pela câmera; camada de edição projetada pela mesma câmera; barra cria Sprite, Malha, Mapa e Grupo; painel com Propriedades, Hierarquia, Recursos, Câmera e Cena | `StudioJourneyTests.Composition_AddFromResources_EditByAxis_DragInTheViewport_SaveReopen`; `CompositionTests` (modelo) | Composição com câmera ao abrir (`3989b55`) | Sem DEVICE; rótulo de esquema depende de a prévia Vulkan estar indisponível |
| Animação | Não descrito nos commits | Curvas e folha de chaves no mesmo eixo de tempo; cursor arrastado na régua; chaves e valores arrastados; painel recolhível; `TimelineEditor.MoveKey` com um passo de desfazer | `StudioJourneyTests.Animation_CreateEditSaveReopen_AndTheGameSamplesIt`; `StudioJourneyTests.Animation_DraggingAKeyOnTheCurveChangesItsValue_AndKeepsItsCurve` | Tempo da Animação nomeado para leitor de tela (`0cc95ee`); captura de linha do tempo não registrada | Sem DEVICE; sem captura registrada da linha do tempo nesta branch |
| Interface | Formulário e JSON na mesma tela (o JSON virou modo) | Tela renderizada pelo Framework ocupa a vista; toque seleciona; arraste move ou reordena; ferramentas por ícone; "Testar toques" entrega toques ao layout; JSON é modo | `InterfaceStudioJourneyTests.SelectAddReorderEditTestAndSave`; `InterfaceStudioJourneyTests.Model_RemoveReorderOffsetAndRenameKeepIdsUnique` | Vetor sem campos cortados e erros de prévia legíveis (`8554601`); JSON legível no editor escuro (`fef7d7a`) | Sem DEVICE; captura da tela de toque não registrada |
| Partículas | Controles em rolagem única; prévia sem papel de palco | Prévia é o palco e o transporte flutua sobre ela; arrastar a seta mira, a borda do cone muda a abertura e o centro move o emissor; painel com Emissão, Movimento, Aparência e Modelos, com valores visíveis | `InterfaceStudioJourneyTests.DraggingTheAimChangesTheDirection_AndTheEffectSaves` (o teste está no arquivo da Interface); `ParticleStudioTests` (modelo) | Não registrada nos commits | Sem DEVICE; o arraste da mira está coberto por teste, mas sem captura registrada |
| Geometria | Não descrito nos commits | Prévia do runtime wgpu com arestas, grade do chão e gizmo de eixos desenhados pelo editor; Objetos, Vértices, Faces, UV e Materiais como ferramentas de ícone; ações do modo num painel que não redimensiona a câmera; lens shift centraliza o modelo na parte visível | `GeometryStudioTests` (formas, extrusão, edição de vértice e UV, instância e reparentagem); sem jornada de interface própria | Centralização do modelo e rótulo da distância (`a93afe9`); frase para erro de prévia sem wgpu (`8554601`) | Sem DEVICE; **sem teste de jornada de interface para a Geometria**; ver known_issues |
| Sprite | Abria arquivo ilegível travando ou sobrescrevendo no Voltar | Sem nova tela; abre com aviso e edição desabilitada; Voltar não grava por cima | `StudioUnreadableFileTests`; `StudioJourneyTests.SystemBack_FromEveryStudioWithASource_SavesTheEdit` | Alvos de toque de 48 dp (`0cc95ee`) | Sem DEVICE; sem captura de tela do Sprite nesta revisão |

## Detalhe por Studio

### Física (`c132d03`)

- **Antes:** o JSON ocupava metade da tela (`c132d03`).
- **Depois:** o viewport ocupa a tela. Tocar seleciona pelo contorno, arrastar move o corpo, arrastar no vazio desloca a vista, pinça e roda dão zoom com o ponto sob os dedos fixo. Ícones criam corpos dinâmicos e estáticos e formas. O inspetor recolhível edita tipo, formas e sensores. Elementos lista os corpos. Desfazer e refazer. A vista fica ancorada quando o painel abre.
- **Jornada:** `PhysicsStudioJourneyTests` cobre tocar, arrastar, criar pelas ferramentas, editar no inspetor, desfazer e reabrir.
- **Capturas:** o registro de `fef7d7a` mostra o JSON legível no editor escuro. A captura do viewport reformulado não está registrada no commit.

### Composição (`63eafed`, `3989b55`)

- **Antes:** a Composição abria com a prévia preta (`3989b55`).
- **Depois:** o viewport mostra a composição pela câmera. A prévia Vulkan do jogo aparece quando existe; sempre há uma camada de edição projetada pela mesma câmera, com as imagens dos sprites, marcadores, grupos e grade. Sem Vulkan, a camada é rotulada como esquema. Tocar seleciona e arrastar move no plano. A barra cria Sprite, Malha, Mapa e Grupo a partir dos recursos do jogo. O painel tem Propriedades (posição, rotação em graus, escala, tamanho, orientação e visibilidade; pivô, recorte e grupo em Avançado), Hierarquia, Recursos, Câmera e Cena. Desfazer e refazer. O painel flutua sobre o viewport.
- **Jornada:** `StudioJourneyTests.Composition_AddFromResources_EditByAxis_DragInTheViewport_SaveReopen`. O commit registra que a jornada achou um defeito: o deslocamento era lido depois de liberar a captura, que o zerava. Adicionar um recurso passou a abrir as suas propriedades.
- **Capturas:** a câmera ao abrir foi registrada em `3989b55`.

### Animação (`7ad1589`)

- **Antes:** não descrito nos commits. A mudança declarada é a curva e a folha de chaves no mesmo eixo de tempo.
- **Depois:** curvas e folha de chaves ocupam a tela, no mesmo eixo de tempo. O cursor é arrastado na régua. As chaves são losangos que se tocam e se arrastam no tempo; seus valores se arrastam na curva. Clip, trilhas, chave exata e eventos ficam num painel recolhível. `TimelineEditor.MoveKey` move a chave em um único passo de desfazer. O painel limita a largura dos campos em telas largas.
- **Jornada:** `StudioJourneyTests.Animation_CreateEditSaveReopen_AndTheGameSamplesIt` e `Animation_DraggingAKeyOnTheCurveChangesItsValue_AndKeepsItsCurve`.
- **Capturas:** não há captura da linha do tempo registrada nos commits da branch.

### Interface (`75fde43`)

- **Antes:** formulário e JSON na mesma tela; o commit `75fde43` declara que o JSON virou modo, não metade da tela.
- **Depois:** a tela que o jogo vai desenhar, renderizada pelo Framework, ocupa a vista. Tocar seleciona. Arrastar move o elemento ancorado num painel ou reordena o elemento numa pilha. Os elementos entram por ferramentas de ícone. Propriedades por tipo e hierarquia ficam no painel recolhível, com âncoras e margens em Avançado. "Testar toques" entrega o toque ao layout. O JSON virou modo. `InterfacePreviewSession` ganhou Hit, SurfaceBounds, Set, Remove, Reorder, Offset e FreeId.
- **Jornada:** `InterfaceStudioJourneyTests.SelectAddReorderEditTestAndSave`; `Model_RemoveReorderOffsetAndRenameKeepIdsUnique` cobre a integridade de identificadores.
- **Capturas:** o registro de `8554601` cobre o Vetor sem campos cortados. A captura da Interface na nova tela não está registrada.

### Partículas (`4212f4c`)

- **Antes:** controles numa rolagem única, sem papel de palco para a prévia.
- **Depois:** a prévia ocupa o palco e o transporte flutua sobre ela. Arrastar a seta mira a emissão; a borda do cone muda a abertura; o centro move o emissor. O toque continua explodindo. Os controles vão para o painel com Emissão, Movimento, Aparência e Modelos, e cada controle mostra o seu valor.
- **Jornada:** o arraste da mira está em `InterfaceStudioJourneyTests.DraggingTheAimChangesTheDirection_AndTheEffectSaves` (o teste fica nesse arquivo por ter sido escrito junto da Interface). `ParticleStudioTests` cobre o modelo: cone, formas, arrasto, gradiente, valores padrão e JSON.
- **Capturas:** não registradas nos commits.

### Geometria (`c69ea6e`, `a93afe9`)

- **Antes:** não descrito nos commits.
- **Depois:** a prévia continua sendo o `StaticModel` do runtime wgpu, que é a biblioteca gráfica de fato disponível. Como o material padrão desenha sem luz, o editor desenha por cima a câmera, as arestas (ligadas por padrão), a grade do chão e o gizmo de eixos. Objetos, Vértices, Faces, UV e Materiais viram ferramentas de ícone. Enquadrar, vistas, perspectiva e arestas flutuam sobre a vista. As ações do modo ficam num painel aberto que não redimensiona a câmera, e Extrudir vem primeiro. Os nomes de automação continuam os mesmos. O modelo é centralizado na parte visível (lens shift), e a distância é rotulada.
- **Jornada:** `GeometryStudioTests` cobre formas, extrusão com edição de vértice e UV com identidade preservada, e instância com reparentagem que recusa ciclos. Não há jornada de interface para a Geometria.
- **Capturas:** o registro de `8554601` mostra a frase no lugar da lista de caminhos do carregador nativo, sem a biblioteca wgpu. A captura da centralização em `a93afe9` não tem imagem anexada ao commit.

### Sprite (`b5d2c38`, `0cc95ee`)

- **Antes:** um arquivo ilegível ou de versão mais nova podia travar a abertura ou ser sobrescrito pelo Voltar.
- **Depois:** abre com aviso e edição desabilitada; o Voltar nunca grava por cima. Os alvos de toque seguem os 48 dp de todos os Studios.
- **Jornada:** `StudioUnreadableFileTests` e o teste de Voltar em `StudioJourneyTests`.
- **Capturas:** não há captura de tela do Sprite nesta revisão.

## Emulador e CI

- `tools/ci-android-journey.sh` toca apenas a interface autorada do jogo exportado (`tap_authored_ui`). O script não referencia a Geometria nem os Studios. Não há evidência de que o layout novo da Geometria quebre a jornada do emulador, porque essa verificação não foi executada.
- O CI do emulador roda o Lunet em Release, como o APK publicado (`0e44920`). Nenhum resultado de execução deste head foi registrado aqui.

## Known issues

- **Sem validação no aparelho.** Nada desta reformulação foi testado em dispositivo real: toque, arraste, pinça, layout em tela de celular e comportamento do painel flutuante. CI e headless não são teste no aparelho (NN-017).
- **Geometria sem jornada de interface.** Os testes de Geometria cobrem o modelo, não a tela de modos, o painel de ações nem o lens shift. A próxima entrega deve adicionar uma jornada pela interface.
- **Script de emulador possivelmente desatualizado.** O `ci-android-journey.sh` não conhece o layout da Geometria. Se a jornada passar a incluir o Studio, os toques podem precisar de ajuste. Não verificado.
- **Capturas incompletas.** Não há captura registrada para a linha do tempo da Animação, a Interface reformulada, as Partículas com palco e a Geometria com lens shift.
- **Versão.** As entradas foram adicionadas à seção de topo do CHANGELOG (`0.0.1-dev.1000623`), conforme a instrução desta revisão. A numeração e o estágio continuam com o proprietário.
- **Suíte completa não rodada nesta revisão.** Esta auditoria é documental; os testes citados são os do estado registrado nos commits.

## Encerramento da missão (04/12/2026, ordem do proprietário)

A missão de implementação dos Studios está **encerrada**. Nenhuma alteração nova de produto entra a partir daqui; a reformulação estrutural dos Studios será uma **missão independente**, depois de um estudo aprofundado de ferramentas profissionais de autoria mobile.

### Conclusão técnica (o que está feito e verificado por automação)

| Versão | O que entrou | Evidência automática |
|---|---|---|
| `0.0.1-dev.1000624` (PR #1074) | Fundação gráfica espacial e Studios de autoria (LUNET-547/548). **Preservada integralmente.** | CI verde, jornada e benchmark GLES × wgpu no emulador; APK, SHA-256 e roteiro no PR #1074. |
| `0.0.1-dev.1000626` (PRs #1077 e #1080) | Studios com viewport, linha do tempo e tela; Sprite refinado; D6; Aprender sem IDs; jornada da Geometria corrigida (`ModelPoint`). | Suíte headless de 1.550 testes; jornada completa no emulador do CI. |

As jornadas pendentes desta auditoria foram fechadas depois: a Geometria tem jornada de interface (`Geometry_PlaneFaceTapExtrude_SavesEightFaces`) e o script do emulador foi ajustado (PR #1080).

### Maturidade do produto (o que **não** está demonstrado)

Conclusão técnica não é maturidade. Nada abaixo foi validado em aparelho, e CI, headless ou emulador não substituem esse teste (NN-017):

- **Validação física pendente** das versões 1000624 e 1000626: toque, arraste, pinça, desempenho percebido, instalação por cima e legibilidade em tela real.
- **Qualidade da UX dos Studios não comprovada.** A revisão de 02–03/12 mudou a estrutura (conteúdo como área principal, ferramentas em ícones, painel recolhível), mas não foi comparada com ferramentas profissionais de autoria mobile nem testada por quem cria. Ela não deve ser tratada como o desenho final.
- **Limite observado no emulador (320×640):** com o painel da Geometria aberto, o modelo fica com uma faixa estreita no topo da tela. Registrado para a missão de reformulação, sem correção nesta missão.
- **Partida a frio (LUNET-535):** 3.138 ms no emulador. O AOT perfilado padrão não compensou (PR #1081); meta de < 1,5 s no moto g32 não atingida.

O próximo passo depende do retorno dos testes físicos do proprietário.
