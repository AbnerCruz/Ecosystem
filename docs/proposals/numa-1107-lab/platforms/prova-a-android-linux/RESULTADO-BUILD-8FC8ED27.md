# Build do laboratório — APK Android x86_64, desktop Linux e servidor

**Fonte dos três artefatos:** `8fc8ed27a3a0c005d6fee2c004bc2a199ac497d1` do #1108, checkout descartável limpo antes/depois; inclui o ajuste de fontes Linux do checkpoint 25. O [manifesto local](build-manifest-8fc8ed27.json) registra o SHA e os hashes dos três arquivos produzidos. Não é assinatura de distribuição nem atestado de cadeia de build.

O wrapper `build-prova-a.sh` rodou com `-m:1 -p:BuildInParallel=false -p:UseSharedCompilation=false` nos três comandos `dotnet publish`. A limitação a um nó contornou a falha local de restore sem diagnóstico de projeto (0 erros reportados). SDK .NET 10.0.405, workload Android 36.1.2, Platform 36 e Build Tools 36.1.0 do catálogo oficial. JDK Temurin 21.0.13.1 verificado por SHA-256; o Java pré-instalado era JRE e faltava `jar` (XA5300). Saídas:

- APK de laboratório `app.urbe.nativepreview-Signed.apk`, **54.275.751 bytes**, Debug com `UrbeEmulatorBuild=true` e `EmbedAssembliesIntoApk=true`. `aapt2` informou só `x86_64`; `apksigner` verificou esquemas v2/v3 da assinatura de debug. Não é APK ARM64 nem release.
- Numa Desktop Linux autocontido (`linux-x64`) e `Ecosystem.Sync.Server.dll` publicados pela compilação local.

**Jornada ainda não validada neste checkpoint.** A criação de AVD novo foi recusada por espaço para a partição de dados (7.372,80 MB exigidos; 4.983,58 MB disponíveis no volume temporário). A cópia isolada de AVD sintético já inicializado passou desse controle em TCG, mas o primeiro processo combinado foi encerrado pelo host antes de reportar `sys.boot_completed`. A causa do encerramento não foi confirmada. Próxima tentativa em sessão isolada única (emulador, ADB, Xvfb e Numa juntos) após devolver só a cópia temporária do toolchain à memória. Nada de instalação em aparelho, login real, tabelas ou Prova A integral comprovados.

**CI:** na consulta dos runs existentes desse SHA, não havia `urbe-checks`; os runs push visíveis eram consistência, Instituição e eco-sync. Nenhum workflow novo foi disparado.
