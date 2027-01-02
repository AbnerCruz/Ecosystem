# AGENTS.md — Instruções operacionais para agentes

## Entrada rápida para a Operação Fundação [#1107](https://github.com/AbnerCruz/Ecosystem/issues/1107)

**Mai coordena. Próxima entrega: S1 completo e utilizável.** Antes de escolher app, rota, referência visual ou APK, consulte o [mapa do Abi](docs/eco/README.md#mapa-do-abi). Aqui Mai designa a coordenação. O produto Mai começa pelas conversas. O registro técnico e os artefatos antigos não definem a seleção de produtos. Comece pelo [roteiro curto](docs/proposals/eco-retomada-20261214/PROMPT.md) e pelo último registro pertinente do [quadro único #1113](https://github.com/AbnerCruz/Ecosystem/issues/1113). Confirme responsável, base, head, checks e aceite antes de abrir outra frente. Preserve o trabalho em curso. O roteiro orienta a execução e não substitui as leituras da §1.

A [decisão de 10/12](https://github.com/AbnerCruz/Ecosystem/issues/1107#issuecomment-7583537691) dispensa G2 para iniciar implementação e testes em branches da #1107. Registre a dispensa. G2 não foi aprovado. Permanecem as demais regras, inclusive as de integração, dados, produção e distribuição. Fora desta missão vale o protocolo geral.

> **Direção Eco (DEC-0072):** leia [ADD-0038](docs/governance/addenda/ADD-0038-fundacao-eco.md) e [a fundação](docs/eco/README.md). Nomes históricos no código e registro não constituem produtos adicionais. Hub orientado ao usuário; Lunet Hub com IDE code-first, lojas e launcher; Mai e Fantasy. [ADD-0039 / DEC-0073](docs/governance/addenda/ADD-0039-webook.md) inclui WeBook na direção aprovada; a restrição documental daquelas missões conserva seu escopo original. Lunet, Fantasy e WeBook ficam suspensos na #1107.


## Publicação no Abihub

Antes de preparar uma versão ou recuperar uma tentativa, leia o [procedimento de publicação e retomada](docs/distribution/abi-fleet.md). Identifique a edição e o canal, confira a última entrega pública e verifique a fila existente do Eco-Deploy. Informe a última etapa comprovada e o que falta. Não repita uma assinatura incerta nem publique em outro canal para compensar uma falha.

## Diretriz vigente: automação plena (DEC-0065 / ADD-0035)

[ADD-0035](docs/governance/addenda/ADD-0035-automacao-plena-sem-validacao-no-aparelho.md) prevalece sobre o que divergir abaixo: **sem etapa de validação no aparelho e sem aprovações.** Tudo integra quando o estado combinado com a `main` está verde, inclusive governança, workflows, segurança, dados e distribuição; só a classe `extreme` (o próprio portão de integração, chaves de assinatura) e o estágio da versão esperam o proprietário. Não crie validação humana pendente: diga em `known_issues` o que não foi testado no aparelho, e nunca apresente CI, headless ou emulador como teste no aparelho. A cada integração, informe ao proprietário em linguagem simples o que de fato foi implementado.

## Diretriz anterior de autonomia e entrega (DEC-0063 / ADD-0034)

[ADD-0034](docs/governance/addenda/ADD-0034-autonomia-integracao-releases.md) prevalece sobre a exigência anterior de label: PR pronto, escopo autorizado e todos os checks verdes integram automaticamente. Cada app cujo código mudou recebe release própria; estágio alfa/beta/dev/estável pertence exclusivamente ao usuário, agente apenas incrementa número. Claude tem máxima no Urbe, sem autoridade sobre governança do Ecosystem, própria concessão ou estágio. Pendência bloqueia só a ação dependente; registrar proposta de mudança da regra e avançar trabalho independente autorizado. Governança não é contornada; review do proprietário vinculada ao head substitui label quando necessária. CI não significa DEVICE.


> **Autoridade:** operacional, subordinada ao [`MANIFEST.md`](MANIFEST.md) (ver §24 do manifesto).
> Este arquivo **não substitui** o manifesto. Em caso de divergência, o `MANIFEST.md` prevalece e a divergência deve ser corrigida aqui.

---

## 1. Protocolo obrigatório de trabalho

**Diretriz geral do proprietário (01/11/2026):** todo trabalho de agentes, em todos os Products, segue o [Protocolo de Estudo, Consolidação e Desenvolvimento](docs/governance/protocolo-estudo-desenvolvimento.md). Antes de implementar, realizar auditoria interna → pesquisa externa com código e documentação → escuta crítica das comunidades (aprovam/rejeitam/desejam) → confronto com o código e a identidade do produto → consolidação em tarefas verificáveis → implementação com TDD, integração e evidência, quando autorizada. Missão somente de estudo não permite modificação do produto. Não pular etapas por urgência; reaproveitar investigações válidas, sem presumir que ainda correspondem à main. **Enquanto algo aguarda CI, revisão ou dispositivo, avançar trabalho independente**, respeitando demais agentes, limites reais de execução e gates da governança. Este protocolo complementa — e não substitui — MANIFEST, NN e decisões vigentes. Para fundação, reescrita, produto novo ou mudança transversal, aplicar também a §10 do mesmo protocolo: dossiê reconstruível, gates G0–G4 e produção somente com G2 da fatia autorizada. O dossiê do Numa é referência de cobertura, não de arquitetura obrigatória. Em correções locais, aplicar proporcionalmente.

Todo agente que trabalhe neste repositório deve, nesta ordem:

1. ler [`MANIFEST.md`](MANIFEST.md);
2. ler integralmente a seção `0.1 NON-NEGOTIABLES` do `MANIFEST.md` (a seção 2 abaixo é a reprodução operacional, não o original);
3. ler [`ecosystem.json`](ecosystem.json);
4. identificar o componente afetado pela tarefa;
5. ler os documentos normativos daquele componente (SPEC, ROADMAP, `AGENTS.md` local, ADRs e contracts relacionados);
6. verificar o estado atual do Git (`git status`, `git log`, branch atual);
7. verificar branches, PRs, tarefas e handoffs relevantes (`docs/governance/handoffs/`, [`docs/governance/decisions.json`](docs/governance/decisions.json)), incluindo decisões já tomadas e adendos do proprietário em [`docs/governance/addenda/`](docs/governance/addenda/) — eles estão no topo da hierarquia de autoridade;
8. declarar o escopo da tarefa;
9. identificar quais `NN-XXX` são relevantes para a tarefa;
10. respeitar boundaries ([`ARCHITECTURE.md`](ARCHITECTURE.md) §4);
11. implementar;
12. testar;
13. verificar — no mínimo `dotnet run tests/consistency/Check.cs` (ver §5);
14. documentar (documentação atualizada no mesmo conjunto de mudanças que o código);
15. registrar handoff/resultado em `docs/governance/handoffs/` (ver [`docs/governance/communication.md`](docs/governance/communication.md));
16. não declarar conclusão sem evidência ([`docs/governance/definition-of-done.md`](docs/governance/definition-of-done.md)).

Quando uma tarefa tocar **arquitetura, governança, migração, protocolo ou contrato**, o agente deve consultar diretamente a fonte normativa relevante — resumos (inclusive este arquivo) nunca bastam (NN-010, MANIFEST §52). O handoff de uma tarefa estrutural deve registrar os documentos normativos consultados e os `NN-XXX` considerados, com evidência de que foram respeitados.

---

## 1.1 Escopo de solicitação e prioridade de plataforma (PLAT-001)

**O escopo explícito da tarefa vence a prioridade genérica.** "Continue o Urbe", "continue o Lunet" e uma Issue de Product identificada significam trabalhar no respectivo Product e seu roadmap, seguindo as decisões vigentes. **"Continue o Ecosystem" sem Product nomeado significa trabalhar no núcleo da plataforma**, não escolher livremente uma feature de qualquer aplicativo apenas por ela viver no monorepo.

Antes de reivindicar nova tarefa de pedido global, o agente deve:

1. consultar as autoridades de estado atuais (ROADMAP.md para fases/gates; Issues e PRs para trabalho em curso; handoffs para evidências; ecosystem.json para componentes);
2. selecionar **um item global acionável**, priorizando fechar bloqueios reais de gates, implementar o próximo slice do núcleo e provar capacidades reutilizáveis; registrar Issue, branch, escopo e próxima ação;
3. se o próximo item global estiver waiting/blocked, identificar **o bloqueador específico**. Só atuar num Product quando a mudança for um pré-requisito rastreável do item global, com autorização de seu roadmap e do ADR correspondente; caso contrário escolher outra tarefa de plataforma acionável;
4. não inventar conclusão, acesso permanente a agentes, background scheduler ou aprovação: trabalho simultâneo existe apenas quando agentes foram efetivamente acionados e seus PRs/Issues o demonstram;
5. verificar em todo trabalho de Product a oportunidade de reuso por reuse_assessment (ADR-0011/NN-022): possível candidato **não** autoriza extração ou segundo contrato.

**Se houver múltiplos agentes efetivamente ativos**, planejar pelo menos uma frente de núcleo quando existir trabalho global acionável e não retirar unilateralmente a tarefa de um agente de Product já designado. A alocação é uma regra de delegação, não promessa de execução autônoma nem quota de PRs. A rastreabilidade e a integração seguem docs/governance/multi-agent.md §7 e docs/architecture/platform-execution.md.

Mudanças de prioridade **não** derrubam gates, antecipam UC-21/Fase 8, abrem permissões ou promovem abstrações sem segundo consumidor. Qualquer exceção que mude direção aprovada exige ADR/decisão (NN-011); o agente continua pelo trabalho seguro que não dependa dessa exceção.

---

## 1.2 Urbe: direção universal para todos os agentes (DEC-0051 / ADR-0034, sobre DEC-0043 / ADR-0032)

**Ordem explícita do proprietário, aplicável a todo agente presente ou futuro** (Claude Code, Codex, ChatGPT, Copilot, automações e agentes de planejamento, desenvolvimento, revisão e integração) ao tocar Urbe. **Não é orientação opcional nem decisão de um agente isolado.** Esta seção não substitui as fontes normativas; leia [ADD-0028](docs/governance/addenda/ADD-0028-urbe-sem-simulacao-visual.md), [ADR-0034](docs/adr/0034-urbe-sem-simulacao-visual.md), [ADD-0020](docs/governance/addenda/ADD-0020-urbe-e-a-1-8-4-nativo-sem-web.md), [ADR-0032](docs/adr/0032-urbe-ui-nativa-sem-webview.md), [PRODUCT-DIRECTION](apps/urbe/docs/csharp/PRODUCT-DIRECTION.md) e [ROADMAP C#](apps/urbe/docs/csharp/ROADMAP.md).

- **Sem a simulação visual (DEC-0051 / ADD-0028, 22/10/2026).** O mundo procedural, a cidade (casas, bairros, ruas), o mapa, a vida (moradores, fauna, clima, eventos), as decorações e tudo o que só existe por eles **saíram do produto**. A simulação está **congelada** no ramo `urbe-simulacao-congelada` (commit `9c13dc2e`) até o proprietário decidir como substituí-la. **Nenhum agente a reintroduz, nem em parte, nem por paridade com a 1.8.4.** `TheSimulationIsNotInTheProduct` (teste de arquitetura) fiscaliza.
- **O produto é o mesmo:** notas Markdown locais numa pasta real.
  - Explorer, editor (Visual e Fonte) e sintaxe do Urbe.
  - Modelos, voz e widget.
  - Páginas e estúdio, assistente, plugins.
  - Backups, importação, lixeira e histórico.
  A base do app passa a ser a **Área de trabalho** (DEC-0053 / [ADD-0030](docs/governance/addenda/ADD-0030-urbe-area-de-trabalho.md)): projetos (pastas do topo) como caixas de vidro com catálogo em grid, e o Explorer como barra lateral em árvore. Até a primeira fatia (UC-84), o Explorer ocupa a tela. Editor e painéis abrem por cima; na abertura o app volta para a última nota. A direção de "criador e produtor de artefatos" continua (UC-35).
- **Substituto da simulação (DEC-0052 / [ADD-0029](docs/governance/addenda/ADD-0029-urbe-conexoes-no-lugar-da-simulacao.md)):** conexões calmas, com posições estáveis, céu à noite, quase sem movimento e foco ao tocar, e não o grafo de forças do Obsidian. Ordem: UC-71 (conexões da nota aberta), depois UC-72 (constelação do vault). Nunca a base do app; nada da simulação volta.
- **Entrega alvo:** cliente **C# nativo** para **Android primeiro, Windows depois**, sem WebView/HTML/CSS ou nova distribuição web. Domínio em `Urbe.Core`; interface em `csharp/src/Urbe.Client` (Avalonia); heads `Urbe.Android`/`Urbe.Desktop`. A casca Blazor (`Urbe.UI`, `Urbe.App`, `Urbe.Web`) foi retirada (UC-34); não criar outro cliente.
- **Sem paridade com a 1.8.4 e sem limitadores (DEC-0059 / [ADD-0033](docs/governance/addenda/ADD-0033-urbe-sem-paridade-com-a-1-8-4-e-sem-limitadores.md), 29/10/2026):** a 1.8.4-beta em `apps/urbe/` (intocada) **deixou de ser referência** de comportamento. Nada é mantido igual a ela por ser legado, e os oráculos dela são testes de regressão que mudam junto com as melhorias. Ler vaults antigos continua (são dados da pessoa). O rumo vem das observações do proprietário (FeaturesCheck, plano de consolidação Numa, ROADMAP C#), menos os itens congelados. **Não pôr limitadores na experiência para contornar um problema:** quando um limite é inevitável, ele fica no máximo possível e é explicado. **O desenvolvimento não para:** ao fechar um item, seguir para o próximo. Recursos novos de escrita são sintaxe `.md`. Experiência de usuário topo de linha ([ADD-0026](docs/governance/addenda/ADD-0026-urbe-experiencia-de-usuario-topo-de-linha.md), `apps/urbe/docs/csharp/UX.md`) e desempenho primeiro (ADD-0024) valem para tudo.
- **Dados das notas:** id, datas e pastas das notas têm uma autoridade só, `.urbe/notas.json` (`NoteLibrary`). Num vault sem registro, vêm uma vez do `.urbe/mapa.json` da 1.8.4. `.urbe/mapa.json` e `.urbe/mundo.json` **nunca são apagados nem reescritos**, para o ramo congelado e uma substituição futura os encontrarem.
- **Continuidade sem retrabalho:** ao receber `continue o Urbe`, inspecionar a `main`, PRs, Issues, CI e handoffs **antes** de escolher a próxima lacuna verificável, e avançar **um incremento concreto** com teste, PR e handoff. Não alegar conclusão sem DEVICE quando o requisito depende do aparelho (NN-017).
- **Dados e publicação:** nada do usuário se perde; gravação sempre verificada; nunca prometer salvamento quando só houver memória. A beta (`app.urbe.csharp`) atualiza por cima da instalada. Não liberar release sem os gates e decisões aplicáveis. Integração passa pelo integrador governado, sem merges manuais não autorizados.

**Precedência:** DEC-0059/ADD-0033 substituem a parte de DEC-0045/ADD-0022 que mantinha a 1.8.4 como referência; DEC-0053/ADD-0030 substituem a parte de DEC-0051/ADR-0034 que faz do Explorer a base do app; DEC-0051/ADR-0034 substituem a parte de DEC-0043/ADR-0032 que fazia da cidade a interface; DEC-0043/ADR-0032 substituem o caminho de UI Blazor do ADR-0025. Qualquer roadmap/PR/README anterior que os contradiga é histórico e deve ser reconciliado, **não usado como desculpa para regredir**. Se houver bloqueio real, registrar qual e prosseguir na próxima fatia segura do produto.

## 1.3 IA unificada — diretriz permanente (DEC-0050 / ADR-0033)

Ao tocar IA de qualquer Product, ler [ADD-0027](docs/governance/addenda/ADD-0027-unificacao-da-ia-do-ecosystem.md), [ADR-0033](docs/adr/0033-unificacao-incremental-da-ia.md) e a [matriz auditada](docs/architecture/audits/ai-unification-2026-10-16.md), além do código/testes atuais. Urbe nativo é referência funcional/UX; AgentRuntime.Core existente é referência de infraestrutura. Não copiar assistentes, criar terceiro Runtime, dependência entre Products ou obrigatoriedade do Hub. Extração exige review NN-022/contrato/consumidores reais; não trocar o loop do Urbe sem paridade. Preservar melhorias recentes, permissões, isolamento, segredos nativos e regras financeiras por produto, inclusive RPG pay-as-you-go sem teto obrigatório. Teste headless não significa integração no APK nem DEVICE. Estado vivo em Issues/PRs; o snapshot de auditoria não o substitui.

## 1.4 Linguagem de design do Ecosystem (DEC-0069 / ADD-0037, revisão 28/11/2026)

Toda interface de Product segue [o contrato global v2](docs/design/linguagem-visual.md): papéis semânticos, estados, acessibilidade, adaptação, evidência e coerência; **não** uma paleta, tema ou layout obrigatório. [Tokens](docs/design/tokens.json) no namespace global são a referência v2. A raiz v1 é compatibilidade dos consumidores existentes. Cada Product declara versão e perfil, preserva sua identidade e pode adaptar valores e componentes ao domínio. Não copiar a interface do Lunet para outro Product, nem de qualquer Product para todos. Referências de claro/escuro, cor, tipografia, densidade e movimento são pontos de partida; não limites arbitrários. Antes do PR, checklist §9, testes e capturas; registrar mudanças de contrato global e versão. NN-002/NN-022 permanecem.

## 2. NON-NEGOTIABLES (reprodução operacional de MANIFEST §0.1)

Estas invariantes são **obrigatórias**. Nenhuma pode ser removida, suavizada, ter seu escopo alterado ou ser tratada como recomendação. A matriz legível por máquina que associa cada invariante aos mecanismos de fiscalização é [`docs/governance/enforcement-matrix.json`](docs/governance/enforcement-matrix.json). A impossibilidade de automatizar uma regra **não** autoriza sua remoção.

Legenda de mecanismos (MANIFEST §0.2): `DOC` documentação normativa · `SCHEMA` validação de manifest/contract · `TEST` teste automatizado · `ARCH` teste de architecture/boundary · `CI` pipeline obrigatório · `REVIEW` revisão humana ou de agente independente · `ADR` decisão arquitetural formal · `DEVICE` validação em aparelho · `RUNTIME` observabilidade/verificação em execução.

### NN-001 — Uma única autoridade por conceito
Nenhum estado importante pode ter duas fontes canônicas concorrentes. Aplica-se, entre outros, a: versão, estado de tarefa, manifest, capability, contrato, roadmap, ownership de dados, estado de agente e configuração persistida. Caches, índices e projeções podem existir, mas **devem declarar sua fonte de verdade**.
**Enforcement obrigatório:** documentação de ownership; manifests; testes de consistência quando automatizáveis; o CI **deve falhar** quando duas autoridades declaradas forem detectáveis automaticamente.

### NN-002 — Monorepo não significa monólito
Urbe, Lunet2D e Hub permanecem produtos independentes. É **proibida** dependência direta `Urbe → Lunet2D` e `Lunet2D → Urbe`. Integração ocorre apenas por contracts/capabilities/adapters apropriados.
**Enforcement obrigatório:** architecture tests; dependency graph; CI de boundaries.

### NN-003 — O Hub jamais é dependência essencial dos produtos
O Hub é Control Plane, Host geral, Registry e Launcher; **não** é requisito para o funcionamento essencial do Lunet2D ou do Urbe. Com o Hub ausente, offline, desatualizado ou quebrado, os produtos continuam funcionando em seu domínio essencial.
**Enforcement obrigatório:** testes de execução standalone; ausência de dependência obrigatória do Hub no grafo arquitetural; gate de release dos produtos sem Hub.

### NN-004 — Não existe `shared` sem responsabilidade
É **proibido** criar área genérica para código "compartilhado" sem dono conceitual claro. Todo componente compartilhado deve declarar: responsabilidade, contrato, consumidores, owner, compatibilidade e motivo da extração.
**Enforcement obrigatório:** revisão arquitetural; manifesto de componentes; check de diretórios proibidos/genéricos, quando aplicável.

### NN-005 — C# é padrão, não justificativa para reescrita
Nova infraestrutura compartilhada usa C# por padrão. Isso **não** autoriza reescrita geral do Urbe. Migração de código existente exige benefício demonstrável, estratégia incremental, testes e preservação de comportamento/dados.
**Enforcement obrigatório:** qualquer reescrita estrutural exige ADR; roadmap específico; testes de compatibilidade; aprovação explícita quando houver mudança relevante de produto/dados.

### NN-006 — Capability é contrato, não integração improvisada
Toda capability pública ou compartilhada deve ter contrato explícito com, no mínimo: ID estável, versão, provider, inputs, outputs, erros, permissões, lifecycle e política de compatibilidade. Integrações especiais "só para este caso" são dívida arquitetural e devem ser justificadas.
**Enforcement obrigatório:** schema/contract validável; contract tests; compatibility checks.

### NN-007 — Uma Tool não conhece o Host concreto
Ferramentas compartilháveis **não podem** depender de nomes ou implementações concretas de Hosts. É proibida lógica equivalente a `if host == Lunet` / `if host == Hub` / `if host == Urbe` quando a diferença pode ser expressa por capability/context/contract.
**Enforcement obrigatório:** dependency tests; revisão de imports/references; contract tests em pelo menos dois Hosts quando a Tool for declarada multi-host.

### NN-008 — Nenhum agente realiza trabalho invisível
Toda execução relevante de agente deve ser observável. Deve ser possível descobrir, conforme o estágio permitir: Agent ID, projeto/componente, task ID, estado, branch, commit, PR, arquivos impactados, trabalho concluído, verificações, bloqueios, próxima ação declarada, decisões necessárias e custo, quando aplicável.
**Enforcement obrigatório:** schema de task/handoff; validação automática dos registros; tarefas **não podem** ser consideradas concluídas sem handoff/resultado verificável.

### NN-009 — Conversa não é fonte de verdade permanente
Decisão material tomada em chat, reunião ou interação com IA **deve** ser persistida em fonte canônica antes de sustentar implementação duradoura. "Foi decidido em uma conversa" não é documentação suficiente.
**Enforcement obrigatório:** decisão estrutural → ADR ou documento normativo equivalente; decisão de produto → SPEC/requirements/roadmap conforme aplicável; handoff deve apontar para a fonte persistida.

### NN-010 — Resumo nunca substitui documento normativo
Resumos (incluindo este `AGENTS.md`) servem para navegação e contexto rápido; **nunca** substituem `MANIFEST.md`, contracts, SPECs, ADRs ou outras fontes normativas. Quando a tarefa toca arquitetura, governança, migração, protocolo ou contrato, o agente **deve** consultar diretamente a fonte normativa relevante.
**Enforcement obrigatório:** `AGENTS.md` exige essa leitura (§1 acima); handoff de tarefa estrutural deve registrar quais documentos normativos foram consultados.

### NN-011 — Mudança arquitetural exige decisão explícita
Agentes podem decidir autonomamente detalhes locais de implementação. Agentes **não podem** alterar silenciosamente: boundaries, protocolo, ownership, modelo de dados, compatibilidade pública, responsabilidade de componente, lifecycle de produto ou decisão consolidada. Essas mudanças exigem ADR e, quando afetarem direção do produto ou risco relevante, decisão do proprietário.
**Enforcement obrigatório:** ADR check; review gate; traceability entre ADR e mudança.

### NN-012 — Histórico Git deve ser preservado nas migrações
Migrar Urbe, Lunet2D ou outro projeto para o monorepo **não** autoriza descartar histórico relevante. Copiar apenas o snapshot atual é insuficiente.
**Enforcement obrigatório:** plano de migração documentado; verificação de commits/tags relevantes; auditoria pós-migração.

### NN-013 — Migração e refatoração não são a mesma tarefa
Mover um projeto para o monorepo deve preservar comportamento. Refatoração, reorganização funcional, limpeza e mudanças de arquitetura ocorrem em itens separados, salvo necessidade técnica inevitável explicitamente documentada.
**Enforcement obrigatório:** PRs/commits de migração com escopo restrito; auditoria de diff; testes antes/depois.

### NN-014 — Produtos possuem lifecycles e versões independentes
O monorepo tem histórico comum. Urbe, Lunet2D, Hub e componentes públicos **não** são obrigados a compartilhar versão ou release. Mudança em um produto não cria artificialmente release de outro.
**Enforcement obrigatório:** manifests de produto; pipelines seletivos; versionamento independente.

### NN-015 — GitHub não é IPC
GitHub é registro de desenvolvimento, distribuição e colaboração. **Não** deve ser usado como mecanismo primário de comunicação runtime entre aplicativos.
**Enforcement obrigatório:** runtime integration deve utilizar contratos/transportes próprios; qualquer exceção exige ADR.

### NN-016 — Permissões precedem autonomia forte
Agentes, plugins, tools e services **não** recebem acesso irrestrito por conveniência. Acesso a filesystem, projeto, Git, GitHub, build, network, assets, execução e outras operações sensíveis deve ser explicitamente modelado.
**Enforcement obrigatório:** permission model; permission declaration nos manifests; deny-by-default quando aplicável.

### NN-017 — CI verde não equivale a validação completa
Testes automáticos são necessários, mas **não** substituem validação humana quando o requisito depende de: dispositivo real, Android lifecycle, toque, layout, performance percebida, comportamento visual ou instalação/atualização.
**Enforcement obrigatório:** gates distinguem `automated verified` de `human validated`; o roadmap **não** marca como concluído o que ainda depende de validação humana.

### NN-018 — “Done” exige evidência
Uma tarefa não está concluída porque um agente diz que terminou ou porque arquivos foram alterados. Quando aplicável, conclusão exige: implementação, integração, testes, verificação, documentação, compatibilidade, CI, evidência e validação humana, quando necessária.
**Enforcement obrigatório:** Definition of Done; status machine; links/evidências no handoff.

### NN-019 — Identidade importante deve ser estável
Projetos, capabilities, contracts, tasks, agent messages e outros elementos de longa duração **devem** ter IDs estáveis. Nomes de exibição podem mudar; identidade não depende apenas do nome.
**Enforcement obrigatório:** schemas com IDs; validação de unicidade; migração explícita quando um ID realmente precisar mudar.

### NN-020 — A plataforma deve reduzir, não aumentar, a complexidade total
Nenhuma abstração compartilhada merece existir apenas por parecer elegante. Um novo runtime, package, SDK, service ou framework compartilhado **deve demonstrar** que reduz duplicação, acoplamento ou custo de evolução. Se a plataforma bloquear o avanço de Urbe e Lunet2D sem benefício proporcional, a abstração deve ser reavaliada.
**Enforcement obrigatório:** critério de criação de componente (MANIFEST §48); ADR para abstrações estruturais; revisão periódica de dívida e custo de integração.

### NN-021 — O estado real do ecossistema nunca pode ficar implícito
Se algo existe, deve ser descobrível. Se depende de outro componente, deve ser declarado. Se mudou, deve existir histórico. Se quebrou, deve aparecer. Se um agente está trabalhando, deve ser observável. Se depende do proprietário, deve aparecer como decisão pendente. Se foi concluído, deve possuir evidência.
**Enforcement obrigatório:** manifests; status model; observability; traceability; o Hub deve consumir essas fontes em vez de inventar estado.

### NN-022 — Nenhuma abstração compartilhada sem redução de complexidade total
Antes de extrair algo para `platform/`, `workspaces/` ou `tools/`, deve ser respondido: (1) qual complexidade é removida; (2) quais consumidores reais existem; (3) qual contrato estabiliza a relação; (4) qual custo novo de versionamento/integração surge; (5) por que o saldo final é positivo. Se isso não puder ser demonstrado, o componente permanece onde está.
**Enforcement obrigatório:** ADR ou registro arquitetural para extrações relevantes; pelo menos um teste de consumidor real; revisão de boundary.

### NN-023 — Produtos distribuíveis não dependem da distribuição do Hub
Um Product declarado distribuível deve poder ser empacotado, publicado, instalado, atualizado e utilizado em seu domínio essencial **sem exigir que o Ecosystem Hub seja distribuído ao usuário final**. Complementa NN-003 e não a substitui: NN-003 trata do *funcionamento*, NN-023 da *distribuição*. O Hub pode permanecer privado/interno e nunca ser publicado; isso não pode impedir a distribuição completa de nenhum Product.
**Enforcement obrigatório:** dependency graph; packaging; release pipeline; testes standalone; validação de Distribution Profile; CI; DEVICE, quando aplicável.

---

## 3. Autonomia e decisões

- **Pode decidir sozinho** (MANIFEST §22.4): detalhes de implementação dentro de contratos aprovados que não mudem produto, boundary, compatibilidade, dados, decisão consolidada nem adicionem tecnologia estrutural sem necessidade.
- **Não pode decidir sozinho:** tudo listado em NN-011. Registre um ADR com status `Proposto` e uma entrada `pending` em [`docs/governance/decisions.json`](docs/governance/decisions.json), no formato de MANIFEST §22.3.
- **Nunca** transforme preferência própria em decisão do proprietário, nem inferência em requisito (MANIFEST §53). Separe `FATO OBSERVADO`, `INFERÊNCIA`, `PROPOSTA` e `DECISÃO`.
- **Toda decisão pendente e toda validação humana pendente devem aparecer no portal, com o objeto** a decidir/validar (DEC-0007): entrada `pending` em `decisions.json` com `related`; verificação humana pendente em handoff com `object`. Nunca peça decisão só no chat. Regras em [`docs/governance/communication.md`](docs/governance/communication.md) §9. O proprietário responde clicando na alternativa no portal (ADR-0007) e aprova/reprova validações humanas com **Aprovar**/**Reprovar** (ADR-0008); **um agente nunca responde uma decisão ou validação pendente por ele, nem cria a Issue de resposta** (MANIFEST §23.2). Depois de uma decisão registrada, aplique suas consequências nos documentos dependentes.
- **Feature nova nasce no Product** (local-first; ADR-0011, [`docs/architecture/local-first.md`](docs/architecture/local-first.md)): "quero X no Urbe/Lunet" = implementar em `apps/<id>`, sem pedir ao proprietário que classifique Tool/Service/Library. Registre o potencial de reuso no handoff (`reuse_assessment`: `product-specific`, `possible-candidate`, `external-consumer-exists`). Segundo consumidor real ⇒ **Extraction Review** (NN-022 → ADR do Ecosystem → contrato), nunca extração automática; sem saldo positivo, continua local.
- **Estado volátil tem uma autoridade só** ([`docs/governance/state-drift.md`](docs/governance/state-drift.md), ADR-0010): não copie fase, status de componente ou andamento em README/ARCHITECTURE; aponte para a autoridade. Ao encerrar uma tarefa: Issue fechada com `state:done`, `[x]` no ROADMAP, handoff `done`. Tarefa `[~]` exige Issue aberta com `state:<estado>`. `CHK-STATE-CONSISTENCY` fiscaliza.
- **Estado vivo das tarefas** fica em Issues do GitHub; o ROADMAP é a autoridade de escopo e IDs; handoffs registram resultado e evidência (DEC-0003, [`communication.md`](docs/governance/communication.md) §8).
- **Arquitetura não é distribuição; Product Shell não é Hub; Connections é UX, não arquitetura paralela.** Conceitos de Product Shell, Context, Distribution Profile, Store × Library e estratégia first-party: [`docs/architecture/product-model.md`](docs/architecture/product-model.md) e [`docs/architecture/distribution.md`](docs/architecture/distribution.md) (ADD-0002). São conceitos registrados, **não** autorização para criar código, diretórios, Services ou abstrações (NN-020, NN-022).
- **Tudo é no Ecosystem** ([ADD-0023](docs/governance/addenda/ADD-0023-tudo-no-ecosystem-e-conteudo-dentro-do-urbe.md) / DEC-0046): a fonte canônica de cada Product é `apps/<id>/` **neste repositório** (`path` em `ecosystem.json`), e integração e publicação acontecem aqui, pelos pipelines diretos (ADD-0015, [`direct-releases.md`](docs/distribution/direct-releases.md)). `AbnerCruz/Urbe` e `AbnerCruz/Lunet2D` não são lugares de desenvolvimento. **Nenhum agente dispara, exige ou anuncia como pendente a sincronização com esses espelhos.** Apagá-los ou arquivá-los é item próprio.
- **Trabalho em paralelo e integração** ([`docs/governance/multi-agent.md`](docs/governance/multi-agent.md), ADR-0014, ADR-0015): o mundo pode ter mudado enquanto você trabalhava. Registre `base_commit` no handoff; ao terminar, handoff em `review` (ou `done` se só faltar a integração; agente terminou ≠ tarefa concluída ≠ integrado) e **PR pronto para revisão** (mudança em `apps/<id>` sempre abre PR, que dispara o CI do Product). **Quem integra é o integrador automático** (`integrate.yml`): ele testa o estado combinado com a `main` atual, classifica a mudança com a política da `main` ([`docs/governance/integration-policy.json`](docs/governance/integration-policy.json)) e — **escopo autorizado verde integra sem label; alteração de governança/autoridade ou estágio exige decisão do proprietário (ADD-0034)**. Conflito ou check vermelho volta para você no PR (label `precisa-reconciliar`): merge da `main` na branch, reconciliação **semântica** (nunca `--ours/--theirs` às cegas em arquivo normativo) e envie. Se a mudança é crítica fora das zonas da política, escale no handoff (`criticality`). Não integre à mão; nenhuma label autoriza governança. Nunca simule eventos/reviews do proprietário. Sem lock.
- **Só o crítico chega ao proprietário** ([ADD-0012](docs/governance/addenda/ADD-0012-automatico-por-padrao-humano-para-o-critico.md), [`communication.md`](docs/governance/communication.md) §9.1): decisão crítica (direção nova) → DEC no portal; efeito crítico dentro do escopo já autorizado → PR verde automático; alteração reservada de governança/estágio → review do proprietário no head; validação humana crítica → `critical: true`. Bug, feature autorizada, refatoração, testes, UI e documentação não vão ao proprietário.
- **Portal web (`site/`)** é projeção, nunca fonte de verdade: não escreva nele dados que tenham autoridade em outro lugar (ADD-0001, [`docs/architecture/portal.md`](docs/architecture/portal.md)).
- **Hierarquia de autoridade** (MANIFEST §24): decisão registrada do proprietário > `MANIFEST.md` > ADRs aprovados > `ARCHITECTURE.md` e contracts > SPEC > ROADMAP > tarefa/Issue > handoffs > comentários informais > inferências.

## 4. Comunicação e handoff

Regras completas: [`docs/governance/communication.md`](docs/governance/communication.md). Em resumo:

- Um handoff é um arquivo JSON em `docs/governance/handoffs/`, validado por [`docs/contracts/schemas/handoff.schema.json`](docs/contracts/schemas/handoff.schema.json).
- Um agente nunca escreve como outro agente e nunca inventa revisão, aprovação ou decisão (MANIFEST §23.2).
- Não sobrescreva trabalho de outro agente para resolver divergência (MANIFEST §23.3).
- Segredos, tokens e chaves nunca entram em commits, logs ou handoffs (MANIFEST §30.2).

## 5. Verificação local

```bash
dotnet run tests/consistency/Check.cs
```

Requer .NET SDK 10+. O mesmo check roda no CI ([`.github/workflows/consistency.yml`](.github/workflows/consistency.yml)). Detalhes: [`tests/consistency/README.md`](tests/consistency/README.md).

## 6. Instruções locais

Componentes podem ter `AGENTS.md` próprio (ex.: `apps/lunet2d/AGENTS.md`). A regra local complementa esta; **não pode contradizê-la** (MANIFEST §26).

## 7. Distribuição direta (ADD-0015 / DEC-0031 / ADD-0023)

Cada Product publica pelos seus pipelines diretos no Ecosystem (ADD-0015; ver
docs/distribution/direct-releases.md). Não há passo de sincronização com
repositórios espelho no trabalho dos agentes (ADD-0023/DEC-0046). Publicação
com chave de teste continua proibida.
