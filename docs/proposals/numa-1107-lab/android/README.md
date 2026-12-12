# Prova A (ECO-1107): continuidade offline Android para outra plataforma

Evidência de estudo. **Não altera código de produto** (`apps/**`, `platform/**`, `ecosystem.json` intocados). **Nada aqui é validação em aparelho (NN-017)**: o que rodou é um substituto headless do head Android, descrito com precisão abaixo. O CI do GitHub e este laboratório não substituem o teste no aparelho.

## 1. O que o container permite (verificado)

| Item | Resultado |
|---|---|
| `dotnet workload list` ao iniciar | vazio. Ao longo da sessão **outro processo no mesmo container** instalou o workload `android` (manifesto 10.0.400, `Microsoft.Android.Sdk.Linux`, runtimes 36) e um SDK Android em `/tmp/claude-0/s/392963400872/scratchpad/androidsdk` (platforms `android-36`, build-tools `36.0.0`, platform-tools; **sem emulador e sem system image**) e gerou `app.urbe.nativepreview(-Signed).apk` em `apps/urbe/csharp/src/Urbe.Android/bin/Release/net10.0-android/`. Eu não compilei o Urbe.Android (para não disputar `obj/`); apenas constatei os artefatos. |
| `ANDROID_HOME`, `adb` no PATH, emulador, `/dev/kvm` | ausentes (`/dev/kvm` inexistente). **Emulador é impossível aqui** (sem KVM, sem system image): um APK compila mas não pode ser executado. |
| CI (`urbe-checks.yml`, job `android-runtime-smoke`) | roda em ubuntu com KVM, emulador API 35 x86_64 e `tools/android-e2e.sh`. No run `48605121188` (PR do #1107) o job terminou `success` e publicou os artefatos `urbe-native-preview-android` (APK, ~48 MB) e `urbe-android-runtime-smoke` (capturas, vídeo, logcat). **O que ele exercita:** instala o APK de emulador (`UrbeEmulatorBuild`), copia um vault de exemplo para os arquivos privados do app (`run-as`), confere que as notas aparecem, abre uma publicação em vídeo no Estúdio e a reproduz (gravada), vai para o Home e volta (ciclo de vida). **Não exercita sincronização, conta, token, servidor nem edição offline**: `grep -i sync` em `android-e2e.sh` não encontra nada. É evidência de emulador, não de aparelho (o próprio script diz que o teste no moto g32 é do proprietário). |
| Rota possível para um e2e de sync em emulador (proposta, não feita) | o build de emulador já recebe um vault via `run-as`; faltaria um servidor eco-sync alcançável do emulador (`10.0.2.2`) e scripts de `input`/`uiautomator` para a tela Sincronização. Exigiria KVM (só CI). |

## 2. O que foi rodado: substituto headless fiel

`AndroidJourneyLab` (xUnit v3 + Avalonia.Headless/Skia) usa o **`MainView` real** do `Urbe.Client`, sobre vaults de pasta reais (`FolderVaultStorage`), com **janela de celular 412x860** e uma de desktop 1280x800, e fala por **HTTP real** (Kestrel + SQLite em arquivo, loopback) com o **servidor eco-sync real** (`TestHost`, mesmo padrão de `tests/eco-sync-numa`). Cada "aparelho" tem sua pasta de dados do app (onde ficam servidor, espaço e token; nunca no vault). "Offline" = servidor **parado** (conexão recusada); "reconectar" = **o mesmo servidor reiniciado** na mesma porta e no mesmo banco. O desktop é um segundo `MainView`/vault de pasta (não é o app Windows).

"Criar conta": o servidor de desenvolvimento só tem tokens **estáticos** em memória (`DevStaticTokenResolver`, `Principals.cs`); não há cadastro (a identidade real é decisão aberta, ADR-0053). A "conta" é o registro de um token com acesso `rw` a um espaço (`host.Tokens.Add(...)`). Foi o que se fez; não existe fluxo de criação de conta para provar.

### Comandos exatos

```bash
export PATH=$HOME/.dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1
cd docs/proposals/numa-1107-lab/android
dotnet build -c Release
LAB_SHOTS=$PWD/screens dotnet bin/Release/net10.0/AndroidJourneyLab.dll   # capturas em screens/, roteiro em journey.log
# um teste só: dotnet bin/Release/net10.0/AndroidJourneyLab.dll -method "*Journey*"
```

SDK 10.0.405, runtime 10.0.16, Linux x64, Avalonia 12.1.3. Commit de produto sob teste: `1b877f0` (HEAD da branch no início).

### Roteiro e resultado (3 testes, todos PASS; 10 execuções seguidas e mais 8 depois: 0 falhas)

`Journey_Account_OfflineCreateAndEdit_Reconnect_SameNotesOnDesktop`:

1. Registra o token da "conta" no servidor. O phone abre um vault com 1 nota (`Bem-vindo.md`), sincronização desligada (`screens/01`). Abre o diálogo real Configurações > Sincronização (`screens/02`; o diálogo é aberto e fechado, mas **os campos não foram digitados**: foi chamado `MainView.ApplySyncSettings`, que é o que o botão Salvar chama via `SyncSettingsHost.Apply`).
2. Liga a sincronização: primeira sincronização OK, linha "Tudo sincronizado" (`screens/03`).
3. **Servidor parado.** O phone cria `Ideia offline.md` e `Viagem/Roteiro.md` (com acentos e emoji) e edita `Bem-vindo.md`. Estado: "4 alterações para enviar · sem conexão" (`screens/04`).
   - 3b. **"Morte do processo" simulada**: o worker é parado, a janela fechada e um **novo `MainView` abre as mesmas pastas** com o servidor ainda parado. As 4 alterações pendentes sobrevivem (diário em disco) (`screens/05`).
   - 3c. Segunda edição de nota já pendente, ainda offline.
4. **Servidor religado** (mesma porta, mesmo banco) e `ReturnFromBackgroundAsync` (o gancho de "voltou ao primeiro plano"). Fases observadas: `Pending > Syncing > Pending+offline > ... > UpToDate`. Fecha em "Tudo sincronizado" (`screens/06`).
5. **Desktop** (vault vazio, mesma conta e espaço) recebe as 3 notas: mesmos caminhos, **bytes idênticos** aos do phone (inclui a segunda edição offline e a edição de `Bem-vindo.md`) e **mesmos ids** (`.urbe/notas.json`; os ids foram impressos em `journey.log`) (`screens/07`).
6. Sentido inverso: o desktop edita `Viagem/Roteiro.md`; o phone recebe após voltar ao primeiro plano (`screens/08`).

`WrongToken_ShowsErrorNotSilentLoss_AndLocalNotesStay`: token inexistente gera fase `Error` com a mensagem "O servidor não aceitou o token (401). Confira o token em Sincronização." e a nota local fica intacta (`screens/09`).

`AndroidSyncStorageLayout_PerVaultPrivateFolder_OffByDefault_CreatedOnlyOnWrite`: nível de interface do desenho de `AndroidVaultStorage.OpenSyncStorage` (AndroidVaultStorage.cs:73): `files/sync/<sha256(tree)>` por vault, desligado por padrão, nada criado antes da primeira escrita, vault vizinho isolado, opt-in persistente entre "processos". **A classe Android em si não foi compilada nem executada**; replica-se a construção de `FolderAssistantStorage` com o mesmo cálculo de chave (`ReaderSessionCatalog.VaultKey`).

### Capturas (revistas)

`screens/` (phone 412x860): 01 sync desligado; 02 diálogo Sincronização; 03 sincronizado; 04 "4 alterações para enviar · sem conexão" em cinza; 05 igual após reabrir; 06 "Tudo sincronizado" em verde; 08 após edição do desktop; 09 "Erro na sincronização" em vermelho. 07 é do desktop (1280x800) com as 3 notas no Explorer e na Área de trabalho. Observação visual: no phone o Explorer aparece como gaveta sobre a Área de trabalho (as capturas mostram a gaveta e o fundo escurecido); o estado de sincronização fica sempre visível logo abaixo do nome do vault. As capturas são do renderizador Skia headless, não de um display Android.

## 3. Achados (produto; NÃO corrigidos)

**D1 (risco, a verificar em aparelho): dois motores sobre o mesmo diário de sincronização travam em laço de erro, e o `MainView` não para o worker ao ser desanexado.** Reprodução: no primeiro desenho do laboratório a janela do phone foi só fechada e um novo `MainView` aberto nas mesmas pastas (o worker do antigo seguiu vivo). Em 3 de 6 execuções a reconexão nunca terminou: fase `Error` ("A sincronização parou: Não foi possível gravar o diário de sincronização.", `SyncJournal.cs:134`) repetida indefinidamente, `Pending = 2`, sem recuperação em 30 s. Causa: `MainView.OnDetachedFromVisualTree` (`MainView.cs:2016`) não para `_syncCoordinator` (só `StartNoteSync` o faz, `MainView.NoteSync.cs:69`), e a invariante "um motor por diário" não é imposta pelo armazenamento. No produto real isso só ocorre se o Android criar um segundo `MainView` no mesmo processo (`single.MainView = CreateMainView()`, `UrbeApp.cs:66`) enquanto o primeiro está vivo, por exemplo recriação da Activity com o processo vivo. A Activity trata mudanças de configuração sem recriar, então a chance é menor, mas **não foi verificada**. O laboratório agora para o worker antes de reabrir (isso é "reinício gracioso", não morte de processo). Quando o laboratório passou a parar o worker: 0 falhas em 18 execuções.

**D2 (observação, não defeito comprovado): sem `https` não há garantia em Android.** O diálogo avisa "Prefira endereços https". O projeto declara `INTERNET` (`MainActivity.cs:12`) mas não encontrei `usesCleartextTraffic` nem configuração de segurança de rede; se o `HttpClient` usado no Android respeita a política de tráfego em texto claro, um servidor dev em `http://` não funcionaria no aparelho. Não verificado (depende do manipulador HTTP em uso e do aparelho).

**D3 (observação): conta.** Não há criação de conta, login nem revogação por UI; só token estático colado em Sincronização (ADR-0053 aberta). Não é defeito.

## 4. LIMITAÇÕES (o que exige aparelho ou emulador)

Tudo abaixo **não foi provado** e não pode ser inferido deste laboratório nem do CI:

- O **head Android** (`Urbe.Android`) não foi executado: nem aparelho, nem emulador (sem KVM/system image). Nenhuma verificação do `AndroidVaultStorage` real (leitura/escrita por **SAF** `content://`, permissões persistentes da pasta, `DocumentFile`, lentidão do provedor, nomes e maiúsculas, arquivos grandes). O laboratório usa `FolderVaultStorage` (sistema de arquivos POSIX).
- **Ciclo de vida real**: morte de processo pelo sistema (low-memory kill), `onPause/onStop/onDestroy`, retorno do Home, recriação de Activity. Aqui só se simulou "fechar e abrir de novo na mesma pasta".
- **Doze / App Standby / economia de bateria / restrições de rede em segundo plano**: o worker não foi observado com o aparelho dormindo; o app só sincroniza com o app em primeiro plano ou no gancho de retorno; ninguém provou que o Android permite rede em segundo plano.
- **Rede real**: "offline" aqui é conexão recusada em loopback. Não foram testados modo avião, troca Wi-Fi/dados, captive portal, DNS, TLS/certificados, timeouts de uma rede ruim, nem resposta perdida no meio (existe teste de resposta perdida em `tests/eco-sync-numa`, sem aparelho). Servidor em `http` loopback sem TLS.
- **Toque, teclado virtual/IME, layout em tela real, desempenho percebido, instalação/atualização do APK**: não avaliados (NN-017). A captura é o render Skia headless em 412x860, não a densidade nem as áreas seguras de um aparelho.
- O diálogo Sincronização não foi preenchido por digitação/toque; o botão Salvar não foi clicado (usou-se `ApplySyncSettings`).
- O "desktop" é outro `MainView` headless sobre pasta, não o app Desktop/Windows nem o Obsidian.
- Servidor e token são de **desenvolvimento** (tokens estáticos, sem TLS, sem expiração). Nada disso vale para produção.
- Concorrência real de dois aparelhos editando a mesma nota, conflitos (`Conflict`) e renomeações não foram exercitados aqui (há cobertura em `tests/eco-sync-numa` e nos testes do Urbe); este laboratório cobre o caminho feliz offline, reabertura e inverso.
- Instabilidade por carga: durante a sessão o container esteve com carga alta (load average ~17, build Android de outro processo). Os testes usam esperas de até 30 s e passaram em todas as execuções finais.
