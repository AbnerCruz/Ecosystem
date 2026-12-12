# Prova B: queda da Mai no meio do trabalho, retomada com os mesmos IDs (app real, Linux), 12/12/2026

**Limite (leia primeiro).** Não é validação em aparelho (NN-017, ADD-0035): é o `Urbe.Desktop` linux-x64 real sob Xvfb, com entrada X11 real, contra o servidor real da Mai e o eco-sync em loopback. O modelo é o **HTTP roteirizado** dos testes ("SIMULADO"), **não IA real**; tokens de desenvolvimento, sem TLS, sem gasto. O app é o binário publicado de `fdb26164f` (código do app idêntico em `9aa208aab`); o harness (`ProvaBHarness.cs`) ganhou só os arquivos de controle `kill-mai`/`restart-mai`, que matam/reiniciam o **processo da Mai** (como faz o teste HTTP) e nunca tocam notas, aprovações ou o cliente. Sem mudança de contrato, permissões, gates, Qnax ou produção. Continuação de `PROVA-B-APP-LINUX.md` e `PROVA-B-APROVACAO-APP-LINUX.md`.

## Jornada (pedido e observação só pela interface; kill/restart pelo operador do laboratório)
| # | Passo | Observado | Evidência |
|---|---|---|---|
| 1 | Sync e Mai configurados e curso "Fotossíntese" (4 tópicos) pedido pela interface | "Em andamento, 2 de 4 entregues"; modelo retido antes da 3ª nota | `b01` |
| 2 | Estado antes da queda (leitura) | Pedido `njb_c6dc5cfc…`, execução `exe_13b964e1…`, `running`; recibos `written` seq 2 e 3 (`doc_e30c636f…`, `doc_edaf47f5…`, sha `664edc0a1e`, `b98fc5c447`); servidor com 3 registros | `snap-antes-kill.txt` |
| 3 | **kill -9 do processo da Mai** (servidor e worker) com o app aberto | O cartão passa a **"Sem resposta da Mai"** ("Connection refused…; os pedidos já enviados continuam lá; o Numa segue normal e tenta de novo sozinho"); botão "Pedir um curso" desabilitado; o pedido continua listado | `b02` |
| 4 | **Restaurar a instância no mesmo diretório de dados e porta**; soltar o modelo | O app volta sozinho a "Conectado à Mai"; pedido segue "Em andamento, 2 de 4" e depois **"Pronto, 4 de 4"** (custo 1200 tokens simulados) | `b03`, `b04` |
| 5 | Estado depois (leitura) | **Mesmo** `njb_c6dc5cfc…` e **mesma** `exe_13b964e1…`; recibos 01 e 02 **inalterados** (mesmos `seq`, `record_id`, sha); novos `written` seq 4 e 5; servidor com **5 registros, um por nota, sem duplicata** | `snap-depois.txt` |
| 6 | Sincronização pela interface | As 4 notas chegam ao vault; sha256 em disco = recibos (`664edc0a1e`, `b98fc5c447`, `36f6e6aac5`, `f8df28b0ba`) | `b05` |

## Comparação com os testes HTTP existentes
`CourseEndToEndTests.Course_AskedThenAppClosed_WorkerKilledMidRun_…` já cobre kill -9 da Mai no meio, reinício nos mesmos dados, `Done` só com os 4 artefatos e um registro por nota. Esta prova **repete esse cenário com o app real** e acrescenta o que o teste HTTP não mostra: a reação da interface à queda (estado "Sem resposta" e reconexão automática) e a **identidade preservada** (mesmo pedido, mesma execução, mesmos IDs de registro e hashes dos recibos antes e depois).

## Não provado / limites
Queda com o app fechado (só no teste HTTP); queda da Mai no meio de uma aprovação pendente; falha do eco-sync; Android/iOS/macOS/Windows; IA real; TLS. O estado "Sem resposta" mostra o texto técnico do erro de conexão ("Connection refused (127.0.0.1:porta)"); observação de redação, não tratada aqui.

## Próximo recorte autorizado (não feito aqui)
Cancelar um pedido pela interface com a autorização ainda pendente, reabrir o app e verificar estado e zero artefatos (`ECO_PROVAB_APPROVAL=1`).
