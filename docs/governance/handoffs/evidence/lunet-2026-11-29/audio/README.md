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

## Limite de dez minutos

Fixture de 150 repetições de um padrão de 32 passos a 120 BPM, com uma nota MIDI 36 de 32 passos. Linux x86-64, AMD EPYC 9V74, cgroup com quota de 2 CPUs. Compilação .NET 10.0.404 em Release. O WAV sem loop contém 26.463.350 frames, equivalentes a 600,076 segundos. SHA-256 `2790517d033465fd3092b05b1ffec2afd74d5318bff86d9e6c176c21a3ccd20d`. [Medição](ten-minutes.txt)

O WAV com loop contém exatamente 26.460.000 frames. O chunk `smpl` registra um loop de 0 a 26.459.999. SHA-256 `f52d89ccf6cad33ea78c4057114b67f8c355897b712ec0d12cefe7a960dc7c73`. [Medição](ten-minutes-loop.txt)

## Foco no Android

Na revisão `14f0abbd`, a Activity emulada solicitou foco às 08:38:45, registrou a posição de 40 ms na composição de 200.076 ms e devolveu o foco do mesmo cliente às 08:38:49 após tocar em **Parar**. A exportação gravou o WAV de 35.293.444 bytes. [Logcat e capturas](https://github.com/AbnerCruz/Ecosystem/actions/runs/46242643687/artifacts/15303401040)

## Cancelamento pela interface desktop

No Lunet Desktop em janela de 412 × 780, abri uma composição de dez minutos com seis notas sustentadas, efeitos e loop. Acrescentei uma nota no piano roll, toquei em salvar e cancelei com a barra de exportação ainda em movimento. A nota continuou visível e a interface informou “Exportação cancelada. As alterações continuam abertas.” A verificação SHA-256 confirmou que o par anterior JSON/WAV permaneceu idêntico. [Exportação em curso](music-cancelling.png) · [Janela após cancelar](music-cancelled.png)

## Jornada final na casca Avalonia Android

Revisão `47fb0d7162809d29c4cf4ca6fed0fbdda06e267e`, emulador x86_64 Android 13. A captura original de 320 × 640 mostra os rótulos Padrão, Música e Parar inteiros. O toque em Música iniciou a composição de 200.076 ms, que apresentou posição de 6 ms no primeiro marcador do harness. O mesmo cliente que adquiriu foco às 08:51:07 devolveu o foco às 08:51:12 após Parar. O toque em Salvar gerou o WAV de 35.293.444 bytes. [Reprodução](music-android-playing.png) · [Retorno após salvar](music-android-exported.png) · [Trecho do logcat](music-android-logcat-excerpt.txt) · [Jornada completa](https://github.com/AbnerCruz/Ecosystem/actions/runs/46243092883/artifacts/15302758494)

O workflow de capturas em modo demo usa a atividade nativa legada em parte do catálogo. A evidência acima vem da jornada da atividade lançadora Avalonia. [Artefato do modo demo](https://github.com/AbnerCruz/Ecosystem/actions/runs/46243092866/artifacts/15303228368)

## APK ARM64 do CI

A revisão `47fb0d7162809d29c4cf4ca6fed0fbdda06e267e` produziu `lunet.apk` com 71.953.799 bytes, ABI `arm64-v8a`, pacote `io.lunet.studio`, versão `0.0.1-dev.1000622` e versionCode `1000622`. SHA-256 do APK `f0e42dd145af62b1528e39e7f1f14cc2061a99082decc3133530d38cfc6994ab`. O `apksigner verify --verbose --print-certs --min-sdk-version 29` confirmou assinatura v3 e certificado de desenvolvimento SHA-256 `4807f9080bf5535d20734476e3e3bc9fe6446c70e384771486e6ac333edd9207`. A jornada emulada instalou a variante x86_64 da mesma revisão. A verificação em aparelho ARM64 e a publicação oficial seguem pendentes. [ZIP do APK](https://github.com/AbnerCruz/Ecosystem/actions/runs/46243092883/artifacts/15303242412) · [Workflow](https://github.com/AbnerCruz/Ecosystem/actions/runs/46243092883)
