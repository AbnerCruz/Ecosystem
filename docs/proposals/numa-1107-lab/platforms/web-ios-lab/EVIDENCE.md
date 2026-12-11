# Laboratório Web e iOS do Numa: evidência técnica (DEC-0075 pendente)

Estudo de 11/12/2026. **Não responde a DEC-0075** (decisão reservada do proprietário), não cria projeto em `apps/`, não altera ADR, decisão, governança nem workflow. Tudo vive nesta pasta; a sonda é descartável (`browser-probe/`, `ios-probe/` guarda só o csproj e o `Program.cs` da tentativa de build iOS (obj/bin apagados)). Nada foi gasto (sem serviço pago, sem conta Apple, sem runner macOS). **Nada disso é teste em aparelho (NN-017)**: "rodou" quer dizer Chrome headless (swiftshader) nesta máquina Linux x64, 4 vCPU. Resultado geral: ver "Fatos medidos"; leitura de decisão fica com o proprietário.

Complementa a linha Web/iOS da matriz em `../README.md`. Base de código: `apps/urbe/csharp` na HEAD desta branch (Avalonia 12.1.3, SkiaSharp 3.119.4, SDK 10.0.405, workload `wasm-tools` 10.0.116).

## 1. Web (browser-wasm)

### Como reproduzir
```
export PATH=$HOME/.dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1
cd docs/proposals/numa-1107-lab/platforms/web-ios-lab
dotnet publish browser-probe -c Release -o out/publish        # ~2 min (emcc/wasm-opt)
(cd out/publish/wwwroot && python3 -m http.server 8771 --bind 127.0.0.1) &
python3 smoke.py "http://127.0.0.1:8771/index.html"        screens/x.png 60   # sem vault
FULL=1 python3 smoke.py "http://127.0.0.1:8771/index.html?seed=1" screens/y.png 40   # com vault semeado
python3 interact.py "http://127.0.0.1:8771/index.html?seed=1" screens/z.png          # abre nota e digita
```
`browser-probe/BrowserProbe.csproj`: SDK `Microsoft.NET.Sdk.WebAssembly`, `net10.0-browser`, `Avalonia.Browser 12.1.3`, `SkiaSharp.NativeAssets.WebAssembly 3.119.4`, `WasmBuildNative=true`, `JsonSerializerIsReflectionEnabledByDefault=true`, `TrimMode=partial`, `ProjectReference` ao `Urbe.Client` (sem editá-lo). `Program.cs` (descartável): `AppBuilder.Configure<UrbeApp>().StartBrowserAppAsync("out")`; com `?seed=1` planta um vault no sistema de arquivos virtual do Emscripten (`/vault`, memória) e aponta o `FolderVaultStorage` **existente** para ele.

