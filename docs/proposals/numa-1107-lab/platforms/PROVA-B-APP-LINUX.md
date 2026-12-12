# Prova B pelo aplicativo (Linux, X11 real), 12/12/2026

**Limite (leia primeiro).** Isto **não é validação em aparelho** (NN-017, ADD-0035): é o aplicativo real `Urbe.Desktop` (Avalonia, publicado self-contained `linux-x64`) sob Xvfb, com **entrada X11 real (XTEST)** e capturas reais. Não é Android/iOS/macOS/Windows, não é provedor real de IA (o modelo é o **HTTP roteirizado** dos testes, "SIMULADO"), não é TLS (loopback, tokens de desenvolvimento) e não substitui revisão independente nem a Prova B re-executada pela Mai no head. Dados e credenciais só de laboratório.

**SHA do aplicativo:** `fdb26164f49f83600ded7a4e1a6965a757f60b66` (head da branch `claude/festive-keller-whkoy0`; `dotnet publish -c Release -r linux-x64 --self-contained`).

## O que sobe (e o que não faz)
`tests/eco-sync-mai-numa/ProvaBHarness.cs` (opt-in: só roda com `ECO_PROVAB_DIR`) sobe, em loopback: o **eco-sync real** (Kestrel/SQLite, `TestHost`), o **servidor real da Mai** (`institution serve`, SQLite, fila durável) e o **modelo roteirizado** (`ScriptedProvider`). Cria organização, provedor, agente, concessão e vínculo na Mai (setup administrativo) e escreve `info.json` com endereços/tokens de laboratório. **Não escreve notas, não usa o cliente do Numa, não toca o vault.** O modelo fica retido antes da 3ª nota até o arquivo `open-gate` aparecer (para provar "fechar o app durante o trabalho").

## Jornada feita só pela interface
| # | Passo (cliques/teclas X11 reais) | Resultado observado | Captura |
|---|---|---|---|
| 1 | Ctrl+K → "Sincronização"; liga, digita endereço/espaço/token; Salvar | "Tudo sincronizado", sincronização ligada | `s04`* |
| 2 | Ctrl+K → "Pedir à Mai" → Conexão; liga, digita endereço, token, vínculo, agente; "Testar conexão" | "Conexão boa: a Mai reconheceu o token e o vínculo" | `s08` |
| 3 | "Pedir um curso": assunto "Fotossíntese", Iniciante, 4 tópicos digitados; "Enviar pedido" | Pedido "Curso Fotossíntese · Em andamento · 2 de 4 notas entregues", notas "chegam na próxima sincronização" | `s10`, `s12-mid` |
| 4 | **Fechar o app (kill -9 do processo que iniciei) com o trabalho em andamento**; soltar o modelo; a Mai conclui sozinha (~25 s) | Vault do aparelho ainda sem notas (só `Lab.md`) enquanto fechado | — |
| 5 | Reabrir o app | Pasta **Mai › Curso Fotossíntese** com as 4 notas (`01 A luz`…`04 Revisão`) chegadas pela Sincronização, sem ação além de abrir | `s15` |
| 6 | Abrir `02 Cloroplastos` no editor; digitar " Minha anotação feita no Numa." | Texto na tela; arquivo no disco passa a conter a anotação | `s16-open` |
| 7 | **Fechar de novo (kill -9) e reabrir**; abrir a nota | Anotação persistiu; `md5` das outras 3 notas inalterado, só a nota 02 mudou | `s18-reopened-note` |
| 8 | "Pedir à Mai" | Pedido **"Pronto · 4 de 4 notas entregues"**; as 4 notas listadas como abríveis | `s19-job-done` |

\* `s04` mostra o formulário de sincronização preenchido; o token é digitado mascarado.

## Conferências em disco e no servidor (não são injeção: só leitura)
- Disco: `vault/Mai/Curso Fotossíntese/01…04 *.md` com o texto exato do modelo roteirizado (`# 0N …`, `> SIMULADO…`, `Conteúdo da aula N.`).
- Diário do cliente após a edição: `ops` vazio, cursor `c1.8` (nada pendente).
- Servidor eco-sync (pull só leitura): seq 2–5 com autor `mai-writer` (as 4 notas da Mai), seq 6–7 pastas do aparelho, seq 8 `tenant-a` = a nota 02 editada no Numa; a revisão original da Mai segue no log.
- Processo do harness: 1 teste, aprovado (3 min).

## O que ficou provado e o que não
- **Provado (neste ambiente):** o fluxo existe no cliente e funciona de ponta a ponta pela interface: configurar sync e Mai, pedir curso, fechar o app durante o trabalho, a Mai concluir com o app fechado, notas reais e editáveis ao reabrir, edição sobrevivendo a nova morte do processo, e o pedido terminar em "Pronto" só com as 4 notas entregues.
- **Não provado:** Android/iOS/macOS/Windows; IA real; TLS/identidade real; aprovação (`Aprovar/Recusar`), orçamento e revogação pela interface (cobertas só nos testes HTTP `CourseEndToEndTests`); queda da própria Mai com o app aberto; gesto de toque; abrir pelo botão "Abrir a nota …" do cartão (abri pela grade de projetos).
- Observação visual: o vault de laboratório recebeu o primeiro-uso "Ligue suas notas", dispensado com "Entendi".
- Nenhum bloqueio no cliente nem no ambiente; nenhuma correção de produto foi necessária.

## Como reproduzir
```bash
dotnet publish apps/urbe/csharp/src/Urbe.Desktop/Urbe.Desktop.csproj -c Release -r linux-x64 --self-contained -o /tmp/provaB/bin
ECO_PROVAB_DIR=/tmp/provaB/lab dotnet test --project tests/eco-sync-mai-numa/Ecosystem.Sync.MaiNumaTests.csproj -c Release --filter-method "*Lab_ServicesForTheRealApp*"   # em segundo plano; espera lab/ready
# Xvfb :99 -screen 0 1400x900x24; HOME/XDG isolados; native-vault.json aponta o vault; DISPLAY=:99 /tmp/provaB/bin/Urbe
# dirigir com platforms/scripts/xdrive2.py; liberar o modelo: touch lab/open-gate; encerrar: touch lab/stop
```
Capturas em `evidence/prova-b-app/`.
