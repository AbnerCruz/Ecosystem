# Numa: primeira execução em "Windows" (Wine) e Web em Chromium real (lab, Missão #1107)

SHA testado: `ae026b7784d9fcb9be31d0b9e7f3d777577fe161` (`git rev-parse HEAD`), 12/12/2026. Nenhum código de produto, workflow ou governança alterado; só esta pasta. **Nada aqui é teste em aparelho (NN-017)**, nem validação em Windows real, nem decisão (DEC-0074/0075 seguem pendentes).

## 1. Windows: bancada real NÃO existe; rodou em **Wine, não Windows**
- `docs/.../platforms/README.md` só registra "Windows não rodei (Linux)"; não há bancada Windows documentada. Sem Windows real neste container.
- Wine instalável sem custo: `apt-get install -y wine64 xvfb xdotool` (Ubuntu noble, wine 9.0 repack-4build3) funcionou pelo proxy.
- Restrições concretas encontradas (e contornadas):
  1. `wine`/`wine64` com o ambiente do container: `free(): invalid pointer` (abort em `ntdll.so __wine_main`, via gdb). Com `env -i HOME=/root PATH=/usr/bin:/bin ...` (ambiente limpo) funciona (`cmd /c ver` = "Microsoft Windows 10.0.19043", que é o que o Wine **declara**). Causa exata (qual variável) não isolada.
  2. `/usr/bin/wine` pede `wine32`; usei `/usr/lib/wine/wine64` direto.
  3. Sem janela de gerenciador: captura da raiz do X fica preta; precisa de `explorer /desktop=Urbe,1400x900`.
  4. Com o caminho GPU/ANGLE padrão a janela "Numa" abre mas o conteúdo captura **preto**; com `WINEDLLOVERRIDES='libEGL=d;libGLESv2=d;opengl32=d'` o Avalonia cai para renderização por software e desenha.
- Build: `dotnet publish apps/urbe/csharp/src/Urbe.Desktop -c Release -r win-x64 --self-contained true` (0 erros; `Urbe.exe` não assinado). Rodado com `launch` equivalente: `env -i ... wine64 explorer /desktop=Urbe,1400x900 Urbe.exe`.
- Vault: `%APPDATA%\Urbe\native-vault.json` escrito à mão (`{"Folder":"Z:\\...\\vault-w"}`), **o seletor de pasta não foi exercitado**. Vault novo: `Bem-vindo.md` + `Estudo/Calculo.md`.
- Jornada (xdotool; coordenadas fixas), capturas em `capturas/wine-*.png`:
  1. abre na Área de trabalho (projeto "Estudo", "Soltas"): `wine-01`
  2. abre `Bem-vindo.md` no editor Visual: `wine-02`
  3. digita ` EDIT-WINE-5521`; **no disco (`cat`) o arquivo passou a ter `linha original EDIT-WINE-5521`** em ≤6 s: `wine-03`
  4. `wineserver -k` (encerra o processo; fechamento forçado, não pelo X da janela), reabre, abre a nota: **texto com a marca visível**: `wine-04`
- Limites: é Wine 9.0 sobre Linux, renderização por software, sem DPI/tema/fontes/WebView2/instalador/SmartScreen/atualizador do Windows reais. WebView2 (leitores PDF/EPUB) não testado. Não prova nada sobre Windows 10/11.

## 2. Web: Chromium do Playwright, `deviceScaleFactor` 1
Escopo: a sonda `web-ios-lab/browser-probe` (laboratório, **não é produto**; não existe cabeça Web, ADR-0032). `prova_e.py` já cobria edição → fechar contexto → reabrir (mesmo perfil), perfil novo e controles; **não repeti**. Novo (`web_reload.py`, Chromium `/opt/pw-browsers/chromium-1243`, não o `google-chrome` da prova E; `seed=1&persist=1&dump=1`):

| Cenário | Resultado |
|---|---|
| A. edita (`RELOAD-WEB-3310`), espera 4 s, `page.reload()` na mesma aba, reabre a nota | marca visível na UI (`capturas/web-a2-apos-reload.png`); reabrindo o contexto, `PROBE-DUMP` do `Calculo.md` lido por `System.IO` contém a marca: **true** |
| B. edita (`ABRUPTO-WEB-9902`) e fecha o contexto 150 ms depois (antes do debounce de 1 s) | marca ausente após reabrir: **false** (`web-b-apos-fechamento-abrupto.png`). Confirma o limite já declarado na PROVA-E: a camada da sonda perde edição fechada em <1 s |

`capturas/web-resultado.json` tem os booleanos. Comando: `(cd web-ios-lab/out/publish/wwwroot && python3 -m http.server 8771 --bind 127.0.0.1) & python3 web_reload.py http://127.0.0.1:8771 capturas`.
Limites: Chromium headless Linux x64, WebGL por software, loopback; persistência é camada da sonda (IndexedDB), não o `IUrbeVaultStorage` do produto; sem Eco Sync; um navegador só; coordenadas fixas de clique. Fonte cai para monoespaçada na sonda (D4 já registrado).

## 3. Não feito
Seletor de pasta e primeira execução sem vault pré-gravado no "Windows"; leitores/WebView2; fechar pelo X da janela; múltiplas abas/navegadores; qualquer aparelho real.
