# Prova E (parcial): pacote de laboratório do Numa para Linux x64

Código do aplicativo: `1e51b3174ea77be19ce4b90cbdfe4879caba5b3c` ([#1108](https://github.com/AbnerCruz/Ecosystem/pull/1108), em rascunho quando auditado). Script: [verify-linux-distribution.sh](scripts/verify-linux-distribution.sh), primeiro checkpoint `fe013e1d1eb8af8a81f5d04e857210be62a3fafc`. Sem mudanças em app, workflows, canal, chaves, produção ou dados de usuário.

## Executar o ensaio

Pré-requisitos: Linux glibc x86_64, SDK .NET compatível com `apps/urbe/csharp/global.json`, Git, tar/gzip, coreutils, readelf, Xvfb e xauth, Python 3 com python-xlib, ImageMagick (`import`), Tesseract com inglês. A árvore de fonte vem do objeto Git, não de arquivos editados no checkout. O cofre só tem a nota sintética. A jornada não usa conta, sync nem IA.

```bash
bash docs/proposals/numa-1107-lab/platforms/scripts/verify-linux-distribution.sh \
  . 1e51b3174ea77be19ce4b90cbdfe4879caba5b3c /tmp/prova-e-linux-nova
```

O diretório de saída deve ser novo. `NUMA_NUGET_FEED` pode indicar feed local, sem dispensar o restore; a execução observada usou cache local já provisionado. O padrão do script usa Xvfb autenticado em display próprio sem TCP. Caso o ambiente imponha outro transporte, `NUMA_USE_DEDICATED_X11=1` permite indicar **somente um display virtual descartável e autenticado já provisionado** por `DISPLAY` e `XAUTHORITY`: nunca use uma sessão compartilhada ou pessoal, pois o driver injeta cliques e captura a tela inteira. Em ambientes sem fonte adequada, `NUMA_LAB_INTER_FONT` indica arquivo Inter variável obtido de fonte confiável **apenas para a contraprova**; não entra no pacote e sua utilização e hash aparecem na evidência.

O critério automatizado exige: publicação self-contained `linux-x64` a partir do SHA; tar.gz local; SHA-256 conferido; extração preservando permissões e ELF x86-64; processo aberto da extração usando o próprio `libcoreclr.so`; edição via interface visível no arquivo; depois da reabertura, marcador visível no editor e SHA-256 da nota idêntico. Falha, execução incompleta ou timeout não geram PASS. OCR e coordenadas fixas são condicionados ao layout/largura/idioma do laboratório, não a um contrato de UI.

## Observado

Host Debian 13 (trixie), kernel 6.18.64, glibc 2.41, RID linux-x64, SDK 10.0.405. Build sem reaproveitar binários do app. Os três ensaios relevantes foram:

| Condição | Resultado |
| --- | --- |
| Xvfb padrão via socket Unix neste ambiente | **Infra bloqueada.** O pacote compilou, foi extraído e passou SHA-256/ELF; o servidor X virtual não conseguiu criar o socket. O erro `XOpenDisplay failed` aqui não informa se a aplicação funciona. |
| Display virtual autenticado via loopback; fontes padrão do host (Inter estática regular/bold) | **Falha de runtime.** A cópia extraída abortou no layout inicial: `Could not create glyphTypeface`, família Inter, peso DemiBold. O socket e o cliente de teste conectaram; não foi falta de display. As primeiras rodadas usaram builds independentes, então o contraste inicial não isolava a causa. |
| Mesmo tipo de host/display com Inter variável isolada via Fontconfig | **PASS condicionado.** O pacote extraído abriu o cofre sintético, editou `Package.md`, gravou, fechou o processo e reabriu a nota; OCR e inspeção visual confirmaram `PERSISTENCE VERIFIED`. `/proc/<pid>/maps` mostra `libcoreclr.so` da própria extração. |

Evidência da execução que passou (apenas hashes; o laboratório não publica binários e capturas):

- Arquivo tar.gz: 57.980.624 bytes, SHA-256 `b786ca9f07a9f2d317d00764990f80b1990cef1d92ec1e112756f51c4bd3a7a4`. Hash identifica esta execução, não promete artefato reprodutível bit a bit.
- Fixture Inter: SHA-256 `29160a80ff49ddcab2c97711247e08b1fab27a484a329ce8b813d820dc559031`.
- Nota antes/depois do reinício: `c1ae47cd43c36ba5341e7f45f434fcd0f7a46f55cfe5716a0ddacd4f364cf98e` em ambos.
- Captura `04-reabertura.png`: `177f0aace879678bc9b6e1a05e76025b9f24a86ca947cda982b92c53100ad3d6`.
- Dependências de sistema observadas por `readelf`: `libc.so.6`, `libstdc++.so.6`, `libgcc_s.so.1`, dentre outras. Self-contained inclui o runtime .NET nesta extração, não todas as bibliotecas do SO; não indica compatibilidade ampla. O SDK estava instalado neste host para compilar.

## Contraprova: mesmo pacote, resolução de fontes variada

Reextraí **uma única vez** o tar.gz de SHA-256 `b786ca9f…` acima e executei o mesmo `Urbe` extraído para todas as condições. Em cada tripla, mantive o host e o display Xvfb autenticado, usei o mesmo conteúdo de nota em perfis descartáveis, verifiquei abertura da área de trabalho por captura/OCR e registrei saída do processo quando abortou.

- **Inter estática isolada → variável isolada → estática isolada:** os três abriram. O perfil Fontconfig isolado teve os mesmos diretórios auxiliares (DejaVu e Liberation), cache descartável e alias `sans-serif` preferindo Inter. Para a estática, copiei as Inter Regular 400/Bold 700 do sistema para a pasta de fontes de teste; para a variável, apenas a Inter variável previamente identificada. Trocar estática por variável não fez a falha aparecer nem desaparecer nesse controle.
- **Fontconfig padrão → estática isolada → Fontconfig padrão:** os dois lançamentos com configuração padrão abortaram com código 134 e a mesma exceção de `glyphTypeface` DemiBold; o perfil isolado estático abriu no meio. `fc-match sans-serif` registrou famílias diferentes (padrão: OpenAI Sans Regular; isolado: Inter Regular). Isso evidencia dependência do **perfil de resolução de fontes nesse host**, mas não identifica qual parte do perfil, qual arquivo ou qual fallback causa o defeito, nem sua prevalência.

A linha de edição e reabertura completa acima foi rodada sob a fixture variável; as contraprovas deste bloco verificam apenas abertura. A correção do app precisa tolerar configurações normais de fontes, não impor uma variante como diagnóstico prematuro.

## Limite e próximo passo

A etapa de distribuição não está cumprida. É uma prova laboratorial de empacotar, extrair e executar, não instalação de sistema, assinatura, publicação, Wayland, máquina física, login, Android→Linux ou prova completa do Multi. Antes de considerar um pacote Linux pronto, uma frente do app deve reproduzir e corrigir o crash de tipografia em instalação glibc limpa **sem ajuste de fontes no teste**, conferir pelo menos o host mais antigo que se pretende suportar e repetir este teste a partir do formato final de distribuição. Não basta adicionar Inter ao computador de quem testa. O caminho atual de assinatura/publicação continua intocado.

Referência primária da técnica de publicação: [Microsoft Learn: dotnet publish](https://learn.microsoft.com/en-us/dotnet/core/tools/dotnet-publish).
