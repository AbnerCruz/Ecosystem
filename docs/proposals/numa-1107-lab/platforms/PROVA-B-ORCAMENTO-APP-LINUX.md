# Prova B: limite de custo pelo aplicativo real (Linux), 12/12/2026

**Limite (leia primeiro).** Não é validação em aparelho (NN-017, ADD-0035): `Urbe.Desktop` linux-x64 real sob Xvfb, entrada X11 real, servidor real da Mai e eco-sync em loopback, modelo HTTP roteirizado ("SIMULADO", não IA real). O provedor é `priced` com **preços simulados** (10/20 por Mtok, mesmos do teste HTTP `BudgetStop_…`): nada é cobrado, não há provedor pago nem despesa. Sem mudança de contrato, permissões, gates, Qnax ou produção.

## Jornada
| # | Passo | Observado | Evidência |
|---|---|---|---|
| 1 | Formulário "Pedir um curso": Fotossíntese, 4 tópicos e **limite digitado na interface** ("0.0125 USD") | Pedido enviado | `e01` |
| 2 | Execução | Chip **"Parou no limite"**, "1 de 4 notas entregues", "Parou no limite de custo do pedido. Quem administra a Mai pode aumentá-lo.", custo 0,0028 USD; Mai `blocked`, **1** recibo `written`; servidor com 1 nota | `e02`, `snap-parou.txt` |
| 3 | Aguardar parado (8 s) | Estado **idêntico**: não escreve mais nada enquanto parado | `e03`, `snap-parado-8s.txt` |
| 4 | O dono da Mai **aumenta o limite** (operação de laboratório `resources.adjust`, a mesma do teste HTTP; o Numa não tem controle para isso, por desenho: "Quem administra a Mai pode aumentá-lo") | Mai retoma o **mesmo pedido/execução**; recibo 01 inalterado; novos `written` 02, 03, 04; **Pronto, 4 de 4**; custo 0,014 USD; servidor com 4 notas da Mai, sem duplicata | `snap-concluido.txt`, `e05` |
| 5 | Sincronizar pela interface | 4 notas no vault; sha256 em disco (`664edc0a1e`, `b98fc5c447`, `36f6e6aac5`, `f8df28b0ba`) = recibos | — |

## Observações
- A parada ocorreu após 1 nota com limite 0,0125 (a Mai reserva o custo máximo de cada chamada antes de executá-la). O ponto exato é regra do executor, não do Numa.
- A tela não se atualiza no mesmo instante em que a Mai conclui (depende do próximo poll do diálogo); ao reabrir, mostra "Pronto". Observação, sem correção.
- O botão que o harness usa para aumentar o limite é **operador da Mai**, fora do Numa; o Numa só mostra o estado e orienta.

## Não provado
Limite com app fechado; combinação com aprovação; limite em moeda diferente; Android/iOS/macOS/Windows; IA real e preços reais; TLS.
