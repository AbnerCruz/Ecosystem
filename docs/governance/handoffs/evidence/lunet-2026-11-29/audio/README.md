# Music Studio

## Janela Linux e saída nativa

Na janela real do Lunet Desktop, abri Studios → Música, toquei o arranjo e salvei o par de arquivos. O WAV foi reaberto e conferido a 44.100 Hz, estéreo PCM16, 1.076.339 frames. SHA-256 `075bc69a1f49a43c651d2878dc7606156879692d391bd147d4aa7f8af063e21b`. [Exportação em curso](music-save.png) · [Música no catálogo](music-reopened-catalog.png)

A saída ALSA de captura recebeu 4.252.732 bytes não nulos. Reabri a música em outro processo e usei a saída SDL de captura cadenciada a 44.100 Hz, estéreo PCM16. A prévia de padrão passou de 45.056 para 135.168 bytes. Após **Parar**, a captura ficou em 135.168 bytes durante a verificação seguinte. Ao tocar a música inteira, o dispositivo gerou 1.024 frames de silêncio inicial. Os 27.648 frames seguintes conferiram exatamente com as amostras do WAV salvo. [Janela após parar](music-desktop-stopped.png)

A janela Linux corrigida em 360 × 640 exibe os três rótulos inteiros. A largura mínima da janela desktop é 360 DIP. A suíte de layout da casca verificou 320 DIP. [Captura da janela compacta](music-compact-fixed.png)

## Composição de 200 segundos

Composição de 100 repetições de um padrão de 16 passos a 120 BPM, com uma nota MIDI 36 de 16 passos, sem loop, a 44.100 Hz. Dois processos .NET Release com aquecimento de uma composição curta. O renderizador de `1247c17b` gera `RenderWav` e grava a saída. A síntese em blocos de `1124027a` usa `WriteWav` em arquivo. Alternada a ordem das três comparações. A alocação se refere ao delta de `GC.GetAllocatedBytesForCurrentThread`. O RSS é o pico do processo Linux. Os tempos incluem gerar e gravar o arquivo.

Em todas as repetições, `cmp` passou e o WAV teve 35.293.444 bytes, SHA-256 `f65d0af15fa3ca80c76f44b478f26be462f6c496e0e0729eff5050d64ee7950c`. [Medições brutas](runs.tsv)

## Android emulado

O CI de `1124027a` iniciou o MediaPlayer e observou o avanço do transporte de uma composição de 200.076 ms. Depois de parar, salvou o par fonte/WAV com o WAV de 35.293.444 bytes. A captura a 320 px revelou corte em dois rótulos do transporte, reproduzido por teste de layout. [Capturas e logs](https://github.com/AbnerCruz/Ecosystem/actions/runs/46241883589/artifacts/15301739908)

Os ensaios não incluem saída acústica em aparelho físico. [PR #1074](https://github.com/AbnerCruz/Ecosystem/pull/1074)
