# Prova B: aprovação com várias notas pelo aplicativo real (Linux), 12/12/2026

**Limite (leia primeiro).** Não é validação em aparelho (NN-017, ADD-0035): `Urbe.Desktop` linux-x64 real (binário publicado a partir do código de `2bc37fd1a`, com a correção C-1) sob Xvfb, entrada X11 real, servidor real da Mai e eco-sync em loopback, modelo HTTP roteirizado ("SIMULADO", não IA real), tokens de desenvolvimento, sem TLS, sem gasto. Regra de aprovação existente (`ECO_PROVAB_APPROVAL=1`); nada relaxado; sem mudança de contrato, permissões, gates, Qnax ou produção.

## Jornada: curso "Digestão" com 3 notas (Boca, Estômago, Intestino), tudo pela interface
| # | Passo | Observado | Evidência |
|---|---|---|---|
| 1 | Pedido enviado | "Aguarda você", 0 de 3; aprovação para escrever **“01 Boca”**; Mai `waiting-approval`, 0 artefatos; servidor só `Lab.md` | `d01`, `snap-1.txt` |
| 2 | **Aprovar** | Só a 01 escrita (`written`, seq 2, autor `mai-writer`); o cartão passa a pedir aprovação para **“02 Estômago”** (a decisão vale para a nota exata; a 02 ainda não existe no servidor) | `d02`, `snap-2.txt` |
| 3 | **Aprovar** | 02 escrita (seq 3); novo pedido para **“03 Intestino”**; servidor com 2 notas da Mai | `d03`, `snap-3.txt` |
| 4 | **Recusar** a 03 | Nada escrito para a 03; Mai: 2 recibos `written` (01, 02) e **zero** artefato da 03; servidor com as mesmas 2 notas | `d04`, `snap-4.txt` |
| 5 | Sincronizar pela interface | As 2 notas aprovadas chegam ao vault; sha256 em disco (`ba427aac4a`, `b6fafcb39a`) = recibos; a 03 não existe | — |

## Observações
- Cada aprovação é pedida **por nota** e só a aprovada é escrita; recusar a última não desfaz nem duplica as anteriores.
- Ao recusar, o pedido termina **"Falhou"** com `artifacts_unconfirmed: …/03 Intestino.md` (achado **A-1**, já registrado; é da Mai, não alterado aqui). Custo simulado 960 tokens.
- O cartão não mostra mais Aprovar/Recusar em pedido encerrado (correção C-1 do checkpoint 38).

## Não provado
**Orçamento pela interface**: o harness cria só provedor `declared_free`; provar a parada de custo exigiria provedor `priced` e limite no formulário, o que é um recorte próprio (cobertura atual: teste HTTP `BudgetStop_…`). Também não provados: aprovação com o app fechado e reaberto, Android/iOS/macOS/Windows, IA real, TLS.
