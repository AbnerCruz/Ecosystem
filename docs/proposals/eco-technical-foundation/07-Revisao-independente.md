# Revisão independente da primeira rodada

Foi feita por agente distinto, sem autoria, leitura da Issue e da candidata local. Reconstruiu separação de identidade, domínios, grants e continuidade; offline não exige Hub/Mai; jobs remotos usam lease/fencing e checkpoint. Reexecutou L01, confirmou replay e recusa de blob corrompido/ausente, validou a sintaxe do roteiro Mai e conferiu 21 referências Markdown locais da rodada. Não afirmou G1 global, T3, G2, produção ou prova vertical.

| Achado | Tratamento e restante |
|---|---|
| MOD-01 | Os seis modos ResourceRef, três grants, despacho prévio seguro, tentativa versus ACK e `evidence.attach` por revisão agora são declarados no contrato de ensaio; validar por domínio antes de congelar wire. |
| REF-01 | Caminho da implementação MCP de Numa corrigido. Rastreio entre E-IDs, produtos e ECO-X foi iniciado; ainda falta detalhar cada requisito da fatia com contraexemplo, precondição, dependência e evidência. |
| OPS-01 | Candidata separa responsáveis lógicos e explicita limite de roles num processo; falta titular operacional, incidente/restore, limites e comparação do laboratório. |
| LAB-01 | Harness e manifesto do artefato Hub salvos; oráculo de orçamento diferencia reserva parcial de outros erros. Os resultados antigos com código de saída 1 são históricos da primeira execução; repetir versão 42. |
| GATE-01 | Oito decisões ainda não são ADRs aceitos. Para G2, faltam provas, contratos versionados/RACI final, revisão reconstruível pós-evidência; não marcar PR pronto só por ter texto e CI. |

Próxima revisão deve receber o SHA remoto e rerodar os oráculos modificados. Não cumprir fiscalização com autor avaliando o próprio trabalho.

## Revalidação remota

O revisor leu o SHA `37ecf4bec62d9bcc16bdd447f58bef58a183ccb6` no PR #1104 e confirmou as correções documentais de MOD-01, REF-01, OPS-01 e LAB-01, incluindo sources versionados e novos exit codes. Pediu trocar “canônicas” por “definidas no contrato lógico” para não promover candidatas a decisões. Revalidação não repetiu o oráculo 42 ou todas as provas sistêmicas; não muda gates. L07 registrado depois desse SHA é evidência adicional ainda sem repetição independente.

## Incremento L08 — restauração lógica

Revisor distinto da autoria executou quatro rodadas independentes do L08 inicial: fonte 16, snapshot e destino 8, com 8 commits novos enquanto `pg_dump` esperava um lock de tabela; blob ausente e blob alterado recusados. Registro local de 0,054–0,061 s, sem pretensão de desempenho. Sugeriu limitar a observação à tabela de bloqueio, rejeitar Python otimizado e exigir isolamento de host pelo `trust` da fixture. Coordenação incorporou os controles e rerodou o script ajustado com o mesmo resultado. A prova não demonstra artefato recuperável após perda do filesystem de origem, retenção/GC concorrente ou PITR; o plano conserva essas exigências.

## Incremento L11 e desenho da prova vertical

Revisor distinto da autoria reexecutou L11 no PostgreSQL nativo; saída idêntica ao registro. Sequência simples perdeu a atualização no *feed*, não no banco. Contador transacional comprovado somente nesta condição, com todas as escritas pelo mesmo caminho. No plano vertical, a revisão encontrou dois recortes que não bastavam: faltar a sessão jogada/sincronizada depois do ruleset de E-13, e não especificar o oráculo de revogar só a conversa. O plano acrescenta ambos e confirma a barreira antes do commit no cenário separado de revogação de domínio. Revisão de plano não é prova funcional, aprovação de G2 ou revisão da implementação.

## Incremento L12 — persistência do Numa

Revisor distinto rodou os três processos compilados em outro vault descartável e comparou saída idêntica, inclusive hashes. As negativas são regravação com hash antigo e criação com nome ocupado, não disputa transacional multicliente, revogação ou resposta idempotente. Autoria e origem são texto sintético. Não foi bloqueado fisicamente o acesso à rede do processo; os passos locais não chamam serviços. Não foi refeito o build pelo revisor.

## Incremento L13 — pacote sem acesso à origem

Revisor distinto repetiu L13 em diretório descartável novo, saída idêntica. Distinguiu a retenção ordenada da fixture de GC concorrente, e exclusão da origem sintética de perda do host. Sugeriu revalidar pacote depois da remoção e imediatamente antes de restaurar, e limitar variáveis PG do cliente ao loopback configurado. A coordenação aplicou os dois ajustes e repetiu L08 e L13; os oráculos não mudaram. Hashes do pacote conferem integridade, não autenticidade do manifesto.
