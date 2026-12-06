# 02 — Perguntas do proprietário, lacunas e requisitos candidatos

> Parte do [dossiê Mai](README.md), como especificação candidata, não normativa. As marcas seguem a legenda do README: **[main]**, **[teste-declarado]**, **[candidata]**, **[não testado]** e **[lacuna]**. A evidência de cada linha está em [01-Auditoria-interna.md](01-Auditoria-interna.md) (§S1–S14 e §4).
> **Todos os requisitos MAI-R abaixo são [candidata].** Nenhum foi aceito, implementado ou testado. Eles não pressupõem solução técnica, e a escolha de mecanismo é posterior (E5/E6) e respeita ADR-0052, NN-011 e NN-022.

## 1. Princípio de prova (vale para todos os requisitos)

- **P1 — A Mai realiza a missão por si.** O aceite de capacidade exige execução pela própria Mai, com provedor de IA real configurado pelo proprietário e sem intervenção externa no meio da missão. Um roteiro de agente de desenvolvimento (Claude, Codex etc.) ou o `ScriptedModel` provam só a plataforma, nunca a capacidade.
- **P2 — Falha observada é dado.** Uma tentativa que falha é registrada com causa, custo e estado preservado. Ela não é escondida, repetida até passar nem substituída por correção manual.
- **P3 — Separação de evidência.** Cada aceite declara o nível de prova:
  - **A** — teste headless com modelo roteirizado (plataforma).
  - **B** — execução real em servidor (processo, systemd, VPS).
  - **C** — missão real com IA real.
  - **D** — observação de uso humano ou aparelho, quando houver evidência disponível. É complementar e **nunca um gate de aceite ou etapa de validação humana pendente**.

  CI, emulador ou headless nunca contam como D (NN-017, [ADD-0035 — automação plena](../../governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md)). Ausência de evidência física vai para `known_issues`, sem suspender integração ou criar aceite manual.
- **P4 — Limites reais.** Nenhum requisito promete execução ilimitada. Os limites (orçamento, passos, profundidade, nó único) são explícitos, configuráveis e explicados, sem limitador arbitrário.

## 2. Cobertura das perguntas do proprietário (comentário de #1099)

| # | Pergunta | Estado hoje | Requisitos candidatos |
|---|---|---|---|
| Q0 | Cozinha organizacional de propósito geral; holding por composição, sem template | **[main]** composição livre **[teste-declarado]** (A); **[não testado]** com IA real | MAI-R01 |
| Q1 | Execução remota persistente com cliente fechado, em limites reais | **[main]** fila durável, lease, fencing, checkpoint; reinício só simulado no mesmo processo (A); **[não testado]** B/C | MAI-R02, MAI-R03 |
| Q2 | Investigar missão desconhecida | **[lacuna]**: sem primitivo de investigação/planejamento, memória não injetada, sem gestão de contexto | MAI-R04, MAI-R05 |
| Q3 | Criar/descobrir ferramentas | criar: **[main]** **[teste-declarado]**; descobrir: parcial (`tools.list` interno), `effects` autodeclarado | MAI-R06 |
| Q4 | Pedir recursos | **[lacuna]**: orçamento só pelo dono, sem comando de pedido | MAI-R07 |
| Q5 | Delegar | **[main]** **[teste-declarado]** (`missions.assign`, grants delegáveis com cascata) | MAI-R08 (ressalva de mensagens) |
| Q6 | Memória e aprendizado persistem | **[main]** **[teste-declarado]** (`knowledge.*` versionado, ACL, FTS) | — |
| Q6b | …são revisados e autorizados | **[lacuna]** | MAI-R09 |
| Q7 | Retomada após falha de agente/diretor/worker | worker: **[teste-declarado]** (simulado); diretor: sem substituição; missão não vira `failed`/`blocked`; efeito de ferramenta externa pode repetir | MAI-R02, MAI-R03, MAI-R10 |
| Q8 | Humanos entram e colaboram | parcial: humano criado pelo dono com token; **[lacuna]** convite/identidade Eco/papéis | MAI-R11 |
| Q8b | …revogam autoridade | **[main]** **[teste-declarado]** (grant em cascata, token) | MAI-R11 (revogação entre humanos) |
| Q9 | Orçamento limita sem eliminar liberdade | **[main]** reserva/liquidação **[teste-declarado]**; sem conta = sem limite; mede só inferência; reservas órfãs (hipótese) | MAI-R07, MAI-R12 |
| Q10 | Resultado comprovado sem intervenção que mascare incapacidade | parcial: evidência = existência de artefato; agente pode se autoconcluir; **[lacuna]** verificador independente | MAI-R13 |
| Q11 | Recursos Numa/Lunet por composição genérica, com direitos, grants e proveniência | só especificado (doc 15/17); **[lacuna]** no código (sem `ResourceRef`, grant só por organização, egress nega rede privada) | MAI-R14, MAI-R15 |
| Q12 | Distinguir mecanismos, hipóteses e provas | este dossiê (legenda + P3) | — |
| Q13 | Referências externas e experiência pública | documento 03 consolida referências e escuta localizada; comunidades/hosts inacessíveis permanecem lacuna explicitada, não evidência de consenso | — |

