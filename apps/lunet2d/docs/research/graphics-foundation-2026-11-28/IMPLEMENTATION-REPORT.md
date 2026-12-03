# Fundação gráfica espacial do Lunet

**Registro parcial de execução · 28/11/2026 · LUNET-547**

Base inicial limpa: [a8281047c6823d9817099e4e877db2a9e7793f89](https://github.com/AbnerCruz/Ecosystem/commit/a8281047c6823d9817099e4e877db2a9e7793f89), que já incorpora o Random e as correções da IDE da dev.1000621. O PR #1069 sobre Point e Size estava aberto quando o trabalho começou. A direção solicitada no documento do proprietário é oferecer espaço e geometria gerais dentro do mesmo projeto C#, preservando a API e a ergonomia 2D. A escolha definitiva do backend e a alteração da SPEC dependem da demonstração de viabilidade no Android.

## Código do ponto de retomada

- O loop de execução e os contadores do preview ficaram em `src/Lunet.Android/PreviewRenderer.cs` e `IPreviewGraphicsBackend.cs`. `GlesSurfaceRenderer` encaminha criação, redimensionamento e quadros da superfície EGL. Preview normal, isolado e APK de jogo continuam usando a mesma sessão de jogo e o GLES existente.
- `Camera3D` usa `view * projection` com os vetores-linha de System.Numerics. A projeção usa profundidade de 0 a 1 e coordenadas do viewport em pixels, com Y para baixo. O raio de picking começa no plano próximo e funciona com perspectiva e ortográfica. A câmera recebe matrizes do chamador, inclusive projeções personalizadas.
- A branch é um checkpoint de implementação. O produto ainda não usa wgpu, Vulkan ou a câmera para renderizar geometria espacial.

## Evidência de biblioteca

Versão v29.0.1.1 de [wgpu-native](https://github.com/gfx-rs/wgpu-native/releases/tag/v29.0.1.1), commit [6aed50955d934ac36049ba8d002034841633ae02](https://github.com/gfx-rs/wgpu-native/tree/6aed50955d934ac36049ba8d002034841633ae02), headers [673658bc2bd70ec39fc55ebe6bb0173cf6d0a603](https://github.com/webgpu-native/webgpu-headers/tree/673658bc2bd70ec39fc55ebe6bb0173cf6d0a603). Os arquivos baixados conferiram com os SHA-256 publicados na release.

| Pacote | SHA-256 verificado |
| --- | --- |
| Linux x86-64 | `95a4d90c071005a98d03eab348beaa6b07e16eb00d1dcdb9f8348f75eb97ec5a` |
| Android arm64-v8a | `721741f1b05a20c1738166bedf7a5efb2ba4b382da689526d3fc33de22bdd573` |
| Android x86-64 | `ef16fc0644bf0e308a39ac4516742da8e22d8c201d3a542cc5baf533d272c491` |

O exemplo upstream `examples/capture` executou cópia de textura para buffer com Vulkan/llvmpipe e mapeamento com status `0x1` (sucesso). O teste adicional compilou WGSL válido, inválido e válido no mesmo dispositivo. A fonte inválida produziu `wgsl:2:16` pelo escopo de validação e o módulo seguinte foi aceito. O entry point `wgpuShaderModuleGetCompilationInfo` dessa revisão está marcado `unimplemented!()` no upstream. O caminho disponível foi `wgpuDevicePushErrorScope` / `wgpuDevicePopErrorScope`. Os três segmentos `PT_LOAD` de cada biblioteca Android mostraram 16 KiB de alinhamento em `readelf -lW`.

O frontend GLSL existe na C ABI e é condicionado à feature de compilação do binário. A emissão de diagnóstico em WGSL não demonstra compatibilidade com o preâmbulo GLSL ES, uniforms e samplers legados do Lunet. Esse resultado antecedeu o teste de superfície Android descrito abaixo. O resultado ainda não qualifica uma substituição de GLES para jogos.

## Verificações

| Verificação | Resultado observado |
| --- | --- |
| SDK .NET 10.0.404, build Debug e Release da suíte na base | Passaram, sem erros |
| Suíte completa na base, Debug e Release, pelo runner xUnit | 1.450 testes em cada configuração, 110 falhas em cada uma. Os testes locais de UI falharam ao resolver o tipo de letra padrão no Avalonia headless. |
| `Camera3DTests`, Debug | 5 passaram, cobrindo picking, convenções, viewport deslocado, round-trip e entradas inválidas |
| `dotnet run tests/consistency/Check.cs` | 22 checks passaram após recuperar as tags históricas do clone |
| APK do shell, Debug x86-64, Android SDK 36 e JDK 21 | Build e assinatura local concluídas |
| APK independente de `samples/apk-smoke`, Debug x86-64 | Build e assinatura local concluídas |
| AVD Android 13 API 33, x86-64 | Hospedeiro sem KVM. QEMU/TCG e SwiftShader inicializaram. ADB permaneceu `offline` durante a tentativa local. |
| Instalação, screenshots do Lunet, benchmarks e teste físico | Ausência de evidência nesta execução local |
| Implementação espacial, compute, importação e Studio | Incompletos. API e UI de produção ainda não ligadas a um novo renderer. |
| Release da missão | Nenhuma. Os APKs locais exercitam o build GLES, sem validar a nova fundação. |

## Fontes técnicas do recorte

- [Código da base Lunet](https://github.com/AbnerCruz/Ecosystem/tree/a8281047c6823d9817099e4e877db2a9e7793f89/apps/lunet2d), incluindo GraphicsDevice, Camera2D, SpriteBatch, GlesBackend, PreviewRenderer, PreviewHost, IsolatedPreview, StandaloneGameActivity e os workflows de release e teste.
- [Governança](../../../../../MANIFEST.md), [protocolo de estudo](../../../../../docs/governance/protocolo-estudo-desenvolvimento.md), [automação plena](../../../../../docs/governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md), [ADR da casca Avalonia](../../adr/0013-casca-unica-avalonia.md) e [ADR code-first](../../adr/0007-framework-ide-studio-code-first.md).
- [W3C WebGPU](https://www.w3.org/TR/webgpu/), [WGSL](https://www.w3.org/TR/WGSL/), [Matrix4x4](https://learn.microsoft.com/en-us/dotnet/api/system.numerics.matrix4x4), [código C ABI e conversão de shaders](https://github.com/gfx-rs/wgpu-native/tree/6aed50955d934ac36049ba8d002034841633ae02/src).
- [Android native window](https://developer.android.com/ndk/reference/group/native-activity), [SurfaceHolder.Callback](https://developer.android.com/reference/android/view/SurfaceHolder.Callback), [aceleração do emulador](https://developer.android.com/studio/run/emulator-acceleration), [MapLibre WebGPU no Android](https://maplibre.org/maplibre-native/docs/book/platforms/android/android-webgpu.html).

## Prova empacotada no host Android

`tools/wgpu-probe/probe.c` executa um pipeline WGSL com uma textura de dois pixels e dois quads à mesma posição, em profundidades diferentes. O quad distante é enviado por último. O readback precisa encontrar vermelho no centro (textura do quad próximo) e azul no canto (clear). Antes disso, o teste verifica que um shader inválido fornece localização do erro e compila o shader válido no mesmo dispositivo.

- Linux x86-64, Vulkan/llvmpipe, wgpu-native v29.0.1.1: compilação C11 com `-Wall -Wextra -Werror`, diagnóstico de WGSL e readback de textura/profundidade aprovados.
- Android: o APK de emulação contém um `SurfaceView` e a prova em processo separado. O CI confirmou apresentação, redimensionamento e retorno em Android 13 (API 33), x86-64, com o adaptador Vulkan SwiftShader. O APK de distribuição segue o pipeline normal.
- ABI: o build Android usa o header do mesmo pacote cujo SHA-256 está registrado acima. A biblioteca fica vinculada somente ao APK de teste. A escolha de backend para jogos e a integração com `GraphicsDevice` ainda estão abertas.

### Resultado do Android no CI

No commit `7079003dbc976eeeda6cd428d3a6f09fe58d911e`, o [workflow de release e jornadas](https://github.com/AbnerCruz/Ecosystem/actions/runs/46195824509) reportou 1.458 testes aprovados e nenhum reprovado. A jornada de Android e o empacotamento do APK concluíram com sucesso. O job de publicação da release foi pulado no contexto de PR.

| Etapa Android 13 | Resultado |
| --- | --- |
| Diagnóstico WGSL e readback de textura e profundidade | Log com `wgsl:1:33` e `offscreen_texture_depth=ok` |
| Primeira apresentação | Superfície de `320×560`. Screenshot de `320×640` |
| Redimensionamento | Superfície de `432×784`. Screenshot de `432×864` |
| Home e retorno | Log com `surface_destroyed`, novo dispositivo e apresentação de `432×784`. Screenshot de `432×864` |

As capturas apresentam o quad vermelho à frente do fundo azul nas três etapas. A inspeção dos pixels RGB confirmou vermelho `(255,0,0)` no centro e azul `(0,0,255)` na parte visível do fundo. O [artefato da jornada](https://github.com/AbnerCruz/Ecosystem/actions/runs/46195824509/artifacts/15283148905) contém as três capturas `shell/android-wgpu-{first,resized,reopened}.png` e o log `shell/android-wgpu-logcat.txt`.

O [APK de CI](https://github.com/AbnerCruz/Ecosystem/actions/runs/46195824509/artifacts/15283732585) contém `lunet.apk` ARM64 com o renderer GLES. SHA-256 do APK: `097004a1463af65f69e834a7ecd9776881ed68e3f84d42b1435145f01bbebdaa`. O teste Vulkan executou no APK x86-64 de emulação. A comprovação em Android fica limitada ao emulador e à Activity de teste.

## Propriedade e uso dos recursos de sprites

`GraphicsDevice.SetRenderTarget` valida o dispositivo de origem antes de encaminhar o identificador ao backend. `SpriteBatch` aplica essa mesma regra ao shader e à textura, inclusive no lote imediato. Identificadores numéricos de dispositivos diferentes podem coincidir.

Para usar uma textura produzida por um alvo, termine o lote que escreve nele, mude para outro alvo (ou volte à tela) e comece o lote que lê a textura. A validação também ocorre no envio dos vértices, pois o alvo e o estado de liberação podem mudar entre `Draw` e `End`. Os testes exercitam rejeições e confirmam que o lote pode ser reutilizado após elas. [Regras de uso de subrecursos do WebGPU](https://www.w3.org/TR/webgpu/#resource-usages)

O backend software passou a liberar a textura que pertence ao alvo descartado, seguindo o contrato de propriedade já aplicado no GLES. A limpeza respeita a área do viewport, inclusive no caso de uma barra de um pixel no modo Fit. A suíte `SoftwareRendererTests` verifica os pixels imediatamente dentro e fora do viewport, além da rejeição do identificador de textura depois do descarte.

## Backend wgpu ligado ao runtime

A opção `"graphicsBackend": "wgpu"` de `lunet.json` seleciona o caminho Vulkan no Android. O preview normal, o isolado, Jogar e a Activity do APK independente usam o mesmo `PreviewRenderer` e o mesmo backend quando selecionado. O exportador inclui a escolha no manifesto empacotado do jogo. Projetos existentes conservam a seleção GLES padrão.

`tools/wgpu-runtime/Android.targets` empacota as bibliotecas x86-64 e ARM64 conforme a ABI construída. A ponte C usa o header da distribuição verificada e o adaptador C# mantém identificadores de recursos por dispositivo. O teste Linux `bash tools/wgpu-runtime/verify-linux.sh` executa um `GameHost` e compara pixels lidos de um dispositivo wgpu, cobrindo sprites, recorte Fit, passagem intermediária e cinco estados de mistura. O resultado no Linux passou com Vulkan/llvmpipe. O roteiro Android abre um projeto C# com a opção pelo fluxo Rodar e solicita uma captura após a apresentação real do quadro.

Os comandos gráficos gerais, compute e as ferramentas espaciais do Studio ainda integram o escopo aberto de LUNET-547/548.

### GLSL legado offline

A revisão usa [glslang 16.0.0](https://github.com/KhronosGroup/glslang/tree/16.0.0), arquivo fonte SHA-256 `172385478520335147d3b03a1587424af0935398184095f24beab128a254ecc7`. O compilador faz parte da ponte APK. A execução e a exportação offline usam as bibliotecas já empacotadas e preservam o texto original. O adaptador troca somente o prelúdio por declarações Vulkan equivalentes, separa textura e sampler, remapeia as posições de entrada e agrupa os uniforms existentes. O SPIR-V compilado é validado pelo wgpu e o layout de offsets é lido das instruções do próprio módulo.

O teste `verify-linux.sh` compilou a ponte C/C++, recebeu diagnóstico na linha 1 de uma fonte inválida, compilou outra fonte no mesmo dispositivo e leu resultado do shader GLSL a partir da GPU. O shader usa `uTex`, `vUv`, `vColor`, `outColor` e uniforms `float`, `vec2`, `vec3` e `vec4`. Outros tipos de uniform recebem diagnóstico quando usados nesse caminho de sprites. O roteiro Android também compila e usa um shader GLSL com uniform ao renderizar o projeto de verificação pelo comando Rodar.

### Malhas e profundidade

`GraphicsDevice.CreateMesh` carrega posições, UV, cores e índices em buffers do dispositivo wgpu. `DrawMesh` liga esses buffers a um pipeline com amostragem de textura, mistura, descarte de faces e profundidade e stencil no formato `Depth24PlusStencil8`. A câmera mantém a convenção de vetores-linha do Framework. O shader recebe a transformação equivalente para vetores-coluna. `ClearDepth` opera no alvo atual. Sprites usam o mesmo dispositivo e permanecem independentes do teste de profundidade.

O oráculo Linux executou a perspectiva no `GameHost`; a malha mais próxima permaneceu visível após a emissão da mais distante e o sprite seguinte pôde escrever por cima. A jornada Android usa dois triângulos sobrepostos, um alvo intermediário e um shader GLSL. Outro APK de jogo offline usa o backend Vulkan sobre os mesmos recursos editados da jornada de autoria. [Manual](../../manual/desenhar-malhas.md)

### Modelo estático e autoria de geometria

[SharpGLTF.Core 1.0.7](https://github.com/vpenades/SharpGLTF/tree/acbc151e70d65ceb8bec24fa95f0067d0e5ed933) fornece leitura, validação de accessors e escrita GLB em `Lunet.Runtime`. O framework recebe o serviço do host por `GameServices` e mantém sua fronteira de dependência. A leitura usa um provedor que recusa rede, escapes e referências que sairiam do diretório do recurso. Importação e exportação mantêm transformações locais e instâncias compartilhadas. A GPU executa máscara de alfa e mistura com política explícita de profundidade.

A casca comum expõe Geometria global e no projeto. A prévia é renderizada em worker pelo backend do próprio runtime. A fonte mantém IDs para objetos, vértices, faces e materiais; o GLB é produzido no salvamento e a Biblioteca preserva o par. Testes reproduzem extrusão, edição de vértice e UV, undo/redo, formas, instâncias, travessia de diretório e round-trip GLB. O Khronos glTF Validator `2.0.0-dev.3.10` reportou 0 erros, 0 avisos, 0 informações e 0 dicas para a fixture estática texturizada.

### Submissões por quadro e configuração do projeto

O proprietário relatou teste físico do APK experimental ARM64 `7962db401317870ff032d197be952b94f2201b7c`, versionCode 1000622, em Moto G32 com Android 13. O jogo externo Frontier 2 apresentou aproximadamente 22 FPS sem pós-processamento e 15 FPS com efeitos adicionais. O relatório do proprietário confirma funcionamento de recursos espaciais no aparelho. Os números são anteriores à otimização e não são resultados de benchmark automatizado. O PR #1075 permanece fora da integração.

A ponte wgpu mantém encoder e passe enquanto os attachments permanecem compatíveis. A troca de alvo, a mudança de attachment de profundidade e as limpezas que exigem load op encerram o passe. Os uploads de constantes e vértices usam fatias distintas de páginas reutilizáveis. As páginas são gravadas antes da submissão. Operações compute e readback enviam antes os comandos gráficos pendentes. Bind groups de malha e sprites são cacheados por textura, layout, sampler e página. As constantes usam o alinhamento consultado no dispositivo. A ordenação dos draws continua definida pelo código do jogo. [WebGPU](https://www.w3.org/TR/webgpu/) · [wgpu-native fixado](https://github.com/gfx-rs/wgpu-native/tree/6aed50955d934ac36049ba8d002034841633ae02) · [Khronos Vulkan Guide](https://docs.vulkan.org/guide/latest/)

No Linux com Vulkan/llvmpipe, uma carga de 160 draws de malha, 160 de sprite e duas limpezas teve 322 passes e 322 submissões na revisão de segurança `4c5af6da`. Após a mudança, teve 3 passes e 1 submissão. As três repetições mantiveram o mesmo hash FNV dos pixels `fab1aa83bc26c12d`. As médias por quadro, incluindo espera pelo dispositivo, ficaram entre 13,683 e 16,048 ms na base e entre 0,875 e 1,316 ms na revisão. A carga usou 192 × 128, 12 quadros de aquecimento e 60 medidos por execução. O resultado mede essa carga no ambiente Linux. A evolução dos FPS no Moto G32 ainda não foi medida.

O runtime passou a ler resolução virtual, frequência de atualização e ajuste do viewport como valores iniciais do manifesto. Atribuições explícitas feitas pelo jogo em C# conservam precedência, inclusive as de código gerado por templates antigos. Templates vazios novos deixam os valores padrão no manifesto. APKs antigos sem manifesto embutido mantêm os padrões anteriores.

### Instancing e pipelines programáveis

O desenho de uma malha com várias transformações usa um buffer de matrizes por instância e um comando indexado por lote. Modelos estáticos agrupam instâncias opacas consecutivas da mesma primitiva com o mesmo estado e orientação de faces. Primitivas transparentes conservam a ordenação por profundidade.

O Framework oferece buffers de vértice, índice e uniformes, layouts por vértice ou por instância e pipelines WGSL com pontos de entrada vertex e fragment. Grupos de bindings associam uniformes, texturas e samplers. A API usa o alvo ativo e o mesmo encoder dos sprites e das malhas. Para atualizar um buffer persistente que um draw anterior pode usar, o runtime grava os dados em uma fatia temporária e insere a cópia no encoder entre os draws. A cópia preserva os dados observados pelo draw anterior e uma atualização de até 1 MiB não exige submissão separada. Atualizações maiores usam gravação direta na fila após submeter comandos pendentes. Para buffers estáticos e bindings reutilizados, os draws continuam no mesmo passe enquanto os attachments forem compatíveis.

O oráculo Vulkan/llvmpipe leu pixels de uma faixa indexada com dois slots de vértices, dois draws instanciados e profundidade. Entre os draws, o teste mudou o conteúdo dos mesmos buffers de vértices e de parâmetros. As regiões esperadas permaneceram verdes e vermelhas, respectivamente, depois que um SpriteBatch compôs o alvo intermediário na tela.

O material `.material.json` editorial usa caminhos relativos a `Content`, número de versão 1, fonte WGSL, pontos de entrada, estados, slots e bindings ordenados no grupo zero. Uniformes podem usar uma lista de palavras `f32` ou bytes Base64 para layouts escritos pelo jogo. Texturas PNG e samplers são bindings explícitos. O jogo pode usar `Content.LoadGraphicsMaterial`, substituir bytes de uniformes e fornecer geometria própria a `DrawPrimitives`. A Biblioteca publica as dependências PNG e WGSL junto com a definição. O teste nativo carregou um PNG verde, aplicou um uniform de intensidade 0,25 pela GPU e conferiu a cor RGBA esperada na leitura de pixels.

## Estado de aceite na retomada de 02/12/2026

A sessão do Codex parou por limite de uso no head `f8a630a`. O trabalho continuou na mesma branch e no mesmo PR (#1074), sem reset nem force-push. Cada item foi confrontado com o checklist do §6 da especificação.

| Critério | Estado | Evidência |
|---|---|---|
| SHA inicial e alterações concorrentes | feito | Base `a8281047`. A retomada parte de `f8a630a`, que já contém a `main`. O commit documental `78dba0b` foi trazido por cherry-pick (`a515fef`). |
| Biblioteca com prova vertical no host real | feito em emulador e Linux Vulkan; **DEVICE pendente** | wgpu-native v29.0.1.1 com hash fixado. Prova Vulkan na Activity Android x86_64 (SwiftShader) e no llvmpipe. Nenhum Adreno, Mali ou PowerVR foi exercitado. |
| Contrato gráfico geral, 2D preservado | feito | Buffers, layouts, instancing, pipelines WGSL de vértice, fragmento e compute, stencil, máscaras, alvos lineares/sRGB/HDR, malhas e profundidade, câmeras e capacidades. Suítes Debug e Release completas passaram (1.521 testes cada) com `ParticleSizeKey` documentado. |
| Shaders offline e legado | feito | GLSL ES legado compilado localmente (glslang → SPIR-V) no renderer wgpu. Diagnóstico WGSL com linha e coluna. Fonte inválida não derruba o app. |
| Preview, superfície e standalone na mesma implementação | feito; **padrão continua GLES** | `"graphicsBackend": "wgpu"` seleciona Vulkan no preview, no isolado, em Jogar e no APK exportado. O padrão só muda depois da comparação no aparelho (ROADMAP LUNET-547). |
| Importação GLB e integração Studio/IDE | feito, recorte estático | Arquivos com skins, animações ou extensões obrigatórias fora do subconjunto são recusados com erro explícito (`StaticGltfReader`), nunca importados com perda silenciosa. Animação esquelética, morph targets e rigging estão fora do escopo (ADR 0014). |
| Benchmark comparativo | harness feito; **números físicos pendentes** | `samples/graphics-bench` roda as cargas 100, 2048 e 10.000, com variantes ordenadas e de textura alternada, nos dois backends. O CI exporta os dois APKs e executa ambos no emulador (`tools/ci-android-bench.sh`, artefato `bench.tsv`): isso prova ausência de crash e dá dados de SwiftShader, não desempenho. Linux/Vulkan: 322 passes → 3 e 322 submissões → 1, com o mesmo hash de pixels. Moto G32 com o APK experimental `7962db40`: ~22 FPS BASE e ~15 FPS MAX no Frontier 2. Esse APK é anterior ao agrupamento de comandos. |
| Emulação com logs e capturas | ver CI do PR | Jornadas `ci-android-journey.sh`, `ci-android-bench.sh` e `ci-android-shell.sh` no Android 13 x86_64. |
| CI, merge e release | em andamento | Versão `0.0.1-dev.1000624`, que atualiza por cima de 1000623. |

### Emulador do CI (SwiftShader, run 47094572426): não é desempenho do aparelho

Medianas das janelas: FPS e P95 em ms.

| Cenário | GLES (software) | wgpu/Vulkan |
|---|---|---|
| 100 | 59,6 · 18,7 | 58,8 · 18,1 |
| 2048 | 60,0 · 18,6 | 58,4 · 19,2 |
| 2048-alt | 5,6 · 217–306 | 23,5 · 48,9 |
| 2048-sorted | — | 58,8 · 18,2 |
| 10000 | — | 36,8 · 33,0 |
| 10000-alt-sorted | — | 8,5 · 169 |

No GLES sob SwiftShader, a troca de texturas (2048-alt) colapsa: o caminho GLES por emulação de CPU não mede o aparelho. O GLES não chegou a terminar as cargas maiores dentro do tempo do job. Nenhuma conclusão sobre o padrão de backend sai daqui; ela depende do roteiro físico do README.


### Compilação otimizada (02/12)

Até a versão 1000622, dois pontos tiravam desempenho de todo jogo:
- **Jogo em modo Debug:** `GameCompiler` compilava o jogo em `OptimizationLevel.Debug`. O assembly levava `DebuggableAttribute(DisableOptimizations)`, e o JIT gerava código sem otimização no Preview, em Jogar e no APK exportado.
- **App em modo Debug:** o APK publicado do Lunet era compilado com `-c Debug`.

Agora as duas coisas são compiladas em Release. O teste `GameCompilerOptimizationTests` confere que o JIT fica livre para otimizar e que erros continuam com arquivo e linha.

Os 22/15 FPS do Moto G32 foram medidos antes dessa mudança. O ganho no aparelho ainda não foi medido.

### DEVICE (não executado por agente)

Roteiro físico: `samples/graphics-bench/README.md` (GLES × wgpu, duas séries de cada) e, com o mesmo APK, um projeto existente aberto, editado, salvo, reaberto e exportado offline. Nenhum desses itens foi validado no aparelho por esta sessão.
