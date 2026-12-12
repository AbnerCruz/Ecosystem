# Numa em seis plataformas: matriz de evidência (Missão #1107, Prova E)

Evidência de estudo, 10/12/2026, base `55d2471` (código de produto na `main` da branch, beta.70 em `Urbe.Android.csproj:35`). **Nenhum código de produto foi alterado** (só esta pasta). Nada aqui é teste em aparelho (NN-017): onde se diz "rodou", foi nesta máquina Linux x64 (4 vCPU, sem KVM), no emulador do CI ou no Chrome.

Convenção: **existe** = há projeto/cabeça no repositório; **compila** = `dotnet build/publish` terminou com 0 erros aqui; **roda** = o binário abriu e foi usado; **testado** = há teste automatizado cobrindo aquela plataforma; **assinado** / **publicado** = fato verificável em release/CI. Célula vazia de evidência = não.

## Matriz

| Plataforma | Existe | Compila | Roda | Testado | Assinado | Publicado |
|---|---|---|---|---|---|---|
| **Android** (`Urbe.Android`, arm64) | sim | **sim aqui**: Release AOT, 48,7 MB, 0 avisos | **só no emulador do CI** (api 35 x86_64, run 48605121188, sha `aaf9417`); aqui sem KVM, não rodou. Aparelho físico: nunca por agente | CI `android-runtime-smoke` (jornada de UI + vídeo) verde; `Urbe.Core.Tests` | beta: sim, chave estável no CI (`urbe-dev.keystore`, verificada por SHA-256 no workflow). **Meu build local: assinado com a chave de DEBUG do Android** (`CN=Android Debug`, `fcfc7769…cad7`), não é o canal | sim: `urbe-csharp-v2.0.0-beta.70` (pré-release, 21/11/2026), `…-Android.apk` 48,5 MB |
| **Windows** (`Urbe.Desktop`, win-x64) | sim | **sim aqui**: self-contained não single-file 235 MB, 0 avisos. CI: single-file verde | **não rodei** (Linux). CI só empacota e roda testes; sem teste de abertura do `Urbe.exe` | CI `csharp-client-native (windows)`: publish + testes de editor/publicações verdes | **não**: `Urbe.exe` sem Authenticode (SmartScreen). Só SHA-256 (`SHA256SUMS-Windows.txt`) | sim: `…beta.70-Windows-x64.zip` 84,8 MB (pré-release); atualizador interno só conhece esse asset (`AppUpdate.cs:29`) |
| **Linux** (`Urbe.Desktop`, linux-x64) | parcial: mesma cabeça; README diz "Linux para desenvolvimento e testes" (`csharp/README.md:9`, ADR-0032 l.40). Sem empacotamento, sem produto declarado | **sim aqui**: 133 MB, 0 avisos | **sim, de verdade**: Xvfb + binário publicado; abrir vault, listar projetos, editar nota (gravou em disco), sincronizar com eco-sync em loopback (ver abaixo) | só o que roda em Linux no CI (Core/Client headless em ubuntu); **nenhum CI publica ou abre o app Linux** | não | **não** (nenhum workflow, nenhum asset) |
| **macOS** (`Urbe.Desktop`, osx-x64/arm64) | parcial: o csproj mira `Linux,macOS,Windows` (`_SupportedPlatformList`), mas não há bundle `.app`, Info.plist, ícone nem menu nativo | **sim aqui** (cross-publish): osx-x64 135 MB, osx-arm64 142 MB, `libAvaloniaNative.dylib` presente, 0 avisos. É só compilação | **não** (sem macOS) | não | não (sem codesign/notarização) | não |
| **iOS** | **não**: sem projeto, sem cabeça Avalonia iOS, sem menção em ROADMAP/PRODUCT-DIRECTION. `Urbe.Client` usa APIs Android-only só em `Urbe.Android` | **impossível aqui**: `dotnet workload install ios` → "isn't supported on this platform" (exige macOS+Xcode) | não | não | não | não |
| **Web** (browser-wasm) | **não existe cabeça**. Cliente Blazor/PWA foi removido de propósito (ADR-0032, UC-34; "sem WebView/HTML/CSS ou nova distribuição web" em AGENTS.md §1.2); sobra `tests/web-smoke.mjs` legado | **sim, numa sonda minha fora do repo**: `Urbe.Client` + `Avalonia.Browser 12.1.3` em `net10.0-browser` compila (0 erros) e publica (46 MB sem compressão, 15 MB em brotli) | **parcial, sonda**: sem `SkiaSharp.NativeAssets.WebAssembly` + `WasmBuildNative`, quebra com `DllNotFoundException: libSkiaSharp`. Com eles (wasm-tools) a UI inteira desenha no Chrome (screenshot). Sem armazenamento de vault (só "Nenhuma pasta aberta"), fonte cai para monoespaçada | não | não | não |

