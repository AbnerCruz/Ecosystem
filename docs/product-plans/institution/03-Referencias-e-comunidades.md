# 03 — Referências externas e escuta de comunidades

> Parte do [dossiê Mai](README.md), como especificação candidata, não normativa. Insumo: [pesquisa externa](../../eco/investigacao-claude-1095/mai-pesquisa-externa.md) (Sonnet 5.5, 05/12/2026), revisada aqui. As marcas de estado do README valem para afirmações sobre a Mai; as de **confiança** abaixo valem para afirmações sobre fontes externas.
> Referência é **mecanismo a estudar**, nunca solução a copiar nem dependência proposta (ADR-0052: loop próprio; NN-020/NN-022: nenhuma extração ou adoção sem saldo positivo demonstrado). Nada aqui é decisão do proprietário.

## 0. Método, confiança e limites desta passagem

**Escala de confiança (por afirmação externa):**

| Grau | Significado |
|---|---|
| **A** | O texto primário foi aberto e lido (aqui: `raw.githubusercontent.com` de repositório oficial). |
| **M** | Só resumo de busca de fonte oficial ou primária; a página não foi aberta. |
| **B** | Terceiros, blog, vendor com interesse comercial, relato anedótico ou imprensa. |

**O que foi reaberto nesta passagem (05/12/2026), todas via `raw.githubusercontent.com`:**

| Fonte | Resultado |
|---|---|
| `temporalio/documentation` `docs/encyclopedia/detecting-activity-failures.mdx` | **A**, lido (timeouts, retry, heartbeat) |
| `temporalio/documentation` `docs/evaluate/understanding-temporal.mdx` | **A**, lido na rodada anterior (02 §4) |
| `temporalio/temporal` `LICENSE` | **A**, MIT |
| `langchain-ai/docs` `src/oss/langgraph/interrupts.mdx` e `persistence.mdx` | **A**, lidos (regras de `interrupt`, checkpointer × store) |
| `langchain-ai/docs` `LICENSE` | **A**, MIT (licença do repositório de documentação; a do pacote `langgraph` foi lida na rodada anterior, MIT) |
| `modelcontextprotocol/modelcontextprotocol` `docs/specification/2026-07-28/basic/authorization/index.mdx` | **A**, relido (token passthrough, audiência, `MUST NOT`) |
| `modelcontextprotocol/modelcontextprotocol` `LICENSE` | **A**, lido: transição MIT para Apache-2.0; código e especificação novos em Apache-2.0, documentação (exceto especificações) em CC-BY-4.0. Fecha a lacuna de licença do MCP deixada pela pesquisa anterior |
| `a2aproject/A2A` `docs/specification.md` | **A**, relido (estados de tarefa, `AUTH_REQUIRED`, terminais) |
| `microsoft/autogen` `LICENSE` (CC-BY-4.0, documentação) e `LICENSE-CODE` (MIT); `microsoft/agent-framework` `LICENSE` (MIT) | **A**. Fecha a lacuna de licença do AutoGen/MAF |
| `crewAIInc/crewAI`, `n8n-io/n8n`, `odoo/odoo`, `frappe/erpnext`, `openai/codex`, `anthropics/claude-code` (arquivos de licença) | **A**, reconferidos |

**Limites registrados (não contornados):**

- `https://docs.temporal.io/durable-execution` retorna 403 no proxy; não foi aberta. O original acessível usado no lugar é `temporalio/documentation` (02 §4). Equivalência de conteúdo com a página indicada **não verificada**.
- Páginas de produto e documentação hospedadas fora do GitHub (docs.langchain.com, modelcontextprotocol.io, a2a-protocol.org, code.claude.com, developers.openai.com, openai.com, docs.x.ai, HN, Reddit) **não foram abertas**. Onde a pesquisa anterior as cita, o grau permanece **M** ou **B**.
- Não consegui localizar em `raw.githubusercontent.com`, nos caminhos tentados, a página de segurança do MCP (`security_best_practices`), a de processos do CrewAI, a de modo fila do n8n nem o `event-history-go` do Temporal (404). **Lacuna**: ficam como **M** as afirmações que vinham deles. Em consequência, a árvore de repositório não pôde ser listada (a API do GitHub não está liberada para esses repositórios nesta sessão).
- **Nenhuma thread de HN ou Reddit foi aberta.** A seção 3 é indício, não pesquisa de opinião.
- Licença **não é parecer jurídico**. Confere o arquivo; reuso de código real exigiria revisão própria (NN-004/NN-022).

