# Prova E Web (lab): persistência da sonda browser-wasm

Estudo de 11/12/2026, complementa `EVIDENCE.md`. **Não responde a DEC-0075** (decisão reservada do proprietário); não existe cabeça Web no produto (ADD-0020/ADR-0032: sem nova distribuição web). Tudo vive nesta pasta. **Sem Eco Sync**: nada aqui sincroniza com servidor ou outro dispositivo.

## 1. Auditoria do que existia

| Script | Afirma (de fato) | NÃO afirma |
|---|---|---|
| `smoke.py` | existe `<canvas>` em `#out`; quanto tempo até o canvas e até a captura deixar de ser idêntica ao primeiro quadro; bytes baixados; mensagens de console. Só imprime; **não há `assert`/código de saída** | que a UI está correta (mudança de hash de pixel não diz o que foi desenhado), que o vault abriu, que não houve erro (logs só são impressos, nada falha com `PAGEERROR`) |
| `interact.py` | clica em coordenadas fixas (466,283 / 700,265), digita e tira captura; imprime logs | que o clique acertou o cartão certo (só a captura humana mostra); **que o texto foi gravado** (só "aparece na tela"); que sobrevive a reload (a página nunca é recarregada); sem asserts. Coordenadas frágeis (dependem de viewport/layout) |
| `Program.cs` (sonda) | com `?seed=1` planta `/vault` no FS virtual do Emscripten e `FolderVaultStorage.RestoreAsync` devolve 2 documentos (`PROBE-RESTORE`) | qualquer persistência: o FS é memória e some no reload; sem seed a sonda sobe sem armazenamento |
| `EVIDENCE.md` | fatos de build, tamanho, tempo, falhas de trim/JSON; já declara "a gravação não foi verificada e nunca persiste" | idem; medidas são de Chrome headless em loopback |

Lacunas: nenhuma leitura do conteúdo do arquivo depois da edição; nenhum reload; nenhum controle negativo; nenhuma asserção automática.

## 2. Camada de persistência (só da sonda)

- `browser-probe/wwwroot/main.js`: com `?persist=1`, **antes** do `runMain` (portanto antes do seed) abre o IndexedDB `urbe-lab-vault`, restaura os `.md`/`.json` em `/vault` via `Module.FS` do Emscripten e, a cada 1 s, se o conteúdo de `/vault` mudou, regrava o espelho inteiro no IndexedDB (debounce simples por comparação). Sem `?persist=1` o comportamento é o anterior (memória).
- `browser-probe/Program.cs`: só semeia se `/vault/Bem-vindo.md` ainda não existe; `?dump=1` imprime no console cada `.md` do vault lido com `System.IO` (`PROBE-DUMP caminho :: texto`), ou seja, lido pelo mesmo caminho que o `FolderVaultStorage` usa, não por inspeção do IndexedDB.
- **Não é** o `IUrbeVaultStorage` do produto, não toca `Urbe.Client`, não é pasta real do usuário (IndexedDB é privado à origem; File System Access API continua sem teste e não existe em Safari/Firefox), não trata conflito, apagamento parcial nem múltiplas abas.

## 3. Como reproduzir
```
export PATH=$HOME/.dotnet:$PATH DOTNET_CLI_TELEMETRY_OPTOUT=1
cd docs/proposals/numa-1107-lab/platforms/web-ios-lab
dotnet publish browser-probe -c Release -o out/publish          # ~2 min
(cd out/publish/wwwroot && python3 -m http.server 8771 --bind 127.0.0.1) &
python3 prova_e.py http://127.0.0.1:8771 evidence/prova-e         # ~2 min; usa /usr/bin/google-chrome headless, swiftshader
```
`prova_e.py` usa `launch_persistent_context` com diretórios temporários (apagados no fim) e marca a edição com `EDIT-PROVA-E-7431`.

## 4. Resultado (evidência em `evidence/prova-e/`)

| # | Cenário | Esperado | Obtido |
|---|---|---|---|
| 1 | `?seed=1&persist=1`, abre nota "Calculo", digita a marca, espera 5 s | marca na tela, 5 arquivos gravados no IndexedDB | sim: `prova-e-1-edicao.png`, `1-edita.log` (`PERSIST: gravados 5 arquivos`) |
| 2 | fecha o contexto, reabre o **mesmo perfil**, mesma URL | `PROBE-DUMP` de `Estudo/Calculo.md` contém a marca; UI mostra a marca | **passou**: `PERSIST: restaurados 5 arquivos`; dump `A derivada de $x^2$ e $2x$. EDIT-PROVA-E-7431`; `prova-e-2-reabertura-mesmo-perfil.png` |
| 3 | controle negativo: perfil **novo** | sem a marca | **passou**: `restaurados 0`, texto original; `prova-e-3-perfil-fresco.png` |
| 4 | controle: mesmo perfil do cenário 2, `?persist=0` | sem a marca (camada desligada) | **passou** (dados ainda estão no IndexedDB, mas não são lidos): `4-controle-persist-desligado.log` |
| 5 | controle: perfil novo sem `persist`, edita (5a), reabre (5b) | marca perdida | **passou**: `5b` sem a marca. Limite: o script não captura a tela da edição 5a, então que a edição ocorreu ali se infere por ser o mesmo código do cenário 1 |

`prova-e-resultado.json` resume os booleanos (`2: true`, `3: false`, `4: false`, `5b: false`). As capturas 1, 2 e 3 foram abertas e conferidas: a 1 mostra a marca no editor (modo de edição), a 2 mostra a nota renderizada com a marca depois da reabertura, a 3 mostra a nota original sem a marca.

## 5. Limites (leia antes de citar)
- Chromium (`/usr/bin/google-chrome`) **headless** em Linux x64, WebGL por software (swiftshader), servidor em loopback. **Não é teste em aparelho (NN-017)**; **não é matriz de navegadores** (nenhum Safari, Firefox, mobile); sem assinatura nem publicação.
- Persistência é camada **da sonda** (IndexedDB + espelho de arquivos por JS), não o armazenamento do produto. Prova que o `FolderVaultStorage` existente lê de volta o que o app gravou no FS virtual e que um espelho em IndexedDB sobrevive ao fechamento e reabertura no mesmo perfil, nada além.
- A janela é de ~1 s de debounce: fechar a aba antes disso perde a última edição (testado com 5 s de espera, não com fechamento abrupto). Quota/limpeza de dados do site pelo navegador não testadas.
- Edição por coordenadas fixas de clique (frágil); o conteúdo foi verificado pelo dump em disco virtual, não só pela tela.
- Nenhum Eco Sync, nenhuma rede além do loopback, nenhuma decisão tomada (DEC-0075 segue pendente).
