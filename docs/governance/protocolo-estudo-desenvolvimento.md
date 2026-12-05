# PROTOCOLO-ESTUDO-DESENVOLVIMENTO — Investigação, consolidação e entrega

> **Status:** diretriz operacional expressamente determinada pelo proprietário em 01/11/2026.
> **Aplicação:** todos os agentes e todos os Products do Ecosystem. Complementa `MANIFEST.md`, `AGENTS.md`, documentos normativos e decisões locais; não altera sua precedência nem dispensa ADR, permissões, integração ou DEVICE.
> **Objetivo:** impedir programação sem entendimento e pesquisa sem decisões executáveis. Este é o protocolo canônico: seis macroetapas (seções 1–6), com fundação, gates e verificação integral explicitados na seção 10; arquivos `AGENTS.md` devem referenciá-lo, não criar versões divergentes.

## 0. Reconhecer o tipo de missão e o estado atual

Antes de agir, classificar o mandato como **estudo**, **consolidação**, **desenvolvimento** ou uma combinação explícita. *Estudar* descobre e compreende; *consolidar* decide e registra tarefas; *desenvolver* implementa e valida. Uma missão só de estudo **não autoriza alterar código**. Missão de desenvolvimento **não autoriza pular** estudo e confronto crítico: reaproveitar evidências recentes, mas conferir validade. Identificar o Product, o escopo autorizado, os documentos/decisões vigentes e trabalho concorrente (main, branches, PRs, Issues e handoffs). Registrar a base observada e os bloqueios reais.

## 1. Auditoria interna — conhecer profundamente o produto

Inspecionar implementação e comportamento efetivos: código, arquitetura, componentes, dependências, contratos, testes, build, documentos, decisões, roadmap, issues, PRs, handoffs e trabalho em curso. Identificar capacidades verificadas, parciais, ausentes, legadas, quebradas e apenas propostas; não converter relatos em causas técnicas. Não presumir que documentação representa a main. Antes de criar recurso, buscar equivalentes existentes e sua autoridade de dados. Registrar evidências com `caminho:linha`, commit, cenário ou teste quando disponível.

**Saída:** inventário rastreável de estado atual, hipóteses, riscos e lacunas; distinção explícita entre fato, inferência e proposta.

## 2. Pesquisa externa abrangente — compreender o estado da arte

Investigar produtos concorrentes e adjacentes, diferentes filosofias, bibliotecas, frameworks e soluções open source reais. **Abrir e estudar código** (não somente README), contratos, ADRs, documentação, artigos técnicos, benchmarks, pesquisas científicas quando aplicáveis e testes. Comparar decisões de arquitetura, trade-offs, desempenho, compatibilidade, segurança, UX e manutenção. Buscar alternativas que desafiem a ideia inicial; evitar catálogos superficiais e copiar tecnologia/propriedade de terceiros.

**Saída:** referências verificáveis com o mecanismo técnico aprendido, suas limitações, condições de aplicação e a relevância para o Product.

## 3. Comunidades — investigar experiência real

Consultar issues, discussões, avaliações, fóruns, propostas e relatos de usuários/desenvolvedores. Catalogar **aprovam / rejeitam / desejam**, incluindo problemas recorrentes de acessibilidade, desempenho, fluxo, ergonomia, manutenção e expectativas frustradas. Distinguir relato isolado, padrão repetido e defeito comprovado; não inventar prevalência ou transformar opinião em estatística. Identificar também demandas não atendidas pela concorrência.

**Saída:** síntese de necessidades e antipadrões com links/evidências e grau de confiança.

## 4. Confronto crítico — realidade externa × código × identidade do produto

Retornar à implementação real e comparar descoberta por descoberta: **já existe e funciona? incompleta? falta? contradiz a visão? aumenta acoplamento ou duplica autoridade?** Classificar em **incorporar / adaptar / rejeitar / investigar mais**, justificando alternativas, impactos, custo, risco, segurança, migração, performance, UX e compatibilidade. Preservar o diferencial do Product, o vault/dados do usuário e os boundaries do Ecosystem; não fazer reescrita ou extração sem prova. Para interfaces, estudar UX como frente própria: elegância, simplicidade progressiva, acessibilidade, conforto, touch/teclado, fluidez e performance.

**Saída:** matriz comparativa rastreável e decisões fundamentadas, inclusive justificativas para NÃO implementar.

## 5. Consolidação — converter conhecimento em execução

Atualizar a **fonte canônica** do Product (requirements/roadmap/plano vigente), sem criar roadmap paralelo concorrente. Cada entrega tem ID estável, escopo verificável, prioridade, dependências reais, decisão e justificativa, critérios de aceitação, testes esperados, status honesto e referências ao inventário/pesquisa. Dividir itens grandes por resultado observável sem perder rastreabilidade. Preservar descobertas e razões de rejeição. **Código presente ≠ tarefa fechada**; checklist marcado exige integração, evidência e validação pertinentes. Mudança normativa segue ADR/decisão do proprietário (NN-009/011).

