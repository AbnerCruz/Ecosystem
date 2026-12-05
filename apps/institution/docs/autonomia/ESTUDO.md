# Prova de autonomia: estudo e lacunas

## Auditoria do que já existia

| Peça | Situação antes |
|---|---|
| Gatilhos (intervalo ≥60 s, diário, evento) | `Worker.Tick`, com chave de deduplicação por disparo |
| Fila e concessões | jobs com lease e fence; `TryClaim`/`RunLeased` retomam após queda |
| Checkpoint | `AgentRunner` grava chamadas pendentes como intent/started/done |
| Idempotência | tabela por chave + principal em `Platform.Execute` |
| Área de trabalho e execução | `files.*`; `exec.run` em bwrap, sem rede, sem segredos |
| Custo | `CostView` (informado, estimado, grátis declarado, desconhecido, parcial) |
| Exportação | `missions.export_package` (ZIP com MISSION.md) |

## Comparação

- **Temporal:** atividades são repetidas na recuperação; a documentação recomenda que sejam idempotentes. Agendamentos têm política de sobreposição (`Skip` é o padrão).
- **OpenHands:** quando o serviço reinicia no meio de uma ferramenta, o SDK interrompe a execução com "A restart occurred while this tool was in progress", porque a ferramenta pode não ser idempotente (issues #19502, #18941, #19927).

Escolha: comandos da plataforma já são idempotentes (chave por chamada). Para programas (`exec.run`), não se repete às cegas: o agente recebe "interrompido" e decide, como no OpenHands, mas a missão continua. A sobreposição de gatilhos segue o padrão do Temporal (pular).

## Lacunas encontradas e corrigidas (testes em `tests/Institution.Tests/AutonomyTests.cs`)

| ID | Lacuna | Correção |
|---|---|---|
| G1 | `exec.run` em andamento na queda seria executado de novo | Na retomada sem registro, devolve `interrupted` e emite `execution.tool_interrupted` |
| G2 | Não havia revisor designado (agente) | `reviewer_id` em `missions.create` (relação `mission_reviewer`, sem mudar o schema); revisor é acordado na entrega; designação não é autoridade (exige `missions.review`) |
| G3 | Gatilho de intervalo podia empilhar execuções | Pula o disparo enquanto a anterior não terminou (`skipped:overlap` na auditoria) |
| G4 | Auxiliar criado por agente sem provedor esperava para sempre (`no_provider`) | Herda provedor e modelo de quem o criou; nenhuma permissão |

Também: o app ganhou chaves em "Seu assistente" para agendar, executar programas e criar auxiliares, cada uma virando permissões visíveis e revogáveis.
