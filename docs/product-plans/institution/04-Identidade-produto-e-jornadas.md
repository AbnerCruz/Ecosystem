# 04 — Identidade, produto acabado e jornadas

> Parte do [dossiê Mai](README.md), como especificação candidata, não normativa. Legenda: **[main]**, **[teste-declarado]**, **[candidata]**, **[não testado]**, **[lacuna]** (README). Separação: FATO, INFERÊNCIA, PROPOSTA. Nenhum teste foi executado nesta missão. Nada aqui afirma G1, G2, CI ou DEVICE.
> Fontes normativas: [docs/eco/15-Mai.md](../../eco/15-Mai.md), [17-Contratos](../../eco/17-Contratos.md), ADD-0038, ADR-0052; comentário 2 do proprietário em #1099. Auditoria: [01](01-Auditoria-interna.md). Requisitos: [02](02-Perguntas-lacunas-e-requisitos.md) (MAI-R01..R15) e [05 §8](05-Dominio-estados-e-falhas.md) (MAI-R16+).
> **Regra de leitura das jornadas.** Cada jornada descreve o **produto acabado desejado** (PROPOSTA/[candidata]) e, ao lado, o que existe hoje. Uma jornada só conta como atendida quando a **própria Mai, com IA real**, a realiza dentro das permissões (P1 do 02). Fixture, CI ou roteiro de agente de desenvolvimento provam plataforma, nunca capacidade. Falha observada é dado (P2).

## 1. Identidade

### 1.1 O que a Mai é