**Saída:** tarefas executáveis e verificáveis, prontas para implementação autorizada; não um amontoado de features.

## 6. Implementação e validação — entregar comportamento real

Quando há autorização de desenvolvimento, priorizar risco de perda de dados, defeitos que bloqueiam uso e dependências indispensáveis; **TDD**: escrever reprodução/testes antes da correção sempre que viável. Implementar na autoridade canônica, integrar operações compartilhadas, evitar gambiarras/duplicações e adicionar regressões. Executar build e testes, comparar desempenho com baseline, observar funcionamento, gerar screenshots quando pertinentes e testar cenários reais. Distinguir rigorosamente:
- **Implementado:** alteração escrita, com commit/branch identificável.
- **Verificado automaticamente:** teste/build/CI executado, versão e resultados registrados.
- **Validado no aparelho:** somente quando houve validação física efetiva (NN-017); APK gerado não equivale a aceito.
- **Integrado/entregue:** PR, estado da integração, artefatos e evidências rastreáveis.

Nenhum agente afirma "corrigido" sem reprodução/evidência suficiente. Tarefas com DEVICE pendente permanecem abertas ou em review; registrar o que falta sem travar incrementos independentes.

## 7. Autonomia responsável e continuidade

- Reduzir ao mínimo aprovações e testes manuais do proprietário: decisões locais em escopo aprovado são autônomas; escalar **somente** direção estrutural/crítica ou ações exigidas pela política de integração. Não inventar consentimento ou validação.
- Buscar entregas substanciais e coerentes, com muitas melhorias compatíveis **sem diluir testes, rastreabilidade, reversibilidade ou qualidade**. Quantidade não é critério de pronto.
- Quando CI, review, terceiro, dispositivo ou outra dependência estiver esperando, registrar o impedimento e **avançar no próximo trabalho independente e autorizado**, sem disputar arquivos de agente ativo.
- Respeitar limites da sessão: não alegar execução contínua ou em segundo plano quando não existe agente/scheduler efetivamente executando.
- Registrar handoff em `docs/governance/handoffs/`: base, branch, tarefa, decisões, arquivos, evidência, bloqueios, próxima ação. A implementação integra via fluxo governado; não fazer merge manual para contornar CI/gates.

## 8. Aplicação específica por Product

| Product | Confronto obrigatório adicional |
|---|---|
| **Urbe / IA** | Editor e persistência confiáveis primeiro; agent tools e UI executam as mesmas operações canônicas; estudar código/agents/skills multimodais e integração, sem converter o Urbe em IDE ou criar segunda fonte de verdade. Publicações referencia notas reais; não replicar Editor de Páginas descontinuado. |
| **Lunet2D** | **Três estudos distintos e ordenados:** framework → editor → estúdio, validando independência e integração por contratos; UX e acessibilidade do editor/estúdio como investigação independente. |
| **Atlas Forge** | Exigir fórmulas, unidades, modelos físicos e fontes científicas; confrontar geografia causal, visual, LOD e performance com implementação e testes observáveis, não apenas aparência. |
| **Ecosystem / plataforma** | Verificar contratos, governança, ownership, reuso comprovado e independência dos Products; nunca promover abstração por mera semelhança (NN-002/004/020/022). |
| **Outros Products** | Aplicar as seis etapas e invariantes do componente, sem impor receitas ou tecnologias de outro Product. |

## 9. Checklist de fiscalização do agente

Uma entrega de estudo/consolidação deve permitir responder: **qual commit e código foram vistos? quais soluções/códigos externos foram estudados? o que a comunidade aprova, rejeita e deseja? que decisões foram confrontadas com o estado real? em quais IDs canônicos viraram trabalho?** Uma entrega de desenvolvimento deve responder adicionalmente: **quais testes foram escritos primeiro, executados, passaram/falharam, quais artefatos foram produzidos e o que permanece sem DEVICE/aceite?** Ausência de evidência deve ser declarada, nunca preenchida por suposição.

## 10. Fundação integral, direção e reconstruibilidade (evolução do método de 05/12/2026)

A qualidade documental do [dossiê Numa Dinâmico 00–10](../product-plans/numa-dinamico/dossie) é a referência de cobertura. **Produção não começa sem direcionamento claro.** O método abaixo explicita as seis macroetapas existentes; não é um segundo protocolo e não substitui MANIFEST, ADRs, permissões ou a política de integração.

### 10.1. Escala da missão

| Classe | Entendimento exigido |
|---|---|
| Correção localizada | Reprodução, contexto e causa, referências pertinentes, teste de regressão, correção e evidência; usar estudos anteriores válidos. |
| Nova funcionalidade ou mudança de UX relevante | Auditoria do domínio e UX, pesquisa, comunidades, alternativas, especificação da jornada e falhas, testes, integração. |
| Novo produto, reescrita, fundação ou arquitetura transversal | Fundação integral, cobertura de todos os domínios relevantes, revisão independente, provas de viabilidade e mandato rastreável. |

