# Prova A: nota do Android emulador ao Linux

Runner guiado de laboratório, uma fatia da [#1107](https://github.com/AbnerCruz/Ecosystem/issues/1107).
**Não é a Prova A integral, validação em aparelho, login real, nem prova de sincronização de tabelas.** Não altera produto, CI, configurações de produção ou vaults de pessoas. Base inspecionada: #1108, SHA 1e51b3174ea77be19ce4b90cbdfe4879caba5b3c.

## Preparação

Use Linux com .NET 10, workload Android, SDK Android, JDK, Python 3.11+, ADB e um emulador x86_64 descartável já iniciado, com visualização e interação nas janelas Android e Linux. O roteiro não instala SDK, não dispara o CI e não aceita celular físico. Use uma instância sem prévia já instalada; não desinstale prévias de uma instância compartilhada.

Compile os três programas **na mesma revisão de código** do #1108; não use o APK ARM64 de distribuição. Abra um checkout descartável, limpo e no SHA exato. O wrapper reproduz os flags de build existentes, verifica o SHA e a limpeza antes e depois e emite o caminho dos três artefatos e do manifesto.

    SHA=1e51b3174ea77be19ce4b90cbdfe4879caba5b3c  # substitua se a revisão verificada for outra
    bash /caminho/do/laboratorio/build-prova-a.sh /caminho/do/checkout-do-numa "$SHA"
    adb devices -l

Substitua BIN pela pasta emitida no build e ajuste o serial/nomes conforme a saída:

    python3 docs/proposals/numa-1107-lab/platforms/prova-a-android-linux/prova-a-android-linux.py \
      --apk "$BIN/android/app.urbe.nativepreview-Signed.apk" \
      --desktop "$BIN/linux/Urbe" \
      --server "$BIN/server/Ecosystem.Sync.Server.dll" \
      --serial emulator-5554 --source-sha "$SHA" --build-manifest "$BIN/build-manifest.json" \
      --output "$BIN/resultados"

O runner recalcula os hashes dos três arquivos e recusa divergência de SHA, artefatos ou formato. Isso vincula os arquivos ao **manifesto local não assinado**, não constitui atestado de fornecedor, nem prova do conjunto de dependências. Sem manifesto, a origem fica **autodeclarada pelo operador**, mesmo com hashes. Em ambos os casos o nível é `partial_notes_lab_only` e `proof_a_integral` permanece falso. Não redirecione a sessão interativa para um log público: o terminal mostra credenciais sintéticas e específicas da execução. Não use credenciais reais.

## O que roda

- Inicia Kestrel + SQLite reais e efêmeros, restritos a loopback, com um espaço vazio e dois tokens sintéticos. Não encaminha chamadas a serviços externos.
- Instala a prévia x86_64 depurável num emulador limpo, com fixture sintética, reutilizando a abertura de cofre de teste do Android. Lança o Numa Linux real com HOME/XDG novos. O operador liga o sync dos dois pela UI. O runner exige **baseline**: nota do Android persistida no cofre Linux e recebida pelo servidor com autoria Android.
- Encerra o processo do aplicativo Android, retira a ponte ADB, exige que uma nova conexão do emulador ao servidor seja recusada com `toybox nc`, reabre e então permite edição/gravação pela **UI Android**; o runner verifica a edição no disco do Android e **ausência do marcador** no Linux e no servidor. Ainda sem ponte, encerra e reinicia a prévia Android, pede confirmação do marcador na interface e repete os controles. É offline em relação ao servidor de sync, não mede o modo avião do sistema.
- Repõe a ponte, manda sincronizar pelas **duas interfaces** e pede inspeção visual no Linux. A edição pela interface Android e a inspeção da interface Linux ficam explicitamente registradas como confirmações do operador, não verificações automáticas. Verifica no arquivo Linux e no registro do servidor que a revisão chegou uma vez, com mesmo ID e autoria. Pede uma segunda sincronização sem edições e verifica de novo que não houve duplicata.
- Salva em `evidence/result.json` separadamente: origem do build, checagens automáticas de **arquivo** e **servidor**, atestações de UI do operador, e situação das capturas. Salva dois PNGs do Android. Em sessão X11 com `xdotool`, `xprop` e ImageMagick disponíveis, tenta capturar somente uma janela associada ao PID do Numa Linux recém-aberto; se faltar ferramenta, display ou associação inequívoca, registra a ausência e não usa captura da tela inteira. Em display dedicado e descartável, `--isolated-x11-capture` habilita o fallback `xwininfo` se `xdotool` não estiver instalado. A captura, quando disponível, é imagem para revisão independente, não reconhecimento automático do conteúdo da UI. Não envie private/ (log e banco descartáveis) junto da evidência. Restaura a ponte usada, encerra só os processos que iniciou e desinstala apenas a prévia que acabou de instalar.

Por que ponte ADB: a segurança de rede do Android aceita 10.0.2.2 para desenvolvimento, mas o validador de conexão do Numa em NoteSyncConnection.Problem só aceita HTTP se Uri.IsLoopback; 10.0.2.2 seria recusado pela própria UI. Usamos localhost via adb reverse, sem desativar as checagens, e removemos a porta reversa como intervenção de perda de conectividade. Referências internas: [smoke Android](../../../../../apps/urbe/csharp/tools/android-e2e.sh), [contrato HTTP](../../../../../platform/eco-sync/contract/eco-sync-wire.v1.md), [prova parcial Linux](../PROVA-A-LINUX.md). A passagem parte do fluxo existente em vez de mudar o produto para facilitar o teste.

## Validação do roteiro, separada da jornada

    cd docs/proposals/numa-1107-lab/platforms/prova-a-android-linux
    python3 -B -m unittest -v test_prova_a.py

Resultado local: 10 testes do oráculo, pré-voo e níveis de evidência passaram; sintaxe do wrapper conferida com `bash -n`. A prévia ARM64 real foi recusada com exit 2 antes de abrir o emulador. Esses controles unitários não executam o Numa. Separadamente, o helper de captura foi executado sobre o Numa Linux real (1e51b317) em display X11 descartável e autenticado, com cofre sintético e sem sync. [Captura de pré-voo Linux](linux-capture-preflight.png), 1190×790, SHA-256 `a1a8ff6659179fbdaf50079ad4e721963097f5d6003b56ae68d7a985967aea9f`: é apenas evidência de que o helper capturou a janela do processo exato, e não a jornada. A jornada completa deste runner **não rodou**: ambiente sem APK x86_64 e sem workload/SDK Android completo; a alternativa via TCG não torna compatível a prévia ARM64. O CI existente do #1108 comprova a execução do smoke de vídeo em seu próprio emulador, não disponibiliza esse APK x86_64 como artefato e não fez este caminho. Próximo passo: compilar/preservar o APK debug da revisão exata num ambiente Android preparado e rodar o roteiro com revisão independente.

## Atualizações de bancada (11 dez 2026)

O legado da primeira rodada não é o estado atual: foram compilados APK x86_64, Linux e servidor com proveniência local. No reteste do transporte `51290c0`, veja [a contraprova de isolamento](RETESTE-51290C0-CONTROLE-OFFLINE.md) e [o ensaio que observou a edição na UI Linux](reteste-51290c0-isolado/README.md). O oráculo atual mantém presa a revisão inicial, aceita revisões intermediárias legítimas depois de voltar a ponte e rejeita qualquer avanço do documento de teste enquanto sem ponte.