### Fatos medidos (o que compilou, rodou, quebrou)
| Fato | Resultado | Evidência |
|---|---|---|
| `Urbe.Client` + `Urbe.Core` compilam e publicam em `net10.0-browser` | **sim**, 0 erros; 106 a 172 avisos de trim (IL2026 etc., sobretudo `System.Text.Json` reflexivo e Jint); `TreatWarningsAsErrors` do repo não se aplica porque a sonda está fora de `apps/urbe/csharp` e não herda o `Directory.Build.props` | `evidence/build-partial-final.txt`, `evidence/size*.txt` |
| Tempo de publish | ~1 min 35 s a 2 min (Release, relink nativo com emcc) | `iteracoes` do log, medido com `time` |
| Tamanho do bundle (config final) | `_framework` cru **50,4 MB** (110 arquivos); **gzip 20,4 MB; brotli 15,8 MB** (wwwroot inteiro). Com trim completo (config inicial, vault falha): 47,6 MB cru, 19,5 MB gzip, 15,2 MB brotli | `evidence/size-partialtrim.txt`, `evidence/size.txt` |
| Maiores peças (cru) | `dotnet.native.wasm` 9,4 MB, `Urbe.Readers.Assets` 7,5 MB, `Urbe.Core` 4,5 MB, `PdfPig` 4,1 MB, `Urbe.Client` 3,2 MB, `Jint` 2,3 MB, CoreLib 2,2 MB, CSharpMath.Rendering 1,8 MB, Avalonia.Base 1,7 MB, ICU 1,1 MB + 1,0 MB | idem |
| Inicialização (máquina local, servidor em loopback, cache frio por página nova) | `<canvas>` aparece em **3,0 a 4,0 s** (3 rodadas: 4,0, 3,1, 3,6 s); com vault semeado a lista de notas aparece em ~4,2 a 7,7 s. **Não é medida de rede real**: servido sem compressão, em loopback; em rede móvel o download de 15 a 20 MB vem antes disso | `evidence/smoke-*.txt` |
| UI desenha sem vault | **sim**: Área de trabalho, Explorer, barra de ferramentas (captura) | `screens/browser-01-baseline.png` |
| Sem `SkiaSharp.NativeAssets.WebAssembly` + `WasmBuildNative` | quebra com `DllNotFoundException: libSkiaSharp` (sonda anterior, `../README.md`) | `../README.md` |
| Vault no navegador, 1ª tentativa (publish padrão) | **falha**: `JsonSerializerIsReflectionDisabled` ao abrir o vault ("Algo deu errado, mas o Numa continuou") | `evidence/smoke-seed-1-*.txt`, `screens/browser-02-seed-json-reflection-disabled.png` |
| 2ª tentativa (reflexão JSON ligada, trim completo) | **falha**: `NotSupportedException ConstructorContainsNullParameterNames` em `FolderVaultStorage.Selection` (o trimmer apara nomes de parâmetros de construtor que o `System.Text.Json` reflexivo precisa) | `evidence/smoke-seed-2-*.txt`, `screens/browser-02-seed-ctor-params.png` |
| 3ª tentativa (`PublishTrimmed=false`) | **runtime não inicia**: `function signature mismatch` / "mono runtime and class libraries are out of sync" (não investigado a fundo: provavelmente IL do runtime sem relink compatível; não é prova de impossibilidade) | `evidence/iteracoes.txt` |
| 4ª (final): `TrimMode=partial` + reflexão JSON | **vault abre** (`snapshot ok docs=2`), Área de trabalho com projeto "Estudo" e "Soltas", **matemática renderizada** (`x² e 2x`), abrir nota abre o editor Visual e o texto digitado entra (Visual → modo fonte `$x^2$ ...`) | `screens/browser-03-*.png`, `screens/browser-04-open-edit*.png`, `evidence/interact.txt` |
| Sistema de arquivos | o `System.IO` do .NET em wasm roda sobre o sistema virtual do Emscripten (**memória; some ao recarregar a página**). `FolderVaultStorage` funcionou sem alteração sobre ele; **não há acesso a pasta real do usuário nem persistência** | `Program.cs`, acima |
| Fonte | cai para monoespaçada (nenhuma fonte embutida; D4 do `../README.md`) | capturas |