Não aplicar burocracia integral a uma correção trivial nem chamar uma alteração estrutural de correção localizada para escapar da investigação. Registre classificação e justificativa. O padrão é de qualidade e compreensão, não quantidade de arquivos nem tecnologias predeterminadas.

### 10.2. Encadeamento único

| Passo | Macroetapa correspondente | Saída mínima |
|---|---|---|
| E0 Direcionar | §0 | Mandato, fronteira de autoridade, objetivos, não objetivos, base e concorrência |
| E1 Auditar | §1 | Código e comportamento existentes, riscos, baseline ou impedimento |
| E2 Pesquisar | §2 | Fontes primárias, mecanismos e alternativas, limitações/licença |
| E3 Ouvir | §3 | Evidência de experiência, críticas/desejos e grau de confiança |
| E4 Entender | §§1–4 | Domínio, fluxos, arquitetura, UX, dados, estados e autoridade |
| E5 Confrontar | §4 | Decisões justificadas, hipóteses em aberto, contraprovas |
| E6 Especificar | §5 | Requisitos com ID, dependências, aceite, testes e plano |
| E7 Experimentar | §§4–5 | Provas isoladas de hipóteses quando necessárias e autorizadas |
| E8 Produzir | §6 | TDD quando viável, incrementos verticais, código e testes reais |
| E9 Verificar | §6 | Revisão, regressão, UX, segurança, desempenho e evidência |
| E10 Entregar e evoluir | §§6–7 | Integração, artefatos, documentação, feedback e próxima ação |

Passos iteram: nova evidência pode reabrir estudo, requisito ou decisão. A produção não é lugar para descobrir arbitrariamente a identidade do produto. Não fingir conclusão; prosseguir em frentes independentes autorizadas.

### 10.3. Gates de direção e prova

- **G0 (mandato):** direção e autoridade claras, escopo e critérios de sucesso registrados.
- **G1 (entendimento):** auditoria e pesquisa suficientemente rastreáveis, lacunas/hipóteses explícitas, mapa de fluxos e alternativas. Permite prova isolada autorizada; não autoriza implementar um produto incompreendido.
- **G2 (produção):** especificação suficiente para a fatia autorizada; arquitetura e contratos justificados, riscos/impedimentos avaliados, critérios e testes. Para produto novo/fundação/reescrita, revisão de reconstruibilidade e provas críticas pertinentes concluídas ou impedimentos explicitamente tratados conforme autoridade. Sem G2, nenhum scaffolding ou implementação produtiva da fatia. Testes de baseline são estudo; experimento novo deve ser separado e não disfarçar produção.
- **G3 (integração):** Definition of Done vigente, CI e evidências; integração pelo processo existente.
- **G4 (lançamento):** critérios do produto, estágio definido pelo proprietário, artefato e provas de distribuição, migração e recuperação. Não inventar validação física.

Gates não mudam a política de merge nem criam aprovação manual para toda tarefa; dentro de escopo autorizado, decisões de engenharia locais são autônomas. Dependências externas são registradas com precisão. Alterações materiais de direção, contratos, segurança e autoridade seguem NN-011 e a política aplicável.

### 10.4. Dossiê de fundação

Cobrir identidade/propósito; visão do produto concluído; auditoria interna; pesquisa externa e comunidades; UX, acessibilidade e jornadas; domínio, entidades, regras e estados; arquitetura, subsistemas, dependências e ownership; dados, persistência, portabilidade, migração, recuperação; integrações e contratos; segurança e privacidade; desempenho e plataforma; confronto crítico e decisões; especificação com requisitos, riscos e aceite; testes e evidências; roadmap e mandato. Incluir índice, precedência, histórico e fontes. Não copiar a arquitetura do Numa para outros domínios. Para produto novo sem código, auditar referências e legado pertinente e registrar ausência de baseline.

Cada requisito material deve ter identificador, fonte, comportamento normal e falhas, dependências, critérios de aceite, método de prova e estado. Separar explicitamente observado, documentado, proposto, testado e pendente. Preservar decisões rejeitadas e razões; não criar roadmap ou autoridade concorrentes.

### 10.5. Teste de reconstruibilidade

Para fundação integral, um revisor independente da autoria recebe somente as fontes canônicas e deve reconstruir a descrição do produto pronto, explicar as jornadas, regras, dados, autoridade, integrações, falhas e critérios de aceitação. Confrontar respostas com o mandato e a matriz de requisitos; registrar lacunas materiais e retornar ao estudo. Não simular independência nem alegar que quantidade de documentos prova entendimento. Quando revisor ou ambiente não estiver disponível, declarar bloqueio e prosseguir apenas no trabalho independente que não dependa do gate.

Fiscalização documental: revisar cobertura, links, rastreabilidade e aderência aos gates; checks automatizados verificam estrutura, não substituem entendimento. A integração e eventual alteração dos checks continuam governadas pelas normas existentes.
