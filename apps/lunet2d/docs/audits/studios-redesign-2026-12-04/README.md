# LUNET-550 — Geometria com Faces aberto: antes/depois

Capturas headless (`LUNET_SCREENS_ALL=1 dotnet run --project src/Lunet.Desktop -- --screens <pasta>`, tela `8f-geometria-faces`). Não são teste no aparelho.

- `geo-compacto320-antes-depois.png` — 320×640: antes, o painel cobria o modelo a partir de ~330 px; depois, a espiada de 30% deixa o modelo até ~390 px.
- `geo-celular-antes-depois.png` — 412×915: sem mudança (o painel só vira espiada abaixo de 760 px de altura).

Pesquisa de referências: [`../../research/studios-autoria-mobile-2026-12-04.md`](../../research/studios-autoria-mobile-2026-12-04.md).

## Emulador Android 13 (API 33), CI do PR #1089

Run `lunet2d-release` 47361511373, job `apk`, commit `c9a31f7`, logcat `android-geometry-logcat.txt` do artefato `lunet-e2e-journey`:

```
geometria=aberta
geometria=plano tabX=162 tabY=381
geometria=faces x=190 y=251
geometria=face selecionadas=1
geometria=exportada faces=8
```

`emulador-api33-geometria-face.png`: face selecionada (contorno laranja) com Faces aberto, a 320 dp. Emulador não é aparelho físico. A barra de navegação do app (Início · Jogar · Aprender · Studios · Mais) continua visível sobre o Studio no Android e ocupa ~64 dp de altura do modelo — próximo item do LUNET-550.