Do comentário do proprietário (#1099, complemento): a Mai completa é uma **cozinha organizacional de propósito geral**. Pessoas, agentes, conhecimento, ferramentas, recursos, missões, relações e autoridade são **componíveis**. Deve ser possível construir uma holding por composição, não por template obrigatório. Execução persistente remota sobrevive ao fechamento do cliente, dentro de limites reais de infraestrutura, provedor e orçamento, sem presumir capacidade da Qnax nem autonomia já demonstrada.

Tradução operacional (INFERÊNCIA a partir de doc 15 e do comentário):

- **Organiza trabalho**, não só conversa. A unidade é a **missão** (objetivo, restrições, recursos, aceite), cumprida por pessoas e agentes dentro de **grants** explícitos.
- **Propósito geral:** a mesma estrutura serve a uma holding, uma equipe plana, uma pessoa com um assistente, uma associação ou uma equipe de pesquisa. O produto não conhece "tipos de empresa".
- **Autonomia limitada por permissão, não por script:** a Mai realiza missões por si dentro do que lhe foi concedido. O dono define fronteira, orçamento e aceite; não conduz cada passo.
- **Produto independente** (DEC-0072 / ADD-0038): funciona sem o Hub (NN-003) e sem depender de Numa ou Lunet (NN-002). Recursos de outros Products entram só por capability e grant (MAI-R14).

### 1.2 O que a Mai não é

O acesso a assistente geral por Mensagens Eco em Numa ou Lunet não exige Mai, uma organização ou um agente configurado pelo usuário. A Mai tampouco é provedor central obrigatório dessa conversa ou de tarefas internas aos domínios Numa/Lunet/Fantasy; cada Product mantém capacidades e trabalho essencial standalone. O usuário abre Mai quando quer a composição organizacional, missões, delegação e orçamento definidos por este dossiê. A sessão Eco, contexto conversacional e acesso a recurso são autoridades distintas: veja [17-Contratos](../../eco/17-Contratos.md) ([ECO-X06..08](../../eco/17-Contratos.md#matriz-candidato-de-integração-e-falhas), [ECO-DP-01..08](../../eco/17-Contratos.md#pendências-técnicas-sem-duplicar-decisões)).

| Não é | Por quê | Situação |
|---|---|---|
| Chatbot | Conversa é um canal (`conversations`/`messages`), não o modelo. O centro é missão, execução, grant, artefato | **[main]** conversas existem como entidade secundária (01 §S9). A UX atual não é chat-primeiro (5 abas, 01 §S12). |
| Desenvolvedor de software especializado | Engenharia é um uso entre outros; o doc 15 pede modelos adequados ao trabalho "especialmente engenharia" sem fixar o domínio. Nenhum agente, papel ou fluxo de software é predefinido (`AGENTS.md:5` de `apps/institution`) | **[main]** sem receitas **[teste-declarado]** (`InstitutionTests.cs:42`). |
| Backend central do Eco | Mai é Product independente; Hub não é dependência (NN-003); Numa e Lunet não dependem da Mai (NN-002). O Eco não "roda sobre" a Mai | **[main]** (doc 15 "não o backend central"; sem dependência de código para outros Products). |
| Solução pronta de holding/empresa/equipe | Sem templates, cargos, organizações ou agentes de fábrica | **[main]**. A tentativa de "equipe de teste" (#1091, fechado sem merge) era receita e foi descartada (01 §3). |
| Garantia de execução ilimitada | Limites reais: nó único, concorrência 2, profundidade 6, fan-out 8, orçamento, `max_steps` (01 §S4) | **[main]**; P4 do 02 exige que sejam explicados. |
| Substituta de pessoas em decisões de autoridade | Aprovação, aceite e revogação são do humano com autoridade ou de quem ele delegou | **[main]** só o dono decide (limitação, MAI-R11). |

### 1.3 Nome e identidade técnica

Nome público **Mai**; ID técnico `institution`; pacote `io.ecosystem.institution`; tags `institution-v*`; código e UI ainda dizem "Instituição" (ADD-0038, 18-Transição; 01 §2.2 contradição 1). **[main]**. Este dossiê usa "Mai" para o produto e preserva os nomes históricos de código. Trocar rótulo de UI é item separado e não é feito aqui.

### 1.4 Público

| Perfil | O que quer | Pressuposto |
|---|---|---|
| **Dono-operador** (o proprietário hoje) | Compor uma organização, dar missões, acompanhar custo e bloqueios, intervir. Hospeda o servidor | Aceita instalar servidor Linux (VPS, Oracle Always Free, máquina própria) e usar o celular como controle remoto (GUIA-DO-PROPRIETARIO). **[main]** |
| **Colaborador humano** | Entrar numa organização, conversar com agentes, revisar e aceitar entregas, ter só a autoridade concedida | Hoje só existe como principal criado pelo dono com token entregue por canal externo. **[lacuna]** convite (MAI-R11) |
| **Agente** (participante, não "usuário") | Executar missões com as ferramentas permitidas | **[main]** com `ScriptedModel`; **[não testado]** com IA real |
| **Agente externo** (Claude Code, Codex etc.) | Receber e devolver trabalho por contrato | Hoje só pacote zip manual (M18). **[lacuna]** MCP/A2A (MAI-E05) |

FATO: o público atual é um único dono técnico. INFERÊNCIA: o público alvo do produto acabado inclui pessoas não técnicas, que não administram servidor; como elas obteriam hospedagem é **decisão pendente proposta** (D-04-01, §9).

## 2. Descrição do produto acabado (PROPOSTA)

> Descrição de chegada, para orientar jornadas e requisitos. Nada abaixo é compromisso de entrega nem estágio.

Uma pessoa instala ou conecta a Mai e vê uma instância **vazia de verdade**. Ela descreve em linguagem natural o que quer organizar. A própria Mai, por seus agentes e ferramentas, ajuda a montar a estrutura (organizações, relações, agentes, grants, orçamento), propondo e registrando cada passo, mas **nunca se concede mais autoridade do que recebeu**. A pessoa define missões; a Mai investiga o que é desconhecido, decompõe, delega, usa ferramentas (criadas ou descobertas), pede recursos quando falta e entrega artefatos com proveniência. O trabalho continua com o celular desligado, porque roda num servidor real; se algo falha (provedor, ferramenta, orçamento, rede, disco, worker), o progresso é preservado e o bloqueio aparece com causa e próxima ação. Humanos entram por convite, colaboram e revogam autoridade dentro do que receberam. Conhecimento e aprendizado passam por revisão antes de valerem. Resultado "concluído" quer dizer verificado por alguém ou por critério executável que não é o próprio executor. Recursos de Numa e Lunet entram por capability e grant, com direitos e origem registrados no artefato.

Estado dessa descrição hoje: **[main]** a base (composição, fila durável, grants em cascata, aprovação por hash, orçamento de inferência, ferramentas criadas por agentes, conhecimento versionado, backup); **[lacuna]** investigação, pedido de recurso, convite, revisão de memória, verificação independente, integração com Numa/Lunet, descoberta de ferramentas; **[não testado]** com IA real em qualquer ponto.

## 3. Mapa de jornadas

| ID | Jornada | Requisitos principais | Estado hoje |
|---|---|---|---|
| J1 | Primeiro uso | MAI-R01, R23 | parcial **[main]** / **[não testado]** com pessoa |
| J2 | Compor organização ou holding por composição | MAI-R01, R15 | estrutura **[teste-declarado]**; por IA real **[não testado]** |
| J3 | Convidar um humano | MAI-R11 | **[lacuna]** |
| J4 | Missão desconhecida, investigada pela própria Mai | MAI-R04, R05 | **[lacuna]** |
| J5 | Pedir recurso | MAI-R07, R12 | **[lacuna]** |
| J6 | Falha e retomada com cliente fechado | MAI-R02, R03, R10, R16–R20 | parcial simulado **[teste-declarado]**; real **[não testado]** |
| J7 | Revisão e aceite | MAI-R13 | parcial |
| J8 | Revogação de autoridade | MAI-R11, R16 | grant e token **[teste-declarado]**; durante execução, ver §4.8 |
| J9 | Backup, restauração e migração | MAI-R22 | backup/restore **[teste-declarado]**; migração de identidade **[lacuna]** |

Os níveis de evidência A/B/C/D seguem 02 §1. D é observação complementar de pessoa/aparelho, não aceite obrigatório; lacunas físicas ficam em `known_issues` conforme [ADD-0035 — automação plena](../../governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md)/NN-017.

## 4. Jornadas ponta a ponta

Formato de cada jornada: **objetivo**, **passos desejados** (PROPOSTA), **hoje**, **falhas e o que o usuário vê**, **aceite e prova**.

### 4.1 J1 — Primeiro uso

- **Objetivo.** Chegar, sem ajuda externa, a uma instância própria vazia, com um modelo configurado e uma primeira conversa ou missão.
- **Passos desejados.**
  1. Instalar/conectar: o dono tem um servidor (instalação por código de uso único) e informa endereço, código e nome.
  2. A instância é **vazia de verdade**: nenhuma organização, cargo ou agente de fábrica. O texto do estado vazio explica que nada é predefinido.
  3. Configurar um **provedor de modelo** (URL, segredo que fica só no servidor) e um **orçamento**; a UI diz explicitamente que **sem conta de orçamento não há limite** (Q9; MAI-R12).
  4. Criar o primeiro agente (ou assistente pessoal) e falar com ele; ou criar a primeira organização.
  5. Ver o primeiro resultado ou o primeiro erro explicado.
- **Hoje.**
  - Conectar e criar dono por código de uso único: **[main]** `Bootstrap.cs:32-47`, **[teste-declarado]** (`ExecutionTests.cs:396`); emulador mostra a tela (`apps/institution/docs/capturas-emulador/1-conectar.png`; **emulador não é aparelho**, NN-017).
  - Estado vazio: texto real "A instância está vazia... Nada é predefinido" em `Screens.cs:156` **[main]**. A captura "2-sede-vazia-ANTES-das-correcoes" mostra um estado vazio anterior à correção (RELATORIO-DE-TESTES).
  - Provedor e orçamento: **[main]**, mas só em **Recursos** e só pelo dono; sem conta = sem limite **[main]** (01 §S6).
  - Assistente pessoal guiado, seletores no lugar de IDs digitados, escolha de modelo com preço informado/estimado/desconhecido: **[candidata]** (PR #1093 rascunho, não integrado). Instalação limpa em VPS (PR #1092): **[candidata]**.
  - Nunca testado com uma pessoa real (01 §5.16). Aparelho (moto g32): **[não testado]**.
- **Falhas e o que o usuário vê.** Código de instalação errado ou reaproveitado: erro normalizado `{error:{code,message}}` e mensagem humana no app (`ApiException.Human`, `Screens.cs:39`) **[main]**; servidor inalcançável: ver §6; provedor sem credencial: a execução fica `waiting` com `credentials_missing: secret 'X' is not set` (`AgentRunner.cs:50`) **[main]**.
- **Aceite.** **A:** concluir o fluxo e exibir primeiro resultado ou erro explicado em prova automatizada. **B:** instalação limpa em VPS com systemd real (hoje **[não testado]**). Uso físico não é gate nem validação humana pendente; limitações de aparelho que não tenham evidência são registradas em `known_issues` conforme [ADD-0035 — automação plena](../../governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md)/NN-017.

### 4.2 J2 — Compor uma organização (inclusive holding) por composição

- **Objetivo.** Montar estruturas diferentes (holding com subsidiárias; equipe plana; pessoa com assistente) usando só os mesmos primitivos, sem template (MAI-R01, MAI-E08).
- **Passos desejados.**
  1. O dono descreve o que quer ("uma holding com duas empresas e um comitê").
  2. A Mai propõe uma estrutura (organizações, relações, vínculos, agentes, grants mínimos) como **proposta revisável**, e o dono confirma ou ajusta.
  3. A estrutura é criada, cada passo auditado; nenhum agente recebe mais autoridade do que o criador tinha.
  4. A estrutura pode mudar depois (mover, arquivar), sem perder histórico.
- **Hoje.** Primitivos existem: árvore de organizações, relações tipadas, vínculos com papel livre, principais, grants delegáveis (01 §S1, §S7) **[main]**; composição de holding, subsidiárias, subunidades, independentes e multi-membership **[teste-declarado]** (`InstitutionTests.cs:11,42`); agente cria organização, agente filho e missão por ferramentas **[teste-declarado]** com **modelo roteirizado** (`InstitutionTests.cs:227`). **[lacuna]** "proposta revisável": a criação é direta, não proposta. **[lacuna]** `relations.create` não valida os alvos (01 §S1). O papel de root do dono e o grant `*` em `instance` aproximam um "root" (MAI-E08 parcial).
- **Falhas e o que o usuário vê.** Autoelevação recusada com `forbidden`; ciclo de composição `composition_cycle`; conflito de versão `conflict` (**[main]**). Modelo que não monta a estrutura ou monta errado: o dono vê o registro auditável e as execuções; **a falha é dado** e não deve ser corrigida por roteiro externo.
- **Aceite.** Nível A já existe para os primitivos. **Nível C:** com IA real e sem instrução de método, a Mai monta duas estruturas pedidas em linguagem natural e distintas (ex.: holding e equipe plana), com trilha auditável. Falhas e custo registrados. **[não testado]**.

### 4.3 J3 — Convidar um humano

- **Objetivo.** Um humano entra, colabora e tem só a autoridade que recebeu (Q8, MAI-R11).
- **Passos desejados.**
  1. Quem tem autoridade cria um **convite** (destinatário, organização, papel, grants ofertados, validade).
  2. O convidado aceita com identidade Eco; a Mai não guarda senha própria.
  3. Passa a ver e agir só dentro do concedido; pode sair; quem concedeu pode revogar.
  4. Aprovações e aceites podem ser delegados a mais de um humano (sem ponto único de falha).
- **Hoje.** **[main]** o dono cria `principals.create_human` e recebe um **token** que entrega por canal externo (`Commands.Institution.cs:80`); revoga token e grant **[teste-declarado]**. **[lacuna]** convite, aceite, identidade Eco, papéis humanos granulares, múltiplos donos, "sair da organização", aprovador delegável (01 §S7). O contrato de Invitation e Identity está em 17-Contratos como direção **sem implementação** na Mai.
- **Falhas e o que o usuário vê (desejado).** Convite expirado, já usado ou revogado: mensagem que diz qual e o que fazer; identidade Eco indisponível: a Mai continua para quem já está dentro e informa que **novos convites** dependem de identidade (não bloqueia o produto, NN-003).
- **Aceite.** **A** (convite e aceite com identidade simulada); quando implementado, **B** (dois principals reais com concessão e revogação verificadas). Depende do contrato Eco (17). **[lacuna]**. Limitações físicas que não forem testadas ficam em `known_issues`, sem criar etapa de aceite manual.

### 4.4 J4 — Missão desconhecida, investigada pela própria Mai

- **Objetivo.** Dar uma missão sobre algo que nem o dono nem os agentes sabem fazer, e a Mai investigar, planejar e executar ou explicar por que não consegue (Q2, MAI-R04, R05).
- **Passos desejados.**
  1. O dono cria a missão com objetivo, restrições, recursos permitidos e **critério de aceite**; **não** descreve o método.
  2. O agente responsável **investiga**: busca (web, arquivos, conhecimento), registra hipóteses e o que falta saber.
  3. Produz um **plano** persistido (decomposição em submissões com dependências), que sobrevive a reinício e é visível.
  4. Executa; quando falta algo (ferramenta, recurso, autoridade, informação), **pede** (J5) e a missão fica `blocked` com motivo, em vez de insistir.
  5. Entrega com evidência, ou declara com causa que não conseguiu.
- **Hoje.** Contexto inicial dá missão, critérios, vínculos e grants (`AgentRunner.cs:143-182`); ferramentas de arquivo, web e conhecimento se permitidas **[main]**; subtarefas via `missions.create` com `parent_id`/`depends_on` **[main]**, mas a missão-mãe não agrega nem fecha (01 §S3). **[lacuna]** primitivo de investigação/planejamento persistido; memória não injetada; sem gestão de contexto (estouro vira `failed` `provider_rejected_request`, `AgentRunner.cs:315`); sem teto de qualidade. O comportamento real depende do modelo e **nunca foi observado**.
- **Falhas e o que o usuário vê.** `step_limit` (`max_steps`, padrão 12) termina em `failed` com texto `step_limit: reached N steps without finishing` (**[main]**; é um limite, não uma falha de capacidade necessariamente, e precisa ser explicado, P4). Busca web sem conector: `search_unavailable` (**[teste-declarado]**).
- **Aceite.** **C:** missão aberta sem instrução de método, trilha observável investigação, plano, execução, resultado ou falha explicada. A correção por fora (um agente de desenvolvimento dando o método no meio) **invalida** a prova. **[lacuna]**.

### 4.5 J5 — Pedir recurso

- **Objetivo.** O agente percebe que precisa de orçamento, ferramenta, acesso ou ajuda humana e pede por canal rastreável (Q4, MAI-R07).
- **Passos desejados.**
  1. O agente emite um **pedido de recurso** (tipo, quantidade, motivo, missão).
  2. A missão fica `blocked` com "aguardando decisão de X".
  3. Quem tem autoridade delegada vê o pedido onde trabalha, decide (concede, nega, ajusta) e a decisão fica auditada.
  4. A missão retoma com o novo recurso ou termina com a negativa explicada.
- **Hoje.** **[lacuna]**: não há comando de pedido de recurso; o agente só tem `approvals.request` genérico (`Commands.Institution.cs:314`) ou mensagem ao dono; `resources.adjust` é `Auth.Owner` e não é ferramenta de agente (01 §S6). Orçamento só mede inferência.
- **Falhas e o que o usuário vê.** Orçamento esgotado hoje: `budget_insufficient: <escopo> has X, step needs up to Y` (`Commands.Resources.cs:153`) deixa a execução `waiting` **[main]**, sem canal de pedido. Pedido sem resposta: deve expirar com estado visível (MAI-R19).
- **Aceite.** **A** (pedido, bloqueio, decisão, retomada) e **C** (um agente real pede quando realmente falta). **[lacuna]**.

### 4.6 J6 — Falha e retomada com o cliente fechado

- **Objetivo.** Iniciar uma missão, **fechar o app** e voltar horas depois a ver o trabalho continuado ou o bloqueio explicado, sem efeito duplicado (Q1, Q7, MAI-R02, R03, R10).
- **Passos desejados.**
  1. O dono atribui a missão e fecha o app.
  2. O worker continua no servidor. Falhas transitórias retomam por backoff; falhas permanentes viram estado explícito.
  3. Ao voltar, o dono vê: o que foi feito, o custo, e o que está bloqueado, **com causa e quem pode resolver**.
  4. Reiniciar o processo ou a máquina retoma do último checkpoint **sem repetir efeito externo**; efeito incerto vira `indeterminate` e vai a decisão.
- **Hoje.**
  - Servidor independente do cliente, fila durável, lease com renovação, `fence`, checkpoint por passo **[main]**; lease vencido e retomada **[teste-declarado]** (`ExecutionTests.cs:258`); crash no meio de ferramenta e reinício **simulados no mesmo processo** (L278, L307).
  - Erros de provedor: espera ou fila com causa (`provider_auth`, `provider_no_credits`, `rate_limited`, `unknown_outcome`), sem fallback silencioso **[teste-declarado]** (`InstitutionTests.cs:253`).
  - **Lacunas:** a missão não vira `blocked`/`failed` (só `executions.wait_reason`); efeito externo (`exec.run`, `web.fetch`, `files.write`) pode repetir após crash (MAI-R03); sem failover entre máquinas; sem varredor de aprovação expirada; reservas `held` órfãs (01 §S4).
  - Reinício de **processo real**, systemd, ARM e cliente móvel real: **[não testado]**.
- **O que o usuário vê (desejado).** Em Trabalho, cada missão mostra estado, causa de espera em português, próxima tentativa, quem decide, custo acumulado. Hoje a UI mostra o estado da missão e a execução separados; a causa vem em `wait_reason` textual (**[main]**).
- **Aceite.** **B:** `kill -9` do processo e reinício da máquina com missão em andamento; verificar retomada, contagem de efeitos e custo. **C:** missão real com IA real nessas condições. Observação do cliente em aparelho é complementar e, se não feita, entra em `known_issues`; não cria etapa de aprovação. Os modos de falha estão em [05 §6](05-Dominio-estados-e-falhas.md).

### 4.7 J7 — Revisão e aceite

- **Objetivo.** O resultado só vale como "concluído" quando verificado por quem não o produziu (Q10, MAI-R13).
- **Passos desejados.**
  1. O executor submete resultado com evidência (artefatos com hash, saída de testes, origem e direitos).
  2. Um **verificador independente** (outro agente, humano, ou critério executável declarado) aprova ou devolve com motivo.
  3. O registro distingue "declarado pelo executor" de "verificado por X com método Y".
  4. Devolução volta ao executor com o motivo; reprovações repetidas viram bloqueio visível, não laço.
- **Hoje.** `missions.submit` exige, se configurado, lista não vazia de artefatos existentes (`requires_evidence`); o assignee não revisa a própria entrega quando há `requires_human_acceptance`; **sem** isso, o agente move a missão para `done` sozinho (**auto-atestado**, 01 §S3) **[main]**. Critério de aceite é texto livre, não verificado contra o conteúdo. **[lacuna]** verificador independente, critério executável, registro de método de verificação.
- **Falhas e o que o usuário vê.** Evidência com id inexistente: erro `invalid`; revisão pelo próprio autor: recusada (**[teste-declarado]** `InstitutionTests.cs:192`). Verificador indisponível: a missão fica em `review` com motivo (hoje `review` sem prazo).
- **Aceite.** **A** (executor não conclui sozinho; verificação independente com critério executável) e **C** (caso adversarial: tentativa de burlar o critério é detectada). **[lacuna]**.

### 4.8 J8 — Revogação de autoridade

- **Objetivo.** Quem concedeu pode retirar a autoridade a qualquer momento, e o efeito é imediato, inclusive em trabalho enfileirado e em curso (Q8b, MAI-R11, R16).
- **Passos desejados.**
  1. O concedente revoga um grant (ou um humano deixa a organização, ou um token é revogado).
  2. Os grants derivados caem em cascata.
  3. A execução em curso **revalida antes do próximo efeito** e para; efeito já em voo é sinalizado e, se possível, interrompido; o estado fica registrado.
  4. O dono vê o que foi interrompido e o que o revogado ainda tinha em andamento.
- **Hoje.** **[main]** cascata e revalidação a cada `Execute` e a cada passo (`Platform.cs:113-125`, `AgentRunner.cs:41`) **[teste-declarado]** (`InstitutionTests.cs:75,116`). `tokens.revoke` **[main]**. Revogar só pelo concedente ou dono (`Commands.Institution.cs:296-304`). **[lacuna]** efeito de longa duração já iniciado (ex.: `exec.run` em curso) não é interrompido pela revogação (hipótese: só a revalidação do próximo passo; MAI-R16); revogação **entre humanos** depende de J3.
- **Aceite.** **A:** revogar durante um passo verifica que nenhuma nova ação externa sem autorização ocorre após a revogação; ação já em voo é cancelada quando possível ou marcada como `indeterminate`, com efeito e estado registrados. **B:** reproduzir em processo real. **[parcial]**.

### 4.9 J9 — Backup, restauração e migração de identidade

- **Objetivo.** Não perder dados; mover a instância para outra máquina; manter identidade (MAI-E07, MAI-R22).
- **Passos desejados.**
  1. Backup cifrado, verificável, fora da máquina, sem segredos.
  2. Restauração em máquina nova inicia **pausada**; o dono revisa execuções interrompidas, reservas e aprovações antes de liberar.
  3. Migração de identidade: a instância restaurada é reconhecida como a mesma (ou como sucessora declarada), sem duplicar nem perder autoridade.
- **Hoje.** `backups.export` (VACUUM INTO, manifesto SHA-256, AES-256-GCM opcional, sem segredos) e `restore` (pasta vazia, inicia pausado, marca execuções em andamento `interrupted`, devolve jobs `leased` a `queued`) **[main]** **[teste-declarado]** (`ExecutionTests.cs:334`). Lê o arquivo inteiro em memória (hipótese de escala). **[lacuna]** backup agendado ou fora da máquina; reservas `held` não são liberadas no restore; migração de identidade; segredos precisam ser reinformados.
- **Aceite.** **B:** restaurar em máquina nova e retomar uma missão. **[parcial]**. Observação de uso humano pode ser registrada como evidência complementar, sem funcionar como gate ou validação humana pendente.

### 4.10 J10 — Trabalho visual autorizado no Lunet

- **Origem.** Complemento do proprietário em [#1099](https://github.com/AbnerCruz/Ecosystem/issues/1099#issuecomment-7445218081) e direção de Mensagens em [#1095](https://github.com/AbnerCruz/Ecosystem/issues/1095#issuecomment-7445443416). A jornada é uma prova futura de composição, não autorização para desenvolver um jogo nem para implementar integrações nesta missão.
- **Objetivo.** A pessoa pede em contexto Lunet um jogo e checkpoints visuais reais. O pedido não exige abrir ou instalar Mai; a pessoa pode optar por rastrear a missão por organização Mai, mas o domínio/projeto continuam pertencendo ao Lunet.
- **Fluxo desejado.** (1) Agente usa capabilities estruturadas para criar/editar projeto, código, assets, build e testes; (2) quando inspeção/ação visual for necessária, recebe um grant explícito a uma sessão gráfica real do Lunet/IDE; (3) captura screenshots por evento ou período junto à revisão do projeto, execução e missão; (4) modelo com capacidade visual inspeciona imagem real, relata e pode propor/corrigir; (5) pessoa vê estado, diff, testes, custo, imagens e bloqueios; artefatos e imagens são links versionados com proveniência.
- **Fronteiras.** Sessão e projeto são autoridade Lunet; capability preferida para operações determinísticas, GUI é complementar para fluxo/UX que exige tela. Acesso à tela, entrada, rede, desktop, Android/emulador, clipboard e captura têm grants/audience específicos, isolamento e revogação; screenshot jamais é mockup apresentado como captura. `Message`, `Capability`, `Job`, `ResourceRef` e `Grant` apontam para [17](../../eco/17-Contratos.md) (`ECO-X04`, `ECO-DP-04/05/06`). Limites de infraestrutura/provider/custo ficam explícitos; não presumir host Qnax, dispositivo ou modelo visual disponível.
- **Hoje.** As superfícies e capabilities candidatas de criação/entrega aparecem em [14-Lunet](../../eco/14-Lunet.md) e no dossiê Lunet ([07 — integrações](../lunet2d/07-Integracoes-seguranca-e-direitos.md), [10 — requisitos R45–R49](../lunet2d/10-Especificacao-de-requisitos.md)). Isso não prova runtime remoto publicado, sessão gráfica disponível à Mai nem modelo visual ativo. Mai não declara integração operacional; ausência ou permissão insuficiente vira bloqueio observável, nunca evidência inventada.
- **Aceite futuro.** **B:** cliente gráfico e worker operam no host declarado, captura vinculada a revisão/horário/hash e sobrevive à perda de cliente conforme contrato. **C:** missão conduzida pela Mai/inteligência autorizada produz e corrige jogo no Lunet, com checkpoints reais, sem intervenção de agente desenvolvedor; verificar arquivos, build/testes e screenshots com modelo visual. Ausência de hardware ou dispositivo físico fica em `known_issues`, sem exigir validação manual.

## 5. UX e acessibilidade

> Base: `apps/institution/docs/*` (**[main]**), código Android (`src/Institution.Android`) lido por amostragem (01 §0.1), e o redesenho do PR #1093 (**[candidata]**, rascunho, não integrado, validado só por percurso cognitivo de agente). Linguagem visual: [docs/design/linguagem-visual.md](../../design/linguagem-visual.md) é contrato global v2 (papéis semânticos, estados, acessibilidade, adaptação, evidência); a Mai declara versão e perfil próprios e não copia a interface de outro Product (ADD-0037). Não há decisão visual neste dossiê.

### 5.1 O que existe

- **[main]** Cliente Android nativo (sem WebView), 5 abas: **Sede, Mensagens, Trabalho, Recursos, Gestão** (`MainActivity.cs:39`); paleta clara/escura seguindo o sistema; nome da aba com autoajuste de tamanho (`MainActivity.cs`, "uma linha sempre"); `Dp` e `sp` usados (`Ui.cs:37`); botão Voltar com `ContentDescription` (`MainActivity.cs`); alvo de toque de 44 a 48 dp em controles principais.
- **[main]** Estados vazios com texto: "A instância está vazia..." (`Screens.cs:156`), "Nenhuma conversa..." (L317), "Nenhuma. O agente só usa ferramentas próprias..." (L259), "Nenhuma missão neste filtro." / "Nenhuma execução ainda." (`Screens2.cs:25,29`). Erro com texto humano vindo do servidor (`ApiException.Human`, `Screens.cs:39`).
- **[main]** Cache de leitura para offline; "Organização indisponível offline." (L133). Token cifrado no Android Keystore.
- **[main]** Telas sem cobertura de UI: gatilhos, memória, criação de ferramentas, metas, arquivos, `tokens.create` (01 §S12, INFERÊNCIA a partir de grep).
- **[candidata]** (#1093): assistente pessoal de primeira abertura, seletores em vez de IDs digitados, escolha de modelo com preço informado/estimado/desconhecido, "Consumo" com fonte e divergência (`reported_cost` em provedor `declared_free`), subtarefas na missão, trilho lateral em ≥840 dp. Não integrado; números de linha podem mudar.

### 5.2 Lacunas de acessibilidade (FATO por grep, impacto = INFERÊNCIA)

- Quase nenhum `ContentDescription` fora do botão Voltar (contagem 0 em `Screens*.cs`, `Ui.cs`, `Client.cs`; 1 em `MainActivity.cs`): **leitor de tela (TalkBack) provavelmente não consegue descrever** a maioria dos controles. **[lacuna]**, **[não testado]**.
- Tamanho de fonte: textos usam `sp`, o que respeita a escala do sistema em princípio; abas têm limite mínimo 9 sp. Comportamento com fonte 200% e telas estreitas: **[não testado]**.
- Estado transmitido por cor? Badges de estado (`Badge`) combinam texto e cor; contraste e daltonismo: **[não testado]**.
- `FLAG_SECURE` no diálogo de chave: **[candidata]** (#1092).
- Tráfego em claro: `network_security_config.xml` permite `cleartextTrafficPermitted="true"` globalmente, contra o próprio comentário (**[main]**, 01 §S12). Item de segurança, não de acessibilidade, mas afeta a confiança da primeira jornada.
- Aparelho real (moto g32): **nunca testado** (RELATORIO-DE-TESTES; ROADMAP "G32: não realizado"). Emulador ≠ aparelho.

### 5.3 Requisitos de UX candidatos

Definidos em [05 §8](05-Dominio-estados-e-falhas.md): **MAI-R21** (estado e causa sempre legíveis; acessibilidade mínima verificável) e **MAI-R23** (primeiro uso sem receita e com limites explicados). Eles são **[candidata]** e não alteram a linguagem visual do Product; o checklist §9 de `docs/design/linguagem-visual.md` continua sendo o portão de PR.

## 6. Estados vazios, de espera e de erro (catálogo visível)

> Cada linha: o que o usuário deve ver, hoje e desejado. "Visível" significa na tela do dono ou do colaborador, não só em log. Texto exato é decisão de design, não deste dossiê.

| Situação | Hoje [main] | Desejado [candidata] |
|---|---|---|
| Instância vazia | Texto explicativo e botão "Criar" (`Screens.cs:156`) | Idem, com próximo passo sugerido (provedor, orçamento, primeiro agente) e aviso "sem orçamento = sem limite" |
| Sem provedor/modelo | Execução `waiting`: `no_provider` / `no_model` / `credentials_missing` (`AgentRunner.cs:47-52`) | Mesmo, mais a ação direta ("configurar provedor"), na missão e na execução |
| Orçamento esgotado | `waiting`: `budget_insufficient: escopo X has..., step needs up to Y` (`Commands.Resources.cs:153`) | Pausa (não aborto) com botão "pedir/ajustar recurso" e quem decide (MAI-R07) |
| Provedor recusa credencial ou sem créditos | `provider_auth` / `provider_no_credits` em espera, sem fallback pago | Idem; destaca "nenhum custo extra foi gerado" |
| Limite de taxa ou falha transitória | `Requeue` com `retry after`; após 5 tentativas, `failed` | Mostra próxima tentativa e contagem; ao falhar, a missão fica `blocked` com causa (MAI-R10) |
| Resposta perdida do provedor | `unknown_outcome`, reserva inteira queimada | Mostrar que o custo é estimado e pode ser reconciliado (MAI-R12) |
| Aprovação pendente | `waiting`: `approval: waiting for decision on <id>` | Fila de aprovações com objeto, hash legível, solicitante, prazo; expira com estado visível (MAI-R19) |
| Ferramenta sem executor (sem bwrap) | `executor_unavailable` 503 | Aviso na instância e na ferramenta; a Mai segue sem ela, como dado (MAI-E03/E04) |
| Rede privada negada | `egress_denied` | Mensagem que diz que Numa/Lunet exigem capability (MAI-R14) |
| Servidor inalcançável | Cache de leitura e "indisponível offline" | Banner persistente "sem conexão com o servidor; o trabalho continua lá" com hora da última sincronização |
| Disco cheio / banco indisponível | NÃO IDENTIFICADO na UI | Servidor para de aceitar escrita com erro claro; cliente mostra "servidor sem espaço"; nunca promete salvar (MAI-R17) |
| Missão em `review` sem revisor | Fica em `review` sem prazo | Mostra quem deve revisar e há quanto tempo |

## 7. Critérios de aceite das jornadas (síntese)

| Jornada | A | B | C | D |
|---|---|---|---|---|
| J1 Primeiro uso | instância vazia (**[teste-declarado]**) | instalação limpa em VPS com systemd | assistente real guia a configuração | observação opcional; se ausente, `known_issues` |
| J2 Compor | primitivos (**[teste-declarado]**) | n/a | duas estruturas distintas montadas pela Mai | n/a |
| J3 Convidar | convite simulado | dois principals reais | n/a | observação opcional; se ausente, `known_issues` |
| J4 Desconhecida | n/a | n/a | missão sem método, trilha completa | n/a |
| J5 Pedir recurso | pedido/bloqueio/decisão | n/a | agente real pede quando falta | n/a |
| J6 Falha e retomada | simulado (**[teste-declarado]**) | kill -9 e reboot reais | missão real nessas condições | observação opcional; se ausente, `known_issues` |
| J7 Aceite | autoconclusão impedida | n/a | caso adversarial | n/a |
| J8 Revogação | cascata (**[teste-declarado]**) e durante passo | processo real | n/a | n/a |
| J9 Backup | restore (**[teste-declarado]**) | máquina nova | n/a | observação opcional; se ausente, `known_issues` |

Nenhum nível D será declarado por CI, emulador ou headless (NN-017, [ADD-0035 — automação plena](../../governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md)). O que não for testado no aparelho vai a `known_issues`, sem pendência humana criada.

## 8. Contradições, tensões e decisões pendentes propostas

1. **Nome:** código e UI dizem "Instituição"; produto é Mai (ADD-0038). Contradição **registrada, não resolvida**. A troca de rótulo de UI é item próprio; paths e IDs permanecem. **Decisão pendente proposta D-04-02:** quando renomear rótulos visíveis.
2. **Doc 15 pede primeiro uso que "autentica conta/conecta instância autorizada"; o código usa código de instalação de uso único e token local (01 §S7).** Conta Eco depende do contrato de identidade (17), ainda não integrado. Não decidido.
3. **Público alvo:** o documento 15 não define se o público acabado inclui pessoas sem servidor próprio. **D-04-01** (decisão do proprietário): hospedagem gerenciada, hospedagem própria do dono ou ambos. Este dossiê não presume.
4. **"A Mai propõe a estrutura" (J2) contra "a Mai cria diretamente"** (comportamento atual). Escolher entre proposta revisável e criação direta com auditoria é decisão de produto. **D-04-03** (PROPOSTA: proposta revisável por padrão para mudanças de autoridade, criação direta para o resto, a definir pelo proprietário).
5. **Estágio:** nenhuma jornada diz alfa/beta/estável; estágio é do proprietário (ADD-0034).
6. A Mai é independente do Hub (NN-003) mas o convite depende de identidade Eco (J3). **Tensão registrada:** sem Hub e sem identidade Eco, a Mai funciona com humanos criados pelo dono. Esse modo degradado deve existir sempre (INFERÊNCIA a partir de NN-003/NN-023).

## 9. Decisões pendentes propostas (nenhuma foi tomada aqui)

| ID proposto | Pergunta | Quem decide |
|---|---|---|
| D-04-01 | Público acabado e modelo de hospedagem (dono técnico, gerenciada, ambos) | proprietário |
| D-04-02 | Quando e como renomear rótulos visíveis de "Instituição" para "Mai" sem tocar IDs | proprietário (ADD-0038) |
| D-04-03 | Estrutura proposta e confirmada ou criada direta, para mudanças de autoridade | proprietário |
| D-04-04 | Modo degradado sem identidade Eco: humanos criados pelo dono continuam suportados como caminho oficial? | proprietário (com NN-003, NN-023) |

Registro formal em `decisions.json` e no portal é tarefa de integração (AGENTS.md §3), fora do escopo desta redação e **não** feito aqui.
