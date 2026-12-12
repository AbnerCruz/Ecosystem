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

## Confronto de reconstruibilidade — antes do plano consolidado

Revisor independente da autoria do conjunto (com contato anterior com L11/08, portanto não cego) reconstruiu primeiro a direção a partir de `MANIFEST.md`, `AGENTS.md`, `ecosystem.json`, `ROADMAP.md`, DEC-0072/ADD-0038, ADR-0033/0052, §10, Eco 12–18 e provas canônicas; depois leu a candidata remota `f15ae21`. Conseguiu descrever a separação dos cinco domínios e das três autorizações (conversa, domínio, divulgação ao modelo), a primeira jornada e o que distingue E-13 e E-14. Não aprovou T3/G2: havia escopo circular no plano, estado agregado desatualizado, e faltavam prova causal, responsáveis operacionais e contrato de autorização/recibo em dois domínios.

| Achado | Tratamento |
|---|---|
| REC-01: 04 agrupava aceites de apps inexistentes como se fossem pré-G2; 05 misturava modelo pago/worker geral à primeira fatia. | 04 e 05 distinguem preparação de aceite real. A [ordem executável](17-Plano-executavel.md) faz G2 por fatia, preserva autorização de produção e mantém E-13/E-14 após implementação. |
| REC-02: 04 repetia estado de 09 sem L09-b, L14/L15 e recortes posteriores. | [09](09-Rastreabilidade.md) é referência individual; 04 agora é síntese com escopo abreviado e link. |
| REC-03: antes do efeito e na entrega não bastam se a autoridade estiver atrasada; falta cruzar recibos. | [L16](15-Autorizacao-e-entrega.md) e [10](10-Recibo-cruzado.md) distinguem contrato e prova atual. Próximo ensaio isolado é ordenar revogação/commit/retorno e perder ACK entre duas autoridades controladas. Uma revisão de grant na mesma fronteira do efeito ou autorização confirmada por política é candidata; não declarar efeito linearizável a partir de duas checagens. |
| REC-04: confundia readiness de iOS, PSP ou worker com direção documental. | Plano declara a superfície e operação essencial, validação específica por canal e rollback. Inspeção independente da distribuição confirmou lacunas em instalador real, direitos, web storage, provedores e responsáveis. Teste de dispositivo não é bloqueio universal; nunca inferir evidência que não existe. |

Precedência confirmada: Hub como usuário/catálogo na DEC-0072/ADD-0038 prevalece sobre descrições antigas de controle central; PostgreSQL remoto não migra implicitamente SQLite e loop corrente da Mai (ADR-0052). A reconstrução canônica e a fiscalização da versão final são registros diferentes; fazer segunda verificação no SHA final do candidato.

### Reconstrução com fontes canônicas apenas (§10.5)

Um segundo revisor, sem contexto anterior do trabalho e sem ler o #1104, usou somente a Issue #1103 e a base `6e90b2c`: `MANIFEST.md`, `AGENTS.md`, `docs/governance/decisions.json` (DEC-0072), ADD-0038, §10, `docs/eco/README.md` e 12–18, e `docs/proposals/eco-foundation/00-Indice.md` e `10-Validacao.md`. Reconstruiu produtos, autoridade, privacidade, jornada principal, recuperação, falhas e requisitos de operação. **Parecer:** direção principal reconstruível, especificação técnica ainda parcial. Não houve aprovação de gate.

Encontrou uma ambiguidade independente em E-14: a matriz original exige fluxo composto escolhido após congelar os contratos, enquanto o § de evidência em `docs/eco/17-Contratos.md` especifica a operação `evidence.attach`. Uma demonstração roteirizada de anexo não prova composição aberta; uma tarefa surpresa sem anexo também não prova ECO-X09. O [plano da prova](08-Prova-vertical.md) passa a exigir os dois oráculos registrados separadamente sem mudar o contrato canônico. Os oito ECO-DP continuam candidatos ou decisões pendentes conforme prova/autoridade. Uma revisão posterior do checkpoint consolidado `180ddfa` confirmou REC-01/02 e a compatibilidade dos dois oráculos de E-14; encontrou duas redações ambíguas. Agora o plano explicita que Numa não exige o aplicativo Mai e que rollback não reduz ou reutiliza a época de autorização. A passagem pelo integrador e o aceite técnico de cada fatia continuam pendentes.

### L18 — revisão independente de leitura

Um agente distinto da autoria inspecionou o script do ensaio, sem executar nem modificar. Confirmou que o subprocesso pai espera o `COMMIT` real e exige `SIGKILL` do processo intermediário sem ACK; um solicitante novo lê a intenção persistida e depois o supervisor reabre o SQLite para validar a resposta. Pediu que o teste tardio exigisse intenção ainda pendente antes de revogar, negasse consulta *e* replay, persistisse só `forbidden` e retivesse os mesmos bytes/revisão/recibo no destino. A coordenação incorporou/reexecutou esses controles. O parecer não é repetição independente, falha real de transporte, aprovação de gate ou teste de uma corrida entre checagem e envio.