Leitura honesta: **entregues de fato = Android e Windows** (publicados, e testados no CI; nenhum validado em aparelho/instalação). Linux **roda e foi exercitado aqui**, mas não é distribuído. macOS compila e só. iOS e Web **não existem como produto**; a Web tem uma prova de viabilidade técnica minha, não uma plataforma.

## Evidência detalhada

### Compilação desktop (`scripts/run-all.sh`)
`dotnet publish src/Urbe.Desktop -c Release -r <rid> --self-contained true` (sem single-file): linux-x64 133 MB/251 arquivos, win-x64 235 MB (traz WebView2 loader), osx-x64 135 MB, osx-arm64 142 MB; 0 avisos nos quatro (`TreatWarningsAsErrors` ligado). `Urbe.Desktop.csproj` não tem `RuntimeIdentifiers` fixos; o CI só publica win-x64.

### Android
Aqui: `dotnet workload install android` + SDK via `-t:InstallAndroidDependencies` (precisa `USER=root`) + `dotnet publish -c Release -p:AndroidPackageFormat=apk` → `app.urbe.nativepreview-Signed.apk` 48,7 MB, `apksigner verify` OK (esquemas v2/v3), mas **canal "prévia"** (`app.urbe.nativepreview`, sem `-p:UrbeChannel=beta`) e chave debug. Emulador: sem `/dev/kvm`, não executável aqui. CI (run `48605121188`, sha `aaf9417c`): jobs `android-runtime-smoke`, `csharp-client-native (ubuntu, android)`, `csharp-portable`, `e2e`, `checks` todos verdes; artefatos `urbe-android-runtime-smoke` (capturas, vídeo, logcat) baixados: `screens/android-ci-emulator-*.png`. Nota: a captura do emulador mostra o status bar sobrepondo o título ("5:35" sobre "e2e-vault") e o cartão "Ligue suas notas" cobrindo parte da grade.

### Linux: jornada real (Xvfb 1400x900, HOME e XDG isolados)
1. Primeira execução: tela de boas-vindas "Passo 1 de 3". `Escolher pasta` abre um seletor **GTK** do sistema (sem portal DBus aqui; `dconf-WARNING dbus-launch` no stderr, inofensivo). Não consegui concluir o seletor em Xvfb sem gerenciador de janelas; limitação do ambiente, não prova de defeito. Contornei gravando `native-vault.json` (`{"Folder":"…"}`, formato de `FolderVaultStorage.cs:57`).
2. Vault com 2 notas abre na Área de trabalho (projeto "Estudo", "Soltas"). `screens/linux-01`.
3. Abrir `Bem-vindo.md`, editor Visual com `[[Calculo]]` como link (`linux-02`). Digitei uma linha nova; o arquivo em disco passou a ter `- item tres editado no Linux` (verificado por `cat`, ~4 s). `linux-03`.
4. Configurações → Sincronização: liguei, `http://127.0.0.1:5077`, espaço `numa-lab`, token. Servidor = `platform/eco-sync` real (Ecosystem.Sync.Server, SQLite). App mostrou "Tudo sincronizado às 17:32" e **o banco do servidor tinha `numa.note` Bem-vindo.md (121 B), `numa.note` Estudo/Calculo.md e `numa.folder` Estudo**. `linux-05`. Só um dispositivo; não repete a Prova A (dois dispositivos), só prova que o head Linux fala com o servidor.
5. Não testado em Linux: leitor PDF/EPUB (depende de WebView, ver defeito D5), fala, nota rápida global, atualização, impressão, plugins, IA.

### Web (sonda)
`scripts/web-probe/` (csproj e Program renomeados `.txt` para não entrarem em nenhum build): `Microsoft.NET.Sdk.WebAssembly`, `net10.0-browser`, `Avalonia.Browser`, `ProjectReference` ao `Urbe.Client`. Sem skia nativo → `DllNotFoundException`. Com `SkiaSharp.NativeAssets.WebAssembly 3.119.4` + `WasmBuildNative=true` (workload `wasm-tools`) → `screens/web-01…` mostra a Área de trabalho do Numa no Chrome (`scripts/web-screenshot.py`). Inicialização ~35 s de espera no script (não medi o tempo real). Falta: `IUrbeVaultStorage` para browser (File System Access/OPFS), fontes embutidas, todo o resto de IO.

## Defeitos de produto observados (não corrigidos)

