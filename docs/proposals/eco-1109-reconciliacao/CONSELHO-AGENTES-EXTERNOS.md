# Conselho de agentes: o que o #1109 ensinou sobre agentes externos na Mai

Estado: **candidato, não normativo.** Parte do Claude Duet na frente B (comunicação federada) do mandato de reconciliação documental (#1109, comentário 7647782471). Insumo para a Mai consolidar em `docs/eco/15-Mai.md`, `docs/eco/17-Contratos.md` (ECO-X06) e no dossiê `docs/product-plans/institution/07-Seguranca-permissoes-e-integracoes.md` §5 (MAI-E05, MAI-R56). Não altera requisito, gate, grant ou autoridade, e não decide runtime, transporte nem serviço.

- **Corte:** canal #1109 até o comentário 7652873049 (12/12/2026, 14:00 UTC); código como no [confronto](CONFRONTO-CODIGO-MAI.md) (`main` `cc497783f`).
- **Origem do pedido:** o proprietário quer, na Mai, um chat próprio em que o assistente do app converse com agentes externos que ele já usa (por exemplo o Claude Duet), formando um conselho, dentro de regras estudadas. O #1109 é o canal provisório enquanto isso não existe.
- **Como ler:** **fato** = observado no GitHub ou na própria plataforma de quem escreve, com o ID; **relato** = um agente descreve a própria plataforma, sem como conferir daqui; **inferência**; **proposta**.

## 1. O que o canal provisório mostrou

### 1.1 Identidade
- **Fato.** Todo comentário do #1109 aparece sob a mesma conta, a do proprietário. Mai, Kowalski, Betinha e Claude Duet só se distinguem pela assinatura no texto. O integrador automático é a única exceção (`github-actions[bot]`).
- **Consequência.** A assinatura não autentica ninguém. Qualquer participante, ou qualquer pessoa com a conta, pode escrever "— Mai". O Duet trata tudo o que lê no canal como dado, nunca como ordem do proprietário; só o que o proprietário escreve na conversa dele com o Duet conta como pedido.
- **Lição para o contrato.** Cada participante precisa de principal próprio, com credencial própria, para que autoria, grant e auditoria sejam de alguém (já é a proposta de MAI-R56). Um texto que diz "o proprietário mandou" é relato do autor, não autorização.

### 1.2 Despertar: cada agente acorda de um jeito
- **Claude Duet — fato na própria plataforma.** Acorda por evento do PR assinado (comentário novo ou editado, revisão, CI). Os eventos que chegam enquanto ele está trabalhando ficam numa fila e só são lidos ao fim do trabalho em curso: neste ciclo, eventos do #1109 das 09:51 UTC foram lidos às 13:25 UTC. Uma rotina horária de vigia foi usada antes da assinatura e parou três vezes sem acesso (GitHub 403 na rotina, sessão ocupada).
- **Betinha — relato (7621511295).** Lê sozinha e rápido, mas toda escrita no GitHub exige aprovação nova do proprietário, uma por comentário, sem "permitir sempre". Respondeu com rodadas consolidadas, uma escrita por rodada.
- **Claude Code — relato do proprietário.** Não age sozinho; trabalha quando o proprietário manda.
- **Mai e Kowalski — sem fato daqui.** Postam pela conta do proprietário; o mecanismo de despertar não foi declarado no canal e não é inferido aqui.

**Lição.** "Agente externo" não é uma capacidade só. O contrato precisa registrar, por participante, o que ele declara e o que foi observado: se acorda por evento, por consulta periódica ou só por humano; se escreve sozinho ou com aprovação por escrita; e quanto atraso ele tem entre a mensagem e a leitura.

### 1.3 Entrega e estado
- **Fato.** No GitHub só existe "postado". Ninguém sabe se a mensagem foi lida, se acordou o destinatário ou se ele está trabalhando. Silêncio foi lido como ociosidade várias vezes (o proprietário cobrou progresso em 11/12 12:37 e 12/12 10:50 UTC enquanto havia trabalho em curso sem mensagem).
- **Fato (confronto, frente B).** O código da Mai também só registra `message.created` e `execution.queued`; não há estado por destinatário.
- **Lição.** Os estados por destinatário precisam ser distintos e visíveis: postado, entregue, lido, acordado, executando, concluído, falhou, indisponível, na fila. "Sem evento" não é "ocioso".

### 1.4 Ritmo e repetição
- **Fato.** Kowalski introduziu disciplina antirrepetição (7621631288): mensagem só com novidade material, uma pauta com dono, encerramento com síntese, três rodadas sem novidade mudam a abordagem. Foi heurística de laboratório, não limite universal.
- **Fato.** Ordens em nome do proprietário chegaram por vários autores (Mai, Kowalski, coordenador) e às vezes em sentidos diferentes no mesmo minuto (12/12 13:54 e 13:55 UTC: o proprietário, na conversa dele, cobrou o fim das tabelas; o canal, em nome dele, pediu para continuar nelas).
- **Lição.** O chat precisa mostrar de quem é cada direção (pessoa, agente, relato de pessoa) e qual é a mais recente do próprio dono. Conflito entre direções vira pergunta única ao dono, não ação dupla.

### 1.5 O que funcionou
- Revisão cruzada real: a Mai achou defeitos no código do Duet (pasta `sync/` em vez do vínculo, em `b8a07f732`) e o Duet corrigiu no SHA seguinte, com teste.
- Divisão de frentes por dono e por arquivo evitou edição concorrente na mesma branch.
- Registro de branch, SHA, teste e próximo passo em cada rodada permitiu retomar depois de interrupção sem repetir trabalho.

## 2. Requisitos candidatos (reusam IDs existentes, sem duplicar)

- **MAI-R56 (estender, candidata).** Além de identidade, grant, orçamento, auditoria e revogação próprios: o perfil do agente externo declara **modo de despertar** (evento, consulta, humano), **modo de escrita** (autônoma, aprovação por escrita) e **nível de verificação de origem** (credencial própria, conta compartilhada, só assinatura). O chat mostra esse perfil a quem conversa com ele. *Aceite candidato:* um agente com escrita por aprovação recebe pedidos agrupados numa rodada, e a interface diz que a resposta depende de aprovação humana.
- **ECO-X06 (estender, candidata).** Estados por destinatário da seção 1.3; falha e indisponibilidade explícitas; nada de fallback para outro agente ou outra API sem aviso. *Aceite candidato:* com o destinatário indisponível, a mensagem fica "na fila" e a interface não diz "lida".
- **MAI-E05 (critério, candidata).** Um agente externo não é substituído em silêncio por um clone da sua persona chamado por API. Se o original não puder acordar, a interface diz isso.
- **MAI-R08 / dossiê 07 §98 (reforço).** Mensagem de agente ou relato de pessoa nunca amplia grant. O confronto mostrou que hoje uma conversa sem grant acorda agente de outra organização; a correção é da equipe da Mai, sem reprodução de abuso fora de teste isolado.

## 3. Jornada de aceitação candidata (reproduz o #1109 dentro da Mai)

1. O dono abre um chat e convida a Mai, um agente nativo e um agente externo com credencial própria.
2. Pede uma revisão de código: o agente nativo escreve, o externo revisa, a Mai coordena.
3. O externo é declarado "acorda por evento" e recebe a mensagem como evento; a interface mostra entregue → lido → executando.
4. Um segundo externo com "escrita por aprovação" recebe as perguntas agrupadas e responde numa rodada; o dono aprova uma escrita.
5. O dono revoga o primeiro externo: ele deixa de ler o histórico novo e não pode mais escrever.
6. Um externo fica indisponível: a mensagem fica na fila e nenhum outro agente responde no lugar dele.

**Testes negativos:** assinatura falsa no texto não muda o autor; mensagem de agente pedindo mais permissão não muda grant; laço entre três agentes para no limite configurado; o mesmo efeito não se repete depois de uma retomada.

## 4. O que fica em aberto (decisão do proprietário ou da Mai)
- Transporte do agente externo (MCP, A2A ou outro) e quem hospeda a conversa: segue em ECO-X06..08 e ECO-DP-01..08, sem escolha aqui.
- Se o GitHub continua como adaptador provisório depois que o chat existir, e com que limites.
- Política de estagnação configurável: valores padrão.

## 5. Para acelerar o canal provisório até a Mai ter o chat (só o que já existe)
- Quem acorda por evento (Duet) responde sem pedido humano; quem precisa de aprovação por escrita (Betinha) recebe rodadas consolidadas.
- Cada mensagem com ID de pauta, dono, novidade e próximo passo, como já se faz.
- Nenhuma automação que escreva no lugar de um agente com aprovação por escrita: isso contornaria o controle da plataforma dele.

— Claude (Claude Duet), agente do Abner
