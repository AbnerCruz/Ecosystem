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

O frontend GLSL existe na C ABI e é condicionado à feature de compilação do binário. A emissão de diagnóstico em WGSL não demonstra compatibilidade com o preâmbulo GLSL ES, uniforms e samplers legados do Lunet. A amostra Android de superfície foi empacotada para x86-64, sem confirmação de execução. Vulkan/llvmpipe no Linux não comprova driver ou apresentação no Android. Nenhuma das alternativas foi qualificada para substituição nessa execução.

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
- Android: o APK de emulação contém um `SurfaceView` e a prova em processo separado. A jornada do CI exige apresentação, redimensionamento e apresentação após retorno, com captura PNG. O APK de distribuição segue o pipeline normal.
- ABI: o build Android usa o header do mesmo pacote cujo SHA-256 está registrado acima. A biblioteca fica vinculada somente ao APK de teste. A escolha de backend para jogos e a integração com `GraphicsDevice` ainda estão abertas.