## 3. Requisitos candidatos

Formato: ID — requisito. *Origem.* **Aceite** (nível de prova). Estado atual.

- **MAI-R01** — Qualquer estrutura organizacional (holding, subsidiárias, equipe plana, assistente pessoal) é composta pelos mesmos primitivos, sem template nem tipo fixo. *Q0, MAI-E01, MAI-E08.* **Aceite:** A já existe (`InstitutionTests.cs:11,42`); C: a Mai, com IA real, monta por ferramentas uma estrutura pedida em linguagem natural, com registro auditável. Estado: A **[teste-declarado]**; C **[não testado]**.
- **MAI-R02** — Missão iniciada continua com o cliente fechado e sobrevive à morte do processo e ao reinício da máquina, retomando do último checkpoint sem duplicar efeitos. *Q1, Q7, MAI-E02.* **Aceite:** B: kill -9 do processo e reboot com missão em andamento, verificando retomada, contagem de efeitos e custo. Estado: só A simulado (`ExecutionTests.cs:278,307`); B **[não testado]**.
- **MAI-R03** — Efeito externo de ferramenta (`exec.run`, `web.fetch`, `files.write`, http) é executado no máximo uma vez por chamada lógica, ou marcado `indeterminate` e exposto à decisão. Nunca é repetido em silêncio. *Q7; risco B em 01 §S4.1.* **Aceite:** A: teste que interrompe entre efeito e registro e prova a não repetição; B como em R02. Estado: **[lacuna]** (só `tools.invoke` protegido).
- **MAI-R04** — Diante de missão desconhecida, o agente consegue investigar, registrar hipóteses e plano, pedir o que falta e decompor em submissões, com estado persistido entre passos. *Q2.* **Aceite:** C: missão aberta sem instrução de método, com trilha observável de investigação → plano → execução → resultado ou falha explicada. Estado: **[lacuna]**.
- **MAI-R05** — Missões longas não falham por crescimento de contexto. A continuidade é preservada por mecanismo explícito e auditável. *Q2; 01 §S4.4.* **Aceite:** A: missão acima do limite de contexto do modelo configurado conclui ou para em estado retomável; C: missão real longa. Estado: **[lacuna]** (estouro leva a `failed`).
- **MAI-R06** — Ferramentas criadas ou descobertas têm descritor com versão, efeitos, permissões exigidas e saúde. Os efeitos declarados são verificados ou tratados como não confiáveis. Descoberta externa só por contrato estudado (ex.: MCP) e grant. *Q3, doc 15 `Tool`.* **Aceite:** A: ferramenta que declara `none` e tenta efeito externo é bloqueada ou reclassificada. Estado: criar **[teste-declarado]**; o resto **[lacuna]**.
- **MAI-R07** — Agente pode pedir recurso (orçamento, ferramenta, acesso, humano) por um pedido rastreável, decidido por quem tem autoridade delegada, e a missão fica bloqueada com motivo visível até a decisão. *Q4, Q9.* **Aceite:** A + C. Estado: **[lacuna]**.
- **MAI-R08** — Delegação entre agentes exige autoridade explícita. Acordar outro agente por mensagem não contorna grant nem orçamento. *Q5; 01 §S7.* **Aceite:** A: agente sem grant não consegue gerar trabalho em outro agente fora do escopo. Estado: delegação por missão **[teste-declarado]**; via mensagem **[lacuna]**.
- **MAI-R09** — Memória e aprendizado têm ciclo proposta → revisão → autorização → uso, com retenção, correção e esquecimento. Instruções de agente mudam por revisão auditável. A memória autorizada chega ao contexto sem depender de o modelo lembrar de buscá-la. *Q6b.* **Aceite:** A + C. Estado: **[lacuna]**.
- **MAI-R10** — Falha de execução, ferramenta, provedor ou orçamento leva a missão a estado explícito (`blocked`/`failed` com causa), preserva progresso e permite reatribuição ou substituição de diretor sem perda. *Q7, MAI-E04.* **Aceite:** A + B. Estado: **[lacuna]** (estados nunca atribuídos, 01 §S3).
- **MAI-R11** — Humanos entram por convite com identidade Eco, têm papéis delegáveis e podem revogar a autoridade de outros dentro do que receberam. Sem dono único como ponto de falha, e com aprovadores delegáveis. *Q8, Q8b, MAI-E01, MAI-E07.* **Aceite:** A; B para dois principals reais e revogação. Observação D é complementar, nunca gate. Estado: **[lacuna]**; depende de contrato de identidade do Eco (doc 17).
- **MAI-R12** — Orçamento cobre todo recurso com custo (inferência, ferramentas, sandbox, busca). Reservas órfãs são recuperadas, e ausência de conta é escolha explícita, não ilimitado implícito. *Q9.* **Aceite:** A: crash entre reserva e liquidação libera ou reconcilia. Estado: inferência **[teste-declarado]**; o resto **[lacuna]**.
- **MAI-R13** — Conclusão de missão exige verificação independente do executor, por outro agente, humano ou verificação automática declarada (ex.: testes, hash, critério executável). O registro distingue "concluída e verificada" de "declarada pelo executor". *Q10.* **Aceite:** A + C, conforme P1/P2. Estado: **[lacuna]** (autoconclusão possível, 01 §S3).
- **MAI-R14** — Mai usa recursos de outros produtos (projeto Numa, operação Lunet) só por capability descoberta e grant por recurso, com direitos e proveniência registrados no artefato. Sem dependência direta entre Products (NN-002) e sem exigir o Hub (NN-003). Ausência de capability vira dado na missão. *Q11, MAI-E03.* **Aceite:** C ponta a ponta. Estado: **[lacuna]**; depende de contratos Eco (doc 17).
- **MAI-R15** — Grant aponta para recurso específico, e `limits` é aplicado de fato ou removido do modelo. *Q11, doc 15 `Grant`.* **Aceite:** A. Estado: **[main]** campo gravado e **nunca lido** (`Commands.Institution.cs:260,290,310`, conferido).

