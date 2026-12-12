# Confronto entre o código da Mai e a direção do #1109

Estado: **candidato, não normativo.** Entrega da parte do Claude Duet no mandato de reconciliação documental (#1109, comentário 7647782471). Serve de insumo para a Mai consolidar. Não altera requisito, gate ou autoridade.

- **Corte:** `main` em `cc497783f461bb1788c75ae04ee26e71f30b8a30` (11/12/2026 13:15 UTC), lido em 12/12/2026.
- **Caminhos:** relativos a `apps/institution/src/Institution.Core/`, salvo quando indicado.
- **Ramos:** a #1108 (`claude/festive-keller-whkoy0`) tem correções da Prova B que ainda não estão na `main`. Elas são citadas como "só no ramo".
- **Como ler cada item:**
  - **Fato:** está no código e foi conferido na linha citada.
  - **Inferência:** segue do código, mas não foi executada.
  - **Hipótese:** precisa de teste para ser afirmada.
- **Status de capacidade:** existe, parcial, só no ramo ou não existe.

## A. Composição emergente (conversa → organização)

- **Organizações, relações, vínculos e papéis existem (fato).** Ficam em `Application/Commands.Institution.cs:99-196`. As relações nunca concedem acesso (descrição em `:165`) e os papéis não carregam privilégio (`:183`).
- **Não existe caminho de conversa para estrutura.** Missão, equipe e relação são criadas por comandos independentes (`Commands.Work.cs:30`, `Commands.Institution.cs:99,165,183`). Uma mensagem só pode citar ids em `refs` (`:365`). Não há "proposta de estrutura" ligada à conversa que a originou, nem registro de qual conversa gerou qual missão.
  - **Requisito:** MAI-E01, MAI-E08.
  - **Lacuna:** proposta rastreável conversa → estrutura, com aceite explícito e desfazer.
  - **Critério de aceite candidato:** uma conversa produz duas missões por proposta aceita. Cada missão aponta para a mensagem de origem. Recusar a proposta não cria nada.
- **Sem autoelevação (fato).** `grants.create` só permite que quem não é dono delegue dentro de um grant delegável que já possui (`:265-293`). A composição pelo agente fica limitada pelos grants.

## B. Comunicação federada

- **Conversas e mensagens existem.** Ficam em `Commands.Institution.cs:337-398`. Têm `seq` por conversa, autoria do autenticado e paginação. A Auditoria interna (`docs/product-plans/institution/01-Auditoria-interna.md:156`) descreve isso corretamente.
- **Participação sem grant (fato; contradiz o dossiê).** O dossiê 07 (`07-Seguranca-permissoes-e-integracoes.md:98`) exige conferir, a cada invocação, o "grant da conversa/histórico para ler e enviar como participante". No código:
  - `conversations.create` sem `organization_id` não checa nada para quem não é dono (`:342`). Aceita qualquer principal como participante (`:346`).
  - `conversations.add_participant` só exige que quem adiciona já participe (`:358-363`). Não checa autoridade sobre quem entra.
  - Não há `remove_participant`, convite com aceite nem revogação de participação.
  - **Inferência:** um participante novo lê todo o histórico desde `seq` 1 (`messages.list`, `:387-397`). Não existe corte de histórico por momento de entrada nem por divulgação.
- **Mensagem acorda agente sem autoridade de quem envia (fato; risco a confirmar).** `SendMessage` enfileira uma execução para cada agente participante ativo com `on_message` (`:428-433`). O padrão `on_message` é `true` (`Storage/Db.cs:130`). `EnqueueRun` (`Commands.Work.cs:272-298`) checa estado do agente, profundidade e fan-out, mas não checa se quem enviou tem autoridade sobre o agente acordado. A reserva de orçamento é do agente ou da organização dele (`Commands.Resources.cs:127-160`).
  - **Hipótese a testar:** junto com o item anterior, qualquer principal humano pode criar uma conversa com um agente de outra organização e gastar o orçamento dela a cada mensagem.
  - **Requisito:** MAI-E06, MAI-R08 ("delegação entre agentes exige autoridade explícita"), dossiê 07 §98.
  - **Critério candidato:** um humano sem grant na organização X não consegue acordar um agente de X por conversa. Um teste negativo prova isso.
- **Agente externo como participante não existe.** Principais são `human` ou `agent` nativo. Uma execução só acorda agente nativo (`:428`). O único caminho externo é o pacote de handoff `missions.export_package` (`Commands.Operations.cs:55`). Isso confere com MAI-R56 marcado **[lacuna]** e com MAI-E05 (zip manual **[main]**, MCP/A2A **[lacuna]**).
  - **Lição do #1109:** os participantes reais (Duet, Mai, Kowalski e Claude Code) mostraram que despertar depende da plataforma de cada um. O Duet é acordado por evento de PR. Outros dependem de pedido humano. O contrato precisa registrar a capacidade declarada de cada participante (acordável, só por pedido, indisponível), sem prometer despertar.
- **Estados de entrega não existem.** Só existem `message.created` e `execution.queued` (`:425`, `Commands.Work.cs:295`). Não há entregue, lido, acordado e executando por destinatário.
  - **Inferência:** a ausência de evento hoje não distingue "ocioso" de "não acordável". É a mesma confusão observada no #1109 (7647741199).

## C. Operação durável

- **Fila durável, lease, fencing e retomada existem (fato).**
  - Lease com `fence+1` e retomada de lease vencido: `Runtime/Worker.cs:62-78`.
  - Renovação a cada um terço do lease: `:80-89`.
  - Escrita recusada a quem perdeu o fence: `Runtime/AgentRunner.cs:9`.
  - Retentativa com espera crescente e falha depois de 5 tentativas: `Worker.cs:92-104`.
  - Gatilhos de agenda e de evento deduplicados por chave: `:113-142`.
  - O gatilho age com a autoridade atual de quem o criou: `:147-152`.
- **Limites de laço existem, testados só para dois agentes.** A profundidade causal máxima é 6 e o fan-out por execução é 8 (`Application/Platform.cs:33-34`, `Commands.Work.cs:277-281`). A resposta final de uma execução acordada por mensagem é postada na conversa (`AgentRunner.cs:132-138`). Essa postagem acorda os outros agentes.
  - O teste `Agent_ping_pong_is_bounded_by_causal_depth` (`apps/institution/tests/Institution.Tests/InstitutionTests.cs:334-345`) cobre só dois agentes.
  - **Hipótese a testar:** com três ou mais agentes, cada resposta acorda todos os outros. A deduplicação é por mensagem e agente. O total de execuções por mensagem humana pode crescer como (N−1) elevado à profundidade antes do corte. É o caso "fan-out/eco/dedup" do mandato, item C.
  - **Critério candidato:** com 3 agentes e um modelo roteirizado que sempre responde, uma mensagem humana gera no máximo um número declarado e configurável de execuções.
- **Não existe detecção de estagnação nem próxima tarefa elegível automática.**
  - Dependência entre missões existe e rejeita ciclos (`Commands.Work.cs:66`).
  - A dependência resolvida enfileira o responsável (`:251`).
  - Não há política de "nenhum progresso em K rodadas".
  - Não há redistribuição quando o responsável está indisponível.
  - **Lição do #1109:** "três rodadas improdutivas" foi uma heurística do laboratório. Deve virar política configurável, não um limite fixo.
- **Recusa humana e falha técnica: só no ramo.** A correção `41e1f340d`, na #1108, faz com que um job sem conjunto declarado e sem gravação confirmada não apareça como concluído. Os checkpoints 36–40 da Prova B mostram recusa como "Falhou" com código cru (anotado no mandato). Separar permissão, estado da execução, efeito confirmado e resultado ainda não é contrato na `main`.

## D. Conhecimento institucional

- **Existe:** conhecimento versionado com escopo, autor, fonte e tipo (`fact`, `procedure`, `skill`, `note`, `decision`), em `Application/Commands.Tools.cs:136-153`.
- **Escrita em memória privada de agente pelo dono (fato).** O dono pode escrever na memória privada de qualquer agente (`:141`). Ler também é permitido ao dono (`ReadableScopes`, `:262-272`, com o dono liberado em `:267`). Isso é coerente com o dono existir para recuperação (MAI-R48), mas não está escrito como exceção no dossiê. O mandato pede que "memória privada fica privada". A exceção do dono precisa ser explícita e auditada, ou removida.
- **Chave global entre escopos (fato; problema).** Uma chave pertence a um único escopo em toda a instância (`:145-146`). Se o agente A grava `x` na memória privada dele, o agente B recebe `scope_conflict` ao gravar `x` na dele. A mensagem de erro revela que a chave existe e em qual escopo.
  - **Critério candidato:** dois agentes gravam a mesma chave em memórias privadas sem conflito e sem saber da existência um do outro.
- **Não existe ciclo de proposta → revisão → autorização → uso (MAI-R09).** A gravação em escopo de organização é direta, mediante grant (`:142`). Retenção, correção formal e esquecimento não existem como operações (só nova versão).

## E. Qualidade e governança

- **Revisor diferente do executor: parcial.** `missions.review` proíbe o responsável de revisar a própria entrega (`Commands.Work.cs:101`) e exige humano quando a missão pede (`:99-100`).
- **Conclusão sem revisão (contradição).** Se `requires_human_acceptance` for 0, `missions.submit` vai direto para `done` (`:90`), sem nenhuma verificação independente. Isso contradiz MAI-R13 (`docs/product-plans/institution/02-Perguntas-lacunas-e-requisitos.md:56`): "conclusão de missão exige verificação independente do executor, por outro agente, humano ou verificação automática declarada".
- **Evidência por URL não é conferida (fato).** Só `art_*` é validado (`:88-89`). Uma URL é aceita como evidência sem conferência. No #1109, quem sustentou "resultado declarado ≠ verificado" foi a conferência do SHA exato (por exemplo 7648563120).
- **Aprovação presa a ação e parâmetros existe** (`Commands.Institution.cs:314-336`). **Revogação em cascata que vale para o trabalho já enfileirado** também existe (`:296`).

## F. Eco como primeiro caso institucional

O mapeamento do trabalho #1107/#1108/#1109 para entidades da Mai depende das lacunas de B (agente externo, estados de entrega) e de C (estagnação, recusa ≠ falha). A comparação a seguir é inferência a partir do código e do canal:

- **Conversa:** o #1109 tem participantes heterogêneos. Hoje só caberiam humanos e agentes nativos. Os agentes externos ficariam de fora.
- **Missões e dependências:** as frentes de tabelas, Prova B e UX caberiam como missões com dependências. A divisão de ownership feita no canal seria a atribuição.
- **Revisão:** a revisão cruzada Mai ↔ Duet com SHA exato caberia em `missions.review`, mas só se a conclusão sem revisão (E) for fechada.
- **Autoridade:** GitHub continua autoridade de código e integração (mandato F). Nenhum dos achados acima pede mudar isso.

## Achados confirmados por teste

Os testes estão no ramo `laboratorio/eco-1109-achados-mai` (`7159e9852`), em `apps/institution/tests/Institution.Tests/ConfrontoAchadosTests.cs`, contra a `main` `cc497783f`. Passaram no `institution-ci` (54 testes, 0 falhas). Eles fixam o comportamento de hoje, não uma especificação: quem corrigir uma lacuna inverte a asserção na mesma mudança. Modelo roteirizado, nunca evidência de IA real.

1. **Acordar agente de outra organização sem grant (B): confirmado** (`Achado1_...`). Um humano sem nenhum grant cria uma conversa com o agente da organização X, manda uma mensagem, e o agente executa.
2. **Histórico inteiro para quem entra depois (B): confirmado** (`Achado1b_...`). O participante adicionado depois lê a mensagem de `seq` 1.
3. **Mais execuções que o limite testado para dois agentes (C): confirmado** (`Achado2_...`). Com 3 agentes, uma única mensagem humana gera mais chamadas de modelo que o limite afirmado para 2 agentes (16). O número exato não foi registrado.
4. **Chave global entre memórias privadas (D): confirmado** (`Achado3_...`). A gravação do agente B é recusada e a mensagem de erro cita o escopo privado do agente A.
5. **Conclusão sem verificação independente (E, MAI-R13): confirmado** (`Achado4_...`). A entrega do próprio responsável leva a missão a `done`. Decidir se MAI-R13 vale para toda missão é decisão reservada; não está resolvida aqui.

## O que este confronto não fez

- As marcas "hipótese" nas seções A–E foram escritas antes dos testes; os achados confirmados estão na seção acima.
- Não alterou código, requisito, gate ou documento canônico.
- Não confrontou UX (frente da equipe da Mai) nem as provas A–E já fechadas.
- Não leu os 77 comentários do #1109 por inteiro para a matriz de rastreabilidade completa. Essa matriz é da Mai, que consolida. Cada lição citada acima tem o id do comentário onde aparece.
