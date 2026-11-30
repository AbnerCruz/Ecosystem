# Evidências de execução gráfica do PR #1074

| Arquivo | Origem e observação |
| --- | --- |
| [linux-benchmark.txt](linux-benchmark.txt) | Três pares de execuções com Vulkan/llvmpipe, revisões `4c5af6da` e `92e45302`. Carga por quadro de 160 malhas e 160 sprites e hash dos pixels igual entre revisões. |
| [linux-game-profiler.png](linux-game-profiler.png) | Captura Xorg da casca Linux com jogo C# no backend wgpu. O viewport inclui um modelo GLB, outras malhas e HUD 2D. |
| [shader-compiled.png](shader-compiled.png) | Captura Xorg da casca Linux com código WGSL compilado e pixels lidos do alvo Vulkan. Obtida durante o desenvolvimento da edição de shaders no Studio. |
| [shader-diagnostic.png](shader-diagnostic.png) | A mesma sessão, após alterar o ponto de entrada fragment para `missing_fs`. A validação Vulkan relata o erro e a imagem anterior fica visível. |
| [android-offline-vulkan.png](android-offline-vulkan.png) | APK offline em Android x86_64, execução [46271563700](https://github.com/AbnerCruz/Ecosystem/actions/runs/46271563700), arquivo `journey/android-wgpu-screen.png`. |
| [android-geometry-plane.png](android-geometry-plane.png) | Casca Android da mesma execução, tela de Geometria com o plano renderizado. O roteiro falhou depois desta captura, ao selecionar a aba Faces. |

O benchmark Linux usa renderização por software. A medição de 22 FPS no modo BASE e 15 FPS no modo MAX foi relatada pelo proprietário no Moto G32 Android 13 usando a build experimental anterior, commit `7962db401317870ff032d197be952b94f2201b7c`, versionCode 1000622. A nova revisão não foi medida no aparelho.

A execução seguinte [46296894149](https://github.com/AbnerCruz/Ecosystem/actions/runs/46296894149), artefato `15325355076`, completou a autoria de geometria no Android 13 x86_64. A [captura após extrusão](android-geometry-extruded.png) e os [marcadores da jornada](android-geometry-journey.txt) mostram que a fonte e o GLB foram gravados com oito faces. A mesma execução apresentou o Preview Vulkan, mas falhou mais adiante esperando o marcador de manifesto no logcat. A instrumentação do processo isolado foi corrigida em `7ac1209f`.

Na revisão `2b125ab0`, [46298592144](https://github.com/AbnerCruz/Ecosystem/actions/runs/46298592144) passou pela instalação e pelas jornadas Android. O [shader no Studio](android-shader-vulkan.png) foi compilado pelo wgpu e salvo. O [jogo no Preview isolado](android-runtime-vulkan.png) aplicou 960 × 540 a 75 Hz e obteve os quatro valores esperados de compute. Os [marcadores](android-runtime-markers.txt) vêm do artefato `15325352511`. A inspeção da primeira imagem mostrou sobreposição do status no rodapé do shader em tela estreita. A casca recebeu um ajuste posterior de layout.

A execução [46302019653](https://github.com/AbnerCruz/Ecosystem/actions/runs/46302019653) passou na revisão `70a984f5`. A [captura Android do editor WGSL com largura de 320 px](android-shader-320px.png), extraída do artefato `15326994309`, mostra o rodapé de diagnóstico abaixo da prévia.

Na revisão `ef314ada`, as suítes locais completas executaram 1.520 testes em Debug e 1.520 em Release, sem falhas, erros ou testes ignorados. A execução [46354540309](https://github.com/AbnerCruz/Ecosystem/actions/runs/46354540309) também passou.
