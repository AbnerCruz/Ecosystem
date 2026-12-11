# Prova A (continuidade offline): jornada real na interface Linux, 11/12/2026

**Escopo e limite (leia primeiro).** Isto **não é a Prova A integral** e **não é validação em aparelho** (NN-017, ADD-0035). A jornada pedida (Android emulador → editar offline → reconectar → Linux mostra o conteúdo) **não pôde ser feita aqui**; o que foi feito é o plano alternativo: edição, fórmula e tabela offline na interface **Linux real** do Numa, num display virtual, com reabertura e captura. Sem login de produção, sem credencial real, sem Qnax, chaves, CI ou infraestrutura tocados.

## Primeiro impedimento exato do emulador Android
Neste ambiente: `/dev/kvm` não existe; `adb`, `emulator`, `avdmanager` e Android SDK ausentes (`ANDROID_HOME` vazio). O emulador do projeto roda só no CI (`android-runtime-smoke`, api 35 x86_64). Não foi tentado instalar/comprar nada.

## O que rodou (comandos)
Base `5de38be73`, Linux 6.18 x64, .NET SDK 10.0.405.
```bash
dotnet publish apps/urbe/csharp/src/Urbe.Desktop/Urbe.Desktop.csproj -c Release -r linux-x64 --self-contained true -o /tmp/provaA/bin   # exit 0, 133 MB
Xvfb :99 -screen 0 1400x900x24 &
# HOME/XDG isolados; vault de laboratório em /tmp/provaA/vault (Lab.md); $XDG_CONFIG_HOME/Urbe/native-vault.json = {"Folder":"/tmp/provaA/vault"}
DISPLAY=:99 HOME=... XDG_CONFIG_HOME=... XDG_DATA_HOME=... /tmp/provaA/bin/Urbe
```
Entrada: eventos X11 reais (XTEST) com `scripts/xdrive2.py` (cliques, teclas, digitação; liga um keycode livre para caracteres acentuados). Capturas: ImageMagick `import -window root`.

## Jornada e resultado (offline: sincronização nunca foi ligada; nenhuma conexão de rede aberta pelo app)
| Passo | Resultado observado | Captura |
|---|---|---|
| Abrir vault de laboratório (1 nota) | Área de trabalho com `Lab` | `01-abertura` |
| Modo Fonte: digitar texto e bloco `calculo` (`preco = 12.5`, `qtd = 4`, `total = preco * qtd`) | Texto na tela; arquivo no disco passou a conter a edição | `03-fonte-editada` |
| Modo Visual | Fórmula calculada: 12,5 / 4 / **50** | `04-visual-formula` |
| `Ctrl+K` → "Tabela de dados" | Paleta de comandos lista o comando | `09-paleta-ctrlk` |
| Criar tabela `Estoque` (`Item*:texto, Preço:número, Qtd:número, Total=Preço*Qtd`) | Criada; coluna Total "calculado". Primeira tentativa com acentos perdidos pelo driver foi **recusada pelo app** ("Tipo de coluna desconhecido em “Preo:nmero”") | `11-tabela-criada` |
| Adicionar linha Caneta, 2,5, 10 | Total **25** | `13-linha-adicionada` |
| Fechar o processo e reabrir | Nota igual (`md5` do arquivo estável) com fórmula = 50 | `15-nota-reaberta` |
| Reabrir "Tabela de dados" | Tabela `Estoque` e a linha Caneta, total 25, persistidas | `16-tabela-reaberta` |

Persistência verificada em disco: `Lab.md` (132 B) com o texto e o bloco; `…/typed-data/<hash>/data.log` com as operações `CreateType` e `Insert` (a tabela fica no armazenamento privado do app, fora do vault, por ADR-0055; "Guardada só neste aparelho").

## Achados de produto (não corrigidos aqui)
- **PA-1 Descobribilidade (CORRIGIDO depois, headless):** o Explorer ganhou os itens "Buscar notas" e "Comandos" (este abre a paleta; teste `Commands_AreReachableFromTheExplorerMenuWithoutAKeyboard`, provado por mutação). Antes: o botão do menu do Explorer "Buscar notas e comandos" abre só a busca de **notas** (rótulo promete comandos). "Tabela de dados" só aparece pela paleta, que só abre por `Ctrl/Cmd+K`; num aparelho de toque não há caminho visível (nenhum chamador de `OpenPalette` fora do atalho). Observado no laboratório local (capturas não guardadas): a busca de notas não lista o comando.
- **PA-2** A pasta de dados tipados resolveu para `<XDG_DATA_HOME>/../Urbe/typed-data` (`/tmp/provaA/Urbe/typed-data`) e não para dentro de `XDG_DATA_HOME`; não investigado.

## O que **não** foi provado (ainda aberto)
Android (emulador ou aparelho) editando offline; reconexão e sincronização entre dois aparelhos pela interface; Linux lendo o resultado de uma edição Android; login real; Prova A integral. A parte de sincronização está coberta só pelos testes automatizados existentes (`eco-sync — servidor, Prova D e Numa sobre HTTP`, loopback) e pelo roteiro anterior em `README.md` (Linux ↔ servidor local). Tudo aqui é headless/virtual.