## 1. Referências, uma a uma

Formato: mecanismo, licença, **adotar como princípio**, **rejeitar e por quê**, relação com requisitos candidatos (MAI-R, ver [02](02-Perguntas-lacunas-e-requisitos.md) e [05](05-Dominio-estados-e-falhas.md)). "Adotar" aqui é **[candidata]**: princípio a discutir, sem decisão.

### 1.1 Temporal (execução durável)

- **Mecanismo.**
  - Durable Execution: o código roda até o fim mesmo se o processo ou a máquina falhar (02 §4; **A**, `understanding-temporal.mdx`).
  - Estado reconstruído por replay do Event History; workers puxam trabalho por Task Queue, nada é empurrado (**A**, idem).
  - Uma "Activity Execution" lógica contém várias tentativas ("Activity Task Executions"); com Retry Policy o serviço agenda nova tentativa da **mesma** Activity após timeout ou erro (**A**, `detecting-activity-failures.mdx`, l. 54-58).
  - O Schedule-To-Start timeout é não retentável por desenho, porque o retry voltaria à mesma fila (**A**, l. 72). O Schedule-To-Close limita a duração total em meio a repetições (**A**, l. 167).
  - Heartbeat é um sinal periódico do worker ao serviço; carrega progresso útil para a próxima tentativa; recomendado para atividades longas (**A**, l. 99, 182-202).
- **Licença.** MIT, Temporal Technologies Inc. (**A**).
- **O que a doc não afirma.** Não diz que o efeito de uma Activity ocorre no máximo uma vez. Pelo texto lido, a tentativa é repetida e a não duplicação é responsabilidade do desenho da Activity (inferência a partir de **A**, confiança média). Fencing token como recurso de usuário: **não confirmado** em nenhuma fonte aberta aqui.
- **Adotar como princípio [candidata].**
  - Separar o que é decisão (determinístico ou registrado) do que é efeito (externo, registrado antes de seguir).
  - Tempo limite por tentativa e tempo limite total, ambos explícitos.
  - Heartbeat com progresso para detectar worker perdido mais cedo que o fim do lease.
  - Fila por puxada (`TryClaim` da Mai já é assim, 01 §S4).
  - Retry é política configurável, não comportamento implícito.
