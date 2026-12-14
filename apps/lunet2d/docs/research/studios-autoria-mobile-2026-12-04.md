# Padrões de UI mobile em ferramentas criativas: canvas, ferramentas, inspetor e sheets

Data: 2026-12-04. Escopo: pesquisa externa para o estúdio de autoria 2D/3D do Lunet2D, com foco em telefone.

Legenda de confiança: **[fonte primária]** = página oficial lida diretamente; **[busca]** = trecho de resultado de busca, não confirmado na página; **[não verificado]** = não consegui ler a fonte.

---

## 1. Procreate (iPad, referência de canvas-first)

**Layout** [busca/parcial]. A página de gestos não descreve a disposição de toolbar, Galeria, Cor, Modify e Actions. Pelos trechos lidos, Actions é acessada pela interface e o canvas ocupa a tela; a Galeria é o retorno ao início. Não tenho a página "Interface" do handbook para afirmar a disposição exata.
Fonte: https://help.procreate.com/procreate/handbook/interface-gestures/gestures [fonte primária, parcial]

**Gestos de canvas** [fonte primária]:
- Pinça: zoom. Pinça rápida: ajusta o canvas à tela; repetir ao contrário volta à visão anterior.
- Pinça com torção: rotação do canvas.
- Quatro dedos (toque): alterna tela cheia, ocultando a interface.
- Desenhar e segurar: snap para forma (QuickShape); toque com segundo dedo enquanto segura para forma perfeita.
- Slider: arrastar afastando o dedo da barra aumenta a precisão do ajuste ("quanto mais longe, mais fino").

**Undo/redo** [fonte primária]:
- Dois dedos (toque): desfazer. Dois dedos (segurar): desfazer em série, até 250 ações; soltar para parar.
- Três dedos (toque): refazer. Três dedos (segurar): refazer em série.
- Três dedos (deslizar para baixo): menu copiar/colar. Três dedos (arrastar de lado): limpa a camada.
- Atraso do "segurar" configurável em Actions > Prefs > Gesture Controls.

**Menus contextuais** [fonte primária]: toque com um dedo abre QuickMenu quando a Pencil está em uso (configurável). Modo de alternativa para acessibilidade: "Single Touch Gestures Companion", painel flutuante com Undo, Redo, Zoom, Move e Fit Canvas, para substituir gestos multitoque.

**Camadas** [fonte primária]: toque seleciona camada primária (azul claro); deslizar à direita adiciona secundárias; pinça entre duas camadas as funde.

Fonte: https://help.procreate.com/procreate/handbook/interface-gestures/gestures

Busca complementar: https://procreate.com/insight/2018/take-our-undo-gesture (origem e justificativa do undo em dois dedos, citada por Daring Fireball: https://daringfireball.net/linked/2019/01/10/procreates-undo-gesture) [busca].

---

## 2. Nomad Sculpt (iPad/Android, 3D touch-first)

