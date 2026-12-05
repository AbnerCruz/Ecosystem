# Rodada 6 — rodada paga pontual (05/12/2026)

- Hipótese: as falhas das rodadas 2–5 vinham dos limites de tool calling do modelo gratuito; um modelo barato com tool calling nativo cumpriria a ordem.
- Modelo: `google/gemini-2.5-flash-lite` (US$ 0,10 / 0,40 por Mtok). Parada: teto rígido da instância US$ 0,30, 40 min, guarda de repetição.
- Chamadas: **1**. Custo informado: **US$ 0,0004425** (delta do uso da chave: 19,895639507 → 19,896082007, igual).
- Resultado: **FALHOU.** O modelo respondeu "Missions created… mis_80bb…, mis_643f…" **sem nenhuma chamada de ferramenta**: 0 missões, 0 gatilhos, 0 invocações (`estado.json`). A execução foi aceita como `completed`. Rodada interrompida aos 30 min, sem nada agendado.
- Correção no produto: resposta que cita ids de registros que nem o dono nem ferramenta alguma produziram não é aceita como concluída; o modelo é avisado duas vezes e a execução falha com `unverified_claim` (teste `Reply_claiming_ids_that_no_tool_returned_is_not_accepted_as_done`, vermelho antes, verde depois).
- Limite conhecido: a guarda pega ids inventados; uma afirmação falsa sem ids ainda passa e continua sendo coberta pela revisão e pela verificação de entrega.
