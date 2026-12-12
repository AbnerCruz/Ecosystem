# Prova B: Aprovar/Recusar pelo aplicativo real (Linux, X11 real), 12/12/2026

**Limite (leia primeiro).** Não é validação em aparelho (NN-017, ADD-0035): é o `Urbe.Desktop` linux-x64 real sob Xvfb, com entrada X11 real (XTEST) e capturas reais. O modelo é o **HTTP roteirizado** dos testes ("SIMULADO"), **não IA real**; loopback, tokens de desenvolvimento, sem TLS, sem credencial real, sem gasto.

**SHAs:** código do aplicativo = binário publicado de `fdb26164f` (de `0f326e5fe` para cá só mudaram harness/docs; o código do app é o mesmo); harness e documentos = o commit que publica esta página. Continuação de `PROVA-B-APP-LINUX.md`.

## Montagem
Harness `tests/eco-sync-mai-numa/ProvaBHarness.cs` reutilizado, com `ECO_PROVAB_APPROVAL=1`: a concessão `numa.notes.write` do agente é criada com `requires_approval=true` (a regra de aprovação **já existente** da Mai; política não relaxada). O modelo lê `lab/course.json` a cada chamada e escreve **uma nota** do curso pedido na interface. O harness só sobe serviços: não escreve notas, não decide aprovações, não usa o cliente do Numa. Conexão de sync e de Mai digitadas na interface.

## Resultados (dois pedidos separados, ambos pela interface)
| Pedido | Passo | Observado | Captura |
|---|---|---|---|
| 1 "Mitose" (tópico "Prófase") | enviar | Chip **"Aguarda você"**, "0 de 1 notas entregues", "Aguarda sua aprovação para escrever “01 Prófase”" com **Aprovar/Recusar/Cancelar** | `a04` |
| 1 | antes de decidir | Servidor eco-sync: só `1 Lab.md`; vault: só `Lab.md` → **nenhuma escrita antes da autorização** | `srv-antes-recusa.txt` |
| 1 | **Recusar** | Servidor e vault **inalterados** (nenhum artefato); Mai: `artifacts: []` | `a05`, `srv-depois-recusa.txt`, `mai-jobs.txt` |
| 2 "Meiose" (tópico "Anáfase") | enviar | "Aguarda você" + Aprovar/Recusar; servidor/vault ainda sem nota | `a06`, `srv-antes-aprovar.txt` |
| 2 | **Aprovar** | Chip **"Pronto"**, "1 de 1 notas entregues"; servidor: `seq 2` autor **`mai-writer`**, `Mai/Curso Meiose/01 Anáfase.md` | `a07`, `srv-depois-aprovar.txt` |
| 2 | recibo | Mai (leitura): artefato `outcome: written`, `seq 2`, `content_sha256 = 7c8d29fd…badf7c7`, igual ao sha256 do corpo no log do servidor | `mai-jobs.txt` |
| 2 | "Sincronizar agora" → botão "01 Anáfase" | Nota chegou ao vault pela Sincronização; aberta pelo cartão; editada na interface ("Minha anotação feita no Numa.") | `a08`, `a09` |
| 2 | fechar (kill -9) e reabrir | Anotação preservada; servidor: `seq 5` autor `tenant-a` (a edição) e a revisão original da Mai (`seq 2`) intacta | `a10`, `srv-final.txt` |

## Achado (não corrigido)
**A-1.** Ao **recusar**, o cartão do pedido vira **"Falhou"** e mostra o código cru `artifacts_unconfirmed: Mai/Curso Mitose/01 Prófase.md`, em vez de dizer que a pessoa recusou. A segurança está correta (nada escrito, nenhum artefato); o defeito é de redação/estado. A causa está no executor da Mai (`Commands.Numa.cs:250`, estado `failed` com o texto técnico quando os artefatos esperados não foram entregues; o modelo roteirizado continua e termina, custando 480 tokens simulados). Distinguir "recusado pela pessoa" exige dado novo do contrato do job ou mudança do estado/semântica da Mai, o que está fora das autorizações desta missão (sem alterar contrato nem modelo de permissões); fica **pendente de decisão**, sem correção local.

## Não provado
Android/iOS/macOS/Windows; IA real; TLS/identidade real; aprovação com várias notas na mesma tela; cancelamento e orçamento pela interface; toque; recusar com o app fechado e reaberto (só nos testes HTTP).

## Reproduzir
Como em `PROVA-B-APP-LINUX.md`, com `ECO_PROVAB_APPROVAL=1` e `lab/course.json` (`{"subject":"Mitose","topics":["Prófase"]}`) trocado a cada pedido.