## 4. Referência primária sobre retomada (Temporal)

- **Fonte indicada pelo proprietário:** https://docs.temporal.io/durable-execution. **Não foi aberta neste ambiente:** o proxy responde `403 no rule or network setting allows this host`. A política de rede não foi contornada e o ambiente não foi alterado.
- **Original acessível usado no lugar:** o repositório oficial `temporalio/documentation`, arquivo `docs/evaluate/understanding-temporal.mdx` (branch `main`, lido em 05/12/2026 via `raw.githubusercontent.com`). Não é a página indicada, e a equivalência de conteúdo não foi verificada.
- **Mecanismos lidos e relevância para a Mai:**
  - "Durable Execution guarantees that your code runs to completion, even when the process or machine running it fails" (l. 33). Esse é o patamar de MAI-R02.
  - Comandos viram eventos persistidos. Após crash, o worker reconstrói o estado por replay do Event History e retoma "from the point of failure" (l. 164–168). A Mai hoje usa checkpoint, não replay; a escolha cabe à fase E5, sob ADR-0052.
  - Activities (efeitos externos) são reexecutadas por política de retry configurável (l. 60–70). A doc não garante que o efeito ocorra no máximo uma vez, o que reforça MAI-R03: a não duplicação é responsabilidade do desenho dos efeitos.
  - Workers pedem trabalho por Task Queue: "Nothing is pushed to a Worker" (l. 132–134). Isso é análogo ao `TryClaim` da Mai (01 §S4).
- **Licença:** Temporal é MIT segundo a [pesquisa](../../eco/investigacao-claude-1095/mai-pesquisa-externa.md), não reverificado aqui. É referência de mecanismo, não dependência proposta (NN-022).

## 5. O que falta para G1 da frente Mai

1. Baseline real: rodar `dotnet test` em `apps/institution` (46 casos) num ambiente com SDK, e registrar o resultado com o SHA.
2. Documento 03: referências e comunidades a partir de fontes primárias completas. A maioria dos hosts está bloqueada aqui, e a pesquisa atual se apoia em resumos de busca.
3. Revisão independente (#1101) de 01 e 02.
4. Documentos 04 em diante (produto acabado, jornadas, domínio/estados, arquitetura, dados, segurança, distribuição, matriz, validação, roadmap, mandato).
5. Reconciliação com #1092 e #1093 quando forem integrados.
6. Handoff da frente em `docs/governance/handoffs/`, validado pelo check de consistência (exige SDK).