- **Rejeitar.**
  - SDK e modelo de workflow determinístico escrito por humano como único modelo: em Mai o fluxo é decidido por um agente LLM não determinístico, então replay do código não se aplica. Aproveita-se o princípio (log de efeitos antes de seguir), não o mecanismo.
  - Adotar Temporal como dependência: contradiz ADR-0052 (loop próprio) sem Extraction Review NN-022, e traria servidor e versionamento de workers (mudar código com execuções em voo causa erro de não determinismo; **B**/**M**, ver pesquisa anterior §1.1).
  - Assumir que "retry" resolve falha: retry de efeito externo sem idempotência duplica (reforça MAI-R03).
- **Teoria de apoio.** Kleppmann, "How to do distributed locking" (lease sem token validado pelo recurso é insegura): **M**, texto não aberto. Fundamenta o `fencing` de `Execution` (doc 15) e o risco de 01 §S4.1 (o efeito da ferramenta não é fenced).
- **Relação:** MAI-R02, MAI-R03, MAI-R10, MAI-R12.

### 1.2 LangGraph (checkpoint, interrupção, memória)

- **Mecanismo (A, `interrupts.mdx` e `persistence.mdx`).**
  - Checkpointer grava o estado por passo, indexado por `thread_id`, "mesmo em estado de erro" (interrupts l. 24-25).
  - `interrupt()` persiste o estado e espera indefinidamente até retomada com `Command` (l. 17, 82).
  - **Regra explícita:** ao retomar, o nó reinicia do começo, então todo código anterior ao `interrupt()` roda de novo (l. 102, 1023). Efeitos colaterais antes do `interrupt()` devem ser idempotentes, ou colocados depois dele, ou em nós separados (l. 1365-1374).
  - Mesmo assim: "se um nó falha depois de confirmar o efeito mas antes de concluir, repetir o nó pode repetir o efeito" (l. 1376). Depois de pausa longa, reler o estado externo antes de mutar (l. 1374).
  - Checkpointer = memória de curto prazo por thread; Store = memória de longo prazo entre threads (preferências, fatos, conhecimento compartilhado) (`persistence.mdx` l. 18-19).
- **Licença.** MIT (LangChain; **A**).
- **Adotar como princípio [candidata].**
  - Pausa para decisão humana como estado persistido e retomável, não como falha. A Mai já tem `waiting` com `wait_reason` (05 §3.2).
  - Reler o mundo antes de efeito depois de espera longa (aprovação que ficou dias). Hoje a Mai só confere a validade do grant e a expiração da aprovação (01 §S7).
  - Separar memória de execução (checkpoint) de memória de organização (`knowledge`). Já é assim, só que o `knowledge` não tem revisão (MAI-R09).
- **Rejeitar.**
  - `thread_id` como única identidade: Mai tem organização, missão, execução, grant e aprovação como entidades próprias com ID estável (NN-019).
  - Persistência acoplada ao grafo do framework e `interrupt()` dentro de laço de reexecução: reexecução do nó é exatamente o risco de duplicar efeito (MAI-R03).
  - Memória sem revisão: o Store do LangGraph não impõe quarentena nem autorização; a Mai precisa de ambas (MAI-R09).
- **Relação:** MAI-R02, MAI-R03, MAI-R09, MAI-R10.

### 1.3 AutoGen e Microsoft Agent Framework

- **Fato (A, pesquisa anterior):** repositório do AutoGen arquivado, sem manutenção, sem correções de segurança; sucessor MAF.
- **Licença (A, lida aqui).** AutoGen: código MIT (`LICENSE-CODE`), documentação CC-BY-4.0 (`LICENSE`). MAF: MIT.
- **Mecanismo no sucessor (M).** Workflows tipados em grafo; checkpoint ao fim de cada superstep; armazenamento em memória ou Cosmos DB; padrão pedido/resposta para humano; foco em processo único, com distribuição planejada (learn.microsoft.com, **não aberto**).
- **Adotar como princípio [candidata].** Risco de ciclo de vida de terceiros é dado de decisão: um framework multiagente de grande fornecedor foi arquivado. Justifica manter o núcleo com contratos próprios (NN-020) e testar a substituição de dependência.
- **Rejeitar.** Conversa de grupo de agentes como mecanismo de coordenação sem contrato de missão e aceite; dependência de framework de terceiros no núcleo.
- **Relação:** decisão de arquitetura (doc 07+, outro redator); MAI-R01 (composição por primitivos próprios).

### 1.4 CrewAI

- **Mecanismo (M, docs.crewai.com não aberto).** Papéis e tarefas; processo hierárquico com gerente; delegação ligada por padrão; entrada humana por tarefa; memória de curto prazo, longo prazo, entidade e contextual; Flows com estado. A própria busca anterior registrou divergência de documentação sobre a criação automática do gerente (confiança baixa nesse detalhe).
- **Licença.** MIT, crewAI Inc. (**A**).
- **Adotar como princípio [candidata].** Entrada humana como ponto explícito de uma tarefa; distinção entre tipos de memória como taxonomia de estudo (não de implementação).
- **Rejeitar.**
  - Delegação irrestrita por padrão: contraria NN-016 e o modelo de `Grant` com pai (a Mai exige `grants.create` delegável dentro da própria concessão; 01 §S7).
  - "Equipe de papéis fixos": MAI-E08/MAI-R01 pedem composição não predefinida e `AGENTS.md:5` de `apps/institution` proíbe receitas.
- **Crítica comunitária (B):** quebra de API entre versões e depuração por log (tianpan.co, autor possivelmente interessado).
- **Relação:** MAI-R01, MAI-R08, MAI-R09.

### 1.5 n8n

- **Mecanismo (M, docs.n8n.io não aberto; 404 no caminho tentado do repositório de docs).** Modo fila com workers e Redis (`EXECUTIONS_MODE=queue`), concorrência por worker padrão 10; gatilhos de webhook e agenda.
- **Licença (A).** Sustainable Use License: não é open source. Uso interno de negócio ou não comercial, redistribuição só gratuita e não comercial; arquivos `.ee.` sob licença própria. Conferido em `n8n-io/n8n/master/LICENSE.md`.
- **Adotar como princípio [candidata].** Trigger como entidade de primeira classe e separação entre quem enfileira e quem executa. A Mai já tem ambos (`triggers`, `jobs`; 01 §S4).
- **Rejeitar.** Reutilizar código (licença incompatível com produto distribuível); workflow visual fixo como linguagem de composição, porque em Mai o fluxo é decidido por missão e agentes.
- **Comunidade (B):** documentação de produção do modo fila tida como rasa; falhas de Redis frequentes. Lição: a Mai é nó único hoje (01 §S4.5) e deve declarar isso, não prometer escala.
- **Relação:** MAI-R02 (limites reais), trigger em 05.

### 1.6 Odoo e ERPNext

- **Mecanismo (M para Odoo; ERPNext sem fonte aberta).** Odoo: grupos mais regras de registro por `company_ids`; atribuição de grupo vale para todas as empresas, e papéis diferentes por empresa exigem regras complicadas (**B**, fórum).
- **Licenças (A).** Odoo Community LGPL-3.0 (a edição Enterprise é separada, **não verificada**); ERPNext GPL-3.0.
- **Adotar como princípio [candidata].** Autoridade por entidade e não global: em uma holding, o mesmo humano tem papéis diferentes em subsidiárias. Reforça a decisão já tomada no doc 15 ("papel organizacional não implica acesso"), onde o acesso vem de `Grant` por escopo e não do papel.
- **Rejeitar.** Código copyleft forte (ERPNext GPL-3.0; só estudo conceitual); esquema contábil e de módulos de ERP; papel como lista de permissões sem prazo, limite nem revogação por delegação.
- **Relação:** MAI-R01, MAI-R11, MAI-R15.

### 1.7 GitHub (Copilot coding agent) e Linear

- **Mecanismo (M, docs não abertas).**
  - GitHub: o agente abre PR em rascunho, não o marca como pronto, não aprova nem faz merge; quem pediu o PR não o aprova; workflows só rodam após clique de usuário com escrita; internet restrita por firewall, com aviso no PR quando algo é bloqueado.
  - Linear: delegar a um agente mantém o humano responsável pela conclusão; o agente só aparece se tiver acesso ao time.
- **Licença.** Serviços proprietários; só referência de desenho.
- **Adotar como princípio [candidata].**
  - Separação entre quem executa e quem aceita (MAI-R13).
  - Humano continua responsável na delegação.
  - Bloqueio registrado como dado visível (firewall com aviso), alinhado a MAI-E03/E04.
  - Rascunho como evidência revisável.
- **Rejeitar.** GitHub como autoridade do ciclo de missão (NN-015: GitHub não é IPC); "issue = tarefa de código" para uma Mai de propósito geral.
- **Relação:** MAI-R07, MAI-R13, MAI-R14.

### 1.8 MCP (Model Context Protocol)

- **Fatos lidos (A, `authorization/index.mdx` de 2026-07-28).**
  - Autorização é opcional; o servidor MCP é resource server OAuth 2.1.
  - Clientes **MUST** usar Resource Indicators (RFC 8707); o servidor **MUST** validar a audiência do token e responder 401 se inválido (l. 305-312).
  - `MUST NOT` enviar ao servidor tokens que não foram emitidos pelo seu servidor de autorização; servidor `MUST NOT` aceitar nem repassar outros tokens (l. 312-317). É a proibição de token passthrough.
  - Escopo vem do desafio `WWW-Authenticate`, com elevação incremental; validação de `iss` (RFC 9207) contra mix-up (l. 211-213); token nunca na query string (l. 271).
- **Licença (A, lida aqui).** Em transição de MIT para Apache-2.0; código e especificação novos em Apache-2.0; documentação, exceto especificação, em CC-BY-4.0.
- **O que a especificação NÃO resolve (inferência, confiança média).** Trata cliente para servidor de ferramenta. Não define delegação entre agentes com grant derivado e limitado, orçamento, revogação em cascata, aprovação por hash de ação, proveniência de artefato nem verificação de resultado. Coerente com o doc 15 ("referências, não solução de domínio").
- **Riscos de ecossistema (M/B, não abertos aqui).** Envenenamento de descrição de ferramenta e "rug pull" (definição muda após aprovação); mitigações citadas: fixar hash da definição, lista de servidores permitidos, saída de ferramenta tratada como entrada hostil, nova aprovação quando a lista de ferramentas muda (CSA, Elastic, OWASP via CSA).
- **Adotar como princípio [candidata].**
  - Audiência explícita em grant e credencial; proibição de repassar token.
  - Escopo mínimo com elevação incremental.
  - Hash da definição da ferramenta fixado na aprovação: a Mai já guarda `content_hash` em `tool_versions` (`Db.cs`) mas não o liga a uma aprovação nem a reaprovação na mudança (MAI-R06).
  - Descoberta de ferramenta só por lista autorizada, nunca por varredura.
- **Rejeitar.** Confiar na descrição da ferramenta como dado seguro; descoberta automática de servidores sem lista; adotar MCP como contrato interno de missão ou de grant sem NN-022.
- **Relação:** MAI-R06, MAI-R14, MAI-R15, MAI-E05.

### 1.9 A2A (Agent2Agent)

- **Fatos lidos (A, `docs/specification.md`).**
  - Estados de tarefa: `SUBMITTED`, `WORKING`, `COMPLETED`, `FAILED`, `CANCELED`, `REJECTED`, mais os interrompidos `INPUT_REQUIRED` e `AUTH_REQUIRED` (l. 423, 1591).
  - Os terminais são `COMPLETED`, `FAILED`, `CANCELED`, `REJECTED`; mensagens a tarefa terminal geram `UnsupportedOperationError` (l. 152, 177, 282).
  - `AUTH_REQUIRED` delega ao cliente a autorização dentro da tarefa (l. 1896).
  - Agent card para descoberta, assinatura opcional; versão 1.0 trouxe mudanças incompatíveis.
- **Licença (A).** Apache-2.0.
- **Adotar como princípio [candidata].**
  - Pedir autorização ou entrada é **estado explícito** da tarefa, não falha. Mapeia para a lacuna de `blocked`/`waiting_approval` da missão da Mai (01 §S3; 05 §3.1).
  - REJEITADA distinta de FALHOU: recusa por política não é erro de execução.
  - Estado terminal imutável.
- **Rejeitar.** Adotar os estados A2A como estados internos de missão (o doc 15 tem estados próprios; mapear, não unificar, até haver segundo consumidor real, NN-022); presumir confiança entre organizações pela existência de agent card.
- **Relação:** MAI-E05, MAI-R10, MAI-R14.

### 1.10 Claude Code e Codex (agentes de engenharia)

- **Mecanismo (M, docs não abertas).**
  - Claude Code: dois eixos, permissão (o agente pede) e sandbox (o SO impede), com isolamento de arquivos e de rede; se o sandbox não sobe, o padrão é avisar e rodar sem ele, a menos que `failIfUnavailable`; modo automático com classificador separado, motivado por fadiga de aprovação.
  - Codex: rede desligada por padrão; política de aprovação separada do sandbox; regras por prefixo de comando; proxy de rede com política de domínio.
- **Licenças (A).** Claude Code: proprietária (Commercial Terms). Codex: Apache-2.0.
- **Adotar como princípio [candidata].** Sandbox como camada independente da decisão do modelo, com **falha fechada** (a Mai já nega `exec.run` sem `bwrap`: `Sandbox.cs:59`, melhor que o padrão do Claude Code descrito acima). Aprovação por hash e uso único (já existe). Reduzir fadiga com grants amplos e revisáveis em vez de perguntar a cada ação.
- **Rejeitar.** Confirmação humana por comando como único controle; modo de pular permissões como atalho; supor que sandbox local equivale a isolamento multiusuário de organização.
- **Relação:** MAI-R03, MAI-R06, MAI-R07.

### 1.11 Devin

- **Mecanismo (M, docs.devin.ai não aberta).** Playbooks gerados de sessões bem-sucedidas; conhecimento marcado como útil ou enganoso por sessão; unidade de custo (ACU); limite de ações repetidas contra laço caro.
- **Licença.** Serviço proprietário.
- **Crítica independente (B, 2025, possivelmente defasada).** Em avaliação da Answer.AI, 3 de 20 tarefas concluídas, com persistência em soluções impossíveis em vez de reconhecer bloqueio.
- **Adotar como princípio [candidata].** Marcar conhecimento como útil ou enganoso (padrão concreto de revisão de memória, MAI-R09); detecção de repetição; reconhecer bloqueio como resultado legítimo (MAI-R10).
- **Rejeitar.** Aprendizado automático sem revisão e grant; autonomia sem sinal de bloqueio.
- **Relação:** MAI-R09, MAI-R10, MAI-R12.

### 1.12 Dots (OpenAI) e Grok Bot (xAI)

- **Confiança: M/B**, principalmente imprensa e blogs (techcrunch, thenewstack; páginas oficiais listadas por busca e **não abertas**). Contexto de mercado, não evidência técnica.
- **Dots (29/09/2026).** Agente pessoal sempre ativo; identidade, credenciais e ferramentas por Dot; permissões configuráveis, pausa e redirecionamento; a OpenAI afirma que injeção de prompt é reduzida, não eliminada. Review independente cita 8,6% de violações de escopo em tarefas de cinco passos (**B**, **não verificado** no system card). Preços divergentes, **não confirmados**.
- **Grok Bot (beta desde agosto/2026).** "Colegas" persistentes com papel e histórico; computador em nuvem que continua com o cliente desligado; transformar demonstração em habilidade reutilizável. Fórum do Cursor traz relatos de "Bot failed to respond" (**B**, relatos de usuários).
- **Adotar como princípio [candidata].** São a referência de produto mais próxima de "trabalho continua com o cliente fechado" (MAI-R02) e confirmam a demanda de mercado por agentes persistentes. **Inferência:** são agentes pessoais por assinatura, não cozinha organizacional com autoridade componível, e isso diferencia a Mai.
- **Rejeitar.** Persona ou nome do agente como identidade (NN-019); "aprender fazendo uma vez" sem revisão e grant; qualquer promessa de continuidade sem declarar a infraestrutura real (a Mai não presume capacidade da Qnax). Ambos fechados, sem licença reutilizável.
- **Relação:** MAI-R02, MAI-R09.

## 2. Síntese: o que as referências cobrem e o que não cobrem

| Tema da Mai | Melhor cobertura externa | Fica sem resposta nas fontes lidas | Requisitos |
|---|---|---|---|
| Retomada sem repetir efeito | Temporal (tentativas, heartbeat), LangGraph (idempotência antes de `interrupt`) | Fencing do efeito externo; nenhuma doc garante no-máximo-uma-vez | R02, R03 |
| Pausa para decisão humana | LangGraph `interrupt`, A2A `INPUT_REQUIRED`/`AUTH_REQUIRED` | Prazo de espera e expiração da pausa | R07, R10 |
| Falha do diretor (coordenador) | nenhuma fonte lida | Substituição de coordenador sem perda | R10 |
| Revogação em cascata de grants | nenhuma (MCP trata audiência; Odoo, grupos) | Grant derivado com cascata e revalidação de execução em curso | R11, R15 |
| Orçamento composto | Devin (ACU), SDKs com teto opcional | Orçamento por organização, missão e agente com liberdade | R07, R12 |
| Criação segura de ferramenta | MCP (hash, lista), Codex (prefixos) | Ferramenta criada por agente nascer com autoridade menor ou igual à do criador | R06 |
| Memória revisada | Devin (útil/enganoso), LangGraph Store | Quarentena e autorização de memória | R09 |
| Prova independente de resultado | GitHub (rascunho, aprovação independente, CI) | Prova de que o agente não foi ajudado por fora | R13 |
| Recursos de outros produtos, direitos, proveniência | MCP/A2A (contratos), Odoo (escopo por entidade) | Proveniência e direitos de artefato | R14 |

**Inferência:** nenhuma referência cobre sozinha revogação em cascata, orçamento composto, falha de diretor e prova independente. São pontos em que a Mai precisa de hipótese própria testável (P1 do 02), e a ausência de referência não é prova de impossibilidade nem de originalidade.

## 3. Escuta de comunidades

**Aviso:** nenhuma thread de HN ou Reddit foi aberta. Os indícios vêm de blogs, fóruns de produto e relatos de fornecedor. Contagens e valores em dólar são autorrelatados. Cada linha traz a confiança.

### 3.1 O que aprovam

| Indício | Fonte | Confiança |
|---|---|---|
| Fronteira dura de sandbox somada à permissão, no lugar de só perguntar | Anthropic (auto mode) e Codex apresentam isso como resposta à fadiga de aprovação | M |
| Humano continua responsável e revisa antes de integrar (rascunho, aprovação independente) | docs do GitHub e do Linear | M |
| Checkpoint e retomada como característica de produção | argumento de venda dos próprios fornecedores (LangGraph, MAF); aprovação do usuário final não medida | M, baixa para "aprovam" |
| Playbooks e habilidades extraídos de sessões boas | Devin, Grok Bot; aceitação real não medida | M/B |
| Voltar ao código simples quando o framework atrapalha | relatos de times que removeram LangChain e LangGraph (dev.to) | B |

### 3.2 O que rejeitam

| Indício | Fonte | Confiança |
|---|---|---|
| Custo descontrolado e laços infinitos (caso autorrelatado de US$ 47.000; preprint sobre laços agênticos) | repositório de relatório de incidentes, runcycles.io (vendor), arXiv 2607.01641 | B, preprint não lido |
| Falta de observabilidade: rastrear uma decisão por vários agentes e dezenas de chamadas | hackernoon | B |
| Depuração através de abstrações e quebra de API entre versões | tianpan.co | B |
| Agente que persiste em tarefa impossível ou ultrapassa escopo | Devin (2025), Dots (8,6%, não verificado) | B |
| Falha de resposta ou perda de bot | fórum do Cursor sobre Grok Bot | B |
| Fadiga de aprovação, que empurra para pular permissões; relatos de exclusão de arquivos com permissões desligadas | atomicobject, Anthropic, blogs; a issue citada (#10077) **não foi verificada** | M/B |
| Injeção de prompt e exfiltração (combinação de dados privados, conteúdo não confiável e canal externo); envenenamento e rug pull de ferramenta MCP | Willison, CSA, Elastic | M/B |
| Operação do Temporal: troca de código com execuções em voo quebra por não determinismo | blogs, vendor | B |

### 3.3 O que desejam (dedução do que pedem ou contornam; confiança baixa)

- Teto de custo e de passos por padrão, com alerta, sem eliminar a liberdade.
- Um rastro único e legível de decisão e ação entre agentes e ferramentas.
- Retomada sem perda de estado e sem repetir efeito colateral.
- Permissão granular, revisável e revogável, com menos cliques, mas com sandbox real.
- Aprovação por humano diferente de quem pediu, e resultado verificável por teste e não por afirmação do agente.
- Autonomia que assuma e sinalize bloqueio em vez de insistir.

### 3.4 Como usar a escuta

Os desejos de 3.3 alinham-se aos princípios do 02 (P2 falha é dado; P4 limites reais) e a MAI-R03, R07, R10, R12 e R13. **Não são requisitos** até serem convertidos em aceite com método de prova (04 e 05). A escuta é indício para priorização, jamais evidência de que a Mai os atende.

## 4. Princípios candidatos extraídos (resumo, todos [candidata])

1. **Efeito externo registrado antes de seguir, com identidade de chamada lógica estável** (Temporal, LangGraph): base de MAI-R03.
2. **Pausa para decisão é estado, não erro** (LangGraph, A2A): base do estado `blocked`/`waiting_approval` (05).
3. **Reler o mundo antes do efeito após espera longa** (LangGraph).
4. **Sandbox falha fechada, independente do modelo; aprovação por hash** (Claude Code, Codex, MCP): já parcialmente na Mai.
5. **Audiência explícita; sem repasse de credencial** (MCP): base de grant por recurso (MAI-R15).
6. **Hash da definição de ferramenta fixado na aprovação** (MCP/CSA): base de MAI-R06.
7. **Quem executa não aceita sozinho** (GitHub, Linear): base de MAI-R13.
8. **Memória candidata em quarentena, marcada útil ou enganosa, com proveniência** (Devin, LangGraph): base de MAI-R09.
9. **Orçamento com alerta e pausa, não aborto, e detecção de repetição** (Devin, escuta 3.2): base de MAI-R12.
10. **Declarar limites reais** (n8n, Temporal, AutoGen arquivado): nó único, sem promessa de escala, sem dependência de framework no núcleo.

## 5. Pendências deste documento

1. Reabrir com acesso liberado as páginas de docs de Temporal, LangGraph, MCP, A2A, Claude Code, Codex e Grok Bot para elevar M a A; ler HN e Reddit diretamente.
2. Verificar: licença do Odoo Enterprise e do ERPNext para qualquer reuso; preços e números do Dots; issue #10077 do Claude Code; limites de histórico e payload do Temporal; existência de fencing no Temporal.
3. Localizar os caminhos corretos (404 aqui) da segurança do MCP, processos e memória do CrewAI, modo fila do n8n e Event History do Temporal.
4. Revisão independente (#1101) deste documento.