**Layout** [fonte primária, parcial, https://nomadsculpt.com/manual/tools]:
- Toolbox à direita, com ferramentas coloridas por categoria.
- Controles da ferramenta (raio e intensidade) à esquerda; menu de configurações extras de cada ferramenta no canto superior direito.
- Barra de atalhos na base da barra esquerda (Smooth, Mask, Hide, Face Group, Gizmo, Color, Alpha).
- Botão "Sub" sob a intensidade alterna o comportamento alternativo; segurar é temporário, tocar torna permanente.

**Contextual / ação rápida** [fonte primária]: Mask é segurado para gestos rápidos sobre o fundo (toque inverte, arrastar limpa) e sobre a área mascarada (toque suaviza).

**Gestos de toque** [fonte primária, parcial]:
- Transformar (Transform): um ou dois dedos movem, giram e escalam o objeto; segundo dedo se toca com o primeiro mantido.
- Toque longo ou clique direito numa ferramenta da toolbox abre menu de contexto.
- Modo View (Tube, Insert): "No drawing mode, so you can move the camera freely". Para navegar pela câmera, a página não descreve gestos de pinça, pan ou rotação da câmera.

**Não confirmado** [não verificado]: o manual não traz, no trecho lido, a tabela de gestos de navegação de câmera nem desfazer. Busca geral: https://apps.apple.com/us/app/-/id1519508653 e https://digitalproduction.com/2020/08/13/nomad-sculpting-app/ (touch e stylus) [busca]. Para a tabela completa, é preciso ler o manual de navegação (não localizado).

---

## 3. Pixelorama (Godot, código aberto, desktop)

**Licença e engine** [fonte primária, README: https://github.com/Orama-Interactive/Pixelorama]: MIT; Godot 4.7.1; GDScript.

**Plataforma** [fonte primária]: "Available on Windows, Linux, macOS and the Web!". O README não menciona mobile, toque ou tablet. Entrada descrita em botões de mouse.

**Mobile** [busca, não confirmado na página oficial]: os desenvolvedores afirmam em comunidade que o projeto é para desktop e alguns tablets, e que a UI não é amigável a celular. Ideia futura de "Simple Mode" (como Clip Studio Paint) para toque, sem compromisso. Fontes: https://github.com/orama-interactive/pixelorama, https://orama-interactive.itch.io/pixelorama [busca].

**Layout** [busca]: UI baseada em docking com o plugin godot-dockable-container. Útil como referência técnica, não como modelo de telefone.

**Lição**: Pixelorama é exemplo do que evitar (painéis dockados fixos sem plano de telefone), não modelo de telefone.

---

## 4. Krita (Android, referência de ferramentas com toque)

Fontes sobretudo de bugs e fóruns [busca], pouco confiáveis como especificação:
- Configuração de gestos: Preferências > Touch ou Canvas Input Settings > Touch Gestures (dependendo da versão).
- Gestos citados: dois dedos arrastar = zoom/rotação; três dedos arrastar = pan; toque duplo = desfazer; três dedos toque = refazer; quatro dedos toque = alterna canvas-only (MR 681).
- Problemas reportados: gestos multitoque não funcionam em alguns tablets (bug 510993); toques repetidos deixam pontos pintados indevidos; long press deixou de emular clique direito na 5.2.14; toque pode conflitar com pintura quando não há caneta reconhecida.
- Fontes: https://bugs.kde.org/show_bug.cgi?id=510993 ; https://invent.kde.org/graphics/krita/-/merge_requests/681 ; https://krita-artists.org/t/v5-2-14-android-touch-and-long-press/152720 ; https://krita-artists.org/t/incorrectly-triggered-touch-gestures-when-drawing-on-an-android-tablet/42496 [busca]

**Lição**: gestos de três e quatro dedos em Android são frágeis. Quem depender deles precisa de alternativa visível.

---

## 5. Godot Android editor (documentação oficial)

Fonte primária: https://docs.godotengine.org/en/stable/tutorials/editor/using_the_android_editor.html

- Requisitos: Android 5+ com OpenGL 3.
- "UX not optimized for Android phones form-factor" (texto oficial).
- Recomendação: "connecting a bluetooth keyboard & mouse is recommended to interact with the Android editor". Toque é tratado como entrada secundária, embora a versão 2023 tenha anunciado suporte a toque e multitoque: https://godotengine.org/article/android_godot_editor_play_store_beta_release/ [busca].
- PiP: em telas pequenas, o modo PiP alterna entre Editor e janela Play; "In PiP mode, the Play window does not have input access."
- Permissões: acesso a todos os arquivos (All files access), instalar pacotes, gravar áudio.

**Lição**: o editor da Godot para Android é um caso de telefone sem layout de toque dedicado. Esse é o problema que o Lunet2D quer evitar.

---

## 6. Material 3, bottom sheets (standard vs modal, peek height)

Não consegui ler o texto oficial. A página M3 atual retornou só o título, e a página M2 redirecionou para uma página sem conteúdo. Os valores abaixo vêm de trechos de busca e precisam ser confirmados antes de virar requisito:

- Modal: altura inicial limitada a 50% da tela; conteúdo maior pode ser puxado para tela cheia. [busca] https://m3.material.io/components/bottom-sheets/guidelines ou https://matraic.github.io/m3e/components/bottom-sheet.html
- Standard: permanece visível com a tela ao fundo, com peek height (altura mínima visível). Na API legada do Android, `behavior_peekHeight` tem padrão "auto" (proporção 16:9 do pai). [busca] https://developer.android.com/reference/com/google/android/material/bottomsheet/BottomSheetBehavior.html
- Compose: `BottomSheetScaffold` tem `SheetPeekHeight`; `ModalBottomSheet` não expõe peek height nativamente (comparativo de terceiros). [busca] https://kotlinlang.org/api/compose-multiplatform/material3/androidx.compose.material3/-bottom-sheet-defaults/-sheet-peek-height.html
- [não verificado] Valor padrão exato de `SheetPeekHeight` e de estados parcial/expandido no spec atual. Confirmar em https://m3.material.io/components/bottom-sheets/specs antes de codificar.

---

## 7. Apple HIG, sheets e detents (iOS/iPadOS)

Fonte primária lida (via mirror do HIG MCP): https://unpkg.com/apple-hig-mcp@1.1.3/content/sheets.md, com conteúdo da página oficial https://developer.apple.com/design/human-interface-guidelines/sheets .

- Detents do sistema: **large** (altura totalmente expandida) e **medium** (cerca de metade). "Sheets automatically support the large detent." Adicionar medium permite repousar em duas alturas; só medium impede expandir.
- Grabber: "Include a grabber in a resizable sheet." "A grabber shows people that they can drag the sheet to resize it; they can also tap it to cycle through the detents." Funciona com VoiceOver.
- Quando usar sheet: "Use a sheet to present simple content or tasks." "For complex or prolonged user flows, consider alternatives to sheets." Para fluxos complexos, tela cheia.
- Redimensionamento: em iOS/iPadOS a sheet "expands when people scroll its contents or drag the grabber".
- API UIKit: `UISheetPresentationController.detents`, em ordem crescente. SwiftUI: `.presentationDetents`, `.presentationDragIndicator`, `.presentationBackgroundInteraction`, e alturas customizadas com `.height(_:)` / `.fraction(_:)` (iOS 16+). Fonte: https://developer.apple.com/documentation/uikit/uisheetpresentationcontroller.md [busca]

---

## 8. Recomendações para o estúdio de autoria (phone-first, 2D/3D)

1. **Canvas primeiro, sem camadas fixas.** Canvas ocupa a tela inteira por padrão, como no Procreate e no Nomad. Toolbar, inspetor e sheets são sobreposições ou bordas recolhíveis. Quatro dedos ou um botão visível alternam tela cheia (copiar o gesto do Procreate, mas com botão para quem não souber).

2. **Toolbar contextual, não permanente.** Mostrar só as ações da ferramenta ativa (tamanho, opacidade, simetria, seleção) em uma faixa curta junto ao canvas, como o "Sub" e o menu de atalhos do Nomad. Ferramentas globais ficam em um menu único e, se possível, na borda inferior, longe do polegar que desenha.

3. **Inspetor em sheet com três detents.** Peek (alça + resumo de uma linha, ex.: "Camada: Corpo · 60%"), medium (controles da seleção) e large (lista completa). Mapear a semântica iOS: large e medium, mais peek como estado inferior para telefone. Toque na alça alterna detents; arrastar a alça ou o conteúdo rolado redimensiona (como no HIG).

4. **Não prender o desenho a um sheet aberto.** Enquanto o inspetor estiver em medium ou large, o canvas recorta a área visível e preserva o transform (zoom/pan) em vez de resetar. Documentar o estado no Lunet2D com um teste.

5. **Undo e redo com dois e três dedos, com alternativa visível.** Copiar o modelo do Procreate (dois dedos = desfazer, três = refazer), mas também oferecer botões de desfazer/refazer na barra superior e um painel de gestos de acessibilidade, como o Companion do Procreate. Gestos multitoque em Android são frágeis (Krita), então não podem ser o único caminho.

6. **Navegação de câmera por gesto consolidado.** Pinça = zoom, dois dedos torcendo = rotação, dois dedos arrastando = pan (em 2D: pan com um dedo fora da ferramenta de desenho). Em 3D, separar modo "navegar" de modo "editar" (como o modo View do Nomad) para que um dedo nunca desenhe por engano. Em 2D, um toque com a caneta ou um modo de desenho explícito evita conflito (problema reportado no Krita).

7. **Ajuste fino de sliders no estilo Procreate.** Arrastar o slider afastando o dedo reduz a sensibilidade. Num telefone isso dá precisão sem ampliar a interface.

8. **Evidência antes da promessa.** Os valores de peek height e os 50% de modal vêm de trechos de busca: confirmar no spec M3 e no HIG antes de codificar, e marcar a verificação em dispositivo como pendente (CI e emulador não substituem toque em aparelho). Ao testar, medir: alcance do polegar, área útil do canvas com sheet em medium, e tempo para desfazer.

---

## Lacunas

- Procreate: layout de telefone não confirmado (página "Interface" não lida).
- Nomad: tabela de gestos de câmera e undo não encontrada no trecho lido.
- Material 3: texto oficial de peek/initial height não lido.
- Krita: fontes primárias atuais de gestos Android não encontradas; base em bugs e fóruns.
- Pixelorama: modo mobile é apenas declarado em comunidade, não há layout mobile no repositório.