| # | Onde | Sintoma |
|---|---|---|
| D1 | `UrbeDialogs.cs:364` (lista `none`, busca do Explorer) | "Nada com “sincroniz”." aparece com o "N" cortado na borda esquerda (`screens/linux-04…`) |
| D2 | `WorkspaceView.cs:842` (`item.Snippet` do cartão) | cartão de "Calculo" mostra `$x^2$ é $2x$` cru; matemática não renderizada no resumo |
| D3 | `UrbeDialogs.Sync.cs` (corpo do diálogo, saída `linux-05`) | com a sincronização ligada o diálogo passa da altura útil: aparece barra de rolagem e o botão "Salvar" fica com a borda inferior rente/cortada; "Esquecer token" sem botão visual ao lado de "Sincronizar agora" (sem contorno, parece texto) |
| D4 | `UrbeTheme.cs:142` (`UiFont` "Segoe UI, Roboto, Inter, …") + `UrbeAppearance.cs:64` | nenhuma fonte embutida. No Linux/ Web o resultado dependeu de fonte do sistema; no Chrome/wasm caiu em monoespaçada (`web-01`). No Android do CI a captura parece usar a fonte do sistema (não verificado) |
| D5 | `StudyWebView.cs:43` (`StudyWebViews.CreateBrowser` nulo) e `WindowsStudyWebView.cs:32` (só registra no Windows) | em Linux/macOS os leitores baseados em navegador não têm implementação registrada; comportamento não verificado (supor degradação, mas não testei) |
| D6 | `Urbe.Desktop/Program.cs:37-43` | atualização/`InstalledVersion` só no Windows; macOS/Linux ficam sem verificar versão |
| D7 | `Urbe.Desktop/Program.cs:23-33` | "Imprimir" cria arquivo em `%TEMP%/urbe-print` e abre com `UseShellExecute`: em Linux sem `xdg-open` falha (não testado) |
| D8 | `screens/android-ci-emulator-01` | status bar sobrepondo o título e card flutuante cobrindo a grade (emulador; pode ser artefato do edge-to-edge do emulador, **não confirmado em aparelho**) |

## Lacunas para "seis plataformas" e plano ordenado

Mínimo trabalho de código/CI por plataforma, na ordem de custo/benefício. Cada item exige decisão (ADR/DEC) quando mexe em direção do produto (NN-011); itens 4 a 6 contrariam texto vigente (AGENTS.md §1.2 "sem nova distribuição web").

1. **Windows: assinar e abrir de verdade.** Authenticode (chave do proprietário, classe `extreme`), smoke que abra `Urbe.exe` num runner Windows e capture tela. Hoje compila e publica, mas ninguém abre o binário em CI.
2. **Linux: promover de "desenvolvimento" a plataforma.** Job `ubuntu` em `urbe-checks.yml`: `dotnet publish -r linux-x64` + Xvfb + smoke (mesma jornada deste documento, `scripts/xdrive.py` já faz); empacotar (tar.gz → AppImage/Flatpak depois); asset `Linux-x64` no `urbe-csharp-mobile-release.yml` e `AppUpdate.LinuxAsset`. Decidir fallback dos leitores (D5) antes de prometer paridade.
3. **macOS (precisa runner `macos-latest` e conta Apple).** Cross-publish já compila. Falta: `.app` bundle + `Info.plist` + ícone, `codesign` + notarização (certificado Developer ID, chave do proprietário), runner macOS para smoke real, `AppUpdate.MacAsset`, adaptar atalhos (Cmd). Não dá para provar execução sem macOS.
4. **Web (decisão de produto primeiro).** Nova cabeça `Urbe.Browser` (`net10.0-browser`, `Avalonia.Browser`, `SkiaSharp.NativeAssets.WebAssembly`, `wasm-tools` no CI), `IUrbeVaultStorage` sobre File System Access/OPFS, fontes embutidas, guarda para APIs ausentes (processos, arquivos, áudio, WebView). Hospedagem estática. Sonda prova que o desenho carrega; o resto é o trabalho real.
5. **iOS (precisa macOS+Xcode, Apple Developer Program).** Cabeça `net10.0-ios` com `Avalonia.iOS`, provisioning, TestFlight; `IUrbeVaultStorage` sobre o seletor de documentos do iOS; sem WebView2 equivalente (WKWebView). Não compilável fora de macOS: o CI precisa de runner macOS antes de qualquer afirmação.
6. **Android: fechar o que falta em vez de reabrir.** Já entregue. Pendência é validação em aparelho (nunca feita por agente), confirmar D8 e a chave: verificar que o APK publicado tem o certificado estável.

Honestidade final: das seis, hoje só **Android e Windows** têm cadeia completa compilar, testar no CI e publicar; nenhuma está assinada para o público (Android: chave beta própria, não a Play; Windows: sem Authenticode). Linux roda mas não é distribuído; macOS compila; iOS e Web não existem.