### O que não foi testado / falhas conhecidas por leitura de código (não por execução)
- **Persistência e pasta real**: faltaria um `IUrbeVaultStorage` sobre File System Access API (Chromium; **não existe em Safari/Firefox**) e/ou OPFS (privado ao site, não é a pasta do usuário). Isso muda a promessa do produto "notas são arquivos Markdown numa pasta real" (AGENTS.md §1.2). Não implementado, só descrito.
- **Threads**: wasm single-thread por padrão no .NET 10 (multithread exige cross-origin isolation e ainda é experimental). Achados estáticos em `src/Urbe.Client/NoteSync/FolderSyncVault.cs:182-183` e `FolderAssetVault.cs:110-111` (`Task.Run(...).GetAwaiter().GetResult()`, sync-over-async) e `PptxReaderView.cs:553` (`SemaphoreSlim.Wait`): em wasm single-thread tendem a travar ou lançar `PlatformNotSupportedException`. A sincronização de notas (a prova A do #1107) **não foi exercitada no navegador**. `Task.Run` em 23 arquivos do Client roda no mesmo fio, sem erro observado na sessão curta.
- **Processos/ffmpeg/WebView**: `Process`/`WebView`/`DllImport` aparecem em 2 arquivos do Core (`PageRenderer.cs`, `Pages/PageImages.cs`) e 11 do Client (vídeo, leitores via WebView, `LiveHtmlPane`). Sem processos no navegador: exportação de vídeo e render de páginas HTML não funcionam sem trabalho novo. Não clicados.
- **Rede**: sync/IA usam `HttpClient`; no navegador exigem CORS no servidor (eco-sync, provedores de IA) e proíbem chamar `http://` de página `https://`. Não testado.
- Aparelho real, toque, teclado virtual de celular, Safari, Firefox: **nada testado**. Só Chrome desktop headless.

### Observações para NN-002 / ADD-0020 / ADR-0032 (fatos, sem recomendar)
- A cabeça `Urbe.Browser` seria cliente C# **nativo** (Avalonia.Browser, canvas/WebGL via Skia), sem Blazor/HTML/CSS próprios; o prefixo de AGENTS.md §1.2 diz "sem WebView/HTML/CSS ou nova distribuição web". Hospedar o wasm é **distribuição web** pelo sentido literal da frase; se isso conta como o que ADD-0020 retirou é uma questão do proprietário. Há também uma casca HTML mínima (`index.html` + `main.js` de 5 linhas) que o SDK exige.
- NN-002: nenhuma dependência Urbe↔Lunet2D surgiu; a sonda só referencia `Urbe.Client` (que já referencia `Urbe.Core`). Não toca Hub (NN-003) nem cria `shared` (NN-004).
- NN-011: nova cabeça de plataforma muda lifecycle de produto e decisão consolidada: exige ADR e decisão, o que a DEC-0075 já registra.
- NN-017: nada aqui vale como "plataforma entregue".

## 2. iOS

### Tentativa de build em Linux (impossível, registrada)
`evidence/ios-attempt.txt` (comandos e saídas exatas):
- `dotnet workload install ios` → `Workload installation failed: Workload ID ios isn't supported on this platform.` (`dotnet workload search ios` lista vazio em Linux.)
- `dotnet build` de um csproj `net10.0-ios` com `Avalonia.iOS` + `Urbe.Client` → `error NETSDK1178: ... workload packs that do not exist ...: Microsoft.iOS.Sdk.net10.0_27.2 ... You may need to build the project on another operating system or architecture`. Não há como contornar sem macOS.
Nenhuma imagem, binário ou "build iOS" foi fabricado.

### O que seria necessário (fatos conhecidos; preços não verificados por mim e podem mudar)
- **macOS com Xcode** (runner macOS hospedado ou máquina Mac) para compilar `net10.0-ios` (workload `ios`) e linkar/assinar. Em CI isso é um runner `macos-*` do GitHub Actions: o custo de minutos macOS é maior que o de Linux e depende do plano do repositório; **não incorrido nem medido aqui**.
- **Apple Developer Program** (conta paga anual) para provisioning/assinatura de dispositivo, TestFlight e App Store; instalação em aparelho próprio por perfil de desenvolvimento também exige conta/certificado. **Não incorrido.** Distribuição fora da App Store tem restrições de política da Apple (e na UE regras próprias); o proprietário decide a via.
- Cabeça nova `net10.0-ios` com `Avalonia.iOS`, ícones/Info.plist/permissões, `IUrbeVaultStorage` sobre o seletor de documentos do iOS (security-scoped bookmarks; sandbox impede `Directory.GetFiles` livre), WKWebView no lugar do WebView2/Android WebView, AOT obrigatório (sem JIT no iOS).

### Portabilidade por leitura de código (nada executado em iOS)
- `Urbe.Core`: 274 arquivos `.cs`, alvo `net10.0` puro. Só 2 arquivos tocam Process/WebView/DllImport (`PageRenderer.cs`, `Pages/PageImages.cs`). Zero `.Wait()`/`Thread.Sleep` bloqueante. Já há ramo de plataforma `OperatingSystem.IsIOS()` em `Assistant/AssistantMcp.cs:22` (servidores MCP locais desligados em Android e iOS). Dependências: `CSharpMath` (SkiaSharp), `PdfPig`, `Jint`, `VersOne.Epub`, `ModelContextProtocol.Core`: gerenciadas; Jint usa `System.Linq.Expressions`/reflexão, que no iOS roda em modo interpretado (mais lento) e com aviso de trim/AOT (os mesmos avisos IL2026 vistos no wasm). Não executado.
- `Urbe.Client`: 197 arquivos; a UI é Avalonia (portável); partes dependentes de plataforma: `FolderVaultStorage` (System.IO + `Process.Start` para abrir arquivos), vídeo (`VideoExport`, `FfmpegVideoEncoder`: ffmpeg, sem processos no iOS), leitores web (`StudyWebView`, `StudyBrowserPanel`, `LiveHtmlPane`: precisam de WKWebView), impressão, atualização interna (só Windows hoje). A interface `IUrbeVaultStorage` isola o armazenamento (o Android a implementa em ~1190 linhas, `AndroidVaultStorage.cs`); um equivalente iOS seria trabalho do mesmo porte.
- O que a cabeça Android traz e iOS precisaria equivaler: voz (`SpeechSynth`, `VoiceSpeech`), widget, notificações, decodificação de áudio, codificador de vídeo, ponte do mapa. Nada disso existe para iOS.

## 3. Resumo de opções (neutro)
| Opção | Custo técnico visto | Custo financeiro | Choque com texto vigente |
|---|---|---|---|
| Web (Avalonia.Browser) | Compila e desenha; vault em memória funciona com `FolderVaultStorage`; falta armazenamento real (File System Access/OPFS), fonte, sync/threads/vídeo/WebView; bundle 15,8 MB brotli (20,4 MB gzip); trim/JSON precisam de ajuste de config e, a longo prazo, serialização por source-generator | nenhum visto (hospedagem estática; não medi) | AGENTS.md §1.2 / ADD-0020 / ADR-0032 ("sem nova distribuição web") |
| iOS | Não compila em Linux; precisa Mac/Xcode e cabeça + armazenamento novos | conta Apple Developer + runner/Mac: **não incorridos nem cotados aqui** | nenhum texto retirando iOS; mas o ADR-0032 e o ROADMAP não mencionam iOS (NN-011 se mudar direção) |
| Nenhuma das duas | zero | zero | preserva ADD-0020 |

## 4. Limites e riscos
- Medidas de tempo vêm de Chrome headless com WebGL por software (swiftshader), loopback e sem compressão: servem para ordem de grandeza, não para experiência de usuário.
- Config final usa `TrimMode=partial` + reflexão JSON: **mais bytes e frágil a avisos de trim**; a rota limpa (JSON por source generator no Core) é mudança em `Urbe.Core`, fora do escopo e não tentada.
- A 3ª tentativa (`PublishTrimmed=false`) falhou por motivo não esclarecido; não conclua que seja impossível.
- A edição no navegador (digitar) foi observada na tela; **a gravação não foi verificada** (sistema de arquivos virtual não é inspecionável daqui) e nunca persiste.
- Risco de superfície: um app wasm de notas vive no sandbox do navegador; segredos (token de sync, chaves de IA) ficariam em armazenamento do navegador, sem o cofre nativo que ADR-0033/§1.3 preserva em Android/Windows (ponto a decidir se Web entrar; não avaliado).
- Preços e políticas da Apple/GitHub citados como pendentes de verificação pelo proprietário; nenhum valor foi consultado aqui.
