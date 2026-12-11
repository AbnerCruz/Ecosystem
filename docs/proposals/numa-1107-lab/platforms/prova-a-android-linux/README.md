# Prova A: nota do Android emulador ao Linux

Runner guiado de laboratório, uma fatia da [#1107](https://github.com/AbnerCruz/Ecosystem/issues/1107).
**Não é a Prova A integral, validação em aparelho, login real, nem prova de sincronização de tabelas.** Não altera produto, CI, configurações de produção ou vaults de pessoas. Base inspecionada: #1108, SHA 1e51b3174ea77be19ce4b90cbdfe4879caba5b3c.

## Preparação

Use Linux com .NET 10, workload Android, SDK Android, JDK, Python 3.11+, ADB e um emulador x86_64 descartável já iniciado, com visualização e interação nas janelas Android e Linux. O roteiro não instala SDK, não dispara o CI e não aceita celular físico. Use uma instância sem prévia já instalada; não desinstale prévias de uma instância compartilhada.

Compile os três programas **na mesma revisão de código** do #1108; não use o APK ARM64 de distribuição. Na raiz de um checkout limpo dessa revisão:

    SHA=$(git rev-parse HEAD)
    BIN=$(mktemp -d)
    dotnet publish apps/urbe/csharp/src/Urbe.Android/Urbe.Android.csproj -c Debug \
      -p:UrbeEmulatorBuild=true -p:EmbedAssembliesIntoApk=true -o "$BIN/android"
    dotnet publish apps/urbe/csharp/src/Urbe.Desktop/Urbe.Desktop.csproj -c Release \
      -r linux-x64 --self-contained true -o "$BIN/linux"
    dotnet publish platform/eco-sync/src/Ecosystem.Sync.Server -c Release -o "$BIN/server"
    adb devices -l

Execute o runner a partir da branch do laboratório ou forneça o caminho absoluto do arquivo. Substitua o serial de exemplo pelo emulador descartável e confira o nome do APK gerado:

    python3 docs/proposals/numa-1107-lab/platforms/prova-a-android-linux/prova-a-android-linux.py \
      --apk "$BIN/android/app.urbe.nativepreview-Signed.apk" \
      --desktop "$BIN/linux/Urbe" \
      --server "$BIN/server/Ecosystem.Sync.Server.dll" \
      --serial emulator-5554 --source-sha "$SHA" --output "$BIN/resultados"

O SHA informado pelo operador e o hash dos artefatos são registrados; o runner **não** atesta sua proveniência. Use o mesmo checkout limpo e arquive o log de build separadamente para esse vínculo. Não redirecione a sessão interativa para um log público: o terminal mostra as credenciais sintéticas, específicas da execução. Não use credenciais reais.

## O que roda

- Inicia Kestrel + SQLite reais e efêmeros, restritos a loopback, com um espaço vazio e dois tokens sintéticos. Não encaminha chamadas a serviços externos.
- Instala a prévia x86_64 depurável num emulador limpo, com fixture sintética, reutilizando a abertura de cofre de teste do Android. Lança o Numa Linux real com HOME/XDG novos. O operador liga o sync dos dois pela UI. O runner exige **baseline**: nota do Android persistida no cofre Linux e recebida pelo servidor com autoria Android.
- Retira a ponte ADB, edição e gravação pela **UI Android**; o runner verifica a edição no disco do Android e **ausência do marcador** no Linux e no servidor. Ainda sem ponte, encerra e reinicia a prévia Android, pede confirmação do marcador na interface e repete os controles. É offline em relação ao servidor de sync, não mede o modo avião do sistema.
- Repõe a ponte, manda sincronizar pelas **duas interfaces** e pede inspeção visual no Linux. Verifica no arquivo Linux e no registro do servidor que a revisão chegou uma vez, com mesmo ID e autoria. Pede uma segunda sincronização sem edições e verifica de novo que não houve duplicata. Numa máquina de revisão, capture a janela Linux mostrando a mesma nota (não a área de trabalho inteira).
- Salva estado alcançado e hashes em result.json e duas capturas Android em evidence/. Não envie private/ (log e banco descartáveis) junto da evidência. Restaura a ponte usada, encerra só os processos que iniciou e desinstala apenas a prévia que acabou de instalar.

Por que ponte ADB: a segurança de rede do Android aceita 10.0.2.2 para desenvolvimento, mas o validador de conexão do Numa em NoteSyncConnection.Problem só aceita HTTP se Uri.IsLoopback; 10.0.2.2 seria recusado pela própria UI. Usamos localhost via adb reverse, sem desativar as checagens, e removemos a porta reversa como intervenção de perda de conectividade. Referências internas: [smoke Android](../../../../../apps/urbe/csharp/tools/android-e2e.sh), [contrato HTTP](../../../../../platform/eco-sync/contract/eco-sync-wire.v1.md), [prova parcial Linux](../PROVA-A-LINUX.md). A passagem parte do fluxo existente em vez de mudar o produto para facilitar o teste.

## Validação do roteiro, separada da jornada

    cd docs/proposals/numa-1107-lab/platforms/prova-a-android-linux
    python3 -B -m unittest -v test_prova_a.py

Resultado local: 4 testes do oráculo e do pré-voo passaram. A prévia ARM64 real foi recusada com exit 2 antes de abrir o emulador. Esses controles não executam o Numa. A jornada completa deste runner **não rodou**: ambiente sem APK x86_64 e sem workload/SDK Android completo; a alternativa via TCG não torna compatível a prévia ARM64. O CI existente do #1108 comprova a execução do smoke de vídeo em seu próprio emulador, não disponibiliza esse APK x86_64 como artefato e não fez este caminho. Próximo passo: compilar/preservar o APK debug da revisão exata num ambiente Android preparado e rodar o roteiro com revisão independente.
